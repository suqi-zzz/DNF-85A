using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Native85Server.Data;

internal sealed record WorldSkill(byte Slot, byte Id, byte Level);
internal sealed record WorldSkillTree(WorldSkill[] Skills, int Sp, int Sfp);
internal sealed record WorldQuestDependency(int ItemId, int Count, int? InventoryCategory)
{
    internal bool IsValid => Count > 0 && (ItemId is 0 or 2 ? InventoryCategory == null
        : ItemId > 0 && InventoryCategory is 1 or 2 or 3 or 4 or 9 or 10);
}
internal sealed record WorldQuestTriggerDefinition(string Type, int Subtype, int[] Conditions)
{
    internal bool Matches(NativeQuestDefinition definition) => Type == definition.TriggerType
        && Subtype == definition.TriggerSubtype && Conditions.SequenceEqual(definition.Conditions);
}
internal sealed record WorldQuest(int Slot, int QuestId, int Trigger)
{
    // Null is an older save with no acceptance-time dependency data.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WorldQuestDependency[]? AcceptedDependencies { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WorldQuestTriggerDefinition? AcceptedTrigger { get; init; }
}
internal sealed record WorldDungeonBestTime(int DungeonId, byte Difficulty, int Milliseconds);
internal sealed record WorldRedeemItem(Guid SaleId, int Price, WorldItem Item);
internal record WorldCoolTimeItem(int ItemId, long ExpireUtcSecond);
internal sealed record WorldEffectItem(int ItemId, long ExpireUtcSecond, bool NotifyOnExpiry)
    : WorldCoolTimeItem(ItemId, ExpireUtcSecond);
