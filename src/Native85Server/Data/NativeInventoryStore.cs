using Microsoft.Data.Sqlite;
using System.Text.Json;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record InventoryMoveResult(LoadedCharacter Loaded, byte Error, short DestinationSlot);
internal sealed record StackableUseResult(LoadedCharacter Loaded, byte Error, bool CoolTimeChanged,
    bool FatigueChanged, WorldCoolTimeItem? SessionCooldown);
internal sealed record MonsterStackablePickupResult(LoadedCharacter Loaded, byte Error,
    short DestinationSlot, byte NotificationCategory);
internal sealed record MonsterEquipmentPickupResult(LoadedCharacter Loaded, byte Error, short DestinationSlot);
internal sealed record MonsterGoldPickupResult(LoadedCharacter Loaded, byte Error,
    int Requested, int Gained);

internal sealed partial class LocalStore
{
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
            foreach (int slot in slots)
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
        CharacterTemplate template, NativePvfArchive archive, WorldItem droppedItem, bool objectDrop = false)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            MonsterEquipmentPickupResult Reject(byte error) => new(loaded, error, -1);
            var catalog = NativeItemCatalog.For(archive);
            if (!catalog.Contains(droppedItem.ItemId)) return Reject(23);
            var definition = catalog.Get(droppedItem.ItemId);
            if (definition.Stackable || droppedItem.Stackable || definition.InventoryCategory != 1
                || definition.RandomOption || !NativeItemFarmingRules.IsEquipmentGradeId(droppedItem.AdditionalInfo)
                    && !(objectDrop && droppedItem.AdditionalInfo == 1)
                || droppedItem.Identity == null || droppedItem.Attributes > 31
                || droppedItem.Count != 1 || droppedItem.StackLimit != 1 || droppedItem.Durability < 0
                || (droppedItem.Attributes & 0x1F) != 0 && !definition.CanNormalUpgrade
                || droppedItem.Durability > definition.Durability
                || droppedItem.SealState != 0
                || definition.AttachType != "[free]" && !(objectDrop && definition.AttachType is "[trade]" or "[account]" or "[trade delete]")
                || HasConflictingItemKind(loaded.State.Items, definition)) return Reject(19);

            // insertItemIntoInventory tries the corresponding page before
            // insertInvenItemIntoQuickSlot, which also accepts category1 gear.
            var slots = definition.StorageSlots(loaded.State.InventoryCapacity).Concat(Enumerable.Range(3, 6));
            int empty = slots.FirstOrDefault(slot => !loaded.State.Items.Any(item =>
                item.Location == "main" && item.Slot == slot), -1);
            if (empty < 0) return Reject(4);
            var stored = droppedItem with { Location = "main", Slot = empty };
            var updated = loaded.State with { Items = [..loaded.State.Items, stored] };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, checked((short)empty));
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
        NativePvfArchive archive, InventoryConsumeRequest request)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (request.Space != 0 || request.Items.Length is 0 or > 100
                || request.Items.Select(item => item.Slot).Distinct().Count() != request.Items.Length) return null;
            var items = loaded.State.Items.ToList();
            foreach (var consume in request.Items)
            {
                // Native DeleteItem's use branch owns the decrement. Item
                // effects use the client's PVF; eligibility comes from the
                // actual owned stack and its current native definition.
                var item = items.SingleOrDefault(item => item.Location == "main" && item.Slot == consume.Slot);
                if (consume.DeleteType != 0 || consume.Count <= 0 || item == null || !item.Stackable
                    || consume.ItemId != item.ItemId || item.Count < consume.Count
                    || !NativeItemCatalog.For(archive).Get(item.ItemId).Stackable) return null;
                items.Remove(item);
                if (item.Count > consume.Count) items.Add(item with { Count = item.Count - consume.Count });
            }
            var updated = loaded.State with { Items = items.ToArray() };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return loaded with { State = updated };
        }
    }

    internal StackableUseResult UseStackable(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeStackableUseRequest request,
        int userState, int usablePlace, bool village, DateTimeOffset now,
        IReadOnlyList<WorldCoolTimeItem>? sessionCooldowns = null)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            StackableUseResult Reject(byte error) => new(loaded, error, false, false, null);
            if (userState is not (3 or 5 or 6 or 7 or 8 or 10 or 12)) return Reject(19);
            if (request.ItemSpace != 0) return Reject(19);
            if (!(request.Slot is >= 3 and <= 8 or >= 65 and <= 120)) return Reject(4);
            var item = loaded.State.Items.SingleOrDefault(entry => entry.Location == "main" && entry.Slot == request.Slot);
            if (item == null) return Reject(23);
            var itemDefinition = NativeItemCatalog.For(archive).Get(item.ItemId);
            if (!itemDefinition.Stackable || !item.Stackable) return Reject(23);
            if (!itemDefinition.StorageSlots(loaded.State.InventoryCapacity).Contains(request.Slot)
                && request.Slot is not (>= 3 and <= 8)) return Reject(4);

            var useDefinition = NativeStackableUseCatalog.For(archive).Get(item.ItemId);
            if (useDefinition.EffectItemEnabled) return Reject(19);
            if (useDefinition.UsablePlaces.Length != 0 && !useDefinition.UsablePlaces.Contains(usablePlace))
                return Reject(19);
            if (village && !IsNativeVillageUseException(item.ItemId, itemDefinition.StackableType))
                return Reject(19);
            if (item.Count <= 0) return Reject(23);

            int fatigueCost = FatigueRecoveryCost(item.ItemId);
            if (fatigueCost != 0 && (userState != 3 || loaded.State.Fatigue < fatigueCost))
                return Reject(userState == 3 ? (byte)95 : (byte)19);

            long nowSecond = now.ToUnixTimeSeconds();
            if (sessionCooldowns != null && sessionCooldowns.Any(coolTime =>
                coolTime.ItemId == item.ItemId && coolTime.ExpireUtcSecond > nowSecond)) return Reject(19);
            var activeCooldowns = loaded.State.CoolTimeItems
                .Where(coolTime => coolTime.ExpireUtcSecond >= nowSecond).ToList();
            if (activeCooldowns.Any(coolTime => coolTime.ItemId == item.ItemId
                && coolTime.ExpireUtcSecond > nowSecond)) return Reject(19);

            var updatedItems = loaded.State.Items.ToList();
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
                CoolTimeItems = activeCooldowns.OrderBy(coolTime => coolTime.ItemId).ToArray(),
                Fatigue = fatigueCost == 0 ? loaded.State.Fatigue : checked((ushort)Math.Max(0, loaded.State.Fatigue - fatigueCost))
            };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated);
            transaction.Commit();
            return new(loaded with { State = updated }, 0, cooldownChanged, fatigueCost != 0, sessionCooldown);
        }
    }

    private static int FatigueRecoveryCost(int itemId) => itemId switch
    {
        7456 => 40,
        7518 => 10,
        7644 or 7645 => 6,
        8079 or 2600026 or 2600413 or 690000094 => 30,
        8221 => 20,
        _ => 0
    };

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
    internal static bool TryInsertCreatureFeed(WorldState state, WorldItem feed, NativeItemDefinition definition,
        out WorldState updated, out int slot)
    {
        updated = state; slot = -1;
        if (definition.StackableType != "[feed]" || definition.Id != feed.ItemId || !feed.Stackable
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
        using var command = db.CreateCommand(); command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", characterId);
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
        command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id AND format='native85-world-v1'";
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
                    && slots.Contains(item.Slot) && item.CanStackWith(incomingStack) && item.Count < definition.StackLimit);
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
            if (move.SourceSpace is not (0 or 3) || move.DestinationSpace is not (0 or 3)
                || move.ChannelSwitch != 0 || move.ExpansionSwitch != 0 || move.SourceSlot < 0
                || move.SourceCount < 0) return Reject();
            string sourceLocation = move.SourceSpace == 3 ? "equipment" : "main";
            string destinationLocation = move.DestinationSpace == 3 ? "equipment" : "main";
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
            if (destinationSlot == -1 && destinationLocation == "main" && source != null)
                destinationSlot = catalog.Get(source.ItemId).StorageSlots(loaded.State.InventoryCapacity)
                    .Concat(!source.Stackable ? Enumerable.Range(3, 6) : [])
                    .FirstOrDefault(slot => !loaded.State.Items.Any(item => item.Location == "main" && item.Slot == slot), -1);
            byte FitError(WorldItem item, string location, int slot) => location == "equipment"
                ? catalog.Get(item.ItemId).EquipError(loaded.Character, slot, loaded.State, revisedLevelChannel)
                : catalog.Get(item.ItemId).StorageSlots(loaded.State.InventoryCapacity).Contains(slot)
                    || !item.Stackable && slot is >= 3 and <= 8 ? (byte)0 : (byte)21;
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
                if (location == "equipment" && definition.UnsealPeriodDays != 0)
                    avatarSelect = NativeItemFactory.EncodeExpiration(unchecked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 86400 * definition.UnsealPeriodDays));
                return item with { Location = location, Slot = slot, Durability = avatarSelect,
                    SealState = location == "equipment" ? (byte)0 : item.SealState };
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
