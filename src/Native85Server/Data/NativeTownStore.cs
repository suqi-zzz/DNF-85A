using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record TownAreaMoveResult(LoadedCharacter Loaded, byte Error, byte ErrorArea, bool Changed);
internal sealed record TownTeleportResult(StackableUseResult Use, int ItemId, bool AreaChanged);

internal sealed partial class LocalStore
{
    internal TownTeleportResult? TeleportWithPotion(int accountId, int characterId, CharacterTemplate template,
        NativePvfResources resources, NativeTeleportRequest request, int usablePlace, DateTimeOffset now,
        IReadOnlyList<WorldCoolTimeItem> sessionCooldowns)
    {
        lock (_gate)
        {
            using var db = Open();
            using var transaction = db.BeginTransaction();
            var owner = LoadCharacter(db, transaction, accountId, characterId, template, resources.Archive);
            if (request.ItemSpace != 0 || request.Village == 0) return null;
            var item = owner.State.Items.SingleOrDefault(entry => entry.Location == "main" && entry.Slot == request.Slot);
            // CMD237's 85A dispatcher recognizes this item and the target EXE sends its ID in the token.
            if (item == null || item.ItemId != NativeStackableUseCatalog.TeleportPotionId || request.RequestItemToken != item.ItemId) return null;
            var definition = NativeItemCatalog.For(resources.Archive).Get(item.ItemId);
            if (!item.Stackable || definition.StackableType != "[teleport potion]" || owner.Character.Level < definition.MinimumLevel
                || !(definition.UsableJobs.Contains(NativeJobIds.AllTag) || definition.UsableJobs.Contains(owner.Character.Job))) return null;
            var useData = NativeStackableUseCatalog.For(resources.Archive).Get(item.ItemId);
            if (!useData.TeleportVillages.Contains(request.Village)
                || !resources.Towns.Towns.TryGetValue(request.Village, out var town)
                || town.CheckMove(owner, false) != 0
                || !resources.TownTravel.TryGetArea(town.Id, town.GateArea, out var entryArea)) return null;
            var (x, y) = entryArea.GateCenter();
            if (x is < 0 or > ushort.MaxValue || y is < 0 or > ushort.MaxValue)
                throw new InvalidDataException($"城镇传送坐标超出客户端字段范围：{entryArea.ServerMap.Resource}");
            var use = PlanStackableUse(owner, resources.Archive, request.StackableUse, 3, usablePlace, false, now, sessionCooldowns);
            if (use.Error != 0) return new(use, item.ItemId, false);
            var state = use.Loaded.State with { Village = town.Id, Area = town.GateArea, X = x, Y = y, Direction = 0 };
            ValidateWorldState(owner.Character, state);
            SaveWorldAndItems(db, transaction, characterId, state);
            transaction.Commit();
            return new(use with { Loaded = owner with { State = state } }, item.ItemId,
                owner.State.Village != state.Village || owner.State.Area != state.Area);
        }
    }

