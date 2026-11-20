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
                CashPrice: 0, WinPointPrice: 0, FinishPointPrice: 0, GuildPowerPrice: 0, UserPowerPrice: 0,
                NeedMaterialId: -1, Price: >= 0, SellPrice: > 0 });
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
            VerifyRepairAll(store, path, account, role, template, archive, repairDefinition);
            Console.WriteLine($"PASS profession-{job} native town transaction shop={goods.Shop.Id} item={goods.ItemId} buy={buyPrice} sell={sellPrice} repair={repairPrice}");
        }
        VerifyMaterialPurchase(archive, directory, templates[0], goods.Shop.Id, goods.Definition!, repairDefinition!);
        VerifyRepairRateTokens(archive, directory, templates[0], repairDefinition!);
        VerifyChangedRepairDurability(archive, directory, templates[0], repairDefinition!);
        VerifyRepairWithMissingDefinition(archive, directory, templates[0], repairDefinition!);
        VerifyConfiguredCurrencies(archive, directory, templates);
        VerifyUnsupportedWarPointPrices(archive, directory, templates);
    }

    private static void VerifyRepairRateTokens(NativePvfArchive archive, string directory,
        CharacterTemplate template, NativeItemDefinition definition)
    {
        const string pricePath = "equipment/pricetable.tbl";
        const string upgradePath = "etc/upgrade.etc";
        var priceTokens = archive.Tokens(pricePath);
        var upgradeTokens = archive.Tokens(upgradePath);
        int price = NativePvfSections.FindUnique(priceTokens, pricePath, "[repair cost]") + 1;
        int rate = NativePvfSections.FindUnique(upgradeTokens, upgradePath, "[repair cost rate by upgrade level]") + 1;
        byte[] mixedRates = NativePvfFixture.ChangeTokenType(archive, upgradePath, upgradeTokens[rate], 2, 2);
        mixedRates = NativePvfFixture.ChangeTokenType(archive, upgradePath, upgradeTokens[rate + 1], 3, 3, mixedRates);
        mixedRates = NativePvfFixture.ChangeTokenType(archive, upgradePath, upgradeTokens[rate + 2], 4,
            BitConverter.SingleToUInt32Bits(0.5f), mixedRates);
        string variantPath = Path.Combine(directory, "npc-repair-mixed-rates.pvf");
        NativePvfFixture.Write(archive, variantPath, new Dictionary<string, byte[]>
        {
            [pricePath] = NativePvfFixture.ChangeTokenType(archive, pricePath, priceTokens[price], 2, 1),
            [upgradePath] = mixedRates
        });

        using var variant = new NativePvfArchive(variantPath);
        string database = Path.Combine(directory, "npc-repair-mixed-rates.db");
        var store = new LocalStore(database);
        var account = store.Login("npc-repair-mixed-rates", 20, 1);
        Check(store.Create(account, "RepairMixedRates"u8.ToArray(), template) == 0, "create isolated repair rate owner");
        var role = store.Characters(account.Id).Single();
        var initial = Reload(store, account.Id, role.Id, template, archive).State;
        float[] rates = [2, 3, 0.5f];
        var items = Enumerable.Range(0, rates.Length)
            .Select(level => NativeItemFactory.Standalone.CreateDefault(definition, 1, 9 + level)
                with { Attributes = (byte)level, Durability = 0 }).ToArray();
        int baseline = NativeTownEconomyRules.For(archive).RepairPrice(items[0], definition);
        int remaining = 100000;
        SetState(database, role.Id, initial with { Money = remaining, Items = [.. initial.Items, .. items] });
        long basePrice = (long)definition.RepairPrice * ((long)definition.Grade + 5) / 10;
        for (int level = 0; level < rates.Length; level++)
        {
            var item = items[level];
            int expected = (int)((double)basePrice / definition.Durability * definition.Durability * rates[level]);
            var repaired = store.RepairEquipment(account.Id, role.Id, template, variant,
                new(0, checked((short)item.Slot), ushort.MaxValue));
            remaining -= expected;
            Check(expected > 0 && repaired.Error == 0 && repaired.Price == expected
                && repaired.Loaded.State.Money == remaining
                && repaired.Loaded.State.Items.Single(saved => saved.Location == "main" && saved.Slot == item.Slot).Durability == definition.Durability,
                $"repair debits the mixed PVF rate at upgrade index {level}");
        }
        Check(Reload(store, account.Id, role.Id, template, variant).State.Money == remaining
            && NativeTownEconomyRules.For(archive).RepairPrice(items[0], definition) == baseline
            && baseline != (int)((double)basePrice / definition.Durability * definition.Durability * rates[0]),
            "mixed numeric rates persist actual debits and leave the original archive's cost unchanged");
        Console.WriteLine("PASS NPC repair uses mixed PVF integer, hexadecimal and floating-point rates at their original upgrade indices");
    }

    private static void VerifyChangedRepairDurability(NativePvfArchive archive, string directory,
        CharacterTemplate template, NativeItemDefinition definition)
    {
        string database = Path.Combine(directory, "npc-repair-durability.db");
        var store = new LocalStore(database);
        var account = store.Login("npc-repair-durability", 20, 1);
        Check(store.Create(account, "RepairDurability"u8.ToArray(), template) == 0, "create isolated repair durability owner");
        var role = store.Characters(account.Id).Single();
        var initial = Reload(store, account.Id, role.Id, template, archive).State;
        int wornSlot = definition.EquipmentSlot;
        var stored = NativeItemFactory.Standalone.CreateDefault(definition, 1, 9);
        var shortcut = NativeItemFactory.Standalone.CreateDefault(definition, 1, 3);
        var worn = NativeItemFactory.Standalone.CreateDefault(definition, 1, wornSlot) with { Location = "equipment" };
        var ticket = NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(8223), 1, 65);
        var fixture = initial with
        {
            Money = 0,
            Items = initial.Items.Where(item => !(item.Location == "main" && item.Slot is 3 or 9 or 65)
                && !(item.Location == "equipment" && item.Slot == wornSlot))
                .Concat([stored, shortcut, worn, ticket]).ToArray()
        };
        SetState(database, role.Id, fixture);

        NativePvfArchive WithDurability(string name, int durability)
        {
            string path = Path.Combine(directory, name);
            NativePvfFixture.Write(archive, path, new Dictionary<string, byte[]>
            {
                [definition.Resource] = NativePvfFixture.SetIntegerTags(archive, definition.Resource,
                    new Dictionary<string, int> { ["[durability]"] = durability })
            });
            return new NativePvfArchive(path);
        }

        int newMaximum = definition.Durability - 1;
        using var reduced = WithDurability("npc-repair-reduced-durability.pvf", newMaximum);
        var single = store.RepairEquipment(account.Id, role.Id, template, reduced, new(0, 9, ushort.MaxValue));
        Check(single.Error == 0 && single.Price == 0 && single.RepairedValue == stored.Durability
            && single.Loaded.State.Money == 0 && single.Loaded.State.Items.Contains(stored with { Durability = newMaximum })
            && single.Loaded.State.Items.Contains(shortcut) && single.Loaded.State.Items.Contains(worn),
            "single repair lowers only the target to the updated maximum and reports its previous endurance");
        var all = store.RepairEquipment(account.Id, role.Id, template, reduced, new(0, -1, 65));
        var saved = Reload(store, account.Id, role.Id, template, reduced).State;
        Check(all.Error == 0 && all.Price == 0 && saved.Money == 0 && saved.Items.Contains(ticket)
            && saved.Items.Contains(stored with { Durability = newMaximum })
            && saved.Items.Contains(shortcut with { Durability = newMaximum })
            && saved.Items.Contains(worn with { Durability = newMaximum }),
            "repair-all persists the updated maximum without a charge or consuming the ticket");

        using var disabled = WithDurability("npc-repair-zero-durability.pvf", 0);
        var refused = store.RepairEquipment(account.Id, role.Id, template, disabled, new(0, 9, 65));
        Check(refused.Error == 17 && refused.Price == 0
            && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, template, disabled).State)
                == JsonSerializer.Serialize(saved),
            "single repair refuses a zero-endurance prototype before changing gold, equipment or tickets");
        Console.WriteLine("PASS NPC repair reconciles saved endurance with changed PVF limits and preserves tickets on rejected repair");
    }

    private static void VerifyRepairWithMissingDefinition(NativePvfArchive archive, string directory,
        CharacterTemplate template, NativeItemDefinition repairable)
    {
        const int absentId = 27601;
        const string indexPath = "equipment/equipment.lst", missingPath = "equipment/[initial value]";
        var catalog = NativeItemCatalog.For(archive);
        var obsolete = catalog.Get(absentId);
        Check(repairable.Id != absentId && !archive.Entries.ContainsKey(missingPath),
            "missing repair fixture has independent item definitions");
        var index = archive.Tokens(indexPath);
        int obsoleteEntry = Enumerable.Range(0, index.Count - 1)
            .Single(at => index[at].Type == 2 && index[at].Integer == absentId);
        var missingName = archive.Tokens(template.Resource).First(t => t.Type == 5 && t.Text == "[initial value]");
        string missingArchive = Path.Combine(directory, "npc-repair-missing-definition.pvf");
        NativePvfFixture.Write(archive, missingArchive, new Dictionary<string, byte[]>
        {
            [indexPath] = NativePvfFixture.ChangeToken(archive, indexPath, index[obsoleteEntry + 1], missingName.Raw)
        });
        string malformedArchive = Path.Combine(directory, "npc-repair-malformed-definition.pvf");
        NativePvfFixture.Write(archive, malformedArchive, new Dictionary<string, byte[]>
        {
            [obsolete.Resource] = [0, 0]
        });
        using var missing = new NativePvfArchive(missingArchive);
        using var malformed = new NativePvfArchive(malformedArchive);

        string database = Path.Combine(directory, "npc-repair-missing-definition.db");
        var store = new LocalStore(database);
        var account = store.Login("npc-repair-missing-definition", 20, 1);
        Check(store.Create(account, "RepairMissing"u8.ToArray(), template) == 0, "create isolated repair definition owner");
        var role = store.Characters(account.Id).Single();
        var initial = Reload(store, account.Id, role.Id, template, archive).State;
        var valid = NativeItemFactory.Standalone.CreateDefault(repairable, 1, 3) with { Durability = 0 };
        var absent = NativeItemFactory.Standalone.CreateDefault(obsolete, 1, 4) with { Durability = 0 };
        var ticket = NativeItemFactory.Standalone.CreateDefault(catalog.Get(8223), 1, 65);
        int price = NativeTownEconomyRules.For(archive).RepairPrice(valid, repairable);
        Check(price > 0, "valid shortcut item needs a paid repair");
        var before = initial with { Money = price, Items = [.. initial.Items, valid, absent, ticket] };
        SetState(database, role.Id, before);
        string originalState = JsonSerializer.Serialize(before);

        var single = store.RepairEquipment(account.Id, role.Id, template, missing, new(0, 4, 65));
        Check(single.Error == 17 && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, template, missing).State) == originalState,
            "single repair refuses a missing item definition and preserves the ticket and balances");
        var invalid = store.RepairEquipment(account.Id, role.Id, template, malformed, new(0, -1, 65));
        Check(invalid.Error == 17 && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, template, malformed).State) == originalState,
            "a malformed definition rejects the whole repair before settlement");
        var all = store.RepairEquipment(account.Id, role.Id, template, missing, new(0, -1, 65));
        var after = Reload(store, account.Id, role.Id, template, missing).State;
        Check(all.Error == 0 && all.Price == price && after.Money == 0
            && after.Items.Contains(valid with { Durability = repairable.Durability })
            && after.Items.Contains(absent) && after.Items.Contains(ticket),
            "repair-all skips absent definitions and commits only the valid repair and its price");
        Console.WriteLine("PASS NPC repair-all skips a missing definition and rejects a malformed one without partial settlement");
    }

    private static void VerifyMaterialPurchase(NativePvfArchive archive, string directory,
        CharacterTemplate template, int shopId, NativeItemDefinition product, NativeItemDefinition equipment)
    {
        var material = NativeItemCatalog.For(archive).Get(product.Id == 1055 ? 1056 : 1055);
        const int materialCost = 2;
        string variantPath = Path.Combine(directory, "npc-material-price.pvf");
        NativePvfFixture.Write(archive, variantPath, new Dictionary<string, byte[]>
        {
            [product.Resource] = NativePvfFixture.PrependIntegerList(archive, product.Resource,
                "[need material]", [material.Id, materialCost])
        });
        using var variant = new NativePvfArchive(variantPath);
        string database = Path.Combine(directory, "npc-material-price.db");
        var store = new LocalStore(database);
        var account = store.Login("npc-material-price", 20, 1);
        Check(store.Create(account, "NpcMaterialPrice"u8.ToArray(), template) == 0, "create isolated shop material owner");
        var role = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, role.Id, template, archive).State;
        int[] page = material.StorageSlots(initial.InventoryCapacity).Where(slot => slot >= 9).Take(2).ToArray();
        var first = NativeItemFactory.Standalone.CreateDefault(material, 1, page[0]);
        var second = NativeItemFactory.Standalone.CreateDefault(material, 4, page[1]) with { AdditionalInfo = 23 };
        var shortcut = NativeItemFactory.Standalone.CreateDefault(material, 4, 3) with { AdditionalInfo = 42 };
        var before = initial with { Money = 100000, Items = [.. initial.Items, shortcut, second, first] };
        var request = new NativeShopBuyRequest((uint)product.Id, 1, (uint)shopId);

        void CheckRefused(WorldState state, byte error, string operation)
        {
            SetState(database, role.Id, state);
            var refused = store.BuyNpcItem(account.Id, role.Id, template, variant, request);
            Check(refused.Error == error && refused.Purchased == null
                && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, template, variant).State)
                    == JsonSerializer.Serialize(state), operation);
        }
        CheckRefused(before, 10, "an insufficient first page stack cannot be replaced with a later stack or shortcut");
        CheckRefused(before with { Items = [.. initial.Items, shortcut, second,
                first with { Stackable = false, StackLimit = 1 }] }, 1,
            "shop material with conflicting saved type leaves gold and inventory intact");

        var ready = before with { Items = [.. initial.Items, shortcut, second, first with { Count = materialCost }] };
        SetState(database, role.Id, ready);
        var bought = store.BuyNpcItem(account.Id, role.Id, template, variant, request);
        var saved = Reload(store, account.Id, role.Id, template, variant).State;
        Check(bought.Error == 0 && bought.Purchased?.ItemId == product.Id && saved.Money == ready.Money - product.Price
            && saved.Items.Where(item => item.ItemId == material.Id).SequenceEqual(new[] { shortcut, second }),
            "purchase consumes only the configured first page material and preserves remaining stack metadata");

        var oldStack = new WorldItem("main", 9, equipment.Id, 2, 0, true, 2);
        var oldSale = initial with { Money = 0, Items = [.. initial.Items, oldStack] };
        SetState(database, role.Id, oldSale);
        var sale = store.SellNpcItem(account.Id, role.Id, template, variant, new(0, 9, 1, 0));
        Check(sale.Error == 23 && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, template, variant).State)
                == JsonSerializer.Serialize(oldSale),
            "sale preserves a historical stack whose current definition has become equipment");
        Console.WriteLine("PASS NPC material first-slot selection, stale type rejection and exact debit");
    }

    private static void VerifyRepairAll(LocalStore store, string path, LocalAccount account, LocalCharacter role,
        CharacterTemplate template, NativePvfArchive archive, NativeItemDefinition repairDefinition)
    {
        var catalog = NativeItemCatalog.For(archive); var before = Reload(store, account.Id, role.Id, template, archive);
        var titleDefinition = catalog.Get(26239); var ticketDefinition = catalog.Get(8223);
        Check(titleDefinition.EquipmentSlot == 12 && titleDefinition.Durability == 0
            && ticketDefinition is { Stackable: true, InventoryCategory: 2 },
            "repair fixture uses a real zero-endurance title and an existing single-repair ticket");
        WorldItem Damaged(string location, int slot) => NativeItemFactory.Standalone.CreateDefault(repairDefinition, 1, slot)
            with { Location = location, Durability = 0 };
        int equippedSlot = repairDefinition.EquipmentSlot;
        var shortcut = Damaged("main", 3); var equipped = Damaged("equipment", equippedSlot); var stored = Damaged("main", 9);
        var title = NativeItemFactory.Standalone.CreateDefault(titleDefinition, 1, 12) with { Location = "equipment" };
        var ticket = NativeItemFactory.Standalone.CreateDefault(ticketDefinition, 1, 65);
        var fixtureItems = before.State.Items.Where(item => !(item.Location == "main" && item.Slot is 3 or 9 or 65)
            && !(item.Location == "equipment" && (item.Slot == equippedSlot || item.Slot == 12)))
            .Concat(new[] { shortcut, equipped, stored, title, ticket }).ToArray();
        var fixture = before.State with { Money = 0, Items = fixtureItems };
        SetState(path, role.Id, fixture);
        var noGold = store.RepairEquipment(account.Id, role.Id, template, archive, new(0, -1, 65));
        Check(noGold.Error == 10
            && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, template, archive).State) == JsonSerializer.Serialize(fixture),
            $"job{role.Job}: a single-item ticket cannot waive repair-all or mutate items when aggregate gold is insufficient");
        fixture = fixture with { Money = 100000 }; SetState(path, role.Id, fixture);
        var rules = NativeTownEconomyRules.For(archive);
        int expectedCost = checked(rules.RepairPrice(shortcut, repairDefinition) + rules.RepairPrice(equipped, repairDefinition));
        var repaired = store.RepairEquipment(account.Id, role.Id, template, archive, new(0, -1, 65));
        Check(repaired.Error == 0 && repaired.Price == expectedCost && repaired.Loaded.State.Money == 100000 - expectedCost
            && repaired.Loaded.State.Items.Single(item => item.Location == "main" && item.Slot == 3).Durability == repairDefinition.Durability
            && repaired.Loaded.State.Items.Single(item => item.Location == "equipment" && item.Slot == equippedSlot).Durability == repairDefinition.Durability
            && repaired.Loaded.State.Items.Single(item => item.Location == "main" && item.Slot == 9) == stored
            && repaired.Loaded.State.Items.Single(item => item.Location == "equipment" && item.Slot == 12) == title
            && repaired.Loaded.State.Items.Single(item => item.Location == "main" && item.Slot == 65).Count == 1,
            $"job{role.Job}: repair-all fixes worn and shortcut equipment, skips storage/zero-endurance title, and preserves the ticket");
        var singleTicket = store.RepairEquipment(account.Id, role.Id, template, archive, new(0, 9, 65));
        Check(singleTicket.Error == 0 && singleTicket.Price == 0 && singleTicket.Loaded.State.Money == repaired.Loaded.State.Money
            && singleTicket.Loaded.State.Items.Single(item => item.Location == "main" && item.Slot == 9).Durability == repairDefinition.Durability
            && !singleTicket.Loaded.State.Items.Any(item => item.Location == "main" && item.Slot == 65),
            $"job{role.Job}: explicitly repairing one stored item consumes exactly one ticket without a gold debit");
        var noDamage = store.RepairEquipment(account.Id, role.Id, template, archive, new(0, -1, 65));
        Check(noDamage.Error == 0 && noDamage.Price == 0
            && JsonSerializer.Serialize(noDamage.Loaded.State) == JsonSerializer.Serialize(singleTicket.Loaded.State),
            $"job{role.Job}: repeated repair-all with no damage leaves balances, ticket and inventory unchanged");
    }

    private static void VerifyUnsupportedWarPointPrices(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates)
    {
        var catalog = NativeItemCatalog.For(archive); var shops = NativeNpcShopCatalog.For(archive);
        var guildBook = catalog.Get(1200); var userTitle = catalog.Get(26239); var userTitleOther = catalog.Get(26240);
        Check(shops.Shops[37].Sells(1200) && shops.Shops[37].Sells(26239) && shops.Shops[37].Sells(26240)
            && guildBook.GuildPowerPrice == 500 && guildBook.Price == 0 && guildBook.CashPrice == 0
            && userTitle.UserPowerPrice == 3000 && userTitleOther.UserPowerPrice == 3000,
            "real Birken offers retain the PVF's independent guild/user power-point prices instead of becoming free");
        string path = Path.Combine(directory, "npc-warpoint-price.db"); var store = new LocalStore(path);
        foreach (byte job in templates.Keys.Order())
        {
            var template = templates[job]; var account = store.Login($"npc-warpoint-{job}", 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"NpcWarPoint{job}"), template) == 0,
                "create isolated unsupported-currency owner");
            var role = store.Characters(account.Id).Single(); var initial = store.LoadCharacter(account.Id, role.Id, template, archive);
            var before = initial.State with { Money = 100000, WinPoints = 100000 }; SetState(path, role.Id, before);
            uint equipmentSeed = LobbyPackets.EquipmentSeed(DateTimeOffset.UtcNow);
            foreach (var definition in new[] { guildBook, userTitle, userTitleOther })
            {
                var result = store.BuyNpcItem(account.Id, role.Id, template, archive,
                    new((uint)definition.Id, definition.Stackable ? 1u : equipmentSeed, 37), equipmentSeed);
                Check(result.Error == 19 && result.Purchased == null
                    && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, template, archive).State) == JsonSerializer.Serialize(before),
                    $"job{job}: independent power-point price for item{definition.Id} rejects before any delivery or ordinary balance debit");
            }
        }
        Console.WriteLine("PASS all12 jobs: real guild/user power-point offers fail closed before debit or grant");
    }

    private static void VerifyConfiguredCurrencies(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates)
    {
        // Real shop7 sells these ordinary stackables with [medal] prices;
        // equipment101040126 carries the same canonical price tag in shop73.
        var definitions = NativeItemCatalog.For(archive);
        var medalItem = definitions.Get(1055);
        var cashFixtureItem = definitions.Get(1056);
        var medalEquipment = definitions.Get(101040126);
        int ReadMedal(string resource)
        {
            var tokens = archive.Tokens(resource);
            int at = Enumerable.Range(0, tokens.Count).Single(index => tokens[index].Type == 5 && tokens[index].Text == "[medal]");
            Check(tokens[at + 1].Type == 2 && tokens[at + 1].Integer > 0, "real canonical medal price is a positive integer");
            return tokens[at + 1].Integer;
        }
        int baseMedal = ReadMedal(medalItem.Resource);
        var shops = NativeNpcShopCatalog.For(archive);
        Check(medalItem.WinPointPrice == baseMedal
            && medalEquipment.WinPointPrice == ReadMedal(medalEquipment.Resource)
            && shops.Shops[7].Sells(medalItem.Id)
            && shops.Shops[7].Sells(cashFixtureItem.Id),
            "stackable and equipment canonical [medal] prices come from the real listed resources");
        var replacementOffer = shops.Shops.Values.OrderBy(shop => shop.Id)
            .Where(shop => shop.Id != 7 && !shop.OnlyBuy && !shop.OneADay && shop.Items.Length > 1)
            .SelectMany(shop => shop.Items.Select(id => (Shop: shop, Item: TryGet(definitions, id))))
            .First(offer => offer.Item is { Id: not (1055 or 1056), Stackable: true, InventoryCategory: 2, Price: >= 0 and < 50000, SellPrice: > 0,
                CashPrice: 0, WinPointPrice: >= 0 and < 50000, FinishPointPrice: 0, GuildPowerPrice: 0, UserPowerPrice: 0, NeedMaterialId: -1 });
        int removedShopItem = replacementOffer.Shop.Items.First(id => id != replacementOffer.Item!.Id);
        string shopResource = "itemshop/" + NativeCharacterInitialData.Index(archive, "itemshop/itemshop.lst")[replacementOffer.Shop.Id];

        string variantPath = Path.Combine(directory, "npc-currency-price.pvf");
        int changedMedal = checked(baseMedal + 7);
        var replacements = new Dictionary<string, byte[]>
        {
            [medalItem.Resource] = NativePvfFixture.ChangeStringAfter(archive, medalItem.Resource, "[attach type]", 1, "[trade delete]",
                NativePvfFixture.ChangeAfter(archive, medalItem.Resource, "[medal]", 1, checked((uint)changedMedal))),
            [cashFixtureItem.Resource] = NativePvfFixture.SetIntegerTags(archive, cashFixtureItem.Resource,
                new Dictionary<string, int> { ["[cash]"] = 23 },
                NativePvfFixture.ChangeStringAfter(archive, cashFixtureItem.Resource, "[attach type]", 1, "[account]")),
            [replacementOffer.Item!.Resource] = NativePvfFixture.SetIntegerTags(archive, replacementOffer.Item.Resource,
                new Dictionary<string, int> { ["[value]"] = int.MaxValue, ["[stack limit]"] = short.MaxValue }),
            [shopResource] = NativePvfFixture.AppendNumericSetting(archive, shopResource, "[sell item]", 2,
                checked((uint)replacementOffer.Item!.Id))
        };
        NativePvfFixture.Write(archive, variantPath, replacements);
        using var variant = new NativePvfArchive(variantPath);
        var current = NativeItemCatalog.For(variant);
        Check(current.Get(medalItem.Id).WinPointPrice == changedMedal && medalItem.WinPointPrice == baseMedal
            && current.Get(cashFixtureItem.Id).CashPrice == 23 && cashFixtureItem.CashPrice == 0,
            "a changed archive refreshes canonical currency prices without changing the retained old catalog");
        var changedShop = NativeNpcShopCatalog.For(variant).Shops[replacementOffer.Shop.Id];
        Check(changedShop.Items.SequenceEqual(new[] { replacementOffer.Item!.Id })
            && !changedShop.Sells(removedShopItem) && replacementOffer.Shop.Sells(removedShopItem),
            "a later [sell item] replaces the original list while the retained archive keeps its original offers");

        string database = Path.Combine(directory, "npc-currency-price.db");
        var store = new LocalStore(database);
        foreach (byte job in templates.Keys.Order())
        {
            var account = store.Login($"npc-currencies-{job}", 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"NpcPrice{job}"), templates[job]) == 0,
                $"job{job}: create isolated configured currency owner");
            var role = store.Characters(account.Id).Single();
            var initial = store.LoadCharacter(account.Id, role.Id, templates[job], archive);
            var before = initial.State with { Money = 100000, WinPoints = 0 };
            SetState(database, role.Id, before);
            var request = new NativeShopBuyRequest((uint)medalItem.Id, 2, 7);
            var insufficient = store.BuyNpcItem(account.Id, role.Id, templates[job], archive, request);
            Check(insufficient.Error == 10
                && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, templates[job], archive).State) == JsonSerializer.Serialize(before),
                $"job{job}: sufficient gold cannot purchase a medal-priced item without its configured points");

            SetState(database, role.Id, before with { WinPoints = checked(2 * baseMedal) });
            var bought = store.BuyNpcItem(account.Id, role.Id, templates[job], archive, request);
            Check(bought.Error == 0 && bought.Loaded.State.WinPoints == 0
                && bought.Loaded.State.Money == before.Money - 2 * medalItem.Price
                && bought.Loaded.State.Items.Where(item => item.ItemId == medalItem.Id).Sum(item => item.Count) == 2,
                $"job{job}: real [medal] price debits gold and points with the two delivered items in one transaction");

            var newPriceBefore = bought.Loaded.State with { WinPoints = checked(2 * changedMedal) };
            SetState(database, role.Id, newPriceBefore);
            var newPriceBuy = store.BuyNpcItem(account.Id, role.Id, templates[job], variant, request);
            Check(newPriceBuy.Error == 0 && newPriceBuy.Loaded.State.WinPoints == 0
                && newPriceBuy.Loaded.State.Items.Where(item => item.ItemId == medalItem.Id).Sum(item => item.Count) == 4,
                $"job{job}: production purchase uses the changed archive's medal price");

            var beforeCash = newPriceBuy.Loaded.State with { WinPoints = 100000 };
            SetState(database, role.Id, beforeCash);
            var cashRejected = store.BuyNpcItem(account.Id, role.Id, templates[job], variant,
                new((uint)cashFixtureItem.Id, 1, 7));
            Check(cashRejected.Error == 19
                && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, templates[job], variant).State) == JsonSerializer.Serialize(beforeCash),
                $"job{job}: canonical [cash] follows the existing unavailable-currency rejection before delivery or debit");

            var shopBefore = beforeCash with { Money = 100000, WinPoints = 100000 };
            SetState(database, role.Id, shopBefore);
            var removedRejected = store.BuyNpcItem(account.Id, role.Id, templates[job], variant,
                new((uint)removedShopItem, 1, (uint)replacementOffer.Shop.Id));
            Check(removedRejected.Error == 17
                && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, templates[job], variant).State) == JsonSerializer.Serialize(shopBefore),
                $"job{job}: a product removed by a replacement [sell item] cannot be purchased");
            var retained = replacementOffer.Item!;
            var retainedBought = store.BuyNpcItem(account.Id, role.Id, templates[job], variant,
                new((uint)retained.Id, 1, (uint)replacementOffer.Shop.Id));
            Check(retainedBought.Error == 0 && retainedBought.Loaded.State.Money == shopBefore.Money - retained.Price
                && retainedBought.Loaded.State.WinPoints == shopBefore.WinPoints - retained.WinPointPrice
                && retainedBought.Loaded.State.Items.Where(item => item.ItemId == retained.Id).Sum(item => item.Count)
                    == shopBefore.Items.Where(item => item.ItemId == retained.Id).Sum(item => item.Count) + 1,
                $"job{job}: the retained product in the final [sell item] section still purchases with its configured price");
            VerifySaleAttachmentTypes(store, database, account.Id, role.Id, templates[job], archive, variant,
                retainedBought.Loaded.State);

            var priced = current.Get(retained.Id);
            var priceTokens = variant.Tokens("equipment/pricetable.tbl");
            int rate = priceTokens.First(token => token.Type == 2).Integer;
            long unit = (long)int.MaxValue * rate / 1000;
            Check(unit is > 0 and <= int.MaxValue && (long)int.MaxValue * rate > int.MaxValue,
                "fixture overflows the old intermediate sale amount, while one unit remains representable");
            int overflowCount = checked((int)(int.MaxValue / unit) + 1);
            Check(overflowCount <= short.MaxValue, "overflow fixture fits the bounded sale quantity");
            var overflowBefore = retainedBought.Loaded.State with { Money = 0,
                Items = retainedBought.Loaded.State.Items.Select(item => item.ItemId == retained.Id
                    ? item with { Count = overflowCount, StackLimit = priced.StackLimit } : item).ToArray() };
            SetState(database, role.Id, overflowBefore);
            var overflowItem = overflowBefore.Items.Single(item => item.Location == "main" && item.ItemId == retained.Id);
            Check(NativeTownEconomyRules.For(variant).SellPrice(overflowItem, priced, 1) == unit,
                $"job{job}: a wide intermediate calculation preserves the valid scaled price");
            var overflowSale = store.SellNpcItem(account.Id, role.Id, templates[job], variant,
                new(0, checked((short)overflowItem.Slot), checked((short)overflowCount), 0));
            Check(current.Get(retained.Id).SellPrice == int.MaxValue && overflowSale.Error == 23
                && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, templates[job], variant).State) == JsonSerializer.Serialize(overflowBefore),
                $"job{job}: an overflowing configured sale value rejects without debiting items or changing any saved field");
        }
        Console.WriteLine("PASS all12 jobs: PVF currency prices, shop-list replacement, account/trade-delete sales and archive generation isolation");
    }

    private static void VerifySaleAttachmentTypes(LocalStore store, string database, int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive original, NativePvfArchive changed, WorldState state)
    {
        // The native sale gate rejects attach enum2 ([trade delete]); enum5
        // ([account]) remains sellable. Neither label is a trading permission
        // that should be inferred from its display name.
        var originalCatalog = NativeItemCatalog.For(original);
        var changedCatalog = NativeItemCatalog.For(changed);
        Check(originalCatalog.Get(1055).AttachType != "[trade delete]"
            && changedCatalog.Get(1055).AttachType == "[trade delete]"
            && changedCatalog.Get(1056).AttachType == "[account]",
            "sale fixtures retain the actual original tag and use the two importer-confirmed attachment labels");

        var normalBefore = state with { Money = 0 };
        SetState(database, characterId, normalBefore);
        var normalItem = normalBefore.Items.Single(item => item.Location == "main" && item.ItemId == 1055);
        int normalPrice = NativeTownEconomyRules.For(original).SellPrice(normalItem, originalCatalog.Get(1055), 1);
        var normalSale = store.SellNpcItem(accountId, characterId, template, original,
            new(0, checked((short)normalItem.Slot), 1, 0));
        Check(normalSale.Error == 0 && normalSale.Loaded.State.Money == normalPrice
            && normalSale.Loaded.State.Items.Single(item => item.ItemId == 1055).Count == normalItem.Count - 1,
            $"job{template.Job}: the original stack remains sellable and credits its configured value");

        var accountBefore = LocalStore.InsertNativeItems(normalSale.Loaded.State, [(1056, 2)], changedCatalog).State with { Money = 0 };
        SetState(database, characterId, accountBefore);
        var accountItem = accountBefore.Items.Single(item => item.Location == "main" && item.ItemId == 1056);
        int accountPrice = NativeTownEconomyRules.For(changed).SellPrice(accountItem, changedCatalog.Get(1056), 1);
        var accountSale = store.SellNpcItem(accountId, characterId, template, changed,
            new(0, checked((short)accountItem.Slot), 1, 0));
        var savedAccountSale = Reload(store, accountId, characterId, template, changed);
        Check(accountPrice > 0 && accountSale.Error == 0 && savedAccountSale.State.Money == accountPrice
            && savedAccountSale.State.Items.Single(item => item.ItemId == 1056).Count == 1
            && JsonSerializer.Serialize(savedAccountSale) == JsonSerializer.Serialize(accountSale.Loaded),
            $"job{template.Job}: selling an [account] stack atomically persists one-item debit and gold credit");

        string beforeDenied = JsonSerializer.Serialize(savedAccountSale);
        var prohibited = savedAccountSale.State.Items.Single(item => item.Location == "main" && item.ItemId == 1055);
        var denied = store.SellNpcItem(accountId, characterId, template, changed,
            new(0, checked((short)prohibited.Slot), 1, 0));
        Check(denied.Error == 23
            && JsonSerializer.Serialize(Reload(store, accountId, characterId, template, changed)) == beforeDenied,
            $"job{template.Job}: [trade delete] cannot become gold and the rejected sale preserves inventory and balances");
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
