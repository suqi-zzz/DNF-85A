using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativePreparedInventorySelfTest
{
    internal static void Run(NativePvfArchive archive, WorldState baseline)
    {
        // Isolated synthetic inventory arrangements use real PVF definitions
        // and real make_item results; no runtime character receives them.
        var catalog = NativeItemCatalog.For(archive); var factory = new NativeItemFactory(17, 41);
        var boots = factory.CreateDefault(catalog.Get(100260012), 1, 0);
        var potion = factory.CreateDefault(catalog.Get(8474), 2, 0);
        var material = factory.CreateDefault(catalog.Get(1055), 3, 0);
        var empty = baseline with { Items = [] };
        var oversized = factory.CreateDefaultForInventoryAttempt(catalog.Get(8474), catalog.Get(8474).StackLimit + 1);
        Check(!LocalStore.TryInsertPreparedItems(empty, [oversized], catalog, out var oversizedPlan)
            && ReferenceEquals(oversizedPlan.State, empty),
            "native creation can retain an oversized pending stack while inventory insertion refuses it without splitting or granting");
        Check(LocalStore.TryInsertPreparedItems(empty, [boots, potion, material], catalog, out var initial), "insert prepared items");
        Check(initial.State.Items.Single(item => item.ItemId == boots.ItemId) == boots with { Location = "main", Slot = 9 },
            "created gear retains its seed, identity, seal, attributes and durability");
        Check(initial.State.Items.Single(item => item.ItemId == potion.ItemId).Slot == 3,
            "a category2 potion uses the first quickslot");
        int materialCategory = catalog.Get(1055).InventoryCategory;
        int materialSlot = initial.State.Items.Single(item => item.ItemId == material.ItemId).Slot;
        Check(materialSlot == (materialCategory == 2 ? 4 : catalog.Get(1055).StorageSlots(0).First()),
            $"additional stackable uses its PVF category{materialCategory} space (actual slot{materialSlot})");

        var pageFirst = empty with { Items = [potion with { Slot = 65, Count = 20 }, potion with { Slot = 3, Count = 1 }] };
        Check(LocalStore.TryInsertPreparedItems(pageFirst, [potion], catalog, out var stacked)
            && stacked.State.Items.Single(item => item.Slot == 3).Count == 3
            && stacked.State.Items.Single(item => item.Slot == 65).Count == 20
            && stacked.Changed.Single() == new ItemGrant(3, 8474, 2),
            "existing quickslot stack wins over an earlier-enumerated corresponding-page stack and reports only the addition");
        var fullQuickStack = pageFirst with { Items = pageFirst.Items.Select(item => item.Slot == 3
            ? item with { Count = item.StackLimit } : item).ToArray() };
        Check(!LocalStore.TryInsertPreparedItems(fullQuickStack, [potion], catalog, out var rejected)
            && ReferenceEquals(rejected.State, fullQuickStack) && rejected.Changed.Count == 0,
            "first quickslot stack-limit failure cannot redirect or split a prepared reward into another stack");
        var pageLimit = empty with { Items = [potion with { Slot = 65, Count = 999 }, potion with { Slot = 66, Count = 1 }] };
        Check(!LocalStore.TryInsertPreparedItems(pageLimit, [potion], catalog, out _),
            "first corresponding-page stack-limit failure cannot skip to a later matching stack or an empty quickslot");

        var existingSeed = potion with { Slot = 65, Count = 3, Attributes = 160, Durability = 4321 };
        Check(LocalStore.TryInsertPreparedItems(empty with { Items = [existingSeed] }, [potion], catalog, out var merged)
            && merged.State.Items.Contains(existingSeed)
            && merged.State.Items.Contains(potion with { Slot = 3 }),
            "prepared rewards preserve both stacks when their attributes and expiration differ");
        foreach (ushort capacity in new ushort[] { 0, 8, 16 })
        {
            var filled = empty with { InventoryCapacity = capacity, Items = catalog.Get(boots.ItemId).StorageSlots(capacity)
                .Where(slot => slot is < 3 or > 8).Select(slot => factory.CreateDefault(catalog.Get(boots.ItemId), 1, slot)).ToArray() };
            Check(LocalStore.TryInsertPreparedItems(filled, [boots], catalog, out var fallback)
                && fallback.State.Items.Last() == boots with { Slot = 3 },
                "a full real equipment page falls back to quickslots without using locked expansion positions");
        }
        Check(!LocalStore.TryInsertPreparedItems(fullQuickStack, [boots, potion], catalog, out var batch)
            && ReferenceEquals(batch.State, fullQuickStack) && batch.Changed.Count == 0,
            "a later rejected item leaves the whole prepared insertion plan unchanged");
        Console.WriteLine("PASS 成品物品入包保留实例字段，核对原生堆叠顺序/完整数量限制/容量和整批失败；尚未接生产领奖事务");
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native prepared inventory selftest failed: " + operation); }
}