    internal LoadedCharacter EnterTownOnSelection(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeTownCatalog towns, long fatigueDayStartUtc, ushort maximumFatigue,
        NativeBlacklistRules blacklist, long now, List<NativeTreeRefund>? refunds = null, bool pvpSkillTree = false,
        List<NativePacket>? letheNotices = null, bool preservePosition=false,NativeFairPvpEquipment? fairRewards=null)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            RefreshBlacklistPoints(db, transaction, characterId, blacklist, now);
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            var letheState = ResolveLethe(db,transaction,loaded.Character,loaded.State,archive);
            if (!ReferenceEquals(letheState,loaded.State))
            {
                letheNotices?.AddRange(WorldPackets.LetheTreeChanges(loaded.State,letheState));
                ValidateWorldState(loaded.Character,letheState);
                SaveWorldDocument(db,transaction,characterId,letheState);
                loaded=loaded with {State=letheState};
            }
            var state = ApplyDailyItems(db,transaction,loaded.Character,loaded.State.LeaveDeathTower(),archive,fatigueDayStartUtc,now,out _,out _,offline:true)
                .AtFatigueDay(fatigueDayStartUtc, loaded.Character.TotalFatigueLimit(maximumFatigue), NativeQuestCatalog.Load(archive));
            state=ReturnPcGear(state);
            state=state with {PvpMissions=NativePvpMissionBook.For(archive).OnSelection(loaded,fatigueDayStartUtc)};
            if (state.EffectItems.Any(item => item.ExpireUtcSecond <= now))
                state = state with { EffectItems = state.EffectItems.Where(item => item.ExpireUtcSecond > now).ToArray() };
            var grants = NativeCharacterSkillGrants.For(archive);
            state = pvpSkillTree ? grants.ReconcileAwakening(loaded.Character, state) : grants.ReconcileOwnedSkills(loaded.Character, state, refunds);
            if (!towns.Towns.TryGetValue(state.Village, out var town))
                throw new InvalidDataException($"角色所在城镇 {state.Village} 不在当前 PVF 中。");
            if (!preservePosition && town.Areas.TryGetValue(town.GateArea, out var gate))
            {
                state = state with { Area = gate.Id };
                if (gate.Type == "[gate]")
                {
                    if (gate.Arguments.Length < 2)
                        throw new InvalidDataException($"城镇入口缺少出生坐标：{town.Resource} area={gate.Id}");
                    state = state with { X = gate.Arguments[0], Y = gate.Arguments[1] };
                }
            }
            bool mailed=false;
            if(fairRewards!=null && !state.FairTrainingReceived)
            {
                (state,_,mailed)=GrantFairItems(db,transaction,loaded with {State=state},archive,fairRewards.FirstGifts(loaded.Character));
                state=state with {FairTrainingReceived=true};
            }
            if (state != loaded.State)
            {
                ValidateWorldState(loaded.Character, state);
                if (loaded.State.InDeathTower || state.Items!=loaded.State.Items) SaveWorldAndItems(db, transaction, characterId, state);
                else SaveWorldDocument(db, transaction, characterId, state);
                loaded = loaded with { State = state };
            }
            transaction.Commit();
            if(mailed) QuestMailDelivered?.Invoke(accountId,characterId);
            return loaded;
        }
    }

    internal TownAreaMoveResult MoveTownArea(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, TownAreaRequest request, bool pvpChannel)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            var towns = NativeTownCatalog.For(archive).Towns;
            if (!towns.TryGetValue(request.Village, out var destination)
                || !destination.Areas.TryGetValue(request.Area, out var area)
                || !towns.TryGetValue(loaded.State.Village, out var origin) || !origin.Areas.ContainsKey(loaded.State.Area))
                return new(loaded, 21, 0, false);
            if (request.Village == loaded.State.Village && request.Area == loaded.State.Area)
                return new(loaded, 0, 0, false);
            if (area.Type is "[fishing place]" or "[safe zone against a]" or "[safe zone against b]"
                || request.Village is 7 or 8 or 10)
                return new(loaded, 19, request.Village, false); // specialized area membership is not implemented
            byte error = pvpChannel ? (byte)0 : destination.CheckEntry(loaded);
            if (error != 0) return new(loaded, error, request.Village, false);
            var updated = loaded.State with { Village = request.Village, Area = request.Area,
                X = request.X, Y = request.Y, Direction = request.Direction };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, 0, true);
        }
    }

    internal LoadedCharacter MoveTownPosition(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, TownPositionRequest request)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            var towns = NativeTownCatalog.For(archive).Towns;
            if (!towns.TryGetValue(loaded.State.Village, out var town)
                || !town.Areas.ContainsKey(loaded.State.Area))
                throw new InvalidDataException("当前位置不属于原生 PVF 的城镇区域。");
            var updated = loaded.State with { X = request.X, Y = request.Y, Direction = request.Direction };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return loaded with { State = updated };
        }
    }
}