internal sealed record WorldItem(string Location, int Slot, int ItemId, int Count, int Durability,
    bool Stackable = false, int StackLimit = 1)
{
    public int AdditionalInfo { get; init; }
    public byte Attributes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte Forging { get; init; }
    public byte SealState { get; init; }
    public int Enchantment { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeEquipmentOptions? RandomOptions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort ChronicleSkills { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte ChronicleJob {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte ChronicleGrow {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte ChroniclePart {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort GrowthProgress { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte GrowthFatigue { get; init; }
    public byte AmplifyType { get; init; }
    public ushort AmplifyValue { get; init; }
    // Null is unlocked, zero is locked, and a positive timestamp is the end of the unlock wait.
    public long? UnlockAtUtc { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte RentalType { get; init; }
    internal bool Identified => (AmplifyType & 0x80) == 0;
    internal bool HasGroundEquipmentLayout(NativeItemDefinition definition)
    {
        if (definition.IsCreatureArtifact)
            return RandomOptions == null && Attributes == 0 && AmplifyType == 0 && AmplifyValue == 0
                && SealState == (definition.AttachType == "[sealing]" ? 1 : 0);
        bool sealedPrototype = definition.AttachType == "[sealing]";
        if (SealState != (sealedPrototype ? 1 : 0) || RandomOptions!=null) return false;
        // Assigned equipment keeps the prototype's rand() value. Farming rolls can also carry an upgrade and a grade item ID.
        return (sealedPrototype || definition.AttachType is "[free]" or "[trade]" or "[account]" or "[trade delete]")
            && (Attributes==0 && AdditionalInfo>=0 || AdditionalInfo==1 || NativeItemFarmingRules.IsEquipmentGradeId(AdditionalInfo));
    }
    internal byte DisplayAmplifyType => Identified ? AmplifyType : (byte)0x80;
    internal ushort DisplayAmplifyValue => AmplifyType != 0 && Identified ? AmplifyValue : (ushort)0;
    public NativeItemIdentity? Identity { get; init; }
    public NativeCreatureState? Creature { get; init; }
    public AvatarInstance? Avatar { get; init; }
    internal int WireAddInfo => Stackable ? Count : AdditionalInfo;
    internal byte ItemSpace => Location switch
    {
        "main" => 0, "avatar" => 1, "cargo" => 2, "equipment" => 3, "creature" => 7, "reserve_equipment" => 18,
        _ => throw new InvalidDataException($"物品位置无法映射到角色库存：{Location}")
    };

    // Slots, quantities and the configured capacity can differ between stacks.
    // Any other difference would discard an owned item's metadata on merge.
    internal bool OverflowsStack(WorldState state,NativeItemCatalog catalog)
    {
        if(!Stackable) return false;
        int limit=catalog.Get(ItemId).StackLimit;
        return Count<=limit && state.Items.Any(i=>i.Location=="main" && i.CanStackWith(this) && Count>limit-i.Count);
    }

    internal bool CanStackWith(WorldItem other) => Stackable && other.Stackable
        && Identity == null && other.Identity == null
        && ItemId == other.ItemId && Durability == other.Durability
        && AdditionalInfo == other.AdditionalInfo && Attributes == other.Attributes
        && SealState == other.SealState && AmplifyType == other.AmplifyType && AmplifyValue == other.AmplifyValue
        && UnlockAtUtc == null && other.UnlockAtUtc == null;
}
internal sealed record WorldState(byte[] Stats, WorldSkill[] Skills, int Sp, int Village, int Area, int X, int Y,
    ushort MaximumFatigue, ushort UsedFatigue, byte Stamina, int Money, int Coins, int WinPoints,
    ushort InventoryCapacity, ushort CargoCapacity, byte[] ClearedQuests, long CreatedUtc, WorldItem[] Items,
    uint TutorialFlags = 0, int Experience = 0)
{
    // Native character data stores tutorial_flag and a separate 16-byte
    // Escalade bitmap. Native flag accessors use IDs 32..127;
    // the database payload reserves sixteen bytes and retains the extra bytes.
    // System.Text.Json persists public properties by default. Keep the native
    // 16-byte bitfield public so it survives LocalStore's transaction reloads.
    public byte[] EscaladeTutorialFlags { get; init; } = new byte[16];
    public long PartyTeleportUntil { get; init; }
    public int InventoryRevision { get; init; }
    public bool InDeathTower { get; init; }
    public AltarRidable? Altar { get; init; }
    public TournamentSettlement? PendingTournament { get; init; }
    public Guid? LastEscortReward { get; init; }
    public Dictionary<int,int> UsedDungeonEntries { get; init; } = [];
    public BloodWeek? BloodWeek { get; init; }
    public BloodSettlement? PendingBlood { get; init; }
    public Guid? LastBloodPayout { get; init; }
    public Dictionary<int,BloodBest> BloodRecords { get; init; }=[];
    public DeathTowerSettlement? PendingDeathTower { get; init; }
    internal WorldState LeaveDeathTower() => !InDeathTower ? this : this with
    {
        InDeathTower = false,
        Items = Items.Where(i => !(i.ItemId is >= 6500 and <= 6999 &&
            (i.Location == "equipment" || i.Location == "main" && i.Slot >= 3))).ToArray()
    };
    internal bool HasEquippedAvatar => Items.Any(item => item.Location == "equipment" && item.Slot is >= 0 and <= 10 && item.ItemId > 0);
    internal WorldItem? EquippedCreature => Items.FirstOrDefault(item => item.Location == "equipment"
        && item.Slot == 23 && item.Creature is { Egg: false });
    public long PlayerTradeDay { get; init; }
    public int PlayerTradeGold { get; init; }
    public int GuildId { get; init; }
    public byte[] GuildName { get; init; } = [];
    public byte GuildLevel { get; init; }
    public BookTitle[] BookTitles { get; init; } = [];
    public int CloneTitle { get; init; }
    internal bool OwnsTitle(int id) => id>0 && (BookTitles.Any(t=>t.Item.ItemId==id) ||
        Items.Any(i=>i.ItemId==id && (i.Location=="main" || i.Location=="equipment" && i.Slot==12)));
    internal int VisibleCloneTitle(NativePvfArchive? archive)
    {
        if (!OwnsTitle(CloneTitle) || archive == null) return 0;
        var catalog = NativeItemCatalog.For(archive);
        return catalog.Contains(CloneTitle) && catalog.Get(CloneTitle) is { Stackable:false, EquipmentSlot:12 } ? CloneTitle : 0;
    }
    public Dictionary<int,WorldAchievement> Achievements { get; init; } = [];
    public byte[] ItemDictionaryFlags { get; init; } = [];
    public WorldQuest[] ActiveQuests { get; init; } = [];
    public int Sfp { get; init; }
    public int QuestPoints { get; init; }
    public ushort UserWarPoints { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long GuildFeaturedDay {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int FeaturedGuild {get;init;}
    public Dictionary<string,ushort> QuestShopPurchases { get; init; } = [];
    public ushort QuestShopResets { get; init; }
    public int QuestPieces { get; init; }
    public byte ExpandedEquipmentSlots { get; init; }
    public byte ChannelEquipmentSet { get; init; }
    public byte EquipmentSetFlag { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WorldPvpMissions? PvpMissions { get; init; }
    public int FairEquipmentGiven { get; init; }
    public bool FairTrainingReceived { get; init; }
    // Coins includes the balance in older saves, where the source was not recorded.
    // Newly credited paid and event coins retain their source. Older unattributed balances stay ordinary.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int PaidCoins { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int EventCoins {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? DailyCoinResetUtc {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool DailyCoinClosed {get;init;}
    internal int OrdinaryCoins=>Coins-PaidCoins-EventCoins;
    internal WorldState SpendCoins(int count)
    {
        int remaining=Coins-count;
        int paid=Math.Min(PaidCoins,remaining);
        return this with {Coins=remaining,PaidCoins=paid,EventCoins=Math.Min(EventCoins,remaining-paid)};
    }
    internal WorldState CreditEventCoins(int count)=>this with {Coins=checked(Coins+count),EventCoins=checked(EventCoins+count)};
    public WorldRedeemItem[] RedeemItems { get; init; } = [];
    internal WorldState CreditPaidCoins(int quantity) => this with
        { Coins = checked(Coins + quantity), PaidCoins = checked(PaidCoins + quantity) };
    public byte Direction { get; init; }
    internal const ushort DefaultMaximumFatigue = 156; // 85A DEFAULT_MAX_FATIGUE
    public ushort Fatigue { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort BatteryCharge {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort GrowthBuff {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int PendingChampionBuff {get;init;}
    public long? FatigueDayStartUtc { get; init; }
    internal WorldState AtFatigueDay(long dayStart, ushort maximum, NativeQuestCatalog quests)
    {
        DespairProgress ResetEntries(DespairProgress progress)=>progress.Day<dayStart && progress.Entries!=0
            ? progress with {Day=dayStart,Entries=0} : progress;
        var daily=this with { MaximumFatigue=maximum,Despair=ResetEntries(Despair),Aincrad=ResetEntries(Aincrad) };
        return FatigueDayStartUtc switch
        {
            null => daily with { FatigueDayStartUtc = dayStart },
            long previous when previous < dayStart => daily with
                { FatigueDayStartUtc = dayStart, Fatigue = 0, UsedFatigue = 0,
                    ClearedQuests = quests.ResetDailyCompletions(ClearedQuests), UsedDungeonEntries = [] },
            _ => daily
        };
    }
    public int ExpertJobType { get; init; }
    public ushort[] ItemMakingPoints { get; init; } = new ushort[11];
    public int ExpertJobExperience { get; init; }
    public bool AcceleratedFatigue { get; init; }
    public ushort AccelerationRunUsed { get; init; }
    public byte ExpertGiveups { get; init; }
    public int[] LearnedRecipeSlots { get; init; } = [];
    public int DisjointEndurance { get; init; }
    public int DisjointGrade { get; init; }
    public int HelpControlRatio { get; init; }
    public Dictionary<byte,ComboChain[]> ComboTrees { get; init; } = [];
    public sbyte SkillTreeIndex { get; init; } = -1;
    public WorldSkillTree? InactiveSkillTree { get; init; }
    // Premium Lethe keeps an independent original tree for each native skill tree.
    public byte OneDayLetheState { get; init; } = byte.MaxValue;
    public byte OneDayLetheSecondState { get; init; } = byte.MaxValue;
    public WorldSkillTree? OneDayLetheBackup { get; init; }
    public WorldSkillTree? OneDayLetheSecondBackup { get; init; }
    internal FairSkillData? DungeonSkillData { get; init; }
    internal WorldSkillTree ActiveSkillTree() => new(Skills, Sp, Sfp);
    internal WorldState GainSkillPoints(long sp, int sfp)
    {
        if (sp < 0 || sfp < 0) throw new InvalidDataException("原生技能点增量不能为负。");
        if (sp == 0 && sfp == 0) return this;
        var other = InactiveSkillTree ?? ActiveSkillTree();
        int Add(int saved, long grant) => (int)(saved + Math.Min(int.MaxValue - (long)saved, grant));
        return this with
        {
            Sp = Add(Sp, sp), Sfp = Add(Sfp, sfp),
            InactiveSkillTree = other with { Sp = Add(other.Sp, sp), Sfp = Add(other.Sfp, sfp) },
            OneDayLetheBackup = OneDayLetheBackup is { } first
                ? first with { Sp = Add(first.Sp, sp), Sfp = Add(first.Sfp, sfp) } : null,
            OneDayLetheSecondBackup = OneDayLetheSecondBackup is { } second
                ? second with { Sp = Add(second.Sp, sp), Sfp = Add(second.Sfp, sfp) } : null
        };
    }
    internal WorldSkillTree GetSkillTree(int index) => (SkillTreeIndex == 1) == (index == 1)
        ? ActiveSkillTree() : InactiveSkillTree ?? ActiveSkillTree();
    internal bool MatchesSkillTree(byte requested) => (SkillTreeIndex == 1) == (requested == 1);
    public Dictionary<ushort, byte[]> SkillCommands { get; init; } = [];
    public WorldDungeonBestTime[] DungeonBestTimes { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeDragonRecord? DragonTimeAttack { get; init; }
    public Dictionary<int, byte>? DungeonPermissions { get; init; }
    public WorldCoolTimeItem[] CoolTimeItems { get; init; } = [];
    public WorldEffectItem[] EffectItems { get; init; } = [];
    // Native UserQuest persists ten 32-bit quest_notify entries (40 bytes);
    // CMD504 exposes at most the first five and zero-fills the rest, while
    // CMD4 sends the first five back.
    public uint[] QuestNotify { get; init; } = new uint[10];
    // UserQuest::urgent_quest_index is UINT32_MAX when no urgent quest has
    // been selected. Null in older local world documents means that sentinel.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? UrgentQuestIndex { get; init; }
    // Legacy world documents that never stored LuckPoint remain unknown.
    // New roles receive the 85A native zero initializer in LocalStore.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LuckPoint { get; init; }
    // CUserCharacInfo::luck_point_update_count_ counts native minute ticks.
    public uint LuckPointUpdateCount { get; init; }
    public Dictionary<int, NpcRelationship> NpcRelationships { get; init; } = [];
    public Dictionary<byte,CollectionBoxState> CollectionBoxes { get; init; } = [];
    public DespairProgress Despair { get; init; } = new();
    public DespairProgress Aincrad { get; init; } = new();
    public long AincradAdvance {get;init;}
}
internal sealed record LoadedCharacter(LocalCharacter Character, WorldState State);

internal sealed partial class LocalStore
{
    internal LoadedCharacter LoadCharacter(int accountId, int characterId, CharacterTemplate template, NativePvfArchive archive)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            transaction.Commit();
            return loaded;
        }
    }

    private LoadedCharacter LoadCharacter(SqliteConnection db, SqliteTransaction transaction,
        int accountId, int characterId, CharacterTemplate template, NativePvfArchive archive)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT c.id,c.account_id,c.slot,c.name,c.job,c.grow_type,c.level,c.start_town,c.initial_stats,c.created_utc,
                   COALESCE(v.grow_avatar_visible,0),MAX(0,COALESCE(b.black_point-b.offset_point,0)),COALESCE(b.problem_child_time,0),r.result,
                   COALESCE((SELECT s.level FROM native_guild_roles m JOIN native_guild_skill s ON s.guild_id=m.guild_id
                       WHERE m.character_id=c.id AND m.grade<>0 AND s.skill_id=201),0),
                   COALESCE((SELECT COALESCE(f.level,1) FROM native_guild_member m
                       LEFT JOIN native_guild_finance f ON f.guild_id=m.guild_id WHERE m.character_id=c.id),0)
            FROM characters c LEFT JOIN character_view_options v ON v.character_id=c.id
            LEFT JOIN charac_black_info b ON b.charac_no=c.id
            LEFT JOIN character_pvp_result r ON r.character_id=c.id
            WHERE c.id=$id AND c.account_id=$account AND c.slot>=0
            """;
        command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$account", accountId);
        LocalCharacter character; int town; long created; byte guildLevel; Dictionary<string,float> initial;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read()) throw new InvalidDataException("选角不存在或不属于当前账号。");
            character = new LocalCharacter(row.GetInt32(0),row.GetInt32(1),row.GetInt32(2),(byte[])row[3],row.GetByte(4),row.GetByte(5),row.GetByte(6))
                { RosterGrowAvatarVisible = row.GetBoolean(10), BlacklistPoints = checked((int)row.GetInt64(11)),
                    BlacklistSince = checked((uint)row.GetInt64(12)), GuildExperienceSkillLevel = row.GetInt32(14),
                    PvpRecord = row.IsDBNull(13) ? default : NativePvpRecord.FromStorage((byte[])row[13]) };
            town = row.GetInt32(7);
            if (row.GetValue(8) is not string initialDocument)
                throw new InvalidDataException($"角色 {characterId} 的初始属性不是 SQLite 文本。");
            try
            {
                initial = JsonSerializer.Deserialize<Dictionary<string, float>>(initialDocument)
                    ?? throw new InvalidDataException($"角色 {characterId} 缺少初始属性。");
            }
            catch (JsonException error)
            {
                throw new InvalidDataException($"角色 {characterId} 的初始属性 JSON 无效。", error);
            }
            created = row.GetInt64(9);
            guildLevel = row.GetByte(15);
        }
        if (character.Job != template.Job) throw new InvalidDataException("选角职业模板归属不符。");
        character = ApplyContractLevels(db,transaction,character,archive);
        command.CommandText = "SELECT format,document FROM character_world_state WHERE character_id=$id";
        WorldState state;
        using (var row = command.ExecuteReader())
        {
            if (row.Read())
            {
                state = ReadWorldState(row, characterId, accountId) with { GuildLevel=guildLevel };
                if (state.InactiveSkillTree == null)
                {
                    // Previous versions published the same saved ranks in both trees.
                    state = state with { InactiveSkillTree = state.ActiveSkillTree() };
                    SaveWorldDocument(db, transaction, characterId, state);
                }
                if (state.DungeonPermissions == null)
                    state = RestoreDungeonPermissions(db, transaction, character, state);
                state = NormalizeStartingInventory(db, transaction, character, state, archive);
                long avatarNow = _clock.GetUtcNow().ToUnixTimeSeconds();
                if (state.NpcRelationships.Values.Any(relation => relation.TrustUntilUtc <= avatarNow))
                {
                    var favor = new NativeNpcFavor(archive);
                    state = state with { NpcRelationships = state.NpcRelationships.ToDictionary(
                        entry => entry.Key, entry => entry.Value.At(avatarNow, favor)) };
                    SaveWorldDocument(db, transaction, characterId, state);
                }
                if (state.Items.Any(i => i.Avatar is { ExpiresUtc: > 0 } avatar && avatar.ExpiresUtc < avatarNow))
                {
                    state = state with { Items = state.Items.Where(i => i.Avatar is not { ExpiresUtc: > 0 } avatar ||
                        avatar.ExpiresUtc >= avatarNow).ToArray() };
                    SaveWorldAndItems(db,transaction,character.Id,state);
                }
                state = RefreshDerivedStats(db, transaction, character, state, template, archive);
                return FairChannelView(db,transaction,character,state,archive);
            }
        }
        // Prior native85-local-v1 only implemented new level-one characters.
        // Initialize its missing sidecar from that real creation record and
        // the pinned native template; never invent progress for an old role.
        if (character.Level != 1 || character.GrowType != 0 || town <= 0)
            throw new InvalidDataException("缺少世界数据的非初始角色拒绝自动补造。");
        _ = NativeCharacterInitialData.StatBytes(initial); // validate the true creation snapshot, independent of later PVF edits
        var historicalTown = NativeCharacterInitialData.Town(archive, town);
        command.CommandText = "SELECT location,slot,item_id,count FROM character_items WHERE character_id=$id ORDER BY location,slot";
        var items = new List<WorldItem>();
        var definitions = NativeItemCatalog.For(archive);
        using (var row = command.ExecuteReader())
        {
            while (row.Read())
            {
                string location = row.GetString(0); int slot = row.GetInt32(1), itemId = row.GetInt32(2), count = row.GetInt32(3);
                var definition = definitions.Get(itemId);
                bool legacyWeapon = location == "main" && slot == 0 && definition.EquipmentSlot == 11;
                if (count != 1 || definition.Stackable || (!legacyWeapon
                    && (location != "equipment" || definition.EquipmentSlot != slot)))
                    throw new InvalidDataException("已有创建记录的装备槽位或类型与原生定义冲突，未改动物品。");
                int durability = definition.Durability;
                // local-v1's main slot is a zero-based equipment gift ordinal.
                // Native inventory reserves 0/1/2 for currencies, 3..8 for
                // quickslots, and starts equipment storage at config.h slot 9.
                items.Add(new WorldItem(location, location == "main" ? 9 + slot : slot, itemId, count, durability));
            }
        }
        if (items.Count == 0) throw new InvalidDataException("角色创建记录没有真实物品，拒绝补造初始装备。");
        state = InitialWorld(template, historicalTown, created, items.ToArray());
        ValidateWorldState(character, state);
        if (!InsertWorldDocument(db, transaction, characterId, state))
            throw new InvalidDataException($"角色 {characterId} 的世界记录初始化失败。");
        state = NormalizeStartingInventory(db, transaction, character, state, archive);
        return FairChannelView(db,transaction,character,state,archive);
    }

    // Session timing is saved independently of gameplay, including when a gameplay transaction rewrites the document.
    private const string UpdateWorldDocumentSql = """
        UPDATE character_world_state
        SET document=json_patch($document,json_object('LastWorldExitUtc',json_extract(document,'$.LastWorldExitUtc')))
        WHERE character_id=$id AND format='native85-world-v1'
        """;

    private static bool InsertWorldDocument(SqliteConnection db, SqliteTransaction transaction, int characterId, WorldState state)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO character_world_state(character_id,format,document) VALUES($id,'native85-world-v1',$document)";
        command.Parameters.AddWithValue("$id", characterId);
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
        return command.ExecuteNonQuery() == 1;
    }

    internal static WorldSkill[] StartingSkillSlots(CharacterTemplate template)
    {
        var skillSlots = new Dictionary<int,WorldSkill>();
        foreach (var skill in template.Skills)
        {
            int slot = skill.Active && template.Job != 9 ? Enumerable.Range(0, 6).Concat(Enumerable.Range(198, 6))
                .FirstOrDefault(x => !skillSlots.ContainsKey(x), -1) : -1;
            if (slot < 0)
            {
                int start = skill.Group switch { 0=>6,1=>54,2=>102,3=>150,_=>throw new InvalidDataException("初始技能组无效。") };
                slot = Enumerable.Range(start,48).FirstOrDefault(x => !skillSlots.ContainsKey(x),-1);
            }
            if (slot < 0) throw new InvalidDataException("初始技能槽位溢出。");
            skillSlots.Add(slot,new WorldSkill(checked((byte)slot),skill.Id,skill.Level));
        }
        return skillSlots.Values.OrderBy(x => x.Slot).ToArray();
    }

    private static WorldState InitialWorld(CharacterTemplate template, InitialTown town, long created, WorldItem[] items)
    {
        // Native CreateCharac/DB_CreateCharac/InventoryMemory defaults, not
        // fabricated rewards: stamina 100, max fatigue 156, no spent fatigue,
        // empty cleared-quest bitset, unexpanded inventories, zero balances.
        var starting = StartingSkillSlots(template);
        return new WorldState(template.StatBytes.ToArray(),starting,template.InitialSp,
            town.Id,town.GateArea,town.X,town.Y,WorldState.DefaultMaximumFatigue,0,100,0,0,0,0,8,new byte[30000],created,items)
        { LuckPoint = 0, DungeonPermissions = [], InactiveSkillTree = new(starting, template.InitialSp, 0) };
    }

    private WorldState RefreshDerivedStats(Microsoft.Data.Sqlite.SqliteConnection db, Microsoft.Data.Sqlite.SqliteTransaction transaction,
        LocalCharacter character, WorldState state, CharacterTemplate template, NativePvfArchive archive)
    {
        byte[] expected = NativeCharacterInitialData.CharacterStatBytes(template, character.Level,
            character.FirstGrowType, character.SecondGrowType);
        if (state.Stats.AsSpan().SequenceEqual(expected)) return state;
        var updated = state with { Stats = expected };
        ValidateWorldState(character, updated); SaveWorldAndItems(db, transaction, character.Id, updated); return updated;
    }

    private static WorldState ReadWorldState(SqliteDataReader row, int characterId, int accountId, int formatColumn = 0)
    {
        try
        {
            if (row.GetValue(formatColumn) is not "native85-world-v1")
                throw new InvalidDataException("角色世界数据格式不匹配。");
            if (row.GetValue(formatColumn + 1) is not string document)
                throw new InvalidDataException("角色世界记录须为 SQLite 文本。");
            var state = JsonSerializer.Deserialize<WorldState>(document)
                ?? throw new InvalidDataException("角色世界记录为空。");
            ValidateWorldState(state, accountId);
            // CUser::load_inventory gives a character eight cargo slots when the database stores zero.
            return state.CargoCapacity == 0 ? state with { CargoCapacity = 8 } : state;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            throw new InvalidDataException($"角色 {characterId} 的世界记录损坏：{error.Message}", error);
        }
    }

    private static void ValidateWorldState(LocalCharacter character, WorldState state) =>
        ValidateWorldState(state, character.AccountId);

    private static bool ValidContinuousItems(WorldCoolTimeItem[]? items) =>
        items is { Length: <= 50 } && items.All(item => item is { ItemId: >= 0 and <= 0x7ffffffe,
            ExpireUtcSecond: >= 0 and <= 0x77359400 }) && items.Select(item => item.ItemId).Distinct().Count() == items.Length;

    private static void ValidateWorldState(WorldState state, int accountId)
    {
        if (state.Stats is not { Length: 82 } || state.ClearedQuests is not { Length: 30000 }
            || state.EscaladeTutorialFlags is not { Length: 16 } || state.CreatedUtc <= 0
            || state.Experience < 0 || state.Money < 0 || state.Coins < 0 || state.WinPoints < 0
            || state.FairEquipmentGiven is <0 or >256
            || state.PvpMissions is { } pvp && (pvp.Within is < 0 or > ushort.MaxValue || pvp.Cleared == null
                || pvp.Cleared.Any(i => i is <= 0 or > 255) || pvp.Active == null
                || pvp.Active.Any(p => p.Key is < 1 or > 35 || p.Value is not { Id: > 0 and < 256 }))
            || state.UserWarPoints>9999 || state.ItemMakingPoints is not {Length:11} || state.ItemMakingPoints.Any(p=>p>1000)
            || state.RedeemItems is not { Length: <= 21 }
            || state.RedeemItems.Any(r => r == null || r.SaleId == Guid.Empty || r.Price < 0 || r.Item == null
                || r.Item.ItemId <= 0 || r.Item.Count <= 0 || r.Item.Count > r.Item.StackLimit || !r.Item.Stackable && r.Item.Count != 1
                || r.Item.Durability is < 0 or > ushort.MaxValue)
            || state.RedeemItems.Select(r => r.SaleId).Distinct().Count() != state.RedeemItems.Length
            || state.PaidCoins < 0 || state.PaidCoins > state.Coins || state.EventCoins<0 || state.EventCoins>state.Coins-state.PaidCoins
            || state.LuckPoint is < 0 or > 100000
            || state.Sp < 0 || state.Sfp < 0
            || state.QuestPoints < 0 || state.QuestPieces < 0 || state.ExpandedEquipmentSlots > 3
            || state.ExpertJobType is < 0 or > 4 || state.ExpertJobExperience < 0 || state.HelpControlRatio < 0
            || state.X is < 0 or > ushort.MaxValue || state.Y is < 0 or > ushort.MaxValue
            || state.SkillTreeIndex is < -1 or > 1
            || state.InactiveSkillTree is { } other && (other.Sp < 0 || other.Sfp < 0
                || !ValidSkills(other.Skills,state.DungeonSkillData!=null))
            || state.OneDayLetheState is not (byte.MaxValue or 1 or 2)
            || state.OneDayLetheSecondState is not (byte.MaxValue or 1 or 2)
            || state.OneDayLetheBackup is { } letheFirst &&
                (letheFirst.Sp < 0 || letheFirst.Sfp < 0 || !ValidSkills(letheFirst.Skills,state.DungeonSkillData!=null))
            || state.OneDayLetheSecondBackup is { } letheSecond &&
                (letheSecond.Sp < 0 || letheSecond.Sfp < 0 || !ValidSkills(letheSecond.Skills,state.DungeonSkillData!=null))
            || state.SkillCommands == null || state.SkillCommands.Any(entry => entry.Key == 0
                || entry.Value is not { Length: >= 1 and <= 5 } || entry.Value.Any(key => key > 7))
            || !ValidContinuousItems(state.CoolTimeItems) || !ValidContinuousItems(state.EffectItems)
            || state.DungeonBestTimes == null || state.DungeonBestTimes.Any(time => time == null || time.DungeonId is <= 0 or > ushort.MaxValue || time.Difficulty > 4 || time.Milliseconds < 0)
            || state.DungeonBestTimes.Select(time => (time.DungeonId, time.Difficulty)).Distinct().Count() != state.DungeonBestTimes.Length
            || state.DungeonBestTimes.Select(time => time.DungeonId).Distinct().Count() > 1000
            || state.DungeonPermissions?.Count > ushort.MaxValue
            || state.DungeonPermissions?.Any(entry => entry.Key is <= 0 or > ushort.MaxValue || entry.Value is < 1 or > 4) == true
            || !ValidSkills(state.Skills,state.DungeonSkillData!=null)
            || state.InventoryRevision is < 0 or > 1
            || state.InventoryCapacity is not (0 or 8 or 16)
            || state.ActiveQuests is not { Length: <= 20 } || state.ActiveQuests.Any(quest => quest == null || quest.Slot is < 0 or >= 20 || quest.QuestId is <= 0 or >= 30000 || quest.Trigger < 0
                || quest.AcceptedDependencies?.Any(dependency => dependency == null || !dependency.IsValid) == true
                || quest.AcceptedTrigger is { } trigger && (string.IsNullOrEmpty(trigger.Type) || trigger.Conditions == null))
            || state.ActiveQuests.Select(quest => quest.Slot).Distinct().Count() != state.ActiveQuests.Length
            || state.ActiveQuests.Select(quest => quest.QuestId).Distinct().Count() != state.ActiveQuests.Length
            || state.QuestNotify is not { Length: 10 } || state.QuestNotify.Any(questId => questId > int.MaxValue)
            || state.UrgentQuestIndex is <= 0 or >= 30000
            || state.Items == null || state.Items.Any(x=>x == null || x.ItemId<=0 || x.Count<=0 || x.StackLimit<=0
                || x.Count > x.StackLimit && !(x.Location == "main" && x.Stackable
                    && NativeItemDefinition.StorageSlots(4, state.InventoryCapacity).Contains(x.Slot))
                || (!x.Stackable && x.Count!=1) || (x.Stackable && x.Location=="equipment")
                || !ValidAmplification(x)
                || x.Stackable && (x.RandomOptions != null || x.Forging != 0)
                || (x.GrowthProgress != 0 || x.GrowthFatigue != 0) && (x.Stackable || x.Identity == null)
                || x.UnlockAtUtc is < 0 || x.UnlockAtUtc.HasValue && x.Stackable
                || x.Creature != null && (!(x.Location == "creature" && x.Slot is >= 0 and < 140
                    || x.Location == "equipment" && x.Slot == 23 && !x.Creature.Egg) || x.Stackable
                    || x.AdditionalInfo <= 0 || x.Creature.Experience < 0 || x.Creature.Stomach > 100)
                || x.Location == "creature" && (x.Slot is >= 140 and <= 188
                    ? x.Stackable || x.Creature != null || x.Avatar != null
                    : x.Identity != null || x.Creature == null && (!x.Stackable || x.Slot is < 189 or > 237))
                || x.Location == "cargo" && (x.Slot >= LocalStore.PersonalCargoSlots || x.Slot >= (state.CargoCapacity == 0 ? 8 : state.CargoCapacity))
                || x.Location == "reserve_equipment" && (x.Stackable || x.Slot is < 11 or > 22)
                || x.Location == "avatar" && (x.Avatar == null || x.Slot >= 105)
                || x.Avatar != null && (x.Stackable || x.AdditionalInfo <= 0 || x.Avatar.Sockets is not { Length: 30 } ||
                    !(x.Location == "avatar" || x.Location == "equipment" && x.Slot <= 10))
                || x.Slot<0 || x.Location is not ("main" or "avatar" or "equipment" or "creature" or "cargo" or "reserve_equipment") || x.Durability is < 0 or > ushort.MaxValue
                || x.Identity is { Sequence: > 0xEA5F })
            || state.Items.Select(x=>(x.Location,x.Slot)).Distinct().Count()!=state.Items.Length
            || state.Stamina>100 || accountId<=0)
            throw new InvalidDataException("角色世界数据结构不完整或校验失败。");
    }

    private static bool ValidSkills(WorldSkill[]? skills,bool allowEmpty=false) => skills is { Length: <= 204 } && (allowEmpty || skills.Length>0)
        && skills.All(s => s != null && s.Id != 0 && s.Level != 0 && s.Slot < 204)
        && skills.Select(s => s.Slot).Distinct().Count() == skills.Length;

    private static bool ValidAmplification(WorldItem item) => item.AmplifyType switch
    {
        0 => item.AmplifyValue == 0,
        >= 1 and <= 4 or >= 0x81 and <= 0x84 => !item.Stackable,
        _ => false
    };
}
