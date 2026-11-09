namespace Native85Server.Data;

internal sealed record NativeItemRemoval(byte Space, int Slot, int Count);
internal sealed record NativeEventRemoval(WorldState State, IReadOnlyList<NativeItemRemoval> Removed, bool Complete);

internal sealed partial class LocalStore
{
    internal static (int ItemId, int Count)[] NativeItemPairs(int[] values)
    {
        if (values.Length % 2 != 0) throw new InvalidDataException("原生物品 ID/数量记录截断。");
        var pairs = new (int, int)[values.Length / 2];
        for (int at = 0; at < values.Length; at += 2)
        {
            if (values[at] < 0 || values[at + 1] <= 0) throw new InvalidDataException("原生物品 ID 或数量无效。");
            pairs[at / 2] = (values[at], values[at + 1]);
        }
        return pairs;
    }

    private static IEnumerable<int> NativeOwnPage(NativeItemDefinition definition, WorldState state) =>
        definition.StorageSlots(state.InventoryCapacity).Where(slot => slot >= 9);

    internal static (int ItemId, int Count)[] MissingQuestDependItems(WorldState state, int[] values, NativeItemCatalog catalog)
    {
        var requested = NativeItemPairs(values);
        var remaining = new List<(int, int)>();
        foreach (var (id, count) in requested)
        {
            // erase_repeated_item skips currency keys without item prototypes.
            if (id is 0 or 2) continue;
            var definition = catalog.Get(id); var page = NativeOwnPage(definition, state).ToHashSet();
            long owned = state.Items.Where(item => item.Location == "main" && item.ItemId == id && page.Contains(item.Slot))
                .Sum(item => (long)(definition.Stackable ? item.Count : 1));
            if (owned < count) remaining.Add((id, checked((int)(count - owned))));
        }
        return remaining.ToArray();
    }

    internal static bool HasNativeEventItems(WorldState state, IReadOnlyList<(int ItemId, int Count)> requested, NativeItemCatalog catalog)
    {
        foreach (var (id, count) in requested)
        {
            if (id == 0) { if (state.Money < count) return false; continue; }
            if (id == 2) { if (state.WinPoints < count) return false; continue; }
            var definition = catalog.Get(id); var page = NativeOwnPage(definition, state).ToHashSet();
            if (!definition.Stackable)
            {
                if (state.Items.Count(item => item.ItemId == id && (item.Location == "equipment"
                    || item.Location == "main" && (page.Contains(item.Slot) || item.Slot is >= 3 and <= 8))) < count) return false;
                continue;
            }
            // CheckNeedItemList checks the first matching own-page stack,
            // then quickslots if no own-page stack exists; it does not sum
            // multiple stacks or bypass an insufficient first matching stack.
            var first = state.Items.Where(item => item.ItemId == id && item.Location == "main" && page.Contains(item.Slot))
                .OrderBy(item => item.Slot).FirstOrDefault()
                ?? state.Items.Where(item => item.ItemId == id && item.Location == "main" && item.Slot is >= 3 and <= 8)
                    .OrderBy(item => item.Slot).FirstOrDefault();
            if (first == null || first.Count < count) return false;
        }
        return true;
    }

    internal static NativeEventRemoval RemoveNativeEventItems(WorldState state,
        IReadOnlyList<(int ItemId, int Count)> requested, NativeItemCatalog catalog)
    {
        var items = state.Items.ToList(); var removed = new List<NativeItemRemoval>();
        int money = state.Money, points = state.WinPoints; bool complete = true;
        foreach (var (id, count) in requested)
        {
            if (count <= 0 || id < 0) throw new InvalidDataException("原生物品回收记录无效。");
            if (id == 0)
            {
                if (money >= count) { money -= count; removed.Add(new(0, 0, count)); } else complete = false;
                continue;
            }
            if (id == 2)
            {
                if (points >= count) { points -= count; removed.Add(new(0, 2, count)); } else complete = false;
                continue;
            }
            var definition = catalog.Get(id); var page = NativeOwnPage(definition, state).ToHashSet();
            if (!definition.Stackable)
            {
                int remaining = count;
                var matches = items.Where(item => item.ItemId == id)
                    .Where(item => item.Location == "equipment" || item.Location == "main" && (page.Contains(item.Slot) || item.Slot is >= 3 and <= 8))
                    .OrderBy(item => item.Location == "equipment" ? 2 : item.Slot is >= 3 and <= 8 ? 1 : 0)
                    .ThenBy(item => item.Slot).ToArray();
                foreach (var item in matches.Take(count))
                {
                    items.Remove(item); remaining--;
                    removed.Add(new(item.Location == "equipment" ? (byte)3 : (byte)0, item.Slot, 0));
                }
                if (remaining != 0) { complete = false; break; }
            }
            else
            {
                // delete_event_items consumes one sufficient quickslot first,
                // then one sufficient own-page stack. This order differs from
                // the check above and is deliberately kept separate.
                var match = items.Where(item => item.ItemId == id && item.Location == "main" && item.Count >= count
                    && (page.Contains(item.Slot) || item.Slot is >= 3 and <= 8))
                    .OrderBy(item => item.Slot is >= 3 and <= 8 ? 0 : 1).ThenBy(item => item.Slot).FirstOrDefault();
                if (match == null) { complete = false; break; }
                items.Remove(match);
                if (match.Count > count) items.Add(match with { Count = match.Count - count });
                removed.Add(new(0, match.Slot, count));
            }
        }
        return new(state with { Money = money, WinPoints = points, Items = items.ToArray() }, removed, complete);
    }
}
