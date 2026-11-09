namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    /// <summary>Insert already-created ordinary-inventory items using the
    /// native CInventory ordering. Does not rerun make_item or split rewards.
    /// Persistence and claim/replay ownership belong to the caller.</summary>
    internal static bool TryInsertPreparedItems(WorldState state, IEnumerable<WorldItem> rewards,
        NativeItemCatalog catalog, out (WorldState State, IReadOnlyList<ItemGrant> Changed) insertedItems)
    {
        insertedItems = (state, []);
        var items = state.Items.ToList(); var changed = new Dictionary<int, ItemGrant>();
        foreach (var reward in rewards)
        {
            if (reward.ItemId <= 0 || reward.Count <= 0)
                throw new InvalidDataException("成品物品插入记录无效；货币须由独立货币事务处理。");
            var definition = catalog.Get(reward.ItemId);
            if (definition.InventoryCategory is 5 or 6 or 7 or 8)
                throw new InvalidDataException("成品物品须由独立时装或宠物背包处理。");
            if (reward.Stackable != definition.Stackable || !reward.Stackable && reward.Count != 1
                || items.Any(item => item.ItemId == reward.ItemId && item.Stackable != definition.Stackable))
                throw new InvalidDataException("成品物品的类别与原生 PVF 冲突。");
            if (reward.Count > definition.StackLimit) return false;

            int[] quick = [3, 4, 5, 6, 7, 8];
            int[] corresponding = definition.StorageSlots(state.InventoryCapacity).Where(slot => slot is < 3 or > 8).ToArray();
            int slot = -1, existingIndex = -1;
            if (definition.Stackable)
            {
                // Native stack owners inspect only the first matching stack
                // in each space. A stack-limit failure is terminal, even if
                // another stack/empty slot could hold the incoming quantity.
                foreach (int[] space in new[] { quick, corresponding })
                {
                    existingIndex = space.Select(candidate => items.FindIndex(item => item.Location == "main"
                        && item.Slot == candidate && item.ItemId == reward.ItemId)).FirstOrDefault(index => index >= 0, -1);
                    if (existingIndex < 0) continue;
                    var existing = items[existingIndex];
                    if (int.MaxValue - reward.Count <= existing.Count) { existingIndex = -1; continue; }
                    if (existing.Count + reward.Count > definition.StackLimit) return false;
                    slot = existing.Slot; break;
                }
            }
            WorldItem placed;
            if (existingIndex >= 0)
            {
                placed = items[existingIndex] with { Count = items[existingIndex].Count + reward.Count,
                    StackLimit = definition.StackLimit };
                items[existingIndex] = placed;
            }
            else
            {
                IEnumerable<int> candidates = definition.InventoryCategory == 2
                    ? quick.Concat(corresponding) : corresponding.Concat(quick);
                slot = candidates.FirstOrDefault(candidate => !items.Any(item => item.Location == "main" && item.Slot == candidate), -1);
                if (slot < 0) return false;
                placed = reward with { Location = "main", Slot = slot, StackLimit = definition.StackLimit };
                items.Add(placed);
            }
            int previous = changed.GetValueOrDefault(slot)?.Count ?? 0;
            changed[slot] = new(slot, placed.ItemId, checked(previous + reward.Count));
        }
        insertedItems = (state with { Items = items.ToArray() }, changed.Values.OrderBy(item => item.Slot).ToArray());
        return true;
    }
}
