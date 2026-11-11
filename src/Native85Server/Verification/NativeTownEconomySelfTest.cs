using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeTownEconomySelfTest
{
    internal static void Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "native85.db");
        var shops = NativeNpcShopCatalog.For(archive);
        var items = NativeItemCatalog.For(archive);
        var goods = shops.Shops.Values.OrderBy(shop => shop.Id)
            .Where(shop => !shop.OneADay)
            .SelectMany(shop => shop.Items.Select(itemId => (Shop: shop, ItemId: itemId)))
            .Select(candidate => (candidate.Shop, candidate.ItemId, Definition: TryGet(items, candidate.ItemId)))
            .FirstOrDefault(candidate => candidate.Definition is { Stackable: true, InventoryCategory: 2,
                CashPrice: 0, WinPointPrice: 0, FinishPointPrice: 0, NeedMaterialId: -1, Price: >= 0, SellPrice: > 0 });
        Check(goods.Definition != null, "PVF contains an ordinary gold-priced stackable shop item with a positive sell price");
        var repairDefinition = NativeCharacterInitialData.Index(archive, "equipment/equipment.lst").Keys
            .OrderBy(id => id).Select(id => TryGet(items, id))
            .FirstOrDefault(definition => definition is { EquipmentSlot: >= 11 and <= 22,
                Durability: > 1, RepairPrice: > 0, Grade: >= 0 });
        Check(repairDefinition != null, "PVF contains an ordinary equipment row with a positive repair cost");

        for (byte job = 0; job < NativeJobIds.Count; job++)
        {
            var template = templates[job];
            var store = new LocalStore(path);
            var account = store.Login($"town-economy-{job}", 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"TownEconomy{job:D2}"), template) == 0,
                $"create profession-{job} town economy fixture");
            var role = store.Characters(account.Id).Single();
            var initial = store.LoadCharacter(account.Id, role.Id, template, archive);
            SetState(path, role.Id, initial.State with { Money = 100000 });
            int count = 2;
            var bought = store.BuyNpcItem(account.Id, role.Id, template, archive,
                new((uint)goods.ItemId, (uint)count, (uint)goods.Shop.Id));
            int buyPrice = checked(goods.Definition!.Price * count);
            Check(bought.Error == 0 && bought.Purchased?.ItemId == goods.ItemId
                && bought.Loaded.State.Money == 100000 - buyPrice
                && Reload(store, account.Id, role.Id, template, archive).State.Items
                    .Where(item => item.ItemId == goods.ItemId).Sum(item => item.Count) == count,
                $"profession-{job} buys the PVF-listed stackable and atomically debits gold");

            var boughtStack = bought.Loaded.State.Items.Single(item => item.Location == "main" && item.ItemId == goods.ItemId);
            var invalidBuy = store.BuyNpcItem(account.Id, role.Id, template, archive,
                new((uint)goods.ItemId, 1, uint.MaxValue));
            Check(invalidBuy.Error == 17
                && Reload(store, account.Id, role.Id, template, archive).State.Items.Single(item => item.ItemId == goods.ItemId).Count == count,
                $"profession-{job} cannot buy from an unlisted shop ID");

            var sold = store.SellNpcItem(account.Id, role.Id, template, archive,
                new(0, checked((short)boughtStack.Slot), 1, (uint)(boughtStack.Slot + 1)));
            int sellPrice = NativeTownEconomyRules.For(archive).SellPrice(boughtStack, goods.Definition, 1);
            Check(sold.Error == 0 && sold.Loaded.State.Money == 100000 - buyPrice + sellPrice
                && Reload(store, account.Id, role.Id, template, archive).State.Items.Single(item => item.ItemId == goods.ItemId).Count == 1,
                $"profession-{job} sells with the PVF rate and persists the inventory debit");

            var beforeRepair = Reload(store, account.Id, role.Id, template, archive);
            var insertedRepairItem = LocalStore.InsertNativeItems(beforeRepair.State, [(repairDefinition!.Id, 1)], items).State;
            var repairItem = insertedRepairItem.Items.Single(item => item.ItemId == repairDefinition.Id && item.Location == "main");
            var damaged = insertedRepairItem with
            {
                Money = 100000,
                Items = insertedRepairItem.Items.Select(item => item == repairItem
                    ? item with { Durability = 0 } : item).ToArray()
            };
            SetState(path, role.Id, damaged);
            int repairPrice = NativeTownEconomyRules.For(archive).RepairPrice(
                damaged.Items.Single(item => item.Location == "main" && item.Slot == repairItem.Slot), repairDefinition);
            var repaired = store.RepairEquipment(account.Id, role.Id, template, archive,
                new(0, checked((short)repairItem.Slot), ushort.MaxValue));
            Check(repaired.Error == 0 && repaired.Price == repairPrice && repairPrice > 0
                && repaired.Loaded.State.Money == 100000 - repairPrice
                && Reload(store, account.Id, role.Id, template, archive).State.Items
                    .Single(item => item.Location == "main" && item.Slot == repairItem.Slot).Durability == repairDefinition.Durability,
                $"profession-{job} repairs an inventory equipment item at the PVF-derived price");
            Console.WriteLine($"PASS profession-{job} native town transaction shop={goods.Shop.Id} item={goods.ItemId} buy={buyPrice} sell={sellPrice} repair={repairPrice}");
        }
    }

    private static NativeItemDefinition? TryGet(NativeItemCatalog catalog, int id)
    {
        try
        {
            var definition = catalog.Get(id);
            _ = definition.InventoryCategory;
            return definition;
        }
        catch (InvalidDataException) { return null; }
    }

    private static LoadedCharacter Reload(LocalStore store, int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive) =>
        store.LoadCharacter(accountId, characterId, template, archive);

    private static void SetState(string path, int characterId, WorldState state)
    {
        using var db = new SqliteConnection($"Data Source={path}"); db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
        command.Parameters.AddWithValue("$id", characterId);
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("town economy fixture state update failed");
    }

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native town economy selftest failed: " + operation);
    }
}
