using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Owner, NativeHuntingExperience Award, List<WorldItem> QuestItems) AwardSoloMonsterKill(int accountId,
        int characterId, NativePvfResources resources, TutorialScene scene, TutorialMonster monster, bool allowGrowth, NativeLootLuck? lootLuck=null,
        bool escortStarted=false)
        => AwardMonsterKill([(accountId, characterId, scene.Job)], resources, scene, monster,allowGrowth,lootLuck,escortStarted)[0];

    internal (LoadedCharacter Owner, NativeHuntingExperience Award, List<WorldItem> QuestItems)[] AwardMonsterKill(
        IReadOnlyList<(int Account, int Role, byte Job)> members, NativePvfResources resources, TutorialScene scene, TutorialMonster monster,bool allowGrowth, NativeLootLuck? lootLuck=null,
        bool escortStarted=false)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            var awards = new (LoadedCharacter, NativeHuntingExperience, List<WorldItem>)[members.Count];
            float partyBonus=(float)ClearRewardEvents.PartyBonus(members.Count);
            var mail = new List<LocalCharacter>();
            long now = _clock.GetUtcNow().ToUnixTimeSeconds();
            for (int i = 0; i < members.Count; i++)
            {
                var (account, role, job) = members[i];
                var template = resources.Templates[job];
                var owner = LoadCharacter(db, tx, account, role, template, resources.Archive);
                if(lootLuck!=null) owner=owner with { State=lootLuck.Apply(i,owner.State) };
                int premiumRate=owner.Character.GrowthContract(resources.Archive,now)?.ExperiencePercent ?? 0;
                if (premiumRate!=0 && resources.WorldMaps.AtArea(resources.Towns,owner.State.Village,owner.State.Area) is { } map &&
                    map.ExistingDungeonIds.Any(id=>resources.Dungeons.Get(id).DeathTowerMaps.Count!=0))
                    premiumRate=0;
                var award = resources.Economy.SoloMonsterExperience(resources.Dungeons.Get(scene.DungeonId),
                    scene.Difficulty, monster, owner.Character.Level, MonsterRewards, WeekendFatigueEvent, members.Count,
                    scene.OrdinaryDungeon && (owner.State.GrowthBuff>0 ||
                        !scene.NoFatigue && owner.State.AcceleratedFatigue && resources.Acceleration.Supports(scene.DungeonId)),
                    NativeSkillCatalog.For(resources.Archive).GuildExperienceRate(owner.Character),premiumRate,owner.Character.AdvantageExperience,
                    scene.ChampionRate(role,"hunter_exp_rate"),partyBonus);
                var items = NativeQuestMonsterRewards.Apply(owner, resources, scene, monster, NativeItemFactory.Standalone,now);
                if (escortStarted && scene.EscortCart!=null)
                    award=award with { Total=checked((int)((long)award.Total*resources.GoldenCommerce.ExperiencePermyriad/10000)) };
                var updated = NativeExperience.Add(owner with { State = items.State }, award.Total, template, resources.Archive);
                var withGrowth = allowGrowth ? resources.GrowthEquipment.Award(updated.State, NativeItemCatalog.For(resources.Archive),monster.Kind,scene.Difficulty) : updated.State;
                bool equipmentChanged = !ReferenceEquals(updated.State,withGrowth);
                updated = updated with { State = withGrowth };
                if (updated.Character.Level != owner.Character.Level || items.Updates.Count != 0) SaveDungeonCharacter(db, tx, updated);
                else if (equipmentChanged || updated.State.Experience != owner.State.Experience) SaveWorldDocument(db, tx, role, updated.State);
                if (PostLevelQuestMail(db, tx, owner.Character.Level, updated, resources.Archive, _clock.GetUtcNow())) mail.Add(updated.Character);
                awards[i] = (updated, award, items.Updates);
            }
            tx.Commit();
            foreach (var role in mail) QuestMailDelivered?.Invoke(role.AccountId, role.Id);
            return awards;
        }
    }

    internal (LoadedCharacter Owner, bool Penalized) ApplySoloGiveupPenalty(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            if (owner.Character.Level <= 17) return (owner, false);
            var state = owner.State with { Stamina = 10 };
            if (owner.State.Stamina != state.Stamina)
                SaveWorldDocument(db, tx, characterId, state);
            tx.Commit();
            return (owner with { State = state }, true);
        }
    }

    internal (LoadedCharacter Owner, byte Error,int? StoneSlot) ReviveSoloCharacter(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, bool free, byte stateError,int? stoneId=null)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            var state = owner.State;
            var stone=stoneId.HasValue ? NativeSoloDungeon.FindTicket(state,archive,stoneId.Value,1) : null;
            if (stoneId.HasValue ? stone==null : !free && state.Coins == 0) return (owner, 17,null);
            if (stateError != 0) return (owner, stateError,null);
            if(stone!=null)
            {
                var updated=state with {Items=state.Items.Where(i=>i!=stone || i.Count>1)
                    .Select(i=>i==stone ? i with {Count=i.Count-1} : i).ToArray()};
                ValidateWorldState(owner.Character,updated);
                SaveWorldAndItems(db,tx,characterId,updated);
                owner=owner with {State=updated};
            }
            else if (!free)
            {
                var updated=state.SpendCoins(1);
                ValidateWorldState(owner.Character, updated);
                SaveWorldDocument(db, tx, characterId, updated);
                owner = owner with { State = updated };
            }
            tx.Commit();
            return (owner, 0,stone?.Slot);
        }
    }

    internal (LoadedCharacter Loaded, byte Error) PurchaseStaminaRecovery(LocalCharacter role, NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            if (owner.State.Stamina == 100) return (owner, 18);
            int price = NativeTownEconomyRules.For(resources.Archive).StaminaPrice(owner.Character.Level, owner.State.Stamina);
            if (owner.State.Money < price) return (owner, 22);
            var state = owner.State with { Stamina = 100, Money = owner.State.Money - price };
            ValidateWorldState(owner.Character, state);
            SaveWorldDocument(db, tx, role.Id, state);
            tx.Commit();
            return (owner with { State = state }, 0);
        }
    }

    internal (LoadedCharacter Loaded, bool StaminaChanged) RecoverStaminaOnTimer(int accountId,
        int characterId, CharacterTemplate template, NativePvfArchive archive, NativeLuckRules luck,
        bool recoverStamina = true)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            var state = owner.State;
            byte stamina = state.Stamina;
            if (recoverStamina && stamina <= 99) stamina = (byte)Math.Min(100, stamina + 9);

            uint updateCount = unchecked(state.LuckPointUpdateCount + 1);
            int? luckPoint = state.LuckPoint;
            if (luck.PlayTimeForPoint <= 0 || updateCount >= (uint)luck.PlayTimeForPoint)
            {
                updateCount = 0;
                if (luckPoint is int current && current != 100000)
                {
                    int increased = unchecked(current + luck.PointPerPlayTime);
                    luckPoint = unchecked(increased - current) == 100000
                        ? 100000 : Math.Clamp(increased, 0, 99999);
                }
            }

            var updated = state with { Stamina = stamina, LuckPointUpdateCount = updateCount, LuckPoint = luckPoint };
            if (updated != state)
            {
                ValidateWorldState(owner.Character, updated);
                SaveWorldDocument(db, tx, characterId, updated);
            }
            tx.Commit();
            return (owner with { State = updated }, stamina != state.Stamina);
        }
    }

    internal (LoadedCharacter Owner, bool Refilled)? TryEnterDungeon(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, TutorialScene scene, NativeLuckRules luck, NativeFatigueRules fatigue)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (scene.OrdinaryDungeon)
            {
                var dungeon = NativeDungeonCatalog.For(archive).Get(scene.DungeonId);
                if (!scene.MarbleDungeon && !HasLeftIntroduction(loaded.State) || scene.ArchiveHash != archive.ContentHash
                    || !scene.MarbleDungeon && NativeSoloDungeon.CheckEntry(archive, loaded, dungeon, scene.Difficulty,practice:scene.Practice) != 0
                    || !dungeon.SoloMazeCandidates(loaded, scene.Difficulty,scene.HellDifficulty!=0).Any(maze => maze.Index == scene.MazeIndex)) return null;
                if(scene.HellDifficulty!=0)
                {
                    var paid=ConsumeHellPass(db,transaction,archive,loaded,dungeon);
                    if(paid==null) return null;
                    loaded=paid;
                }
            }
            if (!NativeTutorial.MeetsEntryRequirements(loaded, scene)) return null;
            if(scene.ChampionBuffs.TryGetValue(characterId,out var buff))
            {
                if(loaded.State.PendingChampionBuff!=buff.Id) return null;
                loaded=loaded with {State=loaded.State with {PendingChampionBuff=0}};
                SaveWorldDocument(db,transaction,characterId,loaded.State);
            }
            if (scene.EscortCart != null) loaded = ChargeEscortEntry(db,transaction,loaded,scene.DungeonId);
            if (scene.NoFatigue) { transaction.Commit(); return (loaded, false); }
            // Native fatigue_acceleration::ConsumeFatigue's ordinary charge
            // is one without an active personal acceleration benefit.
            var charged = ChargeRoomFatigue(db, transaction, loaded, luck, fatigue,
                scene.OrdinaryDungeon ? NativeFatigueAcceleration.For(archive) : null,scene.DungeonId,true);
            transaction.Commit();
            return charged;
        }
    }
    internal (byte Error, byte Seat, bool[] Refills) TryEnterPartyDungeon(NativePvfResources resources,
        NativeDungeonDefinition dungeon, byte difficulty, IReadOnlyList<(byte Seat, LocalCharacter Character)> members,
        int managerSeat,Action<LoadedCharacter[]> prepareRoom, List<byte>? hellMissing=null)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            if (members.Count > dungeon.MaximumPartyMembers) return (243, 0, []);
            var loaded = new LoadedCharacter[members.Count];
            for (int i = 0; i < members.Count; i++)
            {
                var (seat, role) = members[i];
                loaded[i] = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
                if (!HasLeftIntroduction(loaded[i].State)) return (19, seat, []);
                // CParty::dungeon_start checks the manager's clear history, independent of seat order.
                byte error = NativeSoloDungeon.CheckEntry(resources.Archive, loaded[i], dungeon, difficulty,
                    members:members.Count,checkHistory:seat==managerSeat);
                if (error != 0) return (error, seat, []);
                if(hellMissing!=null)
                {
                    var charged=ConsumeHellPass(db,tx,resources.Archive,loaded[i],dungeon);
                    if(charged==null) hellMissing.Add(seat);
                    else loaded[i]=charged;
                }
            }
            if(hellMissing is {Count:>0}) return (27,hellMissing[0],[]);
            prepareRoom(loaded);
            if(resources.ChampionBreak.Enabled(dungeon.Id))
                for(int i=0;i<loaded.Length;i++)
                {
                    if(loaded[i].State.PendingChampionBuff==0) continue;
                    loaded[i]=loaded[i] with { State=loaded[i].State with {PendingChampionBuff=0} };
                    SaveWorldDocument(db,tx,loaded[i].Character.Id,loaded[i].State);
                }
            if (dungeon.GoldenCommerce)
                for (int i=0;i<loaded.Length;i++) loaded[i]=ChargeEscortEntry(db,tx,loaded[i],dungeon.Id);
            var refills = new bool[members.Count];
            if (!dungeon.NoFatigue)
                for (int i = 0; i < members.Count; i++)
                    refills[i] = ChargeRoomFatigue(db, tx, loaded[i], resources.Luck, resources.Fatigue,
                        resources.Acceleration,dungeon.Id,true).Refilled;
            tx.Commit();
            return (0, 0, refills);
        }
    }

    private static LoadedCharacter? ConsumeHellPass(Microsoft.Data.Sqlite.SqliteConnection db,
        Microsoft.Data.Sqlite.SqliteTransaction tx,NativePvfArchive archive,LoadedCharacter owner,NativeDungeonDefinition dungeon)
    {
        var costs=NativeHellParty.EntryItems(archive,owner,dungeon);
        if(costs==null) return null;
        var items=owner.State.Items.ToList();
        foreach(var group in costs.GroupBy(c=>c.Item.Slot))
        {
            var item=group.First().Item;int count=group.Sum(c=>c.Count);
            if(item.Count<count) return null;
            if(item.Count==count) items.Remove(item);
            else items[items.IndexOf(item)]=item with {Count=item.Count-count};
        }
        var state=owner.State with {Items=items.ToArray()};
        SaveWorldAndItems(db,tx,owner.Character.Id,state);
        return owner with {State=state};
    }

    private static LoadedCharacter ChargeEscortEntry(Microsoft.Data.Sqlite.SqliteConnection db,
        Microsoft.Data.Sqlite.SqliteTransaction tx,LoadedCharacter owner,int dungeon)
    {
        var used = new Dictionary<int,int>(owner.State.UsedDungeonEntries);
        used[dungeon] = checked(used.GetValueOrDefault(dungeon)+1);
        var state = owner.State with {UsedDungeonEntries=used};
        SaveWorldDocument(db,tx,owner.Character.Id,state);
        return owner with {State=state};
    }
    internal (LoadedCharacter Owner, int? Slot,bool Accepted) FinishDungeonAdmission(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeDungeonDefinition dungeon)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            var state=owner.State;
            int? slot=null;
            if(dungeon.DeclaredTags.Contains("[dimension dungeon]"))
            {
                if(NativeDungeonEntryCounts.For(archive).Remaining(state,dungeon.Id)<=0) return (owner,null,false);
                var used=new Dictionary<int,int>(state.UsedDungeonEntries);
                used[dungeon.Id]=checked(used.GetValueOrDefault(dungeon.Id)+1);
                state=state with {UsedDungeonEntries=used};
            }
            if (dungeon.RequiredItem is {Consume:true} required)
            {
                var ticket=NativeSoloDungeon.FindTicket(state,archive,required.Id,required.Count);
                if(ticket==null) return (owner,null,false);
                var items=state.Items.ToList();slot=ticket.Slot;
                if(ticket.Count==required.Count) items.Remove(ticket);
                else items[items.IndexOf(ticket)]=ticket with {Count=ticket.Count-required.Count};
                state=state with {Items=items.ToArray()};
            }
            ValidateWorldState(owner.Character, state);
            SaveWorldAndItems(db, tx, characterId, state);
            tx.Commit();
            return (owner with { State = state }, slot,true);
        }
    }

    internal (LoadedCharacter Owner, bool Refilled) EnterNewRoom(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeLuckRules luck, NativeFatigueRules fatigue, int ordinaryDungeon = 0)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            var updated = ChargeRoomFatigue(db, tx, owner, luck, fatigue,NativeFatigueAcceleration.For(archive),ordinaryDungeon);
            tx.Commit();
            return updated;
        }
    }

    internal bool[] ChargePartyRoom(IReadOnlyList<LocalCharacter> members, NativePvfResources resources,int dungeonId)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var refills = new bool[members.Count];
            for (int i = 0; i < members.Count; i++)
            {
                var role = members[i];
                var loaded = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
                refills[i] = ChargeRoomFatigue(db, tx, loaded, resources.Luck, resources.Fatigue,resources.Acceleration,dungeonId).Refilled;
            }
            tx.Commit();
            return refills;
        }
    }

    internal (LoadedCharacter Character,WorldState Before,int[] SharedSlots,int[] UpdatedSlots,int[] RemovedMail) RefreshDailyFatigue(int accountId, int characterId,
        CharacterTemplate template,NativePvfArchive archive, long dayStart, ushort maximumFatigue,IReadOnlySet<int> loadedPackages)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            var before=owner.State;
            long now=_clock.GetUtcNow().ToUnixTimeSeconds();
            var state = ApplyDailyItems(db,tx,owner.Character,before,archive,dayStart,now,out var sharedSlots,out var updatedSlots)
                .AtFatigueDay(dayStart,owner.Character.TotalFatigueLimit(maximumFatigue), NativeQuestCatalog.Load(archive));
            if(before.FatigueDayStartUtc<dayStart)
            {
                var missions=before.PvpMissions;
                var book=NativePvpMissionBook.For(archive);
                state=state with {PvpMissions=missions==null ? book.OnSelection(owner,dayStart) :
                    missions with {Active=book.Select(owner,missions,true)}};
            }
            int[] removedMail=before.FatigueDayStartUtc < dayStart ? RetireExpiredItemMail(db,tx,characterId,loadedPackages,archive,now) : [];
            if(state.Items!=before.Items) SaveWorldAndItems(db,tx,characterId,state);
            else if (state != before) SaveWorldDocument(db, tx, characterId, state);
            tx.Commit();
            return (owner with { State = state },before,sharedSlots,updatedSlots,removedMail);
        }
    }

    private (LoadedCharacter Owner, bool Refilled) ChargeRoomFatigue(SqliteConnection db, SqliteTransaction tx,
        LoadedCharacter owner, NativeLuckRules luck, NativeFatigueRules rules,
        NativeFatigueAcceleration? acceleration = null,int dungeonId = 0,bool newRun = false,int baseCost = 1)
    {
        var state = owner.State;
        int cost = baseCost;
        if (state.AcceleratedFatigue && acceleration?.Supports(dungeonId) == true)
        {
            int already = newRun ? 0 : state.AccelerationRunUsed;
            cost = Math.Min(state.Fatigue > acceleration.Limit ? 2 : 1,Math.Max(0,acceleration.Limit-already));
            if(cost==0)return (owner,false);
            state = state with { AccelerationRunUsed = checked((ushort)(already+cost)) };
        }
        ushort fatigue = state.Fatigue;
        int delta = luck.EventPointPerFatigue;
        ushort used = unchecked((ushort)(state.UsedFatigue + cost));
        int refill = 0;
        if (!UnlimitedFatigueEvent)
        {
            fatigue = (ushort)Math.Min(state.MaximumFatigue, fatigue + cost);
            delta = (fatigue - state.Fatigue) * luck.PointPerFatigue;
            if (ClearRewardEvents.BurningFatigue) refill = rules.BurningRefill(used, (ushort)cost);
        }
        int? points = state.LuckPoint;
        if (points is int previous && previous != 100000)
            points = delta == 100000 ? 100000 : Math.Clamp(unchecked(previous + delta), 0, 99999);
        var updated = state with { Fatigue = (ushort)Math.Max(0, fatigue - refill), UsedFatigue = used, LuckPoint = points,
            GrowthBuff=(ushort)Math.Max(0,state.GrowthBuff-cost) };
        ValidateWorldState(owner.Character, updated);
        SaveWorldDocument(db, tx, owner.Character.Id, updated);
        AddAttendanceFatigue(db,tx,owner.Character.AccountId,rules.Events,cost);
        return (owner with { State = updated }, refill != 0 || state.GrowthBuff!=updated.GrowthBuff);
    }
    internal LoadedCharacter TutorialLevelUp(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, int mapId)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT id,account_id,slot,name,job,grow_type,level FROM characters WHERE id=$id AND account_id=$account AND slot>=0";
            command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$account", accountId);
            LocalCharacter character;
            using (var row = command.ExecuteReader())
            {
                if (!row.Read()) throw new InvalidDataException("教程升级角色不存在或账号归属不符。");
                character = new LocalCharacter(row.GetInt32(0), row.GetInt32(1), row.GetInt32(2),
                    (byte[])row[3], row.GetByte(4), row.GetByte(5), row.GetByte(6));
            }
            if (character.Job != template.Job || mapId != NativeTutorial.LevelUpMapIdFor(character.Job)
                || character.Level != 1 || character.GrowType != 0)
                throw new InvalidDataException("教程升级角色状态不符合原生等级 1 条件。");

            command.Parameters.Clear();
            command.CommandText = "SELECT format,document FROM character_world_state WHERE character_id=$id";
            command.Parameters.AddWithValue("$id", characterId);
            WorldState state;
            using (var row = command.ExecuteReader())
            {
                if (!row.Read()) throw new InvalidDataException("教程升级缺少合法世界状态。");
                state = ReadWorldState(row, characterId, accountId);
            }
            int targetExp = NativeCharacterInitialData.LevelExperience(archive, 2);
            int spGain = NativeCharacterInitialData.SpAtLevelUp(archive, 2);
            if (targetExp <= 0 || spGain < 0 || state.Experience >= targetExp)
                throw new InvalidDataException("教程升级前经验与原生等级不一致。");
            var upgraded = NativeExperience.Add(new(character, state), targetExp - state.Experience, template, archive).State;

            command.Parameters.Clear();
            command.CommandText = "UPDATE characters SET level=2 WHERE id=$id AND account_id=$account AND level=1";
            command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$account", accountId);
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("教程升级角色事务竞争失败。");
            command.Parameters.Clear();
            command.CommandText = UpdateWorldDocumentSql;
            command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(upgraded));
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("教程升级世界状态事务失败。");
            var result = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            bool mailSent = PostLevelQuestMail(db, transaction, character.Level, result, archive, _clock.GetUtcNow());
            transaction.Commit();
            if (mailSent) QuestMailDelivered?.Invoke(accountId, characterId);
            return result;
        }
    }
}
