using System.Buffers.Binary;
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
            using var auditDb = new SqliteConnection($"Data Source={path}");
            auditDb.Open();
            using var audit = auditDb.CreateCommand();
            audit.CommandText = """
                CREATE TABLE sale_updates(slot INTEGER);
                CREATE TRIGGER sale_touches AFTER UPDATE ON character_items
                BEGIN INSERT INTO sale_updates VALUES(OLD.slot); END;
                """;
            audit.ExecuteNonQuery();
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
            audit.CommandText = "SELECT count(*) FROM sale_updates";
            long updates = (long)audit.ExecuteScalar()!;
            audit.CommandText = "DROP TRIGGER sale_touches; DROP TABLE sale_updates";
            audit.ExecuteNonQuery();
            Check(updates == 1, $"selling one item should update only that stack, observed {updates} writes");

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
                damaged.Items.Single(item => item.Location == "main" && item.Slot == repairItem.Slot), repairDefinition, role.Level);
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
        VerifyActiveGrowthEquipmentRepair(archive, directory, templates[0]);
        VerifyChangedRepairDurability(archive, directory, templates[0], repairDefinition!);
        VerifyRepairWithMissingDefinition(archive, directory, templates[0], repairDefinition!);
        VerifyConfiguredCurrencies(archive, directory, templates);
        VerifyUnsupportedWarPointPrices(archive, directory, templates);
        VerifyCraneMaterialRotation(archive, directory);
        VerifyLimitedNpcStock(directory);
        VerifyLimitedNpcBuy(archive, directory, templates[0]);
    }

    private static void VerifyActiveGrowthEquipmentRepair(NativePvfArchive archive, string directory,
        CharacterTemplate template)
    {
        var catalog = NativeItemCatalog.For(archive);
        var selected = NativeCharacterInitialData.Index(archive, "equipment/equipment.lst").Keys
            .OrderBy(id => id).Select(id => TryGet(catalog, id))
            .FirstOrDefault(item => item is { Growth: not null, RepairPrice: > 0,
                EquipmentSlot: >= 11 and <= 22, Durability: > 1, Grade: >= 0 });
        Check(selected?.Growth != null, "active PVF contains an ordinary equipment item with level-dependent repair terms");
        var growth = selected!.Growth!;
        int[] levels = [Math.Max(1, growth.BeginLevel), Math.Clamp(growth.BeginLevel + 1, 1, 85),
            Math.Min(85, growth.EndLevel)];
        Check(levels.Distinct().Count() > 1, "active growth repair curve covers multiple character levels");

        string database = Path.Combine(directory, "npc-active-growth-repair.db");
        var store = new LocalStore(database);
        var account = store.Login("npc-active-growth-repair", 20, 1);
        Check(store.Create(account, "ActiveGrowthRepair"u8.ToArray(), template) == 0,
            "create isolated owner for an active-PVF growth item");
        var role = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, role.Id, template, archive).State;
        const int slot = 9;
        var equipment = NativeItemFactory.Standalone.CreateDefault(selected, 1, slot);
        equipment = equipment with { Durability = 0 };
        var expectedMiddle = growth.RepairAt(levels[1]);
        double curveRatio = (double)(levels[1] - (long)growth.BeginLevel) / (growth.EndLevel - (long)growth.BeginLevel);
        double fraction = Math.Floor(Math.Clamp(curveRatio, 0, 1) * 1_000_000 + 0.5) / 1_000_000;
        int grade = (int)Math.Max(0, growth.BeginGrade + fraction * (growth.EndGrade - (long)growth.BeginGrade));
        int baseCost = (int)Math.Max(0, growth.BeginCost + fraction * (growth.EndCost - (long)growth.BeginCost));
        long unitCost = (long)baseCost * (grade + 5L) / 10;
        float expected = (float)unitCost * NativeTownEconomyRules.For(archive).RepairCost
            / selected.Durability * selected.Durability
            * NativeTownEconomyRules.For(archive).UpgradeRepairRates[0];
        Check(expectedMiddle == (grade, baseCost) && expected > 0,
            "active-PVF intermediate-level repair produces a real charge using the native single-precision formula");

        using (var db = new SqliteConnection($"Data Source={database}"))
        {
            db.Open();
            foreach (int level in levels.Distinct())
            {
                using var update = db.CreateCommand();
                update.CommandText = "UPDATE characters SET level=$level WHERE id=$id";
                update.Parameters.AddWithValue("$level", level);
                update.Parameters.AddWithValue("$id", role.Id);
                Check(update.ExecuteNonQuery() == 1, "set the active growth test level");
                SetState(database, role.Id, initial with { Money = 100000, Items = [..initial.Items, equipment] });
                var repair = store.RepairEquipment(account.Id, role.Id, template, archive,
                    new(0, slot, ushort.MaxValue));
                int currentGrade = growth.RepairAt(level).Grade;
                int currentBase = growth.RepairAt(level).Cost;
                long expectedUnit = (long)currentBase * (currentGrade + 5L) / 10;
                int expectedGold = checked((int)((float)expectedUnit * NativeTownEconomyRules.For(archive).RepairCost
                    / selected.Durability * selected.Durability
                    * NativeTownEconomyRules.For(archive).UpgradeRepairRates[0]));
                var saved = Reload(store, account.Id, role.Id, template, archive).State;
                Check(repair.Error == 0 && repair.Price == expectedGold
                    && repair.Loaded.State.Money == 100000 - expectedGold
                    && repair.Loaded.State.Items.Single(item => item.Location == "main" && item.Slot == slot).Durability
                        == selected.Durability
                    && saved.Money == 100000 - expectedGold
                    && saved.Items
                        .Single(item => item.Location == "main" && item.Slot == slot).Durability == selected.Durability,
                    $"active PVF growth item {selected.Id} repairs at level {level}: expected {expectedGold}, actual {repair.Price}, error {repair.Error}");
            }
        }
        Console.WriteLine($"PASS active PVF growth repair resource={selected.Resource} levels={string.Join(',', levels.Distinct())}");
    }

    private static void VerifyCraneMaterialRotation(NativePvfArchive archive, string directory)
    {
        var catalog = NativeNpcShopCatalog.For(archive);
        Check(catalog.CraneProduct > 0 && catalog.CranePrice(0).Id > 0
            && catalog.CranePrice(0).Count > 0 && catalog.CranePrice(1).Id > 0,
            "crane product and all daily limited-shop prices come from active PVF");
        long beforeReset = new DateTimeOffset(2026, 11, 22, 5, 59, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        long afterReset = beforeReset + 120;
        string database = Path.Combine(directory, "npc-crane-seed.db");
        var store = new LocalStore(database);
        Check(store.CraneSeed(beforeReset) == store.CraneSeed(beforeReset + 30)
            && store.CraneSeed(afterReset) is >= 0 and < 50,
            "daily monitor seed remains stable within a local day and rotates after 06:00");
        const string cranePath = "etc/craneminigameitem.etc";
        var original = archive.Read(cranePath);
        var tokens = archive.Tokens(cranePath);
        int need = NativePvfSections.FindUnique(tokens, cranePath, "[need material]") + 1;
        byte[] updated = NativePvfFixture.ChangeTokenType(archive, cranePath, tokens[need + 1],
            2, 7, original);
        string variantPath = Path.Combine(directory, "npc-crane-prices.pvf");
        NativePvfFixture.Write(archive, variantPath, new Dictionary<string, byte[]> { [cranePath] = updated });
        using var variant = new NativePvfArchive(variantPath);
        var current = NativeNpcShopCatalog.For(variant);
        Check(current.CranePrice(0).Count == 7 && catalog.CranePrice(0).Count != 7,
            "a PVF-only crane price update produces a new catalog while the bound archive keeps its prior value");
    }

    private static void VerifyLimitedNpcStock(string directory)
    {
        string database = Path.Combine(directory, "npc-limit-stock.db");
        var store = new LocalStore(database);
        byte[] empty = store.LimitedNpcStock();
        Check(empty.AsSpan().SequenceEqual(new byte[4]),
            "empty official database quota state serializes as a zero-entry stock list");
        using (var db = new SqliteConnection($"Data Source={database}"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO limit_npc_item VALUES(8474,4,1)";
            command.ExecuteNonQuery();
        }
        byte[] all = store.LimitedNpcStock();
        byte[] one = store.LimitedNpcStock(8474);
        Check(BinaryPrimitives.ReadInt32LittleEndian(all) == 1
            && BinaryPrimitives.ReadInt32LittleEndian(all.AsSpan(4)) == 8474
            && BinaryPrimitives.ReadUInt32LittleEndian(all.AsSpan(8)) == 3
            && one.Length == 8 && BinaryPrimitives.ReadUInt32LittleEndian(one.AsSpan(4)) == 3,
            "limited-item stock replies use PVF-independent database maxima and remaining counts");
    }

    private static void VerifyLimitedNpcBuy(NativePvfArchive archive, string directory,
        CharacterTemplate template)
    {
        var ordinary = NativeNpcShopCatalog.For(archive);
        var shop = ordinary.Shops.Values.First(candidate => candidate.Items.Contains(ordinary.CraneProduct));
        var strings = NativePvfFixture.AppendTableString(archive, "[sell limit item]");
        const string shopPath = "itemshop/nessman.shp";
        byte[] script = NativePvfFixture.AppendIntegerSection(archive.Read(shopPath), strings.Index,
            ordinary.CraneProduct);
        string pvfPath = Path.Combine(directory, "npc-limit-shop.pvf");
        NativePvfFixture.Write(archive, pvfPath, new Dictionary<string, byte[]>
        {
            ["stringtable.bin"] = strings.Table, [shopPath] = script
        });
        using var variant = new NativePvfArchive(pvfPath);
        var limitedCatalog = NativeNpcShopCatalog.For(variant);
        Check(limitedCatalog.Shops[shop.Id].LimitedItems.SequenceEqual([ordinary.CraneProduct]),
            "updated PVF [sell limit item] section publishes the new limited offer");

        string database = Path.Combine(directory, "npc-limited-buy.db");
        var store = new LocalStore(database);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var price = limitedCatalog.CranePrice(store.CraneSeed(now));
        var request = new NativeShopBuyRequest((uint)ordinary.CraneProduct, 1, (uint)shop.Id);
        LocalCharacter Fund(string login, string name)
        {
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), template) == 0,
                "create isolated limited purchase character");
            var role = store.Characters(account.Id).Single();
            var initial = store.LoadCharacter(account.Id, role.Id, template, variant).State;
            initial = initial with { Items = initial.Items
                .Where(item => item.ItemId != price.Id && item.ItemId != ordinary.CraneProduct).ToArray() };
            var funded = LocalStore.InsertNativeItems(initial, [(price.Id, price.Count)], NativeItemCatalog.For(variant)).State;
            SetState(database, role.Id, funded);
            return role;
        }
        var first = Fund("npc-limited-buy-a", "NpcLimitedA");
        var second = Fund("npc-limited-buy-b", "NpcLimitedB");
        NativeShopBuyResult Buy(LocalCharacter role, NativePvfArchive resources) =>
            store.BuyNpcItem(role.AccountId, role.Id, template, resources, request, timestamp: now, limited: true);
        Check(Buy(first, variant).Error == 17, "an unconfigured quota row does not grant the item");
        using (var db = new SqliteConnection($"Data Source={database}"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO limit_npc_item VALUES($item,1,0)";
            command.Parameters.AddWithValue("$item", ordinary.CraneProduct);
            command.ExecuteNonQuery();
        }
        Check(Buy(first, archive).Error == 17, "an ordinary offer outside the PVF limit list cannot consume quota");
        var buyers = new[] { first, second };
        var purchases = Task.WhenAll(buyers.Select(role => Task.Run(() => Buy(role, variant)))).GetAwaiter().GetResult();
        var result = purchases.Single(purchase => purchase.Error == 0);
        var refused = purchases.Single(purchase => purchase.Error == 95);
        WorldState Saved(NativeShopBuyResult purchase) => store.LoadCharacter(purchase.Loaded.Character.AccountId,
            purchase.Loaded.Character.Id, template, variant).State;
        int Count(WorldState state, int id) => state.Items.Where(item => item.ItemId == id).Sum(item => item.Count);
        var packet = NativeTownEconomyPackets.BuyResult(result, limited: true);
        Check(result.Error == 0 && packet[0] == 1 && packet[1] == 0
            && result.Purchased?.ItemId == ordinary.CraneProduct
            && BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(4)) == ordinary.CraneProduct
            && BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(packet.Length - 8)) == price.Id
            && Count(Saved(result), ordinary.CraneProduct) == 1 && Count(Saved(result), price.Id) == 0
            && Count(Saved(refused), ordinary.CraneProduct) == 0 && Count(Saved(refused), price.Id) == price.Count
            && store.LimitedNpcStock(ordinary.CraneProduct).Length == 8
            && BinaryPrimitives.ReadUInt32LittleEndian(store.LimitedNpcStock(ordinary.CraneProduct).AsSpan(4)) == 0,
            "CMD462 buys one PVF-limited item, consumes the rotating PVF material, and atomically exhausts quota");
        Console.WriteLine("PASS CMD462: competing characters share the last item; winner pays the active PVF price, sold-out buyer retains materials");
    }

    private static void VerifyRepairRateTokens(NativePvfArchive archive, string directory,
        CharacterTemplate template, NativeItemDefinition definition)
    {
        const string pricePath = "equipment/pricetable.tbl";
        const string upgradePath = "etc/upgrade.etc";
        const string ampPath = "etc/amplifyupgrade.etc";
        var priceTokens = archive.Tokens(pricePath);
        var upgradeTokens = archive.Tokens(upgradePath);
        int price = NativePvfSections.FindUnique(priceTokens, pricePath, "[repair cost]") + 1;
        int rate = NativePvfSections.FindUnique(upgradeTokens, upgradePath, "[repair cost rate by upgrade level]") + 1;
        byte[] mixedRates = NativePvfFixture.ChangeTokenType(archive, upgradePath, upgradeTokens[rate], 2, 2);
        mixedRates = NativePvfFixture.ChangeTokenType(archive, upgradePath, upgradeTokens[rate + 1], 3, 3, mixedRates);
        mixedRates = NativePvfFixture.ChangeTokenType(archive, upgradePath, upgradeTokens[rate + 2], 4,
            BitConverter.SingleToUInt32Bits(0.5f), mixedRates);
        string variantPath = Path.Combine(directory, "npc-repair-mixed-rates.pvf");
        var priceBytes = NativePvfFixture.ChangeTokenType(archive, pricePath, priceTokens[price], 2, 1);
        priceBytes = NativePvfFixture.ChangeTokenType(archive, pricePath, priceTokens[1], 4,
            BitConverter.SingleToUInt32Bits(731.75f), priceBytes);
        priceBytes = NativePvfFixture.ChangeTokenType(archive, pricePath, priceTokens[3], 3, 417, priceBytes);
        var jobName = archive.Tokens(definition.Resource).First(token => token.Type == 7 && token.Text is "[all]" or "[swordman]"
            or "[fighter]" or "[gunner]" or "[mage]" or "[priest]");
        byte[] gear = NativePvfFixture.AppendNumericSetting(archive, definition.Resource, "[repair price]", 4,
            BitConverter.SingleToUInt32Bits(123.75f));
        gear = NativePvfFixture.AppendCopiedSection(archive, definition.Resource, "[level section ani]", [new(2, 1, null), jobName], gear);
        gear = NativePvfFixture.AppendCopiedSection(archive, definition.Resource, "[/level section ani]", [], gear);
        gear = NativePvfFixture.AppendCopiedSection(archive, definition.Resource, "[level linear ability]", [new(2, 1, null), new(2, 4, null)], gear);
        gear = NativePvfFixture.AppendCopiedSection(archive, definition.Resource, "[grade]", [new(2, 10, null), new(2, 19, null)], gear);
        gear = NativePvfFixture.AppendCopiedSection(archive, definition.Resource, "[repair price]", [new(2, 100, null), new(2, 400, null)], gear);
        gear = NativePvfFixture.AppendCopiedSection(archive, definition.Resource, "[/level linear ability]", [], gear);
        NativePvfFixture.Write(archive, variantPath, new Dictionary<string, byte[]>
        {
            [pricePath] = priceBytes,
            [upgradePath] = mixedRates,
            [ampPath] = NativePvfFixture.ChangeAfter(archive, ampPath, "[repair cost rate by upgrade level]", 2,
                BitConverter.SingleToUInt32Bits(4.5f)),
            [definition.Resource] = gear
        });

        using var variant = new NativePvfArchive(variantPath);
        string database = Path.Combine(directory, "npc-repair-mixed-rates.db");
        var fullDurability = NativeItemFactory.Standalone.CreateDefault(definition, 1, 9);
        var saleRules = NativeTownEconomyRules.For(variant);
        Check(saleRules.SellPrice(fullDurability, definition with { SellPrice = 1000, RandomOption = false }, 1) == 731
            && saleRules.SellPrice(fullDurability, definition with { SellPrice = 1000, RandomOption = true }, 1) == 417,
            "NPC sale rates preserve all three ScanInt positions and truncate the floating rate");
        var store = new LocalStore(database);
        var account = store.Login("npc-repair-mixed-rates", 20, 1);
        Check(store.Create(account, "RepairMixedRates"u8.ToArray(), template) == 0, "create isolated repair rate owner");
        var role = store.Characters(account.Id).Single();
        var initial = Reload(store, account.Id, role.Id, template, archive).State;
        float[] rates = [2, 3, 0.5f, 4.5f];
        var items = Enumerable.Range(0, rates.Length)
            .Select(level => NativeItemFactory.Standalone.CreateDefault(definition, 1, 9 + level)
                with { Attributes = (byte)(level == 3 ? 1 : level), Durability = 0,
                    AmplifyType = level == 3 ? (byte)0x82 : (byte)0, AmplifyValue = level == 3 ? (ushort)5 : (ushort)0 }).ToArray();
        int baseline = NativeTownEconomyRules.For(archive).RepairPrice(items[0], definition, role.Level);
        int remaining = 100000;
        SetState(database, role.Id, initial with { Money = remaining, Items = [.. initial.Items, .. items] });
        var changedGear = NativeItemCatalog.For(variant).Get(definition.Id);
        Check(changedGear.RepairPrice == 123 && changedGear.Growth is { } growth
            && growth.RepairAt(0) == (10, 100) && growth.RepairAt(2) == (12, 199)
            && growth.RepairAt(3) == (16, 300) && growth.RepairAt(5) == (19, 400),
            "growth repair clamps endpoints and rounds the interpolation ratio to six decimal places");
        using (var db = new SqliteConnection($"Data Source={database}"))
        {
            db.Open();
            using var update = db.CreateCommand();
            update.CommandText = "UPDATE characters SET level=2 WHERE id=$id";
            update.Parameters.AddWithValue("$id", role.Id);
            Check(update.ExecuteNonQuery() == 1, "set buyer level inside the isolated growth interval");
        }
        long basePrice = 199 * (12 + 5) / 10;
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
            && NativeTownEconomyRules.For(archive).RepairPrice(items[0], definition, role.Level) == baseline
            && baseline != (int)((double)basePrice / definition.Durability * definition.Durability * rates[0]),
            "mixed numeric rates persist actual debits and leave the original archive's cost unchanged");
        Console.WriteLine("PASS NPC repair uses mixed PVF integer, hexadecimal and floating-point rates at their original upgrade indices");
        Console.WriteLine("PASS level-2 growth equipment repair debits interpolated PVF grade and cost");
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
                [definition.Resource] = NativePvfFixture.AppendNumericSetting(archive, definition.Resource,
                    "[durability]", 4, BitConverter.SingleToUInt32Bits(durability + 0.75f))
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
        int price = NativeTownEconomyRules.For(archive).RepairPrice(valid, repairable, role.Level);
        Check(price > 0, "valid shortcut item needs a paid repair");
        var before = initial with { Money = price, Items = [.. initial.Items, valid, absent, ticket] };
        SetState(database, role.Id, before);
        string originalState = JsonSerializer.Serialize(before);

        var obsoleteSale = store.SellNpcItem(account.Id, role.Id, template, missing, new(0, 4, 1, 0));
        Check(obsoleteSale.Error == 17 && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, template, missing).State) == originalState,
            "selling an item whose current PVF file disappeared preserves the instance, balance and buyback history");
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
        byte[] productScript = NativePvfFixture.PrependIntegerList(archive, product.Resource,
            "[need material]", [material.Id, materialCost + 1]);
        productScript = NativePvfFixture.AppendCopiedSection(archive, product.Resource, "[need material]",
            [new(3, (uint)material.Id, null), new(4, BitConverter.SingleToUInt32Bits(2.75f), null)], productScript);
        int variantPrice = checked(product.Price + 9);
        productScript = NativePvfFixture.AppendCopiedSection(archive, product.Resource, "[price]",
            [new(4, BitConverter.SingleToUInt32Bits(variantPrice + 0.5f), null)], productScript);
        int sellValue = checked(product.SellPrice + 1000);
        productScript = NativePvfFixture.AppendCopiedSection(archive, product.Resource, "[value]",
            [new(4, BitConverter.SingleToUInt32Bits(sellValue + 0.75f), null)], productScript);
        const int equipmentSellValue = 781;
        byte[] equipmentScript = NativePvfFixture.AppendNumericSetting(archive, equipment.Resource, "[value]",
            3, equipmentSellValue);
        equipmentScript = NativePvfFixture.AppendCopiedSection(archive, equipment.Resource, "[all skill item]", [], equipmentScript);
        equipmentScript = NativePvfFixture.AppendCopiedSection(archive, equipment.Resource, "[skill apply condition]", [], equipmentScript);
        equipmentScript = NativePvfFixture.AppendNumericSetting(archive, equipment.Resource, "[value]", 2, 3, equipmentScript);
        equipmentScript = NativePvfFixture.AppendCopiedSection(archive, equipment.Resource, "[/skill apply condition]", [], equipmentScript);
        equipmentScript = NativePvfFixture.AppendCopiedSection(archive, equipment.Resource, "[/all skill item]", [], equipmentScript);
        var materialScript = NativePvfFixture.AppendNumericSetting(archive, material.Resource, "[value]", 2, uint.MaxValue);
        materialScript = NativePvfFixture.AppendNumericSetting(archive, material.Resource, "[price]", 3, 540, materialScript);
        materialScript = NativePvfFixture.AppendNumericSetting(archive, material.Resource, "[stack limit]",
            4, BitConverter.SingleToUInt32Bits(12.75f), materialScript);
        materialScript = NativePvfFixture.AppendNumericSetting(archive, material.Resource, "[minimum level]",
            4, BitConverter.SingleToUInt32Bits(3.5f), materialScript);
        var firstProfession = NativePvfFixture.AppendCopiedSection(archive, material.Resource, "[expertjob only]",
            [new(7, NativePvfFixture.StringIndex(archive, "enchanter"), "enchanter"), new(2, 1, null)], materialScript);
        var professionScript = NativePvfFixture.AppendCopiedSection(archive, material.Resource, "[expertjob only]",
            [new(7, NativePvfFixture.StringIndex(archive, "alchemist"), "alchemist"),
             new(4, BitConverter.SingleToUInt32Bits(6.75f), null)], firstProfession);
        NativePvfFixture.Write(archive, variantPath, new Dictionary<string, byte[]>
        {
            [product.Resource] = productScript,
            [equipment.Resource] = equipmentScript,
            [material.Resource] = professionScript
        });
        using var variant = new NativePvfArchive(variantPath);
        string database = Path.Combine(directory, "npc-material-price.db");
        var store = new LocalStore(database);
        var account = store.Login("npc-material-price", 20, 1);
        Check(store.Create(account, "NpcMaterialPrice"u8.ToArray(), template) == 0, "create isolated shop material owner");
        var role = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, role.Id, template, archive).State;
        var changedMaterial = NativeItemCatalog.For(variant).Get(material.Id);
        Check(changedMaterial.StackLimit == 12 && changedMaterial.MinimumLevel == 3
            && material.StackLimit != changedMaterial.StackLimit && changedMaterial.ExpertJobs.SequenceEqual([(2, 6)]),
            "the current stack limit, level and paired profession level follow the last native ScanInt settings");
        Check(changedMaterial.Price == 540 && changedMaterial.SellPrice == changedMaterial.Price,
            "the explicit -1 sale base uses the final price from the same PVF generation");
        var leaf = NativeItemCatalog.For(archive).Get(1004);
        var leaves = NativeItemFactory.Standalone.CreateDefault(leaf, 6, 4);
        SetState(database, role.Id, initial with { Money = 2000, Items = [leaves] });
        var discard = new InventoryConsumeRequest(0,[new(1,4,1004,2)],0);
        var discarded = store.ConsumeItems(account.Id, role.Id, template, archive, discard)
            ?? throw new InvalidDataException("CMD18 town discard rejected");
        var buyback = discarded.State.RedeemItems.Single();
        Check(discarded.State.Money==2000 && discarded.State.Items.Single().Count==4 &&
            buyback.Price==1000 && buyback.Item.Count==2, "discard without sale proceeds");
        var repurchased = store.RedeemNpcItem(account.Id,role.Id,template,archive,0,buyback.SaleId);
        Check(repurchased.Error==0 && repurchased.Owner.State.Money==1000 &&
            repurchased.Owner.State.Items.Sum(i=>i.Count)==6 && repurchased.Owner.State.RedeemItems.Length==0,
            "discarded stack can be repurchased once");
        SetState(database, role.Id, initial with { Money = 38, Items = [leaves] });
        var leafSale = store.SellNpcItem(account.Id, role.Id, template, archive, new(0, 4, 6, 0));
        Check(leafSale.Error == 0 && leafSale.Price == 180 && leafSale.Loaded.State.Money == 218
            && leafSale.Loaded.State.RedeemItems.Single().Price == 1180,
            "six ramie leaves settle at the original client's 180 gold quote and enter buyback at 1180");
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
        Check(bought.Error == 0 && bought.Purchased?.ItemId == product.Id && saved.Money == ready.Money - variantPrice
            && saved.Items.Where(item => item.ItemId == material.Id).SequenceEqual(new[] { shortcut, second }),
            "purchase consumes only the configured first page material and preserves remaining stack metadata");

        static (int Id, int Remaining) MaterialReply(NativeShopBuyResult purchase)
        {
            byte[] response = NativeTownEconomyPackets.BuyResult(purchase);
            return (BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(response.Length - 8)),
                BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(response.Length - 4)));
        }
        Check(MaterialReply(bought) == (material.Id, 0), "CMD21 reports depletion of the debited slot");
        var partial = store.BuyNpcItem(account.Id, role.Id, template, variant, request);
        Check(partial.Error == 0 && MaterialReply(partial) == (material.Id, second.Count - materialCost)
            && partial.Loaded.State.Items.Single(item => item.Slot == second.Slot && item.Location == "main").Count == 2,
            "CMD21 reports only the remaining quantity in the debited stack");
        var ordinary = store.BuyNpcItem(account.Id, role.Id, template, archive, request);
        Check(ordinary.Error == 0 && MaterialReply(ordinary) == (-1, 0),
            "the original price without a material keeps the native absent-material response");

        var saleStack = ordinary.Purchased!;
        int expectedGold = NativeTownEconomyRules.For(variant)
            .SellPrice(saleStack, product with { SellPrice = sellValue }, 1);
        var updatedSale = store.SellNpcItem(account.Id, role.Id, template, variant,
            new(0, checked((short)saleStack.Slot), 1, 0));
        Check(NativeItemCatalog.For(variant).Get(product.Id).SellPrice == sellValue
            && NativeItemCatalog.For(archive).Get(product.Id).SellPrice == product.SellPrice
            && updatedSale.Error == 0 && updatedSale.Price == expectedGold
            && Reload(store, account.Id, role.Id, template, variant).State.Money == ordinary.Loaded.State.Money + expectedGold,
            "NPC sale uses the last PVF [value] with ScanInt truncation and persists the changed proceeds");

        var fullEquipment = NativeItemFactory.Standalone.CreateDefault(equipment, 1, 9);
        SetState(database, role.Id, initial with { Money = 0, Items = [fullEquipment] });
        var gearSale = store.SellNpcItem(account.Id, role.Id, template, variant, new(0, 9, 1, 0));
        int gearGold = NativeTownEconomyRules.For(variant).SellPrice(fullEquipment,
            equipment with { SellPrice = equipmentSellValue }, 1);
        var afterGearSale = Reload(store, account.Id, role.Id, template, variant).State;
        Check(NativeItemCatalog.For(variant).Get(equipment.Id).SellPrice == equipmentSellValue
            && gearSale.Error == 0 && gearSale.Price == gearGold && afterGearSale.Money == gearGold
            && !afterGearSale.Items.Any(item => item.Location == "main" && item.Slot == 9),
            "equipment resale retains the top-level value when a later skill property defines its own value");
        Console.WriteLine("PASS NPC resale: repeated PVF values and nested equipment skill conditions, persisted gold and item removal");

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
        int expectedCost = checked(rules.RepairPrice(shortcut, repairDefinition, role.Level)
            + rules.RepairPrice(equipped, repairDefinition, role.Level));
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
                Check(result.Error == (definition.GuildPowerPrice>0 ? 19 : 10) && result.Purchased == null
                    && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, template, archive).State) == JsonSerializer.Serialize(before),
                    $"job{job}: independent power-point price for item{definition.Id} rejects before any delivery or ordinary balance debit");
            }
            SetState(path,role.Id,before with {UserWarPoints=3000});
            var paid=store.BuyNpcItem(account.Id,role.Id,template,archive,new((uint)userTitle.Id,equipmentSeed,37),equipmentSeed);
            var saved=Reload(store,account.Id,role.Id,template,archive).State;
            Check(paid.Error==0 && saved.UserWarPoints==0 && paid.Purchased?.ItemId==userTitle.Id &&
                saved.Items.Any(item=>item.ItemId==userTitle.Id && item.Slot==paid.Purchased.Slot),
                $"job{job}: spending 3000 personal points delivers the Birken title and persists the debit");
        }
        Console.WriteLine("PASS all12 jobs: Birken personal point payment, insufficient funds and guild price isolation");
    }

    private static void VerifyDailyShop(NativePvfArchive archive, string directory, CharacterTemplate template,
        string shopResource, int shopId, int firstItemId, int secondItemId)
    {
        const string eventShopTag = "[one a day start time]";
        byte[] dailyShopBytes = NativePvfFixture.AppendCopiedSection(archive, shopResource, eventShopTag,
            [new(2, 2026, null), new(2, 11, null), new(2, 1, null), new(2, 0, null)], archive.Read(shopResource));
        dailyShopBytes = NativePvfFixture.AppendCopiedSection(archive, shopResource, "[one a day item]",
            [new(2, (uint)firstItemId, null)], dailyShopBytes);
        dailyShopBytes = NativePvfFixture.AppendCopiedSection(archive, shopResource, "[one a day item]",
            [new(3, (uint)secondItemId, null)], dailyShopBytes);
        string dailyShopPath = Path.Combine(directory, "npc-daily-shop.pvf");
        NativePvfFixture.Write(archive, dailyShopPath,
            new Dictionary<string, byte[]> { [shopResource] = dailyShopBytes });
        using var dailyShopArchive = new NativePvfArchive(dailyShopPath);
        var dailyShop = NativeNpcShopCatalog.For(dailyShopArchive).Shops[shopId];
        var localDay = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Unspecified);
        long dayStart = new DateTimeOffset(localDay, TimeZoneInfo.Local.GetUtcOffset(localDay)).ToUnixTimeSeconds();
        Check(dailyShop.OneADay && dailyShop.RotationIndex(dayStart) == 0
            && dailyShop.RotationIndex(dayStart + 86400) == 1
            && dailyShop.RotationIndex(dayStart + 2 * 86400) == 0
            && dailyShop.Sells(firstItemId, dayStart)
            && !dailyShop.Sells(secondItemId, dayStart)
            && dailyShop.Sells(secondItemId, dayStart + 86400)
            && !dailyShop.Sells(firstItemId, dayStart + 86400),
            "PVF one-a-day rows select the dated inventory and fall back to the first row after the configured list");

        string dailyDatabase = Path.Combine(directory, "npc-daily-shop.db");
        var dailyStore = new LocalStore(dailyDatabase);
        Check(dailyStore.DailyNpcShopSelection(dailyShopArchive, dayStart + 1) == null,
            "daily shop selection stays unpublished before event 109 starts");
        using (var db = new SqliteConnection($"Data Source={dailyDatabase}"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO dnf_event_log(event_type,server_id,start_time,end_time,parameter1,parameter2) VALUES(109,$realm,$start,0,0,0)";
            command.Parameters.AddWithValue("$realm", ChannelCatalog.ActiveServerGroup);
            command.Parameters.AddWithValue("$start", dayStart);
            command.ExecuteNonQuery();
        }
        byte[]? dailySelection = dailyStore.DailyNpcShopSelection(dailyShopArchive, dayStart + 1);
        byte[]? nextSelection = dailyStore.DailyNpcShopSelection(dailyShopArchive, dayStart + 86401);
        static bool HasRotation(byte[]? packet, int shopId, int rotation)
        {
            if (packet == null || packet.Length < 1 || packet.Length != 1 + packet[0] * 8) return false;
            for (int index = 0; index < packet[0]; index++)
            {
                int offset = 1 + index * 8;
                if (BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(offset)) == shopId
                    && BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(offset + 4)) == rotation) return true;
            }
            return false;
        }
        Check(HasRotation(dailySelection, dailyShop.Id, 0)
            && HasRotation(nextSelection, dailyShop.Id, 1),
            "event 109 publishes each configured shop and the date-derived rotation index");

        var dailyAccount = dailyStore.Login("npc-daily-shop", 20, 1);
        Check(dailyStore.Create(dailyAccount, "NpcDailyShop"u8.ToArray(), template) == 0,
            "create the isolated daily-shop purchaser");
        var dailyRole = dailyStore.Characters(dailyAccount.Id).Single();
        var dailyBefore = dailyStore.LoadCharacter(dailyAccount.Id, dailyRole.Id, template, dailyShopArchive).State with
        { Money = 100000, WinPoints = 100000 };
        SetState(dailyDatabase, dailyRole.Id, dailyBefore);
        var beforeEvent = dailyStore.BuyNpcItem(dailyAccount.Id, dailyRole.Id, template, dailyShopArchive,
            new((uint)firstItemId, 1, (uint)dailyShop.Id), timestamp: dayStart - 1);
        Check(beforeEvent.Error == 17 && beforeEvent.Loaded.State.Money == dailyBefore.Money,
            "the correct product is unavailable before the event starts");
        var allowedDailyBuy = dailyStore.BuyNpcItem(dailyAccount.Id, dailyRole.Id, template, dailyShopArchive,
            new((uint)firstItemId, 1, (uint)dailyShop.Id), timestamp: dayStart + 1);
        Check(allowedDailyBuy.Error == 0, "active event 109 permits the current PVF daily-shop item");
        var excludedDailyBuy = dailyStore.BuyNpcItem(dailyAccount.Id, dailyRole.Id, template, dailyShopArchive,
            new((uint)firstItemId, 1, (uint)dailyShop.Id), timestamp: dayStart + 86401);
        Check(excludedDailyBuy.Error == 17
            && Reload(dailyStore, dailyAccount.Id, dailyRole.Id, template, dailyShopArchive).State.Money == allowedDailyBuy.Loaded.State.Money,
            "a PVF daily item removed on the next day is rejected without charging or granting it");
        var nextDay = dailyStore.BuyNpcItem(dailyAccount.Id, dailyRole.Id, template, dailyShopArchive,
            new((uint)secondItemId, 1, (uint)dailyShop.Id), timestamp: dayStart + 86401);
        Check(nextDay.Error == 0 && nextDay.Purchased?.ItemId == secondItemId,
            "the second day's offer uses the normal item debit and delivery transaction");
        Console.WriteLine("PASS NPC daily shop event activation, rotation, NOTI341 contents, dated purchase and rejection");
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
            .First(offer => offer.Item is { Id: < 1_000_000 and not (1055 or 1056), Stackable: true, InventoryCategory: 2, Price: >= 0 and < 50000, SellPrice: > 0,
                CashPrice: 0, WinPointPrice: >= 0 and < 50000, FinishPointPrice: 0, GuildPowerPrice: 0, UserPowerPrice: 0, NeedMaterialId: -1 });
        int removedShopItem = replacementOffer.Shop.Items.First(id => id != replacementOffer.Item!.Id && id != medalItem.Id);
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
            [shopResource] = NativePvfFixture.AppendCopiedSection(archive, shopResource, "[sell item]",
                [new(2, 0, null), new(3, (uint)medalItem.Id, null),
                 new(4, BitConverter.SingleToUInt32Bits(replacementOffer.Item.Id + 0.75f), null),
                 new(7, 0, null), new(2, (uint)removedShopItem, null)], archive.Read(shopResource))
        };
        replacements[cashFixtureItem.Resource] = NativePvfFixture.AppendStringSections(archive, cashFixtureItem.Resource,
            "[impossible contents]", [["ban redeemitem"]], replacements[cashFixtureItem.Resource]);
        byte[] weapon = NativePvfFixture.RemoveSections(archive, medalEquipment.Resource, "[usable job]");
        weapon = NativePvfFixture.AppendStringSections(archive, medalEquipment.Resource, "[usable job]",
            [["[swordman]"], ["[swordman]", "[at swordman]"]], weapon);
        weapon = NativePvfFixture.AppendCopiedSection(archive, medalEquipment.Resource, "[rarity]", [new(3, 1, null)], weapon);
        replacements[medalEquipment.Resource] = NativePvfFixture.AppendCopiedSection(archive, medalEquipment.Resource,
            "[rarity]", [new(4, BitConverter.SingleToUInt32Bits(3.75f), null)], weapon);
        var tradeMaterial = definitions.Get(3037);
        byte[] material = NativePvfFixture.AppendStringSections(archive, tradeMaterial.Resource, "[attach type]",
            [["[trade limit]"]]);
        foreach (var value in new[] { new ScriptToken(2, 1, null), new ScriptToken(3, 5, null) })
            material = NativePvfFixture.AppendCopiedSection(archive, tradeMaterial.Resource, "[trade limit max]", [value], material);
        replacements[tradeMaterial.Resource] = material;
        NativePvfFixture.Write(archive, variantPath, replacements);
        using var variant = new NativePvfArchive(variantPath);
        var current = NativeItemCatalog.For(variant);
        var limited = NativeItemFactory.Standalone.CreateDefault(current.Get(tradeMaterial.Id), 1, 3);
        var changedWeapon = current.Get(medalEquipment.Id);
        Check(changedWeapon.UsableJobs.Order().SequenceEqual(new[] { 0, 11 }),
            $"the changed weapon contains both usable-job entries: {string.Join(",", changedWeapon.UsableJobs)}");
        Check(current.Get(medalEquipment.Id).Rarity == 3 && limited.Attributes >> 5 == 5 &&
            tradeMaterial.TradeLimitCount != 5,
            "repeated PVF rarity and trade-count fields apply their last native integer to newly created items");
        Check(current.Get(medalItem.Id).WinPointPrice == changedMedal && medalItem.WinPointPrice == baseMedal
            && current.Get(cashFixtureItem.Id).CashPrice == 23 && cashFixtureItem.CashPrice == 0,
            "a changed archive refreshes canonical currency prices without changing the retained old catalog");
        var changedShop = NativeNpcShopCatalog.For(variant).Shops[replacementOffer.Shop.Id];
        Check(changedShop.Items.SequenceEqual(new[] { medalItem.Id, replacementOffer.Item!.Id }.Order())
            && !changedShop.Sells(removedShopItem) && replacementOffer.Shop.Sells(removedShopItem),
            "a later [sell item] replaces the original list while the retained archive keeps its original offers");

        VerifyDailyShop(archive, directory, templates[0], shopResource, changedShop.Id,
            replacementOffer.Item.Id, medalItem.Id);

        string database = Path.Combine(directory, "npc-currency-price.db");
        var store = new LocalStore(database);
        foreach (byte job in templates.Keys.Order())
        {
            var account = store.Login($"npc-currencies-{job}", 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"NpcPrice{job}"), templates[job]) == 0,
                $"job{job}: create isolated configured currency owner");
            var role = store.Characters(account.Id).Single();
            var initial = store.LoadCharacter(account.Id, role.Id, templates[job], archive);
            var eligibleLevel = initial.Character with { Level = checked((byte)Math.Max(1, changedWeapon.MinimumLevel)) };
            var wearingState = initial.State with { HelpControlRatio = 0 };
            if (changedWeapon.RequiredSkill >= 0)
                wearingState = wearingState with { Skills = [.. wearingState.Skills.Where(skill => skill.Id != changedWeapon.RequiredSkill),
                    new(0, checked((byte)changedWeapon.RequiredSkill), 1)] };
            Check(changedWeapon.CanEquip(eligibleLevel, changedWeapon.EquipmentSlot, wearingState) == (job is 0 or 11),
                $"job{job}: equipment eligibility from repeated job sections, level={eligibleLevel.Level}, " +
                $"range={changedWeapon.MinimumLevel}-{changedWeapon.MaximumLevel}, skill={changedWeapon.RequiredSkill}, " +
                $"control={changedWeapon.ControlRateLimit}, expert={string.Join(",", changedWeapon.ExpertJobs.AsEnumerable())}");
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
            Check(cashRejected.Error == 10
                && JsonSerializer.Serialize(Reload(store, account.Id, role.Id, templates[job], variant).State) == JsonSerializer.Serialize(beforeCash),
                $"job{job}: insufficient account CERA rejects the purchase before delivery or debit");

            var accountCredit = new NativeCeraWallet(70, 11, 15);
            store.CreditCeraWallet(account.Id, accountCredit, $"npc-currency-{job}", "test-credit");
            var cashRequest = new NativeShopBuyRequest((uint)cashFixtureItem.Id, 2, 7);
            var cashBuy = store.BuyNpcItem(account.Id, role.Id, templates[job], variant, cashRequest);
            var cashWallet = new LocalStore(database).GetCeraWallet(account.Id);
            Check(cashBuy.Error == 0 && cashWallet == (accountCredit with { Cera = 24 })
                && cashBuy.Loaded.State.Money == beforeCash.Money - 2 * cashFixtureItem.Price
                && cashBuy.Loaded.State.WinPoints == beforeCash.WinPoints - 2 * cashFixtureItem.WinPointPrice
                && cashBuy.Loaded.State.Items.Where(item => item.ItemId == cashFixtureItem.Id).Sum(item => item.Count)
                    == beforeCash.Items.Where(item => item.ItemId == cashFixtureItem.Id).Sum(item => item.Count) + 2
                && BinaryPrimitives.ReadInt32LittleEndian(NativeTownEconomyPackets.BuyResult(cashBuy).AsSpan(13)) == cashWallet.Cera,
                $"job{job}: the PVF cash price debits the account and returns the committed balance in the NPC reply");
            var oldPriceBuy = store.BuyNpcItem(account.Id, role.Id, templates[job], archive, cashRequest);
            Check(oldPriceBuy.Error == 0 && oldPriceBuy.CeraBalance == cashWallet.Cera
                && store.GetCeraWallet(account.Id) == cashWallet,
                $"job{job}: buying the same item with the original prices preserves and reports the account CERA");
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
            && !originalCatalog.Get(1056).BanRedeem && changedCatalog.Get(1056).BanRedeem
            && savedAccountSale.State.RedeemItems.SequenceEqual(accountBefore.RedeemItems)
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
