using Microsoft.Data.Sqlite;
using System.Text.Json;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record InventoryMoveResult(LoadedCharacter Loaded, byte Error, short DestinationSlot);
internal sealed record StackableUseResult(LoadedCharacter Loaded, byte Error, bool CoolTimeChanged,
    bool FatigueChanged, WorldCoolTimeItem? SessionCooldown)
{
    internal bool StartsRevivalBlessing { get; init; }
    internal bool SummonsDelilah { get; init; }
    internal bool UsesDisguise { get; init; }
    internal long? ApcPotionUntil { get; init; }
    internal NativeCeraWallet? UpdatedWallet { get; init; }
    internal NativePremiumTime? DiscountCard {get;init;}
    internal (int Item,NativeCeraWallet Delta)? WalletCredit { get; init; }
}
internal sealed record MonsterStackablePickupResult(LoadedCharacter Loaded, byte Error,
    short DestinationSlot, byte NotificationCategory);
internal sealed record MonsterEquipmentPickupResult(LoadedCharacter Loaded, byte Error, short DestinationSlot, byte NotificationCategory = 0);
internal sealed record MonsterGoldPickupResult(LoadedCharacter Loaded, byte Error,
    int Requested, int Gained);
internal sealed record NativeStatusItemResult(LoadedCharacter Owner, byte Error = 0, byte? Status = null,
    int Value = 0, uint? AvatarCoins = null, ushort SpGain = 0, ushort SfpGain = 0);

