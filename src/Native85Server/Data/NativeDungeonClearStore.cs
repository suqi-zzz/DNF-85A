using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeDungeonMemberPreparation(int AccountId, int CharacterId,
    NativeClearExperienceResult Experience, NativeCardReward Normal, NativeCardReward? Special,
    NativeCardReward Paid, int NormalCost, int PaidCost, byte MemberState,
    NativePaidCardCapacity Capacity, bool DuplicatePaidReward)
{
    public NativeQuestClearPlan? QuestClear { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ChampionBuff {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GoldCardDisabled { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte UnlockedDifficulty { get; init; }
}
internal sealed record NativeDungeonExperienceCredit(int CharacterId, int Requested, int BeforeExperience,
    int AfterExperience, byte BeforeLevel, byte AfterLevel);
internal sealed record NativeDungeonClearDocument(Guid RunId, int DungeonId, string ArchiveHash,
    NativeDungeonResult Result, NativeDungeonMemberPreparation?[] Members,
    NativeDungeonExperienceCredit[] ExperienceCredits, NativeQuestClearReceipt[] QuestItems, NativeCardRoundSnapshot Cards);
internal sealed record NativeStoredDungeonRound(NativeDungeonClearDocument Document, long Revision, bool Settled)
{
    internal string? BackupVersion { get; init; }
}
internal sealed record NativeDungeonClearPrepared(NativeStoredDungeonRound Stored, IReadOnlyList<LoadedCharacter> Members, bool Created)
{
    internal IReadOnlyList<NativeDungeonBestTimeResult> BestTimes { get; init; } = [];
    internal IReadOnlyDictionary<int,int[]> EventSlots {get;init;}=new Dictionary<int,int[]>();
}
internal enum NativeDungeonCardOperation { ScoreScroll, Rights, Select, Timeout }
internal sealed record NativeDungeonCardCommit(NativeStoredDungeonRound Stored, NativeCardRoundChange Change)
{
    public IReadOnlyList<LoadedCharacter> Members { get; init; } = [];
}
internal sealed record NativeDungeonPairPayout(int RequestedGold, int GoldDelta, IReadOnlyList<ItemGrant> Granted,
    WorldItem? DiscardedItem)
{
    public int MoneyAfter { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int OverflowMailId { get; init; }
    public WorldItem[] ItemsAfter { get; init; } = [];
}
internal sealed record NativeDungeonMemberReceipt(int AccountId, int CharacterId, IReadOnlyList<NativeDungeonPairPayout> Pairs);
internal sealed record NativeDungeonClearPaid(NativeStoredDungeonRound Stored, IReadOnlyList<LoadedCharacter> Members,
    IReadOnlyList<NativeDungeonMemberReceipt> Receipts, bool Applied);

internal sealed partial class LocalStore
{
    private const string DungeonRoundFormat = "native85-dungeon-clear-v4";

    internal NativeDungeonClearPrepared PrepareDungeonClear(INativeDungeonRun run, NativeDungeonResult result,
        NativePvfArchive archive, IReadOnlyDictionary<byte, CharacterTemplate> templates,
        IReadOnlyList<NativeDungeonMemberPreparation?> members, long? nowMilliseconds = null)
    {
        if (!run.CanReportResult || run.Scene.ArchiveHash != archive.ContentHash || result.DungeonId != run.Scene.DungeonId
            || result.ClearMilliseconds != unchecked((int)run.Clock.PlayingMilliseconds) || result.Difficulty != run.Scene.Difficulty
            || result.Difficulty > 4
            || result.QuestMaze != run.Scene.QuestMaze || members.Count != 4 || members.All(member => member == null))
            throw new InvalidDataException("奖励准备未绑定已完成的原生副本及其PVF版本。");
        var cardMembers = members.Select(member => member == null ? null
            : new NativeCardMember(member.AccountId, member.CharacterId, member.NormalCost, member.PaidCost,
                member.Paid, member.MemberState){GoldCardDisabled=member.GoldCardDisabled,ChampionBuff=member.ChampionBuff}).ToArray();
        NativeDungeonCardRound.ValidateMembers(cardMembers);
        foreach (var member in members.OfType<NativeDungeonMemberPreparation>())
        {
            if (member.Experience.Components.Count != 21 || member.Experience.Total > int.MaxValue)
                throw new InvalidDataException("结算经验必须由真实owner完整计算且属于当前已实现的有符号经验范围。");
            // Overflow-mail eligibility is not replaced by a successful
            // inventory grant. Its independent mail owner is still pending.
            if (member.Capacity.AllowOverflowMail)
                throw new InvalidDataException("溢出奖励须先接通独立邮件owner，本轮未准备或扣费。");
        }
        string preparationHash = HashDocument(new { run.InstanceId, ArchiveHash = archive.ContentHash, Result = result, Members = members });
        lock (_gate)
        {
            _pvfHistory.Preserve(archive); // durable before any reward/EXP commit refers to this hash
            using var db = Open(); using var transaction = db.BeginTransaction();
            var existing = ReadDungeonRound(db, transaction, run.InstanceId, archive);
            if (existing != null)
            {
                using var hash = db.CreateCommand(); hash.Transaction = transaction;
                hash.CommandText = "SELECT preparation_hash FROM native_dungeon_rounds WHERE run_id=$run";
                hash.Parameters.AddWithValue("$run", run.InstanceId.ToString("N"));
                if (!Equals(hash.ExecuteScalar(), preparationHash))
                    throw new InvalidDataException("同一副本已准备不同奖励，拒绝重抽或重复经验入账。");
                var owners = ReadDungeonMembers(db, transaction, existing.Document, templates, archive);
                transaction.Commit(); return new(existing, owners, false);
            }
            var normalized = new NativeDungeonMemberPreparation?[4]; var loaded = new List<LoadedCharacter>();
            var credits = new List<NativeDungeonExperienceCredit>(); var catalog = NativeItemCatalog.For(archive);
            var questItems = new List<NativeQuestClearReceipt>();
            var bestTimes = new List<NativeDungeonBestTimeResult>();
            var eventSlots=new Dictionary<int,int[]>();
            using var lookup = db.CreateCommand();
            lookup.Transaction = transaction;
            lookup.CommandText = "SELECT job FROM characters WHERE id=$character AND account_id=$account AND slot>=0";
            var characterId = lookup.Parameters.Add("$character", SqliteType.Integer);
            var accountId = lookup.Parameters.Add("$account", SqliteType.Integer);
            var mailed = new List<LocalCharacter>();
            for (int seat = 0; seat < 4; seat++)
            {
                var member = members[seat]; if (member == null) continue;
                characterId.Value = member.CharacterId;
                accountId.Value = member.AccountId;
                if (lookup.ExecuteScalar() is not long job || job is < 0 or > byte.MaxValue
                    || !templates.TryGetValue((byte)job, out var template))
                    throw new InvalidDataException("奖励准备角色不存在、账号归属不符或缺少职业模板。");
                // Any initialization or normalization must roll back with the reward.
                var before = LoadCharacter(db, transaction, member.AccountId, member.CharacterId, template, archive);
                int gained = checked((int)member.Experience.Total);
                var scored = run.Scene.OrdinaryDungeon ? RecordDragonTime(before,result) : before;
                var upgraded = NativeExperience.Add(scored, gained, template, archive);
                if (PostLevelQuestMail(db, transaction, before.Character.Level, upgraded, archive, _clock.GetUtcNow()))
                    mailed.Add(upgraded.Character);
                if (run.Scene.OrdinaryDungeon)
                {
                    var best = PlanDungeonBestTime(upgraded, result);
                    bestTimes.Add(best);
                    upgraded = best.Loaded;
                    if (member.UnlockedDifficulty > 0 && upgraded.Character.Level >= run.Scene.MinimumRequiredLevel)
                    {
                        var permissions = upgraded.State.DungeonPermissions ?? throw new InvalidDataException("副本权限尚未载入。");
                        if (member.UnlockedDifficulty != result.Difficulty + 1 || member.UnlockedDifficulty > 3)
                            throw new InvalidDataException("结算申请的副本难度与本局不符。");
                        if (permissions.GetValueOrDefault(result.DungeonId) < member.UnlockedDifficulty)
                            upgraded = upgraded with { State = upgraded.State with
                            {
                                DungeonPermissions = new Dictionary<int, byte>(permissions) { [result.DungeonId] = member.UnlockedDifficulty }
                            } };
                    }
                }
                var questApplied = NativeQuestClearRewards.Apply(member.QuestClear, upgraded, result.DungeonId, result.Difficulty, archive);
                upgraded = upgraded with { State = questApplied.State }; questItems.AddRange(questApplied.Receipts);
                if(run.Scene.EventDungeon && NativeDungeonCatalog.For(archive).Get(result.DungeonId) is
                    {RequiredItem.Consume:true,EventClearItems.Length:>0} section)
                {
                    var grant=InsertNativeItems(upgraded.State,section.EventClearItems,catalog);
                    upgraded=upgraded with {State=grant.State};
                    eventSlots.Add(member.CharacterId,grant.Changed.Select(c=>c.Slot).ToArray());
                }
                ValidatePreparedCard(member.Normal, upgraded, catalog); ValidatePreparedCard(member.Paid, upgraded, catalog);
                if (member.Special != null) ValidatePreparedCard(member.Special, upgraded, catalog);
                normalized[seat] = member with { Normal = member.Normal.Preview(upgraded.State, catalog),
                    Special = member.Special?.Preview(upgraded.State, catalog) };
                SaveDungeonCharacter(db, transaction, upgraded);
                credits.Add(new(member.CharacterId, gained, before.State.Experience, upgraded.State.Experience,
                    before.Character.Level, upgraded.Character.Level)); loaded.Add(upgraded);
            }
            // Start the native reward timer after archive preservation,
            // EXP/quest work and all reward preflight, not before that I/O.
            var cards = NativeDungeonCardRound.AfterRewardPreparation(run, cardMembers, nowMilliseconds);
            var document = new NativeDungeonClearDocument(run.InstanceId, result.DungeonId, archive.ContentHash,
                result, normalized, credits.ToArray(), questItems.ToArray(), cards.Snapshot());
            using var insert = db.CreateCommand(); insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO native_dungeon_rounds(run_id,dungeon_id,pvf_hash,preparation_hash,revision,format,document,settled,created_utc)
                VALUES($run,$dungeon,$pvf,$hash,0,$format,$document,0,$time)
                """;
            insert.Parameters.AddWithValue("$run", run.InstanceId.ToString("N")); insert.Parameters.AddWithValue("$dungeon", result.DungeonId);
            insert.Parameters.AddWithValue("$pvf", archive.ContentHash); insert.Parameters.AddWithValue("$hash", preparationHash);
            insert.Parameters.AddWithValue("$format", DungeonRoundFormat); insert.Parameters.AddWithValue("$document", JsonSerializer.Serialize(document));
            insert.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (insert.ExecuteNonQuery() != 1) throw new InvalidDataException("结算准备记录写入失败。");
            for (int seat = 0; seat < 4; seat++)
            {
                var member = normalized[seat]; if (member == null) continue;
                using var membership = db.CreateCommand(); membership.Transaction = transaction;
                membership.CommandText = "INSERT INTO native_dungeon_round_members(run_id,seat,character_id,account_id) VALUES($run,$seat,$character,$account)";
                membership.Parameters.AddWithValue("$run", run.InstanceId.ToString("N")); membership.Parameters.AddWithValue("$seat", seat);
                membership.Parameters.AddWithValue("$character", member.CharacterId); membership.Parameters.AddWithValue("$account", member.AccountId);
                if (membership.ExecuteNonQuery() != 1) throw new InvalidDataException("结算成员记录写入失败。");
            }
            transaction.Commit();
            foreach (var recipient in mailed) QuestMailDelivered?.Invoke(recipient.AccountId, recipient.Id);
            return new(new(document, 0, false), loaded, true) { BestTimes = bestTimes, EventSlots=eventSlots };
        }
    }

    internal NativeStoredDungeonRound LoadDungeonRound(Guid runId, NativePvfArchive archive, string? expectedVersion = null)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var stored = ReadDungeonRound(db, transaction, runId, archive, expectedVersion) ?? throw new InvalidDataException("副本没有已准备奖励。");
            transaction.Commit(); return stored;
        }
    }

    internal NativeDungeonCardCommit AdvanceDungeonCards(Guid runId, NativePvfArchive archive,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, NativeDungeonCardOperation operation,
        int accountId, int characterId, long nowMilliseconds, NativeCardSelectRequest? selection = null, string? expectedVersion = null)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var stored = ReadDungeonRound(db, transaction, runId, archive, expectedVersion) ?? throw new InvalidDataException("副本没有已准备奖励。");
            var round = NativeDungeonCardRound.Restore(stored.Document.Cards); NativeCardRoundChange change;
            if (operation == NativeDungeonCardOperation.Timeout) change = round.Expire(nowMilliseconds);
            else
            {
                var member = stored.Document.Members.SingleOrDefault(member => member?.CharacterId == characterId && member.AccountId == accountId)
                    ?? throw new InvalidDataException("该角色不属于本轮结算成员。");
                var owner = ReadDungeonCharacter(db, transaction, accountId, characterId, templates, archive);
                change = operation switch
                {
                    NativeDungeonCardOperation.ScoreScroll => round.ScoreScrolled(owner, nowMilliseconds),
                    NativeDungeonCardOperation.Rights => round.RightsShown(owner, nowMilliseconds),
                    NativeDungeonCardOperation.Select when selection != null => round.Select(owner, selection,
                        NativeItemCatalog.For(archive), member.Capacity),
                    _ => throw new InvalidDataException("未知的原生翻牌状态请求。")
                };
            }
            var snapshot=change.Round.Snapshot();
            if(operation==NativeDungeonCardOperation.Timeout && change.Settle && round.Champion)
            {
                // Preview only newly assigned lower cards. Manual picks already own their committed preview.
                foreach(byte seat in snapshot.Owners[1].Except(stored.Document.Cards.Owners[1]))
                {
                    var member=stored.Document.Members[seat]!;
                    var owner=ReadDungeonCharacter(db,transaction,member.AccountId,member.CharacterId,templates,archive);
                    snapshot.Members[seat]=snapshot.Members[seat]!.PreviewPaid(owner.State,NativeItemCatalog.For(archive),member.Capacity);
                }
                change=change with {Round=NativeDungeonCardRound.Restore(snapshot)};
            }
            if(round.Phase==2 && snapshot.Phase==3 && NativeDungeonCatalog.For(archive).Get(stored.Document.DungeonId)
                .DeclaredTags.Contains("[tower of despair sao]"))
            {
                snapshot=snapshot with {StageDeadlineMilliseconds=checked(nowMilliseconds+3000)};
                change=change with {Round=NativeDungeonCardRound.Restore(snapshot)};
            }
            var document = stored.Document with { Cards = snapshot };
            if (JsonSerializer.Serialize(document) == JsonSerializer.Serialize(stored.Document))
            { transaction.Commit(); return new(stored, change); }
            if (stored.Settled) throw new InvalidDataException("已发放的结算不能再修改卡片状态。");
            if (change.ChargedOwner != null) SaveDungeonCharacter(db, transaction, change.ChargedOwner);
            var updated = WriteDungeonRound(db, transaction, stored, document, false);
            var owners = change.PublishRights ? ReadDungeonMembers(db, transaction, document, templates, archive) : [];
            transaction.Commit(); return new(updated, change) { Members = owners };
        }
    }

    internal NativeDungeonClearPaid PayDungeonClear(Guid runId, NativePvfArchive archive,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, string? expectedVersion = null)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var stored = ReadDungeonRound(db, transaction, runId, archive, expectedVersion) ?? throw new InvalidDataException("副本没有已准备奖励。");
            if (stored.Document.Cards.Phase != 5) throw new InvalidDataException("普通翻牌尚未完成，不能提前发放奖励。");
            var receipts = new List<NativeDungeonMemberReceipt>(); var loaded = new List<LoadedCharacter>();
            var mailed=new List<LocalCharacter>();
            var catalog = NativeItemCatalog.For(archive); var limits = NativeGoldLimits.Load(archive);
            for (int seat = 0; seat < 4; seat++)
            {
                var member = stored.Document.Members[seat]; if (member == null) continue;
                var owner = ReadDungeonCharacter(db, transaction, member.AccountId, member.CharacterId, templates, archive);
                var pairs = new List<NativeCardReward> { member.Normal };
                if (member.Special != null) pairs.Add(member.Special);
                if (stored.Document.Cards.Owners[1].Contains((byte)seat))
                {
                    var paid = stored.Document.Cards.Members[seat]!.PaidReward; pairs.Add(paid);
                    if (member.DuplicatePaidReward) pairs.Add(paid);
                }
                if (stored.Settled)
                {
                    using var receipt = db.CreateCommand(); receipt.Transaction = transaction;
                    receipt.CommandText = "SELECT document FROM native_dungeon_reward_receipts WHERE run_id=$run AND character_id=$character";
                    receipt.Parameters.AddWithValue("$run", runId.ToString("N")); receipt.Parameters.AddWithValue("$character", member.CharacterId);
                    receipts.Add(ReadDungeonPayoutReceipt(receipt.ExecuteScalar(), runId, member, pairs,catalog));
                    loaded.Add(owner); continue;
                }
                var payouts = new List<NativeDungeonPairPayout>(); var state = owner.State;
                if(member.ChampionBuff is >0 && stored.Document.Cards.Owners[1].Contains((byte)seat))
                    state=state with {PendingChampionBuff=member.ChampionBuff.Value};
                foreach (var pair in pairs)
                {
                    int moneyBefore = state.Money;
                    if (pair.Gold > 0)
                        state = state with { Money = state.Money + Math.Min(pair.Gold,
                            Math.Max(0, limits.AtLevel(owner.Character.Level) - state.Money)) };
                    IReadOnlyList<ItemGrant> granted = []; WorldItem? discarded = null;
                    int mailId=0;
                    if (pair.Item != null)
                    {
                        if (TryInsertCardItem(state,pair.Item,catalog,out var inserted))
                        { state = inserted.State; granted = inserted.Changed; }
                        else if(pair.Item.OverflowsStack(state,catalog))
                        {
                            var title=NativeScriptStrings.For(archive).Lookup(4,"game_server_msg_250"u8,true);
                            var now=_clock.GetUtcNow();
                            mailId=InsertMail(db,transaction,member.CharacterId,0,NativeScriptStrings.ClientText(title.Span,20),
                                CashShopMailText(archive),0,pair.Item with {Location="mail"},now.ToUnixTimeSeconds(),MailExpiration(now));
                        }
                        else discarded = pair.Item; // native no-mail capacity failure still credits its money pair
                    }
                    payouts.Add(new(pair.Gold, state.Money - moneyBefore, granted, discarded)
                    {
                        MoneyAfter = state.Money,
                        OverflowMailId=mailId,
                        ItemsAfter = granted.Select(grant => state.Items.Single(item =>
                            item.Location==CardLocation(catalog.Get(grant.ItemId)) && item.Slot==grant.Slot)).ToArray()
                    });
                }
                var updated = owner with { State = state }; SaveDungeonCharacter(db, transaction, updated); loaded.Add(updated);
                if(payouts.Any(p=>p.OverflowMailId>0)) mailed.Add(owner.Character);
                var record = new NativeDungeonMemberReceipt(member.AccountId, member.CharacterId, payouts); receipts.Add(record);
                using var insert = db.CreateCommand(); insert.Transaction = transaction;
                insert.CommandText = "INSERT INTO native_dungeon_reward_receipts(run_id,character_id,document,created_utc) VALUES($run,$character,$document,$time)";
                insert.Parameters.AddWithValue("$run", runId.ToString("N")); insert.Parameters.AddWithValue("$character", member.CharacterId);
                insert.Parameters.AddWithValue("$document", JsonSerializer.Serialize(record));
                insert.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                if (insert.ExecuteNonQuery() != 1) throw new InvalidDataException("结算奖励回执写入失败。");
            }
            var result = stored.Settled ? stored : WriteDungeonRound(db, transaction, stored, stored.Document, true);
            transaction.Commit();
            foreach(var recipient in mailed) QuestMailDelivered?.Invoke(recipient.AccountId,recipient.Id);
            return new(result, loaded, receipts, !stored.Settled);
        }
    }

    private static string CardLocation(NativeItemDefinition item) =>
        item.IsCreatureArtifact || item.IsSupportedCreatureSupply ? "creature" : "main";

    private static NativeDungeonMemberReceipt ReadDungeonPayoutReceipt(object? rawReceipt, Guid runId,
        NativeDungeonMemberPreparation member, IReadOnlyList<NativeCardReward> rewards,NativeItemCatalog catalog)
    {
        string context = $"结算 {runId:N} 的角色 {member.CharacterId} 领奖凭据";
        if (rawReceipt is not string document)
            throw new InvalidDataException($"{context}缺失或不是 SQLite 文本。");
        NativeDungeonMemberReceipt? receipt;
        try { receipt = JsonSerializer.Deserialize<NativeDungeonMemberReceipt>(document); }
        catch (JsonException error) { throw new InvalidDataException($"{context}的 JSON 无效。", error); }
        if (receipt == null || receipt.AccountId != member.AccountId || receipt.CharacterId != member.CharacterId
            || receipt.Pairs == null || receipt.Pairs.Count != rewards.Count)
            throw new InvalidDataException($"{context}的归属或记录数量不符。");
        for (int index = 0; index < rewards.Count; index++)
        {
            var pair = receipt.Pairs[index];
            var reward = rewards[index];
            if (pair == null || pair.RequestedGold != reward.Gold || pair.GoldDelta < 0
                || pair.GoldDelta > pair.RequestedGold || pair.MoneyAfter < pair.GoldDelta
                || pair.Granted == null || pair.ItemsAfter == null || pair.Granted.Count != pair.ItemsAfter.Length
                || pair.DiscardedItem != null && pair.DiscardedItem != reward.Item
                || pair.OverflowMailId<0 || pair.OverflowMailId>0 && (pair.DiscardedItem!=null || reward.Item is not {Stackable:true}))
                throw new InvalidDataException($"{context}的第 {index + 1} 条记录无效。");
            long grantedCount = 0;
            var affectedSlots = new HashSet<int>();
            for (int itemIndex = 0; itemIndex < pair.Granted.Count; itemIndex++)
            {
                var grant = pair.Granted[itemIndex];
                var item = pair.ItemsAfter[itemIndex];
                if (grant == null || item == null || item.Location != CardLocation(catalog.Get(item.ItemId)) || grant.Slot < 0 || item.Slot != grant.Slot
                    || !affectedSlots.Add(grant.Slot) || grant.ItemId != reward.Item?.ItemId || item.ItemId != grant.ItemId
                    || grant.Count <= 0 || item.Count < grant.Count)
                    throw new InvalidDataException($"{context}的第 {index + 1} 条物品快照无效。");
                grantedCount += grant.Count;
            }
            if (grantedCount != (pair.DiscardedItem == null && pair.OverflowMailId==0 ? reward.Item?.Count ?? 0 : 0))
                throw new InvalidDataException($"{context}的第 {index + 1} 条物品数量不符。");
        }
        return receipt;
    }

    private static void ValidatePreparedCard(NativeCardReward reward, LoadedCharacter owner, NativeItemCatalog catalog)
    {
        if (reward.Gold < 0) throw new InvalidDataException("已准备金币奖励无效。");
        if (reward.Item is not { } item) return;
        var definition = catalog.Get(item.ItemId);
        if (definition.RandomOption) throw new InvalidDataException("随机词条奖励仍须其独立创建owner。");
        if (!TryInsertCardItem(owner.State with { Items = [] },item,catalog,out var inserted))
            throw new InvalidDataException("成品奖励数量与原生背包物品定义不符。");
        ValidateWorldState(owner.Character,inserted.State);
    }
    private static string HashDocument<T>(T document) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(document))));

    private static LoadedCharacter ReadDungeonCharacter(SqliteConnection db, SqliteTransaction transaction,
        int accountId, int characterId, IReadOnlyDictionary<byte, CharacterTemplate> templates, NativePvfArchive archive)
    {
        using var command = db.CreateCommand(); command.Transaction = transaction;
        command.CommandText = """
            SELECT c.id,c.account_id,c.slot,c.name,c.job,c.grow_type,c.level,w.format,w.document
            FROM characters c JOIN character_world_state w ON w.character_id=c.id
            WHERE c.id=$character AND c.account_id=$account AND c.slot>=0
            """;
        command.Parameters.AddWithValue("$character", characterId); command.Parameters.AddWithValue("$account", accountId);
        LocalCharacter character; WorldState state;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read()) throw new InvalidDataException("结算角色归属或世界记录无效。");
            character = new(row.GetInt32(0), row.GetInt32(1), row.GetInt32(2), (byte[])row[3], row.GetByte(4), row.GetByte(5), row.GetByte(6));
            state = ReadWorldState(row, characterId, accountId, formatColumn: 7);
        }
        if (!templates.TryGetValue(character.Job, out var template) || template.Job != character.Job)
            throw new InvalidDataException("结算角色缺少原生职业模板。");
        state = state with { Stats = NativeCharacterInitialData.CharacterStatBytes(template, character.Level,
            character.FirstGrowType, character.SecondGrowType) };
        return new(character, state);
    }
    private static void SaveDungeonCharacter(SqliteConnection db, SqliteTransaction transaction, LoadedCharacter loaded)
    {
        ValidateWorldState(loaded.Character, loaded.State);
        using var command = db.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "UPDATE characters SET level=$level WHERE id=$character AND account_id=$account AND slot>=0";
        command.Parameters.AddWithValue("$level", loaded.Character.Level); command.Parameters.AddWithValue("$character", loaded.Character.Id);
        command.Parameters.AddWithValue("$account", loaded.Character.AccountId);
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("结算角色写入归属不符。");
        SaveWorldAndItems(db, transaction, loaded.Character.Id, loaded.State);
    }
    private static LoadedCharacter[] ReadDungeonMembers(SqliteConnection db, SqliteTransaction transaction,
        NativeDungeonClearDocument document, IReadOnlyDictionary<byte, CharacterTemplate> templates, NativePvfArchive archive) =>
        document.Members.OfType<NativeDungeonMemberPreparation>().Select(member =>
            ReadDungeonCharacter(db, transaction, member.AccountId, member.CharacterId, templates, archive)).ToArray();

    private static NativeStoredDungeonRound? ReadDungeonRound(SqliteConnection db, SqliteTransaction transaction,
        Guid runId, NativePvfArchive archive, string? expectedVersion = null)
    {
        if (runId == Guid.Empty) throw new InvalidDataException("副本实例标识无效。");
        using var command = db.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT * FROM native_dungeon_rounds WHERE run_id=$run";
        command.Parameters.AddWithValue("$run", runId.ToString("N")); NativeStoredDungeonRound stored;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read()) return null;
            if (expectedVersion != null) CheckDungeonBackupVersion(expectedVersion, row);
            int dungeonId = (int)ReadDungeonInteger(row, row.GetOrdinal("dungeon_id"), "dungeon_id", 1, int.MaxValue);
            bool settled = ReadDungeonInteger(row, row.GetOrdinal("settled"), "settled", 0, 1) == 1;
            long revision = ReadDungeonRevision(row, row.GetOrdinal("revision"), settled);
            string archiveHash = ReadDungeonText(row, row.GetOrdinal("pvf_hash"), "pvf_hash");
            string format = ReadDungeonText(row, row.GetOrdinal("format"), "format");
            if (archiveHash != archive.ContentHash || format != DungeonRoundFormat)
                throw new InvalidDataException("结算归档与已准备PVF版本或记录格式不符。");
            var document = JsonSerializer.Deserialize<NativeDungeonClearDocument>(ReadDungeonText(row, row.GetOrdinal("document"), "document"))
                ?? throw new InvalidDataException("结算记录损坏。");
            if (document.Cards == null || document.Result == null || document.Members == null
                || document.ExperienceCredits == null || document.QuestItems == null
                || document.QuestItems.Any(item => item == null) || document.ExperienceCredits.Any(credit => credit == null)
                || document.RunId != runId || document.DungeonId != dungeonId || document.ArchiveHash != archive.ContentHash
                || document.Result.DungeonId != document.DungeonId || document.Members.Length != 4
                || document.ExperienceCredits.Length != document.Members.Count(member => member != null))
                throw new InvalidDataException("已存结算实例与内容归属不符。");
            if (document.QuestItems.Any(item => !document.Members.Any(member => member?.CharacterId == item.CharacterId)))
                throw new InvalidDataException("任务通关物品凭据缺少真实结算成员。");
            _ = NativeDungeonCardRound.Restore(document.Cards);
            for (int seat = 0; seat < 4; seat++)
            {
                var member = document.Members[seat]; var card = document.Cards.Members[seat];
                if ((member == null) != (card == null) || member != null && (member.AccountId != card!.AccountId
                    || member.CharacterId != card.CharacterId || member.NormalCost != card.NormalCost || member.PaidCost != card.PaidCost
                    || member.ChampionBuff!=card.ChampionBuff))
                    throw new InvalidDataException("已存结算成员与选牌owner不符。");
                if (member != null && (member.Normal == null || member.Paid == null || member.Capacity == null
                    || member.Capacity.AllowOverflowMail || member.Experience?.Components is not { Count: 21 }
                    || document.ExperienceCredits.Count(credit => credit.CharacterId == member.CharacterId) != 1))
                    throw new InvalidDataException("已存结算成员缺少经验入账凭据或需要未接通的邮件owner。");
            }
            stored = new(document, revision, settled) { BackupVersion = expectedVersion };
            if (stored.Settled && document.Cards.Phase != 5) throw new InvalidDataException("已发放的结算不是完成状态。");
        }
        command.CommandText = "SELECT seat,character_id,account_id FROM native_dungeon_round_members WHERE run_id=$run ORDER BY seat";
        int count = 0;
        using (var members = command.ExecuteReader())
            while (members.Read())
            {
                int seat = (int)ReadDungeonInteger(members, 0, "seat", 0, stored.Document.Members.Length - 1);
                var expected = stored.Document.Members[seat];
                int characterId = (int)ReadDungeonInteger(members, 1, "character_id", 1, int.MaxValue);
                int accountId = (int)ReadDungeonInteger(members, 2, "account_id", 1, int.MaxValue);
                if (expected == null || expected.CharacterId != characterId || expected.AccountId != accountId)
                    throw new InvalidDataException("结算成员索引与实际记录不符。");
                count++;
            }
        if (count != stored.Document.Members.Count(member => member != null)) throw new InvalidDataException("结算缺少真实成员索引。");
        return stored;
    }

    private static long ReadDungeonInteger(SqliteDataReader row, int column, string field, long minimum, long maximum)
    {
        if (row.GetValue(column) is long value && value >= minimum && value <= maximum) return value;
        throw new InvalidDataException($"结算字段 {field} 不是范围内的 SQLite 整数。");
    }

    private static string ReadDungeonText(SqliteDataReader row, int column, string field)
    {
        if (row.GetValue(column) is string value) return value;
        throw new InvalidDataException($"结算字段 {field} 不是 SQLite 文本。");
    }

    private static long ReadDungeonRevision(SqliteDataReader row, int column, bool settled)
    {
        long revision = ReadDungeonInteger(row, column, "revision", 0, long.MaxValue);
        if (!settled && revision == long.MaxValue)
            throw new InvalidDataException("待结算记录的 revision 已达 SQLite 整数上限。");
        return revision;
    }

    private static NativeStoredDungeonRound WriteDungeonRound(SqliteConnection db, SqliteTransaction transaction,
        NativeStoredDungeonRound previous, NativeDungeonClearDocument document, bool settled)
    {
        if (!settled && previous.Revision == long.MaxValue - 1)
            throw new InvalidDataException("待结算记录无法再推进 revision，未提交部分扣费或发放。");
        long nextRevision = checked(previous.Revision + 1);
        using var command = db.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "UPDATE native_dungeon_rounds SET revision=revision+1,document=$document,settled=$settled WHERE run_id=$run AND revision=$before AND settled=0";
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(document)); command.Parameters.AddWithValue("$settled", settled ? 1 : 0);
        command.Parameters.AddWithValue("$run", document.RunId.ToString("N")); command.Parameters.AddWithValue("$before", previous.Revision);
        if (previous.BackupVersion == null)
        {
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("结算事务版本竞争，未提交部分扣费或发放。");
            return new(document, nextRevision, settled);
        }

        // RETURNING yields this write's version before any trigger-side edits.
        command.CommandText += " RETURNING *";
        using var row = command.ExecuteReader();
        if (!row.Read()) throw new InvalidDataException("结算事务版本竞争，未提交部分扣费或发放。");
        string nextVersion = DungeonRoundVersion(row);
        if (row.Read()) throw new InvalidDataException("维护恢复写入了多条结算记录。");
        return new(document, nextRevision, settled) { BackupVersion = nextVersion };
    }
}