internal sealed partial class LocalStore
{
    internal NativeStatusItemResult UseStatusItem(int accountId, int characterId,
        NativePvfResources resources, byte job, short slot, bool pvpSkillTree,int? ticketPlace=null,int? expectedItem=null)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, resources.Templates[job], resources.Archive);
            var item = owner.State.Items.SingleOrDefault(i => i.Location == "main" && i.Slot == slot);
            if(expectedItem.HasValue && item?.ItemId!=expectedItem) return new(owner,17);
            if (item == null || slot > 152) return ticketPlace.HasValue ? new(owner,17) : new(owner);
            var definition = NativeItemCatalog.For(resources.Archive).Get(item.ItemId);
            if (!item.Stackable || !definition.Stackable) return new(owner, 17);
            var use=NativeStackableUseCatalog.For(resources.Archive).Get(item.ItemId);
            var ticket=use.LevelTicket;
            if(ticketPlace.HasValue!=(ticket is {Action:true})) return new(owner,17);
            if(ticketPlace is int place && (!use.AllowsGeneralServer || use.UsablePlaces.Length!=0 &&
                !use.UsablePlaces.Contains(place) && !(place==4 && use.UsablePlaces.Contains(1)))) return new(owner,17);
            bool avatarCoin = item.ItemId == 690000301;
            bool guildBook = item.ItemId==690000220 || definition.GuildPowerPrice>0;
            int skillPoints = item.ItemId switch { 1031 => 5, 1038 => 20, _ => 0 };
            int? experience;
            if(ticket!=null)
            {
                if(item.UnlockAtUtc.HasValue || pvpSkillTree) return new(owner,23);
                int level=owner.Character.Level;
                byte levelError=ticket.Action ? (byte)3 : (byte)19;
                if(level<definition.MinimumLevel || level>ticket.Maximum || level>=NativeExperience.MaximumLevel ||
                    !definition.UsableJobs.Contains(NativeJobIds.AllTag) && !definition.UsableJobs.Contains(job))
                    return new(owner,levelError);
                // 0x8542F90 checks the game server type (general=1), not the channel environment.
                bool standalone=ticket.ServerType==0 && item.ItemId is 10000213 or 10000215;
                if(ticket.ServerType is not (-1 or 1) && !standalone) return new(owner,99);
                int amount=1;
                if(ticket.Range>1)
                {
                    var booster=NativeBooster.Read(resources.Archive,definition);
                    if(booster.Pools.Sum(p=>p.Draws)!=1) return new(owner,levelError);
                    amount=booster.Draw().Single().Count;
                    if(amount>ticket.Range) return new(owner,levelError);
                }
                int target=ticket.Mode==1 ? amount : Math.Min(NativeExperience.MaximumLevel,level+amount);
                if(target<=level || target>NativeExperience.MaximumLevel) return new(owner,levelError);
                experience=NativeCharacterInitialData.LevelExperience(resources.Archive,target)-owner.State.Experience;
                if(experience<=0) return new(owner,levelError);
            }
            else experience = avatarCoin || skillPoints != 0 ? null : StatusExperience(definition, owner.Character, resources.GrowthCapsuleItem);
            if (!guildBook && !avatarCoin && skillPoints == 0 && !experience.HasValue) return new(owner, 17);
            if (!guildBook && !avatarCoin && pvpSkillTree) return new(owner, 19);
            if (definition.MinimumPvpRank > owner.Character.PvpRecord.Grade) return new(owner, 1);
            var state = owner.State;
            // CMD30 exempts native stackable type 21; CMD44 has its own consumption rule.
            if (definition.StackableType != "[unlimited etc]")
            {
                var items = state.Items.Where(i => i != item || i.Count > 1)
                    .Select(i => i == item ? i with { Count = i.Count - 1 } : i).ToArray();
                state = state with { Items = items };
            }
            var updated = owner with { State = state };
            NativeStatusItemResult result;
            if (guildBook)
            {
                var book=ApplyGuildBook(db,tx,owner,definition,resources.GuildGrowth);
                if(book.Error!=0) return new(owner,book.Error);
                result=new(updated,Status:16,Value:book.Value);
            }
            else if (avatarCoin)
                result = new(updated, Status: 25, Value: 1, AvatarCoins: AddAvatarCoins(db, tx, accountId, 1));
            else if (skillPoints != 0)
            {
                updated = updated with { State = state.GainSkillPoints(skillPoints, 0) };
                result = new(updated, Status: 0, Value: skillPoints);
            }
            else
            {
                int value = owner.Character.Level == NativeExperience.MaximumLevel ? 0 : experience!.Value;
                updated = NativeExperience.Add(updated, Math.Max(0, value), resources.Templates[job], resources.Archive);
                if(ticket is {Quests:not LevelTicketQuests.None})
                    updated=resources.Quests.CompleteTicketQuests(owner,updated,ticket.Quests,resources.QuestRewards);
                result = new(updated, Status: 1, Value: value, SpGain: unchecked((ushort)(updated.State.Sp - state.Sp)),
                    SfpGain: unchecked((ushort)(updated.State.Sfp - state.Sfp)));
            }
            SaveDungeonCharacter(db, tx, updated);
            bool mailSent = PostLevelQuestMail(db, tx, owner.Character.Level, updated, resources.Archive, _clock.GetUtcNow());
            tx.Commit();
            if (mailSent) QuestMailDelivered?.Invoke(accountId, characterId);
            return result;
        }
    }

    private static int? StatusExperience(NativeItemDefinition item, LocalCharacter character, int capsule)
    {
        // CUser::increase_status resolves fixed item cases before the generic script branch.
        return item.Id switch
        {
            1034 => 100, 1035 => 1000, 1036 => 10000, 1037 => 100000, 1231 => 1000000, 1232 => 10000000,
            3 or 28 or 42 or 109 or 161 or 162 or 201 or 916 or 960 or 963 or 1031 or >= 1038 and <= 1046
                or 1204 or 1205 or 1206 or 1247 or 1253 or 3204 or 7101 or 7105 or 7180 or 7181 or 7298
                or 7958 or 2660171 or 2660172 or 2660232 or 2660396 or 2670008
                or 2675021 or 690000220 => null,
            _ when item.GuildPowerPrice > 0 => null, // the guild experience book handler takes precedence
            _ when item.Id == capsule => character.Level >= item.MinimumLevel && character.Level <= 71 ? item.StatusItemValue : null,
            _ when item.GrantsStatusExperience => item.StatusItemValue ?? 0,
            _ => null
        };
    }

    internal MonsterGoldPickupResult PickupMonsterGold(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, int requested)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (requested <= 0) return new(loaded, 21, requested, 0);
            int maximum = NativeGoldLimits.Load(archive).AtLevel(loaded.Character.Level);
            int gained = Math.Min(requested, Math.Max(0, maximum - loaded.State.Money));
            int newBalance = loaded.State.Money + gained;
            var updated = loaded.State with { Money = newBalance };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, requested, gained);
        }
    }

    internal MonsterGoldPickupResult[] ShareGroundGold(IReadOnlyList<LocalCharacter> members, int picker,
        int amount, NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
            var results = new MonsterGoldPickupResult[members.Count];
            var limits = NativeGoldLimits.Load(resources.Archive);
            for (int i = 0; i < members.Count; i++)
            {
                var role = members[i];
                var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
                int requested = amount / members.Count + (role.Id == picker ? amount % members.Count : 0);
                int gained = Math.Min(requested, Math.Max(0, limits.AtLevel(owner.Character.Level) - owner.State.Money));
                var state = owner.State with { Money = owner.State.Money + gained };
                if (gained > 0) SaveWorldDocument(db, tx, role.Id, state);
                results[i] = new(owner with { State = state }, 0, requested, gained);
            }
            tx.Commit();
            return results;
        }
    }

    internal MonsterStackablePickupResult PickupMonsterStackable(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, WorldItem droppedItem)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            MonsterStackablePickupResult Reject(byte error) => new(loaded, error, -1, 0);
            var catalog = NativeItemCatalog.For(archive);
            if (!catalog.Contains(droppedItem.ItemId)) return Reject(23);
            var definition = catalog.Get(droppedItem.ItemId);
            if (!definition.Stackable || !droppedItem.Stackable || droppedItem.Count is <= 0 or > 999
                || droppedItem.Count > definition.StackLimit || definition.RandomOption
                || definition.AttachType == "[trade limit]" || droppedItem.Attributes != 0
                || droppedItem.SealState != 0 || droppedItem.Identity != null
                || definition.InventoryCategory is not (2 or 3 or 4 or 9 or 10)
                || HasConflictingItemKind(loaded.State.Items, definition)) return Reject(19);

            var items = loaded.State.Items.ToList();
            var slots = definition.StorageSlots(loaded.State.InventoryCapacity).ToArray();
            int existingIndex = -1;
            foreach (int slot in Enumerable.Range(3,6).Concat(slots.Where(s=>s>8)))
            {
                existingIndex = items.FindIndex(item => item.Location == "main" && item.Slot == slot
                    && item.CanStackWith(droppedItem));
                if (existingIndex >= 0) break;
            }
            short destinationSlot;
            if (existingIndex >= 0)
            {
                var existing = items[existingIndex];
                if (droppedItem.Count > definition.StackLimit - existing.Count) return Reject(4);
                items[existingIndex] = existing with { Count = existing.Count + droppedItem.Count,
                    StackLimit = definition.StackLimit };
                destinationSlot = checked((short)existing.Slot);
            }
            else
            {
                int empty = slots.FirstOrDefault(slot => !items.Any(item => item.Location == "main" && item.Slot == slot), -1);
                if (empty < 0) return Reject(4);
                items.Add(droppedItem with { Location = "main", Slot = empty, StackLimit = definition.StackLimit });
                destinationSlot = checked((short)empty);
            }

            var updated = loaded.State with { Items = items.ToArray() };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            byte notificationCategory = definition.StackableType == "[creature]" ? (byte)7 : (byte)0;
            return new(loaded with { State = updated }, 0, destinationSlot, notificationCategory);
        }
    }

    internal MonsterEquipmentPickupResult PickupMonsterEquipment(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, WorldItem droppedItem)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            MonsterEquipmentPickupResult Reject(byte error) => new(loaded, error, -1);
            var catalog = NativeItemCatalog.For(archive);
            if (!catalog.Contains(droppedItem.ItemId)) return Reject(23);
            var definition = catalog.Get(droppedItem.ItemId);
            if (definition.Stackable || droppedItem.Stackable || definition.InventoryCategory is not (1 or 6)
                || !droppedItem.HasGroundEquipmentLayout(definition)
                || (!definition.IsCreatureArtifact && droppedItem.Identity == null) || droppedItem.Attributes > 31
                || droppedItem.Count != 1 || droppedItem.StackLimit != 1 || droppedItem.Durability < 0
                || (droppedItem.Attributes & 0x1F) != 0 && !definition.CanNormalUpgrade
                || droppedItem.Durability > definition.Durability
                || HasConflictingItemKind(loaded.State.Items, definition)) return Reject(19);

            // insertItemIntoInventory tries the corresponding page before
            // insertInvenItemIntoQuickSlot, which also accepts category1 gear.
            string location = definition.IsCreatureArtifact ? "creature" : "main";
            var slots = definition.IsCreatureArtifact ? Enumerable.Range(140, 49)
                : definition.StorageSlots(loaded.State.InventoryCapacity).Concat(Enumerable.Range(3, 6));
            int empty = slots.FirstOrDefault(slot => !loaded.State.Items.Any(item =>
                item.Location == location && item.Slot == slot), -1);
            if (empty < 0) return Reject(4);
            var stored = droppedItem with { Location = location, Slot = empty };
            var updated = loaded.State with { Items = [..loaded.State.Items, stored] };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, checked((short)empty), stored.ItemSpace);
        }
    }

    internal InventoryMoveResult UseEquipment(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, byte slot)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (slot >= 27) return new(loaded, 1, slot);
            var item = loaded.State.Items.SingleOrDefault(item => item.Location == "equipment" && item.Slot == slot);
            if (item == null || item.Stackable) return new(loaded, 19, slot);
            if (item.Durability <= 0 || NativeItemCatalog.For(archive).Get(item.ItemId).Durability == 0) return new(loaded, 11, slot);
            var updated = loaded.State with { Items = loaded.State.Items.Select(entry => entry == item
                ? entry with { Durability = entry.Durability - 1 } : entry).ToArray() };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, slot);
        }
    }
    internal LoadedCharacter? ConsumeItems(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, InventoryConsumeRequest request) =>
        ConsumeItems(accountId,characterId,template,archive,request,out _);

    internal LoadedCharacter? ConsumeItems(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, InventoryConsumeRequest request,out byte[]? titleComplete)
    {
        titleComplete=null;
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (request.Space != 0 || request.Items.Length is 0 or > 100
                || request.Items.Select(item => item.Slot).Distinct().Count() != request.Items.Length) return null;
            var items = loaded.State.Items.ToList();
            var redeem = loaded.State.RedeemItems;
            foreach (var consume in request.Items)
            {
                // Native DeleteItem's use branch owns the decrement. Item
                // effects use the client's PVF; eligibility comes from the
                // actual owned stack and its current native definition.
                var item = items.SingleOrDefault(item => item.Location == "main" && item.Slot == consume.Slot);
                if (consume.DeleteType is < 0 or > 4 || consume.Count <= 0 || item == null
                    || consume.ItemId != item.ItemId || item.Count < consume.Count
                    || item.UnlockAtUtc.HasValue) return null;
                var definition = NativeItemCatalog.For(archive).Get(item.ItemId);
                if (consume.DeleteType == 1)
                {
                    if (item.RentalType != 0 || item.Stackable != definition.Stackable) return null;
                    // VM 0x859CCE0 calls Add_RedeemInfo(item,0,false) for town discards.
                    if (CanRedeemItem(item, definition))
                        redeem = [..redeem.TakeLast(20), new(Guid.NewGuid(),1000,item with {Count=consume.Count})];
                }
                else if (!item.Stackable || !definition.Stackable ||
                    consume.DeleteType != 0 && definition.StackableType != "[material]") return null;
                items.Remove(item);
                if (item.Count > consume.Count) items.Add(item with { Count = item.Count - consume.Count });
            }
            var updated = loaded.State with { Items = items.ToArray(), RedeemItems = redeem };
            bool posted=false;
            long cubes=request.Items.Where(i=>i.ItemId==3037 && i.DeleteType!=1).Sum(i=>(long)i.Count);
            if(cubes>0 && NativeQuestCatalog.Load(archive).ClearCubeTitle is { } quest &&
                loaded.Character.Level>=quest.MinimumLevel && loaded.Character.Level<=quest.MaximumLevel &&
                updated.Achievements.GetValueOrDefault(quest.Id)?.Complete!=true)
            {
                int remaining=updated.Achievements.GetValueOrDefault(quest.Id)?.First ?? quest.AchievementCounts[0];
                var progress=new WorldAchievement((ushort)Math.Max(0,remaining-cubes),0,0);
                updated=updated with {Achievements=new(updated.Achievements){[quest.Id]=progress}};
                if(progress.Complete)
                    (updated,titleComplete,posted)=CompleteAchievement(db,transaction,characterId,archive,quest,updated,_clock.GetUtcNow());
            }
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            if(posted) QuestMailDelivered?.Invoke(accountId,characterId);
            return loaded with { State = updated };
        }
    }

    private static NativePremiumTime ActivateDiscountCard(SqliteConnection db,SqliteTransaction tx,int account,
        NativePvfArchive archive,long now)
    {
        var catalog=NativeCeraCatalog.For(archive);
        if(!catalog.Contracts.TryGetValue(48,out var card) || card.DiscountPercent==0 || !card.SupportsCheckout)
            throw new InvalidDataException("物品 48 缺少有效的商城优惠比例或期限");
        return ActivateContract(db,tx,account,card,now,1,catalog.RestrictCodes.GetValueOrDefault(card.TargetItem));
    }

    internal StackableUseResult UseStackable(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeStackableUseRequest request,
        int userState, int usablePlace, bool village, DateTimeOffset now,
        IReadOnlyList<WorldCoolTimeItem>? sessionCooldowns = null, bool apcPotionActive = false,
        NativeDungeonDefinition? restrictedRoom=null)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (userState is not (3 or 5 or 6 or 7 or 8 or 10 or 12))
                return new(loaded, 19, false, false, null);
            if(request.ItemSpace==0 && loaded.State.Items.FirstOrDefault(i=>i.Location=="main" && i.Slot==request.Slot) is {ItemId:48} card)
            {
                if(userState!=3 || request.Action.HasValue || request.Argument2!=48 || card.UnlockAtUtc.HasValue)
                    return new(loaded,19,false,false,null);
                var term=ActivateDiscountCard(db,transaction,accountId,archive,now.ToUnixTimeSeconds());
                var state=loaded.State with {Items=loaded.State.Items.Where(i=>i!=card || card.Count>1)
                    .Select(i=>i==card ? i with {Count=i.Count-1}:i).ToArray()};
                SaveWorldAndItems(db,transaction,characterId,state);transaction.Commit();
                return new(loaded with {State=state},0,false,false,null){DiscountCard=term};
            }
            var result = PlanStackableUse(loaded, archive, request, userState, usablePlace, village, now, sessionCooldowns,apcPotionActive,restrictedRoom);
            if (result.Error == 0)
            {
                if(result.WalletCredit is var (itemId,delta))
                {
                    var wallet=ReadCeraWallet(db,transaction,accountId);
                    if(wallet.CeraPoint>int.MaxValue-delta.CeraPoint || wallet.Mileage>int.MaxValue-delta.Mileage)
                        return new(loaded,19,false,false,null);
                    wallet=wallet with { CeraPoint=wallet.CeraPoint+delta.CeraPoint, Mileage=wallet.Mileage+delta.Mileage };
                    WriteCeraWallet(db,transaction,accountId,wallet);
                    string source=delta.Mileage>0 ? "mileage" : "dpoint";
                    AddCeraLedger(db,transaction,accountId,$"{source}:{Guid.NewGuid():N}",delta,
                        $"event item {itemId}",now.ToUnixTimeSeconds());
                    result=result with {UpdatedWallet=wallet};
                }
                SaveWorldAndItems(db, transaction, characterId, result.Loaded.State);
            }
            transaction.Commit();
            return result;
        }
    }

    private static StackableUseResult PlanStackableUse(LoadedCharacter loaded, NativePvfArchive archive,
        NativeStackableUseRequest request, int userState, int usablePlace, bool village,
        DateTimeOffset now, IReadOnlyList<WorldCoolTimeItem>? sessionCooldowns,bool apcPotionActive=false,
        NativeDungeonDefinition? restrictedRoom=null)
    {
        StackableUseResult Reject(byte error) => new(loaded, error, false, false, null);
        bool creatureBag = request.ItemSpace == 7;
        if (!creatureBag && request.ItemSpace != 0) return Reject(19);
        if (creatureBag ? request.Slot is < 189 or > 237 : request.Slot is not (>= 3 and <= 8 or >= 65 and <= 120))
            return Reject(4);
        var location = creatureBag ? "creature" : "main";
        var item = loaded.State.Items.SingleOrDefault(entry => entry.Location == location && entry.Slot == request.Slot);
        if (item == null) return Reject(23);
        // CMD44 right-click carries the item number. CMD513 and internal shortcut uses have different arguments.
        if(!creatureBag && request.Action==null && request.Argument2>0 && request.Argument2!=item.ItemId) return Reject(23);
        var itemDefinition = NativeItemCatalog.For(archive).Get(item.ItemId);
        if (!itemDefinition.Stackable || !item.Stackable) return Reject(23);
        if (creatureBag && (item.ItemId != 24 || itemDefinition.StackableType != "[feed]")) return Reject(19);
        if (!creatureBag && !itemDefinition.StorageSlots(loaded.State.InventoryCapacity).Contains(request.Slot)
            && request.Slot is not (>= 3 and <= 8)) return Reject(4);

        var useDefinition = NativeStackableUseCatalog.For(archive).Get(item.ItemId);
        if(useDefinition.LevelTicket!=null) return Reject(23);
        // DisPatcher_UseStack and CDeathTower::handleUseStackable have distinct tower allowlists.
        if(restrictedRoom?.Tournament!=null)
        {
            if(useDefinition.IsApcPotion) return Reject(255);
        }
        else if(restrictedRoom is {LimitsTowerConsumables:true} && item.ItemId is not (10 or 24 or 51 or 2660234))
        {
            bool allowed=restrictedRoom.DeathTowerMaps.Count>0
                ? item.ItemId is >=6500 and <=6999 : item.ItemId is 10086505 or 10086507;
            if(!allowed) return Reject(19);
        }
        if(request.Action.HasValue && (request.Action!=55 || !useDefinition.UsesActionPacket ||
            !useDefinition.AllowsGeneralServer || useDefinition.FatigueRecovery==0)) return Reject(23);
        if (useDefinition.IsApcPotion && apcPotionActive) return Reject(7);
        if (useDefinition.UsablePlaces.Length != 0 && !useDefinition.UsablePlaces.Contains(usablePlace) &&
            !(request.Action.HasValue && usablePlace==4 && useDefinition.UsablePlaces.Contains(1)))
            return Reject(request.Action.HasValue ? (byte)23 : (byte)19);
        // Standalone rule: the original 1999 script has no denomination or action.
        bool mileage=item.ItemId==1999;
        if(mileage && request.Argument2!=item.ItemId) return Reject(23);
        if ((mileage || useDefinition.DPoints>0) && (itemDefinition.StackableType!="[waste]" || item.UnlockAtUtc.HasValue))
            return Reject(item.UnlockAtUtc.HasValue ? (byte)213 : (byte)19);
        if (village && !mileage && useDefinition.DPoints==0 && !IsNativeVillageUseException(item.ItemId, itemDefinition.StackableType))
            return Reject(19);
        if (item.Count <= 0) return Reject(23);

        int[] learnedRecipes = loaded.State.LearnedRecipeSlots;
        if (itemDefinition.StackableType == "[recipe]" && NativeRecipe.Read(archive,itemDefinition).Mode == 2)
        {
            var jobs = NativeExpertJobCatalog.For(archive);
            int profession = loaded.State.ExpertJobType;
            var recipe = jobs.Recipe(profession,item.ItemId);
            if (recipe == null || recipe.Level > jobs.Level(loaded.Character.Level,profession,loaded.State.ExpertJobExperience)+2)
                return Reject(13);
            if (item.UnlockAtUtc.HasValue) return Reject(213);
            if (!learnedRecipes.Contains(recipe.Index)) learnedRecipes = [..learnedRecipes,recipe.Index];
        }

        long nowSecond = now.ToUnixTimeSeconds();
        if (sessionCooldowns != null && sessionCooldowns.Any(coolTime =>
            coolTime.ItemId == item.ItemId && coolTime.ExpireUtcSecond > nowSecond)) return Reject(19);
        var activeCooldowns = loaded.State.CoolTimeItems
            .Where(coolTime => coolTime.ExpireUtcSecond >= nowSecond).ToList();
        if (activeCooldowns.Any(coolTime => coolTime.ItemId == item.ItemId
            && coolTime.ExpireUtcSecond > nowSecond)) return Reject(19);

        int fatigueCost = useDefinition.FatigueRecovery;
        if (fatigueCost != 0 && (userState != 3 || loaded.State.Fatigue < fatigueCost))
            return Reject(userState == 3 ? (byte)95 : (byte)19);

        var effects = loaded.State.EffectItems;
        if (useDefinition.EffectItemEnabled)
        {
            // 0x91BF20 applies both PC room scrolls locally. Their STKs supply duration but no [stat change].
            if (useDefinition.ExperienceBonusRate <= 0 && !useDefinition.HasStatChange && item.ItemId is not (8495 or 8496)
                && !NativeExpertJobCatalog.IsQuestDropPotion(item.ItemId) && item.ItemId!=NativeExpertJobCatalog.ReinforcementPotion
                || useDefinition.EffectDurationMilliseconds is not int duration || duration <= 0) return Reject(19);
            var remaining = effects.Where(effect => effect.ExpireUtcSecond > nowSecond).ToList();
            var previous = remaining.Find(effect => effect.ItemId == item.ItemId);
            if (previous != null) remaining.Remove(previous);
            if (remaining.Count >= 50) return Reject(19);
            long expiry = Math.Max(previous?.ExpireUtcSecond ?? 0, nowSecond + duration / 1000);
            if (expiry > 0x77359400) return Reject(19);
            remaining.Add(new(item.ItemId, expiry, useDefinition.EffectTimerEnabled));
            effects = remaining.ToArray();
        }

        var updatedItems = loaded.State.Items.ToList();
        if (creatureBag)
        {
            if (item.UnlockAtUtc.HasValue) return Reject(213);
            var pet = loaded.State.EquippedCreature;
            if (pet?.Creature is not { } companion) return Reject(133);
            var species = NativeItemCatalog.For(archive).Get(pet.ItemId).CreatureSpecies;
            if (NativeCreatureCatalog.For(archive).Get(species).UsesGrowthItems) return Reject(133);
            updatedItems[updatedItems.IndexOf(pet)] = pet with
            {
                Creature = companion with { Stomach = (byte)Math.Min(100, companion.Stomach + 30) }
            };
        }
        if (itemDefinition.ConsumesOnUse)
        {
            if (item.Count == 1) updatedItems.Remove(item);
            else updatedItems[updatedItems.IndexOf(item)] = item with { Count = item.Count - 1 };
        }

        bool cooldownChanged = false;
        WorldCoolTimeItem? sessionCooldown = null;
        if (useDefinition.CoolTimeEnabled)
        {
            long expiry = checked(nowSecond + (uint)useDefinition.CoolTimeMilliseconds / 1000u);
            if (expiry > 0x77359400) throw new InvalidDataException("原生物品冷却到期时间超出保存范围。");
            var existingIndex = activeCooldowns.FindIndex(coolTime => coolTime.ItemId == item.ItemId);
            var cooldown = new WorldCoolTimeItem(item.ItemId, expiry);
            if (existingIndex >= 0)
            {
                if (expiry > activeCooldowns[existingIndex].ExpireUtcSecond)
                    activeCooldowns[existingIndex] = cooldown;
            }
            else if (activeCooldowns.Count < 50)
            {
                activeCooldowns.Add(cooldown);
                cooldownChanged = true;
            }
            else sessionCooldown = cooldown;
        }
        var updated = loaded.State with
        {
            Items = updatedItems.ToArray(),
            LearnedRecipeSlots = learnedRecipes,
            EffectItems = effects,
            CoolTimeItems = activeCooldowns.OrderBy(coolTime => coolTime.ItemId).ToArray(),
            Fatigue = fatigueCost == 0 ? loaded.State.Fatigue : checked((ushort)Math.Max(0, loaded.State.Fatigue - fatigueCost))
        };
        ValidateWorldState(loaded.Character, updated);
        return new(loaded with { State = updated }, 0, cooldownChanged, fatigueCost != 0, sessionCooldown)
            { StartsRevivalBlessing=item.ItemId is 2600020 or 2680783 or 2749063 or 2749165,
                SummonsDelilah=item.ItemId==2600154,
                UsesDisguise=itemDefinition.StackableType=="[disguise]",
                WalletCredit=mileage ? (item.ItemId,new NativeCeraWallet(Mileage:1)) :
                    useDefinition.DPoints>0 ? (item.ItemId,new NativeCeraWallet(CeraPoint:useDefinition.DPoints)) : null,
                ApcPotionUntil=useDefinition.IsApcPotion ? nowSecond+useDefinition.CoolTimeMilliseconds/1000 : null };
    }

    private static bool IsNativeVillageUseException(int itemId, string stackableType) =>
        stackableType is "[recipe]" or "[disguise]" or "[expert town potion]" or "[creature expitem]"
        || itemId is 10 or 24 or 51 or 2660234
        || itemId is >= 0x1e6d and <= 0x1e73;
    private WorldState NormalizeStartingInventory(SqliteConnection db, SqliteTransaction transaction,
        LocalCharacter character, WorldState state, NativePvfArchive archive)
    {
        if (state.InventoryRevision != 0) return state;
        var items = state.Items.ToArray();
        if (!items.Any(item => item.Location == "equipment" && item.Slot == 11))
        {
            var definitions = NativeItemCatalog.For(archive);
            int gift = Array.FindIndex(items, item => item.Location == "main" && item.Count == 1 && !item.Stackable
                && definitions.Get(item.ItemId).CanEquip(character, 11, state));
            if (gift >= 0) items[gift] = items[gift] with { Location = "equipment", Slot = 11 };
        }
        var updated = state with { Items = items, InventoryRevision = 1 };
        ValidateWorldState(character, updated);
        SaveWorldAndItems(db, transaction, character.Id, updated);
        return updated;
    }

    private static void SaveWorldAndItems(SqliteConnection db, SqliteTransaction transaction, int characterId, WorldState state)
    {
        using var command = db.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT id,item_id FROM character_items WHERE character_id=$id ORDER BY id";
        command.Parameters.AddWithValue("$id", characterId);
        var old = new List<(long Id, int Item)>();
        using (var reader = command.ExecuteReader()) while (reader.Read()) old.Add((reader.GetInt64(0), reader.GetInt32(1)));
        command.CommandText = "UPDATE character_items SET location='_native85_edit',slot=id WHERE character_id=$id";
        if (command.ExecuteNonQuery() != old.Count) throw new InvalidDataException("物品事务暂存写入失败。");
        var reused = new HashSet<long>();
        foreach (var item in state.Items)
        {
            var previous = old.FirstOrDefault(row => row.Item == item.ItemId && !reused.Contains(row.Id));
            command.Parameters.Clear(); command.Parameters.AddWithValue("$character", characterId);
            command.Parameters.AddWithValue("$location", item.Location); command.Parameters.AddWithValue("$slot", item.Slot);
            command.Parameters.AddWithValue("$item", item.ItemId); command.Parameters.AddWithValue("$count", item.Count);
            if (previous.Id != 0)
            {
                command.Parameters.AddWithValue("$row", previous.Id);
                command.CommandText = "UPDATE character_items SET location=$location,slot=$slot,item_id=$item,count=$count WHERE id=$row AND character_id=$character";
                reused.Add(previous.Id);
            }
            else command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($character,$location,$slot,$item,$count)";
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("物品事务写入失败。");
        }
        foreach (var row in old.Where(row => !reused.Contains(row.Id)))
        {
            command.Parameters.Clear(); command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$row", row.Id);
            command.CommandText = "DELETE FROM character_items WHERE character_id=$id AND id=$row";
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("物品事务删除失败。");
        }
        SaveWorldDocument(db, transaction, characterId, state);
    }

    // CSlotBoundChecker's category 7 range and CInventory::insertItemIntoCreatureStackable.
    internal static bool TryInsertCreatureSupply(WorldState state, WorldItem feed, NativeItemDefinition definition,
        out WorldState updated, out int slot)
    {
        updated = state; slot = -1;
        if (!definition.IsSupportedCreatureSupply || definition.Id != feed.ItemId || !feed.Stackable
            || feed.Count <= 0 || feed.Count > definition.StackLimit || HasConflictingItemKind(state.Items, definition)) return false;
        var existing = state.Items.Where(i => i.Location == "creature" && i.ItemId == feed.ItemId)
            .MinBy(i => i.Slot);
        if (existing != null && existing.Count < int.MaxValue - feed.Count)
        {
            int sum = existing.Count + feed.Count;
            if (sum > definition.StackLimit) return false;
            slot = existing.Slot;
            updated = state with { Items = state.Items.Select(i => i == existing
                ? i with { Count = sum, StackLimit = definition.StackLimit } : i).ToArray() };
            return true;
        }
        slot = Enumerable.Range(189, 49).FirstOrDefault(s => !state.Items.Any(i => i.Location == "creature" && i.Slot == s), -1);
        if (slot < 0) return false;
        updated = state with { Items = [.. state.Items, feed with { Location = "creature", Slot = slot, StackLimit = definition.StackLimit }] };
        return true;
    }

    private static void SaveWorldDocument(SqliteConnection db, SqliteTransaction transaction, int characterId, WorldState state)
    {
        state=SaveFairChannelSkills(db,transaction,characterId,state);
        using var command = db.CreateCommand(); command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", characterId);
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
        command.CommandText = UpdateWorldDocumentSql;
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("物品世界状态事务写入失败。");
    }

    internal static (WorldState State, IReadOnlyList<ItemGrant> Changed) InsertNativeItems(WorldState state,
        IEnumerable<(int ItemId, int Count)> rewards, NativeItemCatalog catalog)
    {
        if (!TryInsertNativeItems(state, rewards, catalog, out var inserted))
            throw new InvalidDataException("原生物品所属背包分页已满，未修改发放状态。");
        return inserted;
    }

    private static bool HasConflictingItemKind(IEnumerable<WorldItem> items, NativeItemDefinition definition) =>
        items.Any(item => item.ItemId == definition.Id && item.Stackable != definition.Stackable);

    internal static bool TryInsertNativeItems(WorldState state,
        IEnumerable<(int ItemId, int Count)> rewards, NativeItemCatalog catalog,
        out (WorldState State, IReadOnlyList<ItemGrant> Changed) insertedItems, int? equipAddInfo = null)
    {
        insertedItems = (state, []);
        var items = state.Items.ToList(); var changed = new Dictionary<int, ItemGrant>();
        foreach (var reward in rewards)
        {
            if (reward.ItemId <= 0 || reward.Count <= 0) throw new InvalidDataException("原生物品插入记录无效；货币须由独立货币事务处理。");
            var definition = catalog.Get(reward.ItemId);
            if (HasConflictingItemKind(items, definition))
                throw new InvalidDataException("已存物品的类别与更新后的原生 PVF 冲突。");
            int[] slots = definition.StorageSlots(state.InventoryCapacity).ToArray();
            var incomingStack = definition.Stackable
                ? NativeItemFactory.Standalone.CreateDefault(definition, 1, 0) : null;
            int remaining = reward.Count;
            while (remaining > 0)
            {
                int stack = incomingStack == null ? -1 : items.FindIndex(item => item.Location == "main"
                    && (item.Slot is >=3 and <=8 || slots.Contains(item.Slot)) && item.CanStackWith(incomingStack));
                if (incomingStack != null && remaining > definition.StackLimit - (stack < 0 ? 0 : items[stack].Count))
                    return false;
                WorldItem inserted; int added;
                if (stack >= 0)
                {
                    added = Math.Min(remaining, definition.StackLimit - items[stack].Count);
                    inserted = items[stack] with { Count = items[stack].Count + added, StackLimit = definition.StackLimit };
                    items[stack] = inserted; remaining -= added;
                }
                else
                {
                    int slot = slots.FirstOrDefault(candidate =>
                        !items.Any(item => item.Location == "main" && item.Slot == candidate), -1);
                    if (slot < 0) return false;
                    int count = Math.Min(remaining, definition.StackLimit);
                    added = count;
                    inserted = incomingStack is null
                        ? NativeItemFactory.Standalone.CreateDefault(definition, count, slot, equipAddInfo)
                        : incomingStack with { Slot = slot, Count = count };
                    items.Add(inserted); remaining -= count;
                }
                int grantedBefore = changed.GetValueOrDefault(inserted.Slot)?.Count ?? 0;
                changed[inserted.Slot] = new(inserted.Slot, inserted.ItemId, grantedBefore + added);
            }
        }
        insertedItems = (state with { Items = items.ToArray() }, changed.Values.OrderBy(item => item.Slot).ToArray());
        return true;
    }

    internal (LoadedCharacter Loaded, byte Error) SortInventory(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, byte space)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            if (space is not (0 or 2 or 7)) return (owner, 1);
            var catalog = NativeItemCatalog.For(archive);
            var items = owner.State.Items.ToArray();
            bool changed = false;
            void SortPage(string location, int start, int end, bool byId = false)
            {
                // Collect the original indices before relocating anything. Equal keys keep physical slot order.
                var indices = Enumerable.Range(0, items.Length)
                    .Where(i => items[i].Location == location && items[i].Slot >= start && items[i].Slot <= end)
                    .OrderBy(i => catalog.Get(items[i].ItemId).InventoryCategory)
                    .ThenBy(i => byId ? items[i].ItemId : 0)
                    .ThenBy(i => items[i].Slot).ToArray();
                int target = start;
                foreach (int index in indices)
                {
                    if (items[index].Slot != target)
                    {
                        items[index] = items[index] with { Slot = target };
                        changed = true;
                    }
                    target++;
                }
            }
            switch (space)
            {
                case 0:
                    foreach (int category in new[] { 1, 2, 3, 4, 10 })
                    {
                        var page = NativeItemDefinition.StorageSlots(category, owner.State.InventoryCapacity)
                            .Where(slot => slot >= 9).ToArray();
                        SortPage("main", page[0], page[^1]);
                    }
                    break;
                case 2:
                    SortPage("cargo", 0, PersonalCargoSlots - 1, byId: true);
                    break;
                case 7:
                    SortPage("creature", 189, 237);
                    break;
            }
            if (changed)
            {
                owner = owner with { State = owner.State with { Items = items } };
                ValidateWorldState(owner.Character, owner.State);
                SaveWorldAndItems(db, tx, characterId, owner.State);
            }
            tx.Commit();
            return (owner, 0);
        }
    }

    internal InventoryMoveResult MoveInventory(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, InventoryMoveRequest move, bool revisedLevelChannel = false)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            InventoryMoveResult Reject() => new(loaded, 21, move.DestinationSlot);
            if (move.SourceSpace == 1 || move.DestinationSpace == 1)
            {
                var moved = MoveAvatar(loaded, NativeItemCatalog.For(archive), move, revisedLevelChannel);
                if (moved.Error != 0) return moved;
                ValidateWorldState(loaded.Character, moved.Loaded.State);
                SaveWorldAndItems(db,transaction,characterId,moved.Loaded.State);
                transaction.Commit();
                return moved;
            }
            if (move.SourceSpace == 12 || move.DestinationSpace == 12)
                return MoveAccountCargoItems(db, transaction, loaded, NativeItemCatalog.For(archive), move);
            if (move.SourceSpace == 7 || move.DestinationSpace == 7)
            {
                var result = MoveCreature(loaded, move, archive);
                if (result.Error != 0) return result;
                ValidateWorldState(loaded.Character, result.Loaded.State);
                SaveWorldAndItems(db, transaction, characterId, result.Loaded.State);
                transaction.Commit();
                return result;
            }
            if (move.SourceSpace == 2 || move.DestinationSpace == 2)
            {
                var result = MovePersonalCargo(loaded, NativeItemCatalog.For(archive), move);
                if (result.Error != 0) return result;
                ValidateWorldState(loaded.Character, result.Loaded.State);
                SaveWorldAndItems(db, transaction, characterId, result.Loaded.State);
                transaction.Commit();
                return result;
            }
            if (move.DestinationSpace is 4 or 5 or 14 && move.SourceSpace is 0 or 3 &&
                loaded.State.Items.Any(i => i.Location == (move.SourceSpace == 0 ? "main" : "equipment") &&
                    i.Slot == move.SourceSlot && i.UnlockAtUtc.HasValue))
                return new(loaded, 213, move.DestinationSlot);
            bool toReserve = move.SourceSpace == 0 && move.DestinationSpace == 18;
            if (move.SourceSpace is not (0 or 3) || !toReserve && move.DestinationSpace is not (0 or 3)
                || move.ChannelSwitch != loaded.State.ChannelEquipmentSet || move.ExpansionSwitch != 0 || move.SourceSlot < 0
                || move.SourceCount < 0) return Reject();
            string sourceLocation = move.SourceSpace == 3 ? "equipment" : "main";
            string destinationLocation = toReserve ? "reserve_equipment" : move.DestinationSpace == 3 ? "equipment" : "main";
            var catalog = NativeItemCatalog.For(archive);
            var source = loaded.State.Items.SingleOrDefault(item => item.Location == sourceLocation && item.Slot == move.SourceSlot);
            // In the supported main/equipment branches source_count is not
            // a quantity transfer or a seed check. CUser::exchange_interspace
            // forwards only the two spaces/slots to the real swap owner.
            // The native wear/unwear operation is a symmetric swap. The
            // client also removes equipment by naming an empty MAIN slot as
            // the source and the equipped item as the destination (0 -> 3).
            // Zero is the real empty-slot identity, not a missing request.
            if (move.SourceItem != (source?.ItemId ?? 0)) return Reject();
            int destinationSlot = move.DestinationSlot;
            if (toReserve && (destinationSlot is < 11 or > 22 ||
                source != null && loaded.State.ChannelEquipmentSet == 0 && (catalog.Get(source.ItemId).UsableWorldMask & 2) == 0))
                return new(loaded, 1, move.DestinationSlot);
            if (destinationSlot == -1 && destinationLocation == "main" && source != null)
                destinationSlot = catalog.Get(source.ItemId).StorageSlots(loaded.State.InventoryCapacity)
                    .Concat(!source.Stackable ? Enumerable.Range(3, 6) : [])
                    .FirstOrDefault(slot => !loaded.State.Items.Any(item => item.Location == "main" && item.Slot == slot), -1);
            byte FitError(WorldItem item, string location, int slot)
            {
                var definition = catalog.Get(item.ItemId);
                if (location == "main")
                    return definition.StorageSlots(loaded.State.InventoryCapacity).Contains(slot)
                        || slot is >= 3 and <= 8 ? (byte)0 : (byte)21;
                byte error = definition.EquipError(loaded.Character, slot, loaded.State, revisedLevelChannel);
                if (error != 0) return error;
                if (location == "equipment" && (move.SourceSpace == 0 || move.DestinationSpace == 0)
                    && definition.RandomOption && item.RandomOptions is not { First.Index: > 0 }) return 17;
                return 0;
            }
            if (destinationSlot < 0) return Reject();
            var target = loaded.State.Items.SingleOrDefault(item => item.Location == destinationLocation && item.Slot == destinationSlot);
            if (sourceLocation != destinationLocation && (source is { Identified: false } || target is { Identified: false }))
                return new(loaded, 17, move.DestinationSlot);
            if (move.DestinationItem != (target?.ItemId ?? 0)) return Reject();
            if (source == null && target == null) return Reject();
            if (source != null)
            {
                byte sourceFit = FitError(source, destinationLocation, destinationSlot);
                if (sourceFit != 0) return new(loaded, sourceFit, move.DestinationSlot);
            }
            if (source == target) { transaction.Commit(); return new(loaded, 0, checked((short)destinationSlot)); }
            var items = loaded.State.Items.Where(item => item != source && item != target).ToList();
            // CUser::exchange_interspace -> CInventory::move_item uses
            // SwapItemValues for main-to-main movement, including two
            // identical stackable IDs. Merging belongs to separate owners.
            if (target != null)
            {
                byte targetFit = FitError(target, sourceLocation, move.SourceSlot);
                if (targetFit != 0) return new(loaded, targetFit, move.DestinationSlot);
            }
            WorldItem Relocate(WorldItem item, string location, int slot)
            {
                int avatarSelect = item.Durability;
                var definition = catalog.Get(item.ItemId);
                if (location is "equipment" or "reserve_equipment" && definition.UnsealPeriodDays != 0)
                    avatarSelect = NativeItemFactory.EncodeExpiration(unchecked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 86400 * definition.UnsealPeriodDays));
                return item with { Location = location, Slot = slot, Durability = avatarSelect,
                    SealState = location is "equipment" or "reserve_equipment" ? (byte)0 : item.SealState };
            }
            if (source != null) items.Add(Relocate(source, destinationLocation, destinationSlot));
            if (target != null) items.Add(Relocate(target, sourceLocation, move.SourceSlot));
            var updated = loaded.State with { Items = items.ToArray() };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, checked((short)destinationSlot));
        }
    }
}
