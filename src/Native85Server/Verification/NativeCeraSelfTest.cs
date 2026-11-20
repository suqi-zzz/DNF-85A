using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeCeraSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates)
    {
        VerifyWire(); VerifyPvfPrices();
        Directory.CreateDirectory(directory); string path = Path.Combine(directory, "native85.db");
        var catalog = NativeCeraCatalog.For(archive); var items = NativeItemCatalog.For(archive);
        var goods = catalog.Goods.Values.Where(value => value.Group == 2 && value.Sticker != 99
            && value.Gold > 0 && value.Cera == 0 && value.Mileage == 0 && value.WinPoint == 0
            && value.Featured == 0 && !value.GiftOnly && !catalog.BuyLimits.ContainsKey(value.GoodsNo))
            .OrderBy(value => value.GoodsNo).First(value => Ordinary(items, value.ItemId));
        Check(catalog.Goods.Count > 0 && catalog.Goods.Values.All(value => value.Source != "cashshop/newarad_cashshop.shp"),
            "native CItemList active goods selector is used instead of the UI table");
        for (byte job = 0; job < NativeJobIds.Count; job++)
        {
            var store = new LocalStore(path); var template = templates[job];
            var account = store.Login($"cera-shop-{job}", 20, 1);
            Check(store.Create(account, Encoding.ASCII.GetBytes($"CeraShop{job:D2}"), template) == 0,
                $"create cash-shop fixture for profession {job}");
            var role = store.Characters(account.Id).Single();
            NativeCeraBuyRequest Buy(uint id) => new(0, 0, [], [new(0, 0, id, [], [])]);
            var before = store.LoadCharacter(account.Id, role.Id, template, archive);
            Check(store.GetCeraWallet(account.Id) == new NativeCeraWallet(), $"profession {job} receives no manufactured CERA");
            var noGold = store.BuyCeraItems(account.Id, role.Id, template, archive, Buy(goods.GoodsNo), "no-gold");
            Check(noGold.Lines.Single().Error == 10 && noGold.Loaded.State.Items.Length == before.State.Items.Length,
                $"profession {job} cannot buy without the PVF gold price");
            SetState(path, role.Id, before.State with { Money = Math.Max(100000, goods.Gold) });
            var result = store.BuyCeraItems(account.Id, role.Id, template, archive, Buy(goods.GoodsNo), "purchase");
            Check(result.Lines.Single().Error == 0 && result.Loaded.State.Money == Math.Max(100000, goods.Gold) - goods.Gold
                && result.Wallet == new NativeCeraWallet() && result.Changed.Sum(value => value.Count) == goods.Count,
                $"profession {job} delivers real PVF cash-shop item and debits its real price");
            var receipt = ReadReceipt(path, account.Id, "purchase");
            Check(receipt.Checkout is { Version: 1 } checkout && checkout.Before.Gold == Math.Max(100000, goods.Gold)
                && checkout.After.Gold == result.Loaded.State.Money && checkout.Debited == new NativeCeraAuditAmounts(Gold: goods.Gold)
                && checkout.Lines.Single().Quoted == new NativeCeraAuditAmounts(Gold: goods.Gold),
                $"profession {job} persists the actual gold debit and both balance snapshots");
            int expectedCount = before.State.Items.Where(value => value.ItemId == goods.ItemId).Sum(value => value.Count) + goods.Count;
            var replay = store.BuyCeraItems(account.Id, role.Id, template, archive, Buy(goods.GoodsNo), "purchase");
            Check(replay.Replayed && replay.Changed.Length == 0 && replay.Loaded.State.Items
                    .Where(value => value.ItemId == goods.ItemId).Sum(value => value.Count) == expectedCount,
                $"profession {job} purchase replay cannot deliver or charge twice");
            bool replayMismatch = false;
            try { _ = store.BuyCeraItems(account.Id, role.Id, template, archive, Buy(uint.MaxValue), "purchase"); }
            catch (InvalidDataException) { replayMismatch = true; }
            Check(replayMismatch, $"profession {job} rejects changed cart under a reused reference");
            var credit = new NativeCeraWallet(37, 11, 29);
            Check(store.CreditCeraWallet(account.Id, credit, $"fixture-{job}", "isolated selftest credit") == credit
                && store.CreditCeraWallet(account.Id, credit, $"fixture-{job}", "isolated selftest credit") == credit
                && new LocalStore(path).GetCeraWallet(account.Id) == credit,
                $"profession {job} explicit billing credit is persistent and idempotent");
            if (job == 0)
            {
                VerifyTransactionGuards(store, path, account, role, template, archive, goods);
                VerifyWalletStorage(store, path, account, role, template, archive, Buy(goods.GoodsNo), credit);
                VerifyLegacyReceipt(store, path, account, role, template, archive, Buy(goods.GoodsNo));
                VerifyCheckoutAudit(archive, Path.Combine(directory, "checkout-audit"), template, goods);
            }
            var unknown = store.BuyCeraItems(account.Id, role.Id, template, archive, Buy(uint.MaxValue), "unknown");
            Check(unknown.Lines.Single().Error == 21 && unknown.Wallet == credit,
                $"profession {job} unknown goods do not debit wallet");
            Check(store.Characters(account.Id + 1000000).Count == 0, "fixture account ownership remains isolated");
            Console.WriteLine($"PASS profession-{job} CERA cart goods={goods.GoodsNo} item={goods.ItemId} count={goods.Count} price={goods.Gold}");
        }
    }

    private static NativeCeraReceipt ReadReceipt(string path, int accountId, string reference)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT document FROM native_cera_receipts WHERE account_id=$account AND reference=$ref";
        command.Parameters.AddWithValue("$account", accountId); command.Parameters.AddWithValue("$ref", reference);
        return JsonSerializer.Deserialize<NativeCeraReceipt>((string)command.ExecuteScalar()!)
            ?? throw new InvalidDataException("Missing checkout test receipt.");
    }

    private static void VerifyLegacyReceipt(LocalStore store, string path, LocalAccount account, LocalCharacter role,
        CharacterTemplate template, NativePvfArchive archive, NativeCeraBuyRequest request)
    {
        var receipt = ReadReceipt(path, account.Id, "purchase");
        string legacy = JsonSerializer.Serialize(new NativeCeraReceipt(receipt.Lines, receipt.Changed));
        Check(!legacy.Contains("Checkout", StringComparison.Ordinal), "legacy fixture has no manufactured audit history");
        void Replace(string document)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "UPDATE native_cera_receipts SET document=$document WHERE account_id=$account AND reference='purchase'";
            command.Parameters.AddWithValue("$document", document); command.Parameters.AddWithValue("$account", account.Id);
            Check(command.ExecuteNonQuery() == 1, "replace only the isolated legacy receipt fixture");
        }
        var before = store.LoadCharacter(account.Id, role.Id, template, archive); var wallet = store.GetCeraWallet(account.Id);
        var checkout = receipt.Checkout!;
        var oversizedDebit = checkout.Lines[0].Debited with { Gold = int.MaxValue };
        var oversizedAfter = checkout.Lines[0].After with { Gold = int.MaxValue };
        var overflowingLine = checkout.Lines[0] with { Debited = oversizedDebit, Quoted = oversizedDebit, After = oversizedAfter };
        var malformedReceipts = new[]
        {
            "{",
            JsonSerializer.Serialize(new NativeCeraReceipt([null!], receipt.Changed)),
            JsonSerializer.Serialize(new NativeCeraReceipt([receipt.Lines[0] with { Outputs = null! }], receipt.Changed)),
            JsonSerializer.Serialize(new NativeCeraReceipt([receipt.Lines[0] with { GoodsNo = uint.MaxValue }], receipt.Changed)),
            JsonSerializer.Serialize(receipt with { Checkout = checkout with { CreatedUtc = checkout.CreatedUtc + 1 } }),
            JsonSerializer.Serialize(receipt with { Checkout = checkout with { Lines = [overflowingLine] } })
        };
        foreach (string malformed in malformedReceipts)
        {
            Replace(malformed);
            bool rejected = false;
            try { _ = store.BuyCeraItems(account.Id, role.Id, template, archive, request, "purchase"); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && store.GetCeraWallet(account.Id) == wallet
                && JsonSerializer.Serialize(store.LoadCharacter(account.Id, role.Id, template, archive).State) == JsonSerializer.Serialize(before.State),
                "reject a malformed replay without applying another checkout");
        }
        Replace(legacy);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "DELETE FROM native_cera_ledger WHERE reference=$ref";
            command.Parameters.AddWithValue("$ref", $"purchase:{account.Id}:purchase");
            Check(command.ExecuteNonQuery() == 1, "prepare a legacy receipt without a matching journal row");
        }
        var replay = store.BuyCeraItems(account.Id, role.Id, template, archive, request, "purchase");
        Check(replay.Replayed && replay.Changed.Length == 0 && replay.Wallet == wallet
            && JsonSerializer.Serialize(replay.Loaded.State) == JsonSerializer.Serialize(before.State)
            && ReadReceipt(path, account.Id, "purchase").Checkout == null,
            "legacy committed receipt replays without repricing, redelivery or invented prior balances");
    }

    private static void VerifyCheckoutAudit(NativePvfArchive source, string directory,
        CharacterTemplate template, NativeCeraGoods originalGoods)
    {
        Directory.CreateDirectory(directory); string fixture = Path.Combine(directory, "checkout-prices.pvf");
        const string resource = "etc/newcashshop.etc";
        var tokens = source.Tokens(resource);
        uint mileageGoods = checked(NativeCeraCatalog.For(source).Goods.Keys.Max() + 1);
        using (var script = new MemoryStream())
        {
            using var writer = new BinaryWriter(script, Encoding.UTF8, true);
            writer.Write((byte)0xB0); writer.Write((byte)0xD0);
            void Tag(string value) { writer.Write((byte)5); writer.Write(tokens.First(token => token.Type == 5 && token.Text == value).Raw); }
            void Int(int value) { writer.Write((byte)2); writer.Write(value); }
            void Name() { writer.Write((byte)7); writer.Write(tokens.First(token => token.Type == 7).Raw); }
            // Only fixture prices change; the actual item prototype and
            // delivery owner remain the same as the successful base purchase.
            Tag("[item]"); Int(checked((int)originalGoods.GoodsNo)); Int(originalGoods.ItemId); Int(originalGoods.Count);
            Int(17); Int(19); Int(23); Name(); Int(0); Int(0); Tag("[/item]");
            Tag("[mileage item]"); Int(checked((int)mileageGoods)); Int(2); Int(originalGoods.ItemId); Int(1);
            Int(29); Name(); Int(0); Tag("[/mileage item]");
            NativePvfFixture.Write(source, fixture, new Dictionary<string, byte[]> { [resource] = script.ToArray() });
        }
        using var archive = new NativePvfArchive(fixture);
        string path = Path.Combine(directory, "native85.db"); var store = new LocalStore(path);
        var account = store.Login("checkout-audit", 20, 1);
        Check(store.Create(account, Encoding.ASCII.GetBytes("CheckoutAudit"), template) == 0, "create isolated checkout-audit owner");
        var role = store.Characters(account.Id).Single(); var initial = store.LoadCharacter(account.Id, role.Id, template, archive);
        SetState(path, role.Id, initial.State with { Money = 1000, WinPoints = 1000 });
        var funded = store.CreditCeraWallet(account.Id, new(200, 200, 200), "audit-funding", "isolated checkout audit");
        NativeCeraBuyRequest Cart(ushort mode) => new(mode, 0, [],
            [new(0, 0, originalGoods.GoodsNo, [], []), new(0, 0, mileageGoods, [], []), new(0, 0, uint.MaxValue, [], [])]);
        var first = store.BuyCeraItems(account.Id, role.Id, template, archive, Cart(0), "cash-mode");
        Check(first.Lines.Count(line => line.Error == 0) == 2 && first.Lines[2].Error != 0
            && first.Loaded.State.Money == 983 && first.Loaded.State.WinPoints == 981
            && first.Wallet == (funded with { Cera = 177, Mileage = 171 }),
            "checkout fixture actually debits gold, win points, CERA and mileage with a failed cart line");
        var firstReceipt = ReadReceipt(path, account.Id, "cash-mode"); var firstAudit = firstReceipt.Checkout!;
        Check(firstAudit.Before == new NativeCeraAuditAmounts(1000, initial.State.Coins, 1000, 200, 200, 200)
            && firstAudit.After == new NativeCeraAuditAmounts(983, initial.State.Coins, 981, 177, 171, 200)
            && firstAudit.Debited == new NativeCeraAuditAmounts(Gold: 17, WinPoints: 19, Cera: 23, Mileage: 29)
            && firstAudit.Credited == new NativeCeraAuditAmounts()
            && firstAudit.Lines[0].Quantity == originalGoods.Count && firstAudit.Lines[0].ItemId == originalGoods.ItemId
            && firstAudit.Lines[1].Debited == new NativeCeraAuditAmounts(Mileage: 29)
            && firstAudit.Lines[2] is { Quoted: null, ItemId: 0, Quantity: 0 }
            && firstAudit.Lines[2].Before == firstAudit.Lines[2].After,
            "audit persists actual prices, every currency, consecutive balance snapshots and zero-debit failed lines");
        Check(ReadLedgerDelta(path, $"purchase:{account.Id}:cash-mode") == new NativeCeraWallet(-23, -29, 0),
            "committed wallet journal agrees with the persisted checkout debit snapshot");
        var second = store.BuyCeraItems(account.Id, role.Id, template, archive, Cart(1), "point-mode");
        var secondAudit = ReadReceipt(path, account.Id, "point-mode").Checkout!;
        Check(second.Loaded.State.Money == 966 && second.Loaded.State.WinPoints == 962
            && second.Wallet == new NativeCeraWallet(177, 142, 177)
            && secondAudit.Before == firstAudit.After
            && secondAudit.Debited == new NativeCeraAuditAmounts(Gold: 17, WinPoints: 19, Mileage: 29, CeraPoint: 23)
            && ReadLedgerDelta(path, $"purchase:{account.Id}:point-mode") == new NativeCeraWallet(0, -29, -23),
            "alternate wallet debit is recorded as CERA points with no CERA debit");
        string immutable = JsonSerializer.Serialize(firstReceipt);
        var replay = store.BuyCeraItems(account.Id, role.Id, template, source, Cart(0), "cash-mode");
        Check(replay.Replayed && replay.Wallet == second.Wallet && replay.Changed.Length == 0
            && JsonSerializer.Serialize(ReadReceipt(path, account.Id, "cash-mode")) == immutable,
            "replay under different configuration retains original charges and returns current balances");
        string beforeRollback = JsonSerializer.Serialize(replay.Loaded.State);
        VerifyPurchaseLedgerReplay(store, path, account, role, template, source, Cart(0), firstAudit,
            second.Wallet, beforeRollback, immutable);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "CREATE TRIGGER cera_audit_fail_receipt BEFORE INSERT ON native_cera_receipts WHEN NEW.reference='audit-rollback' BEGIN SELECT RAISE(ABORT,'isolated audit rollback'); END;";
            command.ExecuteNonQuery();
        }
        bool rolledBack = false;
        try { _ = store.BuyCeraItems(account.Id, role.Id, template, archive, Cart(1), "audit-rollback"); }
        catch (SqliteException) { rolledBack = true; }
        finally
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
            using var command = db.CreateCommand(); command.CommandText = "DROP TRIGGER cera_audit_fail_receipt"; command.ExecuteNonQuery();
        }
        Check(rolledBack && store.GetCeraWallet(account.Id) == second.Wallet
            && JsonSerializer.Serialize(store.LoadCharacter(account.Id, role.Id, template, archive).State) == beforeRollback
            && CountRows(path, "native_cera_receipts", "audit-rollback") == 0
            && CountRows(path, "native_cera_ledger", $"purchase:{account.Id}:audit-rollback") == 0,
            "failed final audit persistence rolls back all debit currencies, inventory, ledger and snapshot");
        var committed = store.LoadCharacter(account.Id, role.Id, template, archive).State;
        var incompatible = new WorldItem("main", 9, originalGoods.ItemId, 1, 0);
        SetState(path, role.Id, committed with { Items = [.. committed.Items, incompatible] });
        var conflict = store.BuyCeraItems(account.Id, role.Id, template, archive, Cart(0), "checkout-kind-conflict");
        var conflictAudit = ReadReceipt(path, account.Id, "checkout-kind-conflict").Checkout!;
        Check(conflict.Lines[0].Error == 17 && conflict.Lines[1].Error == 17
            && conflict.Loaded.State.Items.Contains(incompatible) && conflict.Changed.Length == 0
            && conflict.Wallet == second.Wallet && conflictAudit.Debited == new NativeCeraAuditAmounts(),
            "checkout rejects an item kind conflict as an audited line failure without taking payment");
        VerifyBonusEligibility(archive, Path.Combine(directory, "bonus-eligibility"), template,
            originalGoods.GoodsNo, mileageGoods, originalGoods.ItemId);
        VerifyActivityWindows(archive, Path.Combine(directory, "activity-windows"), template, originalGoods.GoodsNo, mileageGoods);
    }

    private static void VerifyBonusEligibility(NativePvfArchive source, string directory,
        CharacterTemplate template, uint ceraGoods, uint mileageGoods, int rewardItem)
    {
        const string shop = "etc/newcashshop.etc";
        const int ceraPrice = 23;
        Directory.CreateDirectory(directory);
        NativePvfArchive BonusArchive(string name, int threshold)
        {
            var replacements = new Dictionary<string, byte[]>();
            // This price fixture ends at a complete token and has no bonus
            // section. The existing helper supplies or appends its string ID.
            NativePvfFixture.AppendIntegerSetting(source, replacements, shop, "[bonus item info]", threshold);
            using var script = new MemoryStream();
            script.Write(replacements[shop]);
            using var writer = new BinaryWriter(script);
            foreach (int field in new[] { threshold, 1, rewardItem, 1, 1000 })
            {
                writer.Write((byte)2);
                writer.Write(field);
            }
            replacements[shop] = script.ToArray();
            string fixture = Path.Combine(directory, name + ".pvf");
            NativePvfFixture.Write(source, fixture, replacements);
            return new NativePvfArchive(fixture);
        }
        using var positive = BonusArchive("positive", ceraPrice * 2);
        using var zero = BonusArchive("zero", 0);
        string path = Path.Combine(directory, "native85.db");
        var store = new LocalStore(path);
        var account = store.Login("cera-bonus-checkout", 20, 1);
        Check(store.Create(account, "CeraBonusCheckout"u8.ToArray(), template) == 0, "create bonus eligibility owner");
        var role = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, role.Id, template, source);
        SetState(path, role.Id, initial.State with { Money = 1000, WinPoints = 1000 });
        store.CreditCeraWallet(account.Id, new(ceraPrice * 2 - 1, 100, 100), "bonus-funding", "isolated bonus eligibility");
        var product = new NativeCeraCartItem(0, 0, ceraGoods, [], []);
        var cash = new NativeCeraBuyRequest(0, 0, [], [product, product]);
        var points = new NativeCeraBuyRequest(1, 0, [], [product]);
        var mileage = new NativeCeraBuyRequest(0, 0, [], [new(0, 0, mileageGoods, [], [])]);
        NativeCeraPurchaseResult Buy(NativePvfArchive archive, NativeCeraBuyRequest cart, string reference) =>
            store.BuyCeraItems(account.Id, role.Id, template, archive, cart, reference);

        var limitedByWallet = Buy(positive, cash, "wallet-bound");
        var receipt = ReadReceipt(path, account.Id, "wallet-bound");
        Check(limitedByWallet.Lines.Select(line => line.Error).SequenceEqual(new ushort[] { 0, 11 })
            && limitedByWallet.Wallet.Cera == ceraPrice - 1
            && receipt.Checkout is { } audit && audit.Debited.Cera == ceraPrice && audit.PvfHash == positive.ContentHash,
            "balance below the first bonus interval permits the affordable line and records its actual CERA debit");
        store.CreditCeraWallet(account.Id, new(ceraPrice + 1), "bonus-top-up", "isolated inclusive boundary");
        var beforeOverlap = store.LoadCharacter(account.Id, role.Id, template, positive);
        var overlap = Buy(positive, cash, "possible-bonus");
        Check(overlap.Lines.All(line => line.Error == 17) && overlap.Changed.Length == 0
            && JsonSerializer.Serialize(overlap.Loaded.State) == JsonSerializer.Serialize(beforeOverlap.State)
            && overlap.Wallet.Cera == ceraPrice * 2
            && ReadReceipt(path, account.Id, "possible-bonus").Checkout?.Debited == new NativeCeraAuditAmounts(),
            "a bonus threshold at the sum of both quotes rejects the cart before taking payment");

        var pointPurchase = Buy(positive, points, "points-outside-range");
        var mileagePurchase = Buy(positive, mileage, "zero-cera-outside-range");
        Check(pointPurchase.Lines.Single().Error == 0 && pointPurchase.Wallet.CeraPoint == 100 - ceraPrice
            && mileagePurchase.Lines.Single().Error == 0 && mileagePurchase.Wallet.Mileage == 71
            && mileagePurchase.Wallet.Cera == ceraPrice * 2,
            "points and mileage purchases can complete when zero is outside the bonus window");
        var zeroPoints = Buy(zero, points, "points-within-zero-range");
        var zeroMileage = Buy(zero, mileage, "zero-cera-within-zero-range");
        Check(zeroPoints.Lines.Single().Error == 17 && zeroMileage.Lines.Single().Error == 17
            && zeroPoints.Wallet == mileagePurchase.Wallet && zeroMileage.Wallet == mileagePurchase.Wallet
            && zeroPoints.Changed.Length == 0 && zeroMileage.Changed.Length == 0,
            "an inclusive zero threshold can affect a points or zero-CERA purchase");

        var replay = Buy(zero, cash, "wallet-bound");
        Check(replay.Replayed && replay.Changed.Length == 0 && replay.Wallet == mileagePurchase.Wallet
            && replay.Lines.Select(line => line.Error).SequenceEqual(limitedByWallet.Lines.Select(line => line.Error))
            && JsonSerializer.Serialize(ReadReceipt(path, account.Id, "wallet-bound")) == JsonSerializer.Serialize(receipt),
            "replay returns the historical result after changing bonus eligibility without a second debit");
        Console.WriteLine("PASS CERA: checkout applies the configured bonus bounds to possible cash spend and preserves prior receipts");
    }

    private static void VerifyPurchaseLedgerReplay(LocalStore store, string path, LocalAccount account,
        LocalCharacter role, CharacterTemplate template, NativePvfArchive archive, NativeCeraBuyRequest request,
        NativeCeraCheckoutSnapshot checkout, NativeCeraWallet currentWallet, string currentState, string receiptJson)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        string reference = $"purchase:{account.Id}:{checkout.Reference}";
        string archivedReference = reference + ":fixture";
        int otherAccount = store.Login("isolated-checkout-ledger-other", 20, 1).Id;
        (string Column, object Old, object Mismatch)[] fixtures =
        [
            ("cera_delta", (long)checkout.After.Cera - checkout.Before.Cera, 0L),
            ("mileage_delta", (long)checkout.After.Mileage - checkout.Before.Mileage, -29.5),
            ("account_id", (long)account.Id, (long)otherAccount),
            ("created_utc", checkout.CreatedUtc, checkout.CreatedUtc + 1),
            ("reference", reference, archivedReference)
        ];
        foreach (var (column, old, mismatch) in fixtures)
        {
            using var update = db.CreateCommand();
            update.CommandText = $"UPDATE native_cera_ledger SET {column}=$value WHERE reference=$ref";
            var value = update.Parameters.AddWithValue("$value", mismatch);
            var key = update.Parameters.AddWithValue("$ref", reference);
            Check(update.ExecuteNonQuery() == 1, "alter one field in the isolated checkout ledger fixture");
            if (column == "reference") key.Value = archivedReference;
            bool rejected = false;
            try { _ = store.BuyCeraItems(account.Id, role.Id, template, archive, request, checkout.Reference); }
            catch (InvalidDataException error) { rejected = error.Message.Contains("ledger", StringComparison.Ordinal); }
            using var read = db.CreateCommand();
            read.CommandText = $"SELECT {column} FROM native_cera_ledger WHERE reference=$ref";
            read.Parameters.AddWithValue("$ref", key.Value);
            Check(rejected && Equals(read.ExecuteScalar(), mismatch)
                && store.GetCeraWallet(account.Id) == currentWallet
                && JsonSerializer.Serialize(store.LoadCharacter(account.Id, role.Id, template, archive).State) == currentState
                && JsonSerializer.Serialize(ReadReceipt(path, account.Id, checkout.Reference)) == receiptJson,
                "a versioned receipt rejects a missing or inconsistent journal without changing stored checkout data");
            value.Value = old;
            Check(update.ExecuteNonQuery() == 1, "restore the original checkout ledger fixture");
        }
        var restored = store.BuyCeraItems(account.Id, role.Id, template, archive, request, checkout.Reference);
        Check(restored.Replayed && restored.Changed.Length == 0 && restored.Wallet == currentWallet,
            "restoring the journal makes the same receipt replay without a second debit or delivery");
        Console.WriteLine("PASS checkout: versioned replay reconciles its original journal and preserves mismatched records");
    }

    private static void VerifyActivityWindows(NativePvfArchive source, string directory,
        CharacterTemplate template, uint goodsNo, uint characterGoods)
    {
        Directory.CreateDirectory(directory);
        var start = new DateTimeOffset(2032, 1, 1, 0, 0, 0, TimeSpan.FromHours(8));
        var end = start.AddDays(1); var nextStart = start.AddDays(3);
        const string restriction = "etc/newcashshop_restrict.etc", shop = "etc/newcashshop.etc";
        var restrictionTokens = source.Tokens(restriction);
        byte[] Rules(DateTimeOffset begin, DateTimeOffset finish, int limit, int interval = 0, bool accountScope = true)
        {
            using var script = new MemoryStream(); using var writer = new BinaryWriter(script, Encoding.UTF8, true);
            writer.Write((byte)0xB0); writer.Write((byte)0xD0);
            void Tag(string value) { writer.Write((byte)5); writer.Write(restrictionTokens.First(token => token.Type == 5 && token.Text == value).Raw); }
            void Int(int value) { writer.Write((byte)2); writer.Write(value); }
            void Row(uint id, int maximum, int days)
            {
                Int(checked((int)id)); Int(maximum); Int(days);
                foreach (var value in new[] { begin, finish }) { Int(value.Year); Int(value.Month); Int(value.Day); Int(value.Hour); }
                Int(50000);
            }
            Tag("[account restrict]");
            if (accountScope) Row(goodsNo, limit, interval);
            Tag("[/account restrict]");
            Tag("[character restrict]");
            if (!accountScope) Row(goodsNo, limit, interval);
            Row(characterGoods, 1, 0);
            Tag("[/character restrict]");
            return script.ToArray();
        }
        string originalPath = Path.Combine(directory, "window-original.pvf"), changedPath = Path.Combine(directory, "window-repriced.pvf"),
            renewedPath = Path.Combine(directory, "window-renewed.pvf");
        NativePvfFixture.Write(source, originalPath, new Dictionary<string, byte[]> { [restriction] = Rules(start, end, 2) });
        NativePvfFixture.Write(source, changedPath, new Dictionary<string, byte[]>
        {
            [restriction] = Rules(start, end.AddDays(1), 3),
            [shop] = NativePvfFixture.ChangeAfter(source, shop, "[item]", 4, 31)
        });
        NativePvfFixture.Write(source, renewedPath, new Dictionary<string, byte[]> { [restriction] = Rules(nextStart, nextStart.AddDays(1), 2) });
        using var original = new NativePvfArchive(originalPath); using var changed = new NativePvfArchive(changedPath);
        using var renewed = new NativePvfArchive(renewedPath);
        string path = Path.Combine(directory, "native85.db"); var store = new LocalStore(path);
        (LocalAccount Account, LocalCharacter Character) Owner(string login, string name)
        {
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, Encoding.ASCII.GetBytes(name), template) == 0, "create isolated activity-window owner");
            var role = store.Characters(account.Id).Single(); var loaded = store.LoadCharacter(account.Id, role.Id, template, original);
            SetState(path, role.Id, loaded.State with { Money = 1000, WinPoints = 1000 });
            _ = store.CreditCeraWallet(account.Id, new(1000, 1000, 1000), login, "isolated window funding");
            return (account, role);
        }
        var main = Owner("activity-window", "ActivityWindow");
        NativeCeraBuyRequest Request(uint product) => new(0, 0, [], [new(0, 0, product, [], [])]);
        NativeCeraPurchaseResult Buy((LocalAccount Account, LocalCharacter Character) owner, NativePvfArchive archive,
            string reference, DateTimeOffset now, uint? product = null, int? reset = null) => store.BuyCeraItems(owner.Account.Id, owner.Character.Id,
                template, archive, Request(product ?? goodsNo), reference, now.ToUniversalTime(), reset);
        var beforeStart = Buy(main, original, "before-start", start.AddSeconds(-1));
        Check(beforeStart.Lines.Single().Error == 113 && beforeStart.Loaded.State.Money == 1000
            && LimitValue(path, "native_cera_limit_windows", "account", main.Account.Id, goodsNo, start.ToUnixTimeSeconds()) == null,
            "future activity denies checkout without allocating a window or debiting balances");
        var atStart = Buy(main, original, "at-start", start);
        Check(atStart.Lines.Single().Error == 0 && atStart.Loaded.State.Money == 983
            && LimitValue(path, "native_cera_limit_windows", "account", main.Account.Id, goodsNo, start.ToUnixTimeSeconds()) == 1,
            "Taiwan UTC+8 activity start is inclusive even when checkout time is supplied in UTC");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                SELECT ledger.created_utc, receipt.created_utc FROM native_cera_ledger ledger
                JOIN native_cera_receipts receipt ON receipt.account_id=ledger.account_id
                WHERE ledger.reference=$ledger AND receipt.reference='at-start'
                """;
            command.Parameters.AddWithValue("$ledger", $"purchase:{main.Account.Id}:at-start");
            using var row = command.ExecuteReader();
            Check(row.Read() && row.GetInt64(0) == start.ToUnixTimeSeconds() && row.GetInt64(1) == row.GetInt64(0)
                && ReadReceipt(path, main.Account.Id, "at-start").Checkout?.CreatedUtc == row.GetInt64(0),
                "limit evaluation, receipt and ledger share the same checkout timestamp");
        }
        var atEnd = Buy(main, original, "at-end", end);
        Check(atEnd.Lines.Single().Error == 0 && atEnd.Loaded.State.Money == 966
            && LimitValue(path, "native_cera_limit_windows", "account", main.Account.Id, goodsNo, start.ToUnixTimeSeconds()) == 2,
            "activity end instant is inclusive and consumes the original window count");
        var afterEnd = Buy(main, original, "after-end", end.AddSeconds(1));
        Check(afterEnd.Lines.Single().Error == 113 && afterEnd.Wallet == atEnd.Wallet
            && JsonSerializer.Serialize(afterEnd.Loaded.State) == JsonSerializer.Serialize(atEnd.Loaded.State)
            && LimitValue(path, "native_cera_limit_windows", "account", main.Account.Id, goodsNo, start.ToUnixTimeSeconds()) == 2,
            "expired checkout leaves balances and activity-window storage unchanged");
        var repriced = Buy(main, changed, "same-start-repriced", end.AddHours(1));
        var exhausted = Buy(main, changed, "same-start-exhausted", end.AddHours(1));
        Check(original.ContentHash != changed.ContentHash && repriced.Lines.Single().Error == 0
            && repriced.Loaded.State.Money == 935 && exhausted.Lines.Single().Error == 113
            && exhausted.Wallet == repriced.Wallet
            && LimitValue(path, "native_cera_limit_windows", "account", main.Account.Id, goodsNo, start.ToUnixTimeSeconds()) == 3
            && WindowRowCount(path, "account", main.Account.Id, goodsNo) == 1,
            "same-begin price, end and allowance updates preserve the accumulated count in one storage row");
        var oldReplay = Buy(main, changed, "at-start", end.AddHours(1));
        Check(oldReplay.Replayed && oldReplay.Wallet == repriced.Wallet
            && WindowRowCount(path, "account", main.Account.Id, goodsNo) == 1
            && LimitValue(path, "native_cera_limit_windows", "account", main.Account.Id, goodsNo, start.ToUnixTimeSeconds()) == 3,
            "receipt replay under updated activity configuration does not increment its limit counter");
        var next = Buy(main, renewed, "new-start", nextStart);
        Check(next.Lines.Single().Error == 0 && next.Loaded.State.Money == 918
            && next.Wallet == (repriced.Wallet with { Cera = repriced.Wallet.Cera - 23 })
            && WindowRowCount(path, "account", main.Account.Id, goodsNo) == 2
            && LimitValue(path, "native_cera_limit_windows", "account", main.Account.Id, goodsNo, start.ToUnixTimeSeconds()) == 3
            && LimitValue(path, "native_cera_limit_windows", "account", main.Account.Id, goodsNo, nextStart.ToUnixTimeSeconds()) == 1,
            "new activity begin allocates a fresh counter while retaining old history and current wallet balances");

        var legacy = Owner("activity-legacy", "ActivityLegacy");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO native_cera_limits(scope,owner_id,goods_no,count) VALUES('account',$owner,$goods,1)";
            command.Parameters.AddWithValue("$owner", legacy.Account.Id); command.Parameters.AddWithValue("$goods", goodsNo); command.ExecuteNonQuery();
            command.CommandText = "CREATE TRIGGER cera_window_fail_receipt BEFORE INSERT ON native_cera_receipts WHEN NEW.reference='legacy-window-rollback' BEGIN SELECT RAISE(ABORT,'isolated window rollback'); END;";
            command.Parameters.Clear(); command.ExecuteNonQuery();
        }
        var legacyBefore = Buy(legacy, original, "legacy-future", start.AddSeconds(-1));
        var legacyExpired = Buy(legacy, original, "legacy-expired", end.AddSeconds(1));
        Check(legacyBefore.Lines.Single().Error == 113
            && legacyExpired.Lines.Single().Error == 113 && legacyExpired.Wallet == legacyBefore.Wallet
            && WindowRowCount(path, "account", legacy.Account.Id, goodsNo) == 0
            && LimitValue(path, "native_cera_legacy_limit_binding", "account", legacy.Account.Id, goodsNo) == null,
            "future and expired activity cannot debit or bind legacy counts even when unused allowance remains");
        SetState(path, legacy.Character.Id, legacyBefore.Loaded.State with { Money = 0 });
        var legacyUnfunded = Buy(legacy, original, "legacy-unfunded", start);
        Check(legacyUnfunded.Lines.Single().Error == 10 && legacyUnfunded.Loaded.State.Money == 0
            && CountRows(path, "native_cera_receipts", "legacy-unfunded") == 1
            && LimitValue(path, "native_cera_legacy_limit_binding", "account", legacy.Account.Id, goodsNo) == null
            && WindowRowCount(path, "account", legacy.Account.Id, goodsNo) == 0,
            "an unaffordable active checkout saves its receipt without binding or incrementing historical usage");
        SetState(path, legacy.Character.Id, legacyBefore.Loaded.State);
        bool rolledBack = false;
        try { _ = Buy(legacy, original, "legacy-window-rollback", start); }
        catch (SqliteException) { rolledBack = true; }
        finally
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
            using var command = db.CreateCommand(); command.CommandText = "DROP TRIGGER cera_window_fail_receipt"; command.ExecuteNonQuery();
        }
        Check(rolledBack && store.GetCeraWallet(legacy.Account.Id) == legacyBefore.Wallet
            && JsonSerializer.Serialize(store.LoadCharacter(legacy.Account.Id, legacy.Character.Id, template, original).State)
                == JsonSerializer.Serialize(legacyBefore.Loaded.State)
            && LimitValue(path, "native_cera_legacy_limit_binding", "account", legacy.Account.Id, goodsNo) == null
            && WindowRowCount(path, "account", legacy.Account.Id, goodsNo) == 0
            && CountRows(path, "native_cera_receipts", "legacy-window-rollback") == 0
            && CountRows(path, "native_cera_ledger", $"purchase:{legacy.Account.Id}:legacy-window-rollback") == 0,
            "late checkout failure rolls back first-active legacy binding, new counter, balances and receipt");
        var legacyFirst = Buy(legacy, original, "legacy-first", start);
        var legacyExhausted = Buy(legacy, original, "legacy-exhausted", start.AddSeconds(1));
        Check(legacyFirst.Lines.Single().Error == 0 && legacyExhausted.Lines.Single().Error == 113
            && LimitValue(path, "native_cera_legacy_limit_binding", "account", legacy.Account.Id, goodsNo) == start.ToUnixTimeSeconds()
            && LimitValue(path, "native_cera_limit_windows", "account", legacy.Account.Id, goodsNo, start.ToUnixTimeSeconds()) == 1
            && LimitValue(path, "native_cera_limits", "account", legacy.Account.Id, goodsNo) == 1,
            "legacy count binds once to the first committed active window and remains separate from new purchases");
        var legacyNext = Buy(legacy, renewed, "legacy-new-first", nextStart);
        var legacyNextSecond = Buy(legacy, renewed, "legacy-new-second", nextStart.AddSeconds(1));
        var legacyNextThird = Buy(legacy, renewed, "legacy-new-exhausted", nextStart.AddSeconds(2));
        Check(legacyNext.Lines.Single().Error == 0 && legacyNextSecond.Lines.Single().Error == 0 && legacyNextThird.Lines.Single().Error == 113
            && LimitValue(path, "native_cera_legacy_limit_binding", "account", legacy.Account.Id, goodsNo) == start.ToUnixTimeSeconds()
            && LimitValue(path, "native_cera_limit_windows", "account", legacy.Account.Id, goodsNo, nextStart.ToUnixTimeSeconds()) == 2,
            "renewed activity gets its complete allowance without reapplying the bound legacy count");
        var exhaustedLegacy = Owner("activity-exhausted-legacy", "ExhaustedLegacy");
        RunSql($"INSERT INTO native_cera_limits(scope,owner_id,goods_no,count) VALUES('account',{exhaustedLegacy.Account.Id},{goodsNo},2)");
        var exhaustedFirst = Buy(exhaustedLegacy, original, "legacy-exact-cap", start);
        Check(exhaustedFirst.Lines.Single().Error == 113 && exhaustedFirst.Loaded.State.Money == 1000
            && LimitValue(path, "native_cera_legacy_limit_binding", "account", exhaustedLegacy.Account.Id, goodsNo) == start.ToUnixTimeSeconds()
            && WindowRowCount(path, "account", exhaustedLegacy.Account.Id, goodsNo) == 0,
            "historical usage consuming the whole allowance is bound to the current activity without a new purchase");
        var exhaustedNext = Buy(exhaustedLegacy, renewed, "exhausted-history-renewed", nextStart);
        var exhaustedNextSecond = Buy(exhaustedLegacy, renewed, "exhausted-history-renewed-second", nextStart);
        var exhaustedNextThird = Buy(exhaustedLegacy, renewed, "exhausted-history-renewed-third", nextStart);
        Check(exhaustedNext.Lines.Single().Error == 0 && exhaustedNextSecond.Lines.Single().Error == 0
            && exhaustedNextThird.Lines.Single().Error == 113
            && LimitValue(path, "native_cera_legacy_limit_binding", "account", exhaustedLegacy.Account.Id, goodsNo) == start.ToUnixTimeSeconds()
            && LimitValue(path, "native_cera_limit_windows", "account", exhaustedLegacy.Account.Id, goodsNo, nextStart.ToUnixTimeSeconds()) == 2,
            "exhausted history leaves the renewed activity its full allowance");
        var characterFirst = Buy(main, original, "character-limit-first", start, characterGoods);
        var characterAgain = Buy(main, original, "character-limit-exhausted", start, characterGoods);
        Check(characterFirst.Lines.Single().Error == 0 && characterAgain.Lines.Single().Error == 113
            && LimitValue(path, "native_cera_limit_windows", "character", main.Character.Id, characterGoods, start.ToUnixTimeSeconds()) == 1,
            "character-scoped configuration records its counter under the character owner");

        // Exercise the same item and storage through real archive generations.
        var begins = start.AddDays(10).AddHours(18);
        var ends = begins.AddDays(5);
        var resetAt = begins.Date.AddDays(2).AddHours(6);
        var firstReset = new DateTimeOffset(resetAt, begins.Offset);
        NativePvfArchive Variant(string name, DateTimeOffset opening, DateTimeOffset closing,
            int days, int cap = 1, bool accountScope = true, uint? price = null)
        {
            string fixture = Path.Combine(directory, name + ".pvf");
            var scripts = new Dictionary<string, byte[]> { [restriction] = Rules(opening, closing, cap, days, accountScope) };
            if (price is { } value) scripts[shop] = NativePvfFixture.ChangeAfter(source, shop, "[item]", 4, value);
            NativePvfFixture.Write(source, fixture, scripts);
            return new NativePvfArchive(fixture);
        }
        using var recurring = Variant("recurring", begins, ends, 2);
        using var repricedRecurring = Variant("recurring-repriced", begins, ends.AddDays(1), 2, 2, price: 31);
        using var whole = Variant("recurring-to-whole", begins, ends, 0);
        using var shorter = Variant("recurring-to-shorter", begins, ends, 1);
        using var characterScope = Variant("recurring-to-character", begins, ends, 2, accountScope: false);

        void RunSql(string sql)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
            using var command = db.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
        }
        long Rows(string table, DateTimeOffset activity)
        {
            if (table is not ("native_cera_limit_schedules" or "native_cera_recurring_limit_windows"))
                throw new ArgumentException("Unexpected recurring-limit fixture table.");
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
            using var command = db.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM {table} WHERE goods_no=$goods AND activity_begin_utc=$begin";
            command.Parameters.AddWithValue("$goods", goodsNo);
            command.Parameters.AddWithValue("$begin", activity.ToUnixTimeSeconds());
            return (long)command.ExecuteScalar()!;
        }
        Check(Buy(main, recurring, "recurring-no-reset-hour", begins).Lines.Single().Error == 113
            && Buy(main, recurring, "recurring-future", begins.AddSeconds(-1), reset: 6).Lines.Single().Error == 113
            && Rows("native_cera_limit_schedules", begins) == 0,
            "recurring rule needs an explicit reset hour and an active event");
        var unfunded = Owner("recurring-unfunded", "RecurringLow");
        var available = store.LoadCharacter(unfunded.Account.Id, unfunded.Character.Id, template, recurring);
        SetState(path, unfunded.Character.Id, available.State with { Money = 0 });
        Check(Buy(unfunded, recurring, "recurring-unfunded", begins, reset: 6).Lines.Single().Error == 10
            && Rows("native_cera_limit_schedules", begins) == 0
            && Rows("native_cera_recurring_limit_windows", begins) == 0,
            "failed delivery eligibility does not allocate a schedule or counter");
        RunSql("CREATE TRIGGER cera_period_fail_receipt BEFORE INSERT ON native_cera_receipts WHEN NEW.reference='recurring-rollback' BEGIN SELECT RAISE(ABORT,'isolated period rollback'); END;");
        bool periodRolledBack = false;
        try { _ = Buy(main, recurring, "recurring-rollback", begins, reset: 6); }
        catch (SqliteException) { periodRolledBack = true; }
        finally { RunSql("DROP TRIGGER cera_period_fail_receipt"); }
        Check(periodRolledBack && Rows("native_cera_limit_schedules", begins) == 0
            && Rows("native_cera_recurring_limit_windows", begins) == 0
            && CountRows(path, "native_cera_ledger", $"purchase:{main.Account.Id}:recurring-rollback") == 0,
            "receipt failure rolls back schedule, period count and debit journal");

        var beforeSkippedWrite = store.LoadCharacter(main.Account.Id, main.Character.Id, template, recurring).State;
        var walletBeforeSkippedWrite = store.GetCeraWallet(main.Account.Id);
        RunSql("CREATE TRIGGER cera_period_skip_receipt BEFORE INSERT ON native_cera_receipts WHEN NEW.reference='recurring-first' BEGIN SELECT RAISE(IGNORE); END;");
        bool skippedWriteRejected = false;
        try { _ = Buy(main, recurring, "recurring-first", begins, reset: 6); }
        catch (InvalidDataException error)
        {
            skippedWriteRejected = error.Message.Contains("purchase receipt write", StringComparison.Ordinal);
        }
        finally { RunSql("DROP TRIGGER cera_period_skip_receipt"); }
        Check(skippedWriteRejected && store.GetCeraWallet(main.Account.Id) == walletBeforeSkippedWrite
            && JsonSerializer.Serialize(store.LoadCharacter(main.Account.Id, main.Character.Id, template, recurring).State)
                == JsonSerializer.Serialize(beforeSkippedWrite)
            && Rows("native_cera_limit_schedules", begins) == 0
            && Rows("native_cera_recurring_limit_windows", begins) == 0
            && CountRows(path, "native_cera_receipts", "recurring-first") == 0
            && CountRows(path, "native_cera_ledger", $"purchase:{main.Account.Id}:recurring-first") == 0,
            "a final receipt insert affecting zero rows rolls back inventory, balances, schedule, counter and journal");
        var first = Buy(main, recurring, "recurring-first", begins, reset: 6);
        Check(first.Lines.Single().Error == 0 && !first.Replayed
            && first.Loaded.State.Money == beforeSkippedWrite.Money - 17
            && first.Wallet == (walletBeforeSkippedWrite with { Cera = walletBeforeSkippedWrite.Cera - 23 })
            && Rows("native_cera_limit_schedules", begins) == 1 && Rows("native_cera_recurring_limit_windows", begins) == 1
            && CountRows(path, "native_cera_receipts", "recurring-first") == 1
            && CountRows(path, "native_cera_ledger", $"purchase:{main.Account.Id}:recurring-first") == 1,
            "after restoring receipt writes the same reference completes exactly one checkout");
        Console.WriteLine("PASS checkout rejects a skipped final receipt write with complete rollback and retries once");
        store = new LocalStore(path);
        Check(first.Lines.Single().Error == 0
            && Buy(main, recurring, "recurring-before-reset", firstReset.AddSeconds(-1), reset: 6).Lines.Single().Error == 113,
            "the opening period starts at the actual opening hour and survives reopening the store");
        var boundary = Buy(main, recurring, "recurring-reset", firstReset, reset: 6);
        var old = Buy(main, repricedRecurring, "recurring-first", firstReset, reset: 6);
        var reprice = Buy(main, repricedRecurring, "recurring-reprice", firstReset, reset: 6);
        Check(boundary.Lines.Single().Error == 0 && old.Replayed && old.Changed.Length == 0
            && reprice.Lines.Single().Error == 0 && reprice.Loaded.State.Money == boundary.Loaded.State.Money - 31
            && Buy(main, repricedRecurring, "recurring-reprice-limit", firstReset.AddSeconds(1), reset: 6).Lines.Single().Error == 113
            && Rows("native_cera_recurring_limit_windows", begins) == 2,
            "exact boundary resets the allowance, and replay, repricing and cap changes preserve its usage");
        Check(Buy(main, whole, "recurring-becomes-whole", firstReset, reset: 6).Lines.Single().Error == 113
            && Buy(main, shorter, "recurring-changes-cadence", firstReset, reset: 6).Lines.Single().Error == 113
            && Buy(main, characterScope, "recurring-changes-scope", firstReset, reset: 6).Lines.Single().Error == 113
            && Buy(main, recurring, "recurring-changes-hour", firstReset, reset: 7).Lines.Single().Error == 113,
            "incompatible same-activity counter identity changes cannot grant a second allowance");
        Check(Buy(main, recurring, "recurring-before-second-reset", firstReset.AddDays(2).AddSeconds(-1), reset: 6).Lines.Single().Error == 113
            && Buy(main, recurring, "recurring-at-end", ends, reset: 6).Lines.Single().Error == 0
            && Buy(main, recurring, "recurring-after-end", ends.AddSeconds(1), reset: 6).Lines.Single().Error == 113
            && Rows("native_cera_recurring_limit_windows", begins) == 3,
            "multi-day cadence continues after the first reset and still respects the inclusive event end");

        void RejectInvalidLimitStorage((LocalAccount Account, LocalCharacter Character) owner,
            NativePvfArchive archive, string reference, DateTimeOffset now, string diagnostic, int? reset = null)
        {
            var wallet = store.GetCeraWallet(owner.Account.Id);
            string state = JsonSerializer.Serialize(store.LoadCharacter(owner.Account.Id, owner.Character.Id, template, archive).State);
            bool rejected = false;
            try { _ = Buy(owner, archive, reference, now, reset: reset); }
            catch (InvalidDataException error) { rejected = error.Message.Contains(diagnostic, StringComparison.Ordinal); }
            Check(rejected && store.GetCeraWallet(owner.Account.Id) == wallet
                && JsonSerializer.Serialize(store.LoadCharacter(owner.Account.Id, owner.Character.Id, template, archive).State) == state
                && CountRows(path, "native_cera_receipts", reference) == 0
                && CountRows(path, "native_cera_ledger", $"purchase:{owner.Account.Id}:{reference}") == 0,
                "invalid persisted limit identity aborts checkout without updating balances, inventory, or audit records");
        }

        object? Scalar(string sql)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
            using var command = db.CreateCommand(); command.CommandText = sql; return command.ExecuteScalar();
        }

        var identityOwner = Owner("quota-identity", "QuotaIdentity");
        string scheduleKey = $"goods_no={goodsNo} AND activity_begin_utc={begins.ToUnixTimeSeconds()}";
        RunSql($"UPDATE native_cera_limit_schedules SET interval_days=2.5,reset_hour=6.5 WHERE {scheduleKey}");
        RejectInvalidLimitStorage(identityOwner, recurring, "bad-limit-identity", begins, "invalid stored limit schedule", reset: 6);
        Check(Equals(Scalar($"SELECT interval_days FROM native_cera_limit_schedules WHERE {scheduleKey}"), 2.5)
            && Equals(Scalar($"SELECT reset_hour FROM native_cera_limit_schedules WHERE {scheduleKey}"), 6.5)
            && Rows("native_cera_recurring_limit_windows", begins) == 3,
            "a malformed schedule leaves the original fields and unrelated usage unchanged");

        RunSql($"DELETE FROM native_cera_limit_schedules WHERE {scheduleKey}");
        RejectInvalidLimitStorage(identityOwner, whole, "orphan-recurring-usage", begins, "without a stored limit schedule");
        Check(Rows("native_cera_limit_schedules", begins) == 0 && Rows("native_cera_recurring_limit_windows", begins) == 3
            && WindowRowCount(path, "account", identityOwner.Account.Id, goodsNo) == 0,
            "orphaned period usage prevents replacing the missing schedule with a whole-activity rule");
        RunSql($"INSERT INTO native_cera_limit_schedules(scope,goods_no,activity_begin_utc,interval_days,reset_hour) VALUES('account',{goodsNo},{begins.ToUnixTimeSeconds()},2,6)");
        Check(Buy(identityOwner, recurring, "bad-limit-identity", begins, reset: 6).Lines.Single().Error == 0,
            "restoring the committed schedule makes the original checkout reference usable again");

        string legacyBindingKey = $"scope='account' AND owner_id={legacy.Account.Id} AND goods_no={goodsNo}";
        RunSql($"UPDATE native_cera_legacy_limit_binding SET begin_utc='invalid timestamp' WHERE {legacyBindingKey}");
        RejectInvalidLimitStorage(legacy, original, "bad-legacy-binding", start, "invalid historical limit binding");
        RejectInvalidLimitStorage(identityOwner, recurring, "bad-recurring-legacy-binding", begins, "invalid historical limit binding", reset: 6);
        Check(Equals(Scalar($"SELECT begin_utc FROM native_cera_legacy_limit_binding WHERE {legacyBindingKey}"), "invalid timestamp")
            && LimitValue(path, "native_cera_limit_windows", "account", legacy.Account.Id, goodsNo, start.ToUnixTimeSeconds()) == 1,
            "an invalid binding is retained without reassigning or incrementing the migrated account's history");
        RunSql($"UPDATE native_cera_legacy_limit_binding SET begin_utc={start.ToUnixTimeSeconds()} WHERE {legacyBindingKey}");
        Check(Buy(legacy, original, "bad-legacy-binding", start).Lines.Single().Error == 113,
            "the repaired binding preserves the original activity usage");

        // Model a database migrated from the earlier schema with no schedule row.
        RunSql($"DELETE FROM native_cera_limit_schedules WHERE goods_no={goodsNo} AND activity_begin_utc={start.ToUnixTimeSeconds()}");
        using var oldWholeToRecurring = Variant("legacy-to-recurring", start, end, 2);
        using var oldWholeToCharacter = Variant("legacy-to-character", start, end, 0, accountScope: false);
        Check(Buy(unfunded, oldWholeToRecurring, "whole-history-to-recurring", start, reset: 6).Lines.Single().Error == 113
            && Buy(main, oldWholeToCharacter, "whole-history-to-character", start).Lines.Single().Error == 113
            && Rows("native_cera_limit_schedules", start) == 0,
            "historical usage cannot be reassigned to a new period or moved into another owner scope");

        var quotaOwner = Owner("quota-storage", "QuotaStorage");
        const string legacyTable = "native_cera_limits";
        const string wholeTable = "native_cera_limit_windows";
        const string recurringTable = "native_cera_recurring_limit_windows";
        string quotaKey = $"scope='account' AND owner_id={quotaOwner.Account.Id} AND goods_no={goodsNo}";
        string wholeKey = $"{quotaKey} AND begin_utc={start.ToUnixTimeSeconds()}";
        string recurringKey = $"{quotaKey} AND activity_begin_utc={begins.ToUnixTimeSeconds()} AND window_begin_utc={begins.ToUnixTimeSeconds()}";

        void VerifyCorruptCount(string table, string key, object badCount, long restoredCount,
            NativePvfArchive archive, string reference, DateTimeOffset now, string diagnostic, int? reset = null)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
            using var update = db.CreateCommand();
            update.CommandText = $"UPDATE {table} SET count=$count WHERE {key}";
            var count = update.Parameters.AddWithValue("$count", badCount);
            Check(update.ExecuteNonQuery() == 1, "replace one counter in the isolated quota fixture");
            var wallet = store.GetCeraWallet(quotaOwner.Account.Id);
            string state = JsonSerializer.Serialize(store.LoadCharacter(quotaOwner.Account.Id, quotaOwner.Character.Id, template, archive).State);
            long? binding = LimitValue(path, "native_cera_legacy_limit_binding", "account", quotaOwner.Account.Id, goodsNo);
            bool rejected = false;
            try { _ = Buy(quotaOwner, archive, reference, now, reset: reset); }
            catch (InvalidDataException error) { rejected = error.Message.Contains(diagnostic, StringComparison.Ordinal); }
            using var read = db.CreateCommand();
            read.CommandText = $"SELECT count FROM {table} WHERE {key}";
            Check(rejected && Equals(read.ExecuteScalar(), badCount)
                && store.GetCeraWallet(quotaOwner.Account.Id) == wallet
                && JsonSerializer.Serialize(store.LoadCharacter(quotaOwner.Account.Id, quotaOwner.Character.Id, template, archive).State) == state
                && LimitValue(path, "native_cera_legacy_limit_binding", "account", quotaOwner.Account.Id, goodsNo) == binding
                && CountRows(path, "native_cera_receipts", reference) == 0
                && CountRows(path, "native_cera_ledger", $"purchase:{quotaOwner.Account.Id}:{reference}") == 0,
                "malformed quota storage aborts checkout without rewriting balances, binding, counters, or audit data");
            count.Value = restoredCount;
            Check(update.ExecuteNonQuery() == 1, "restore the original integer counter for the retry");
        }

        RunSql($"INSERT INTO {legacyTable}(scope,owner_id,goods_no,count) VALUES('account',{quotaOwner.Account.Id},{goodsNo},0)");
        VerifyCorruptCount(legacyTable, quotaKey, "invalid count", 0, recurring, "bad-incompatible-history", begins,
            "historical limit count", reset: 6);
        VerifyCorruptCount(legacyTable, quotaKey, "invalid count", 0, original, "bad-legacy-count", start, "historical limit count");
        Check(Buy(quotaOwner, original, "bad-legacy-count", start).Lines.Single().Error == 0,
            "a restored historical count allows the same checkout reference to complete");
        VerifyCorruptCount(wholeTable, wholeKey, 0.5, 1, original, "bad-whole-count", start, "whole activity limit count");
        Check(Buy(quotaOwner, original, "bad-whole-count", start).Lines.Single().Error == 0,
            "a restored whole-activity count allows the same checkout reference to complete");
        Check(Buy(quotaOwner, recurring, "quota-storage-period", begins, reset: 6).Lines.Single().Error == 0,
            "create a real recurring count before replacing it");
        RunSql($"UPDATE {recurringTable} SET count={long.MaxValue} WHERE {recurringKey}");
        Check(Buy(quotaOwner, repricedRecurring, "maximum-integer-count", begins, reset: 6).Lines.Single().Error == 113,
            "a full-range nonnegative SQLite integer count is valid exhausted usage");
        VerifyCorruptCount(recurringTable, recurringKey, 1.5, 1, repricedRecurring, "bad-period-count", begins,
            "recurring window limit count", reset: 6);
        Check(Buy(quotaOwner, repricedRecurring, "bad-period-count", begins, reset: 6).Lines.Single().Error == 0,
            "a restored recurring count allows the same checkout reference to complete");

        RunSql($"INSERT INTO native_cera_limits(scope,owner_id,goods_no,count) VALUES('account',{unfunded.Account.Id},{goodsNo},1)");
        var later = begins.AddDays(10);
        using var unbound = Variant("unbound-to-recurring", later, later.AddDays(2), 1);
        Check(Buy(main, unbound, "unbound-to-recurring", later, reset: 6).Lines.Single().Error == 113
            && Rows("native_cera_limit_schedules", later) == 0,
            "an unbound historical count cannot be guessed into a recurring activity");
        Console.WriteLine("PASS checkout recurring periods, migration guards, repricing, replay and rollback");
    }

    private static long? LimitValue(string path, string table, string scope, int owner, uint goods, long? begin = null)
    {
        if (table is not ("native_cera_limits" or "native_cera_limit_windows" or "native_cera_legacy_limit_binding"))
            throw new ArgumentException("Unexpected limit fixture table.");
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT {(table == "native_cera_legacy_limit_binding" ? "begin_utc" : "count")} FROM {table} WHERE scope=$scope AND owner_id=$owner AND goods_no=$goods"
            + (begin.HasValue ? " AND begin_utc=$begin" : "");
        command.Parameters.AddWithValue("$scope", scope); command.Parameters.AddWithValue("$owner", owner); command.Parameters.AddWithValue("$goods", goods);
        if (begin.HasValue) command.Parameters.AddWithValue("$begin", begin.Value);
        object? value = command.ExecuteScalar(); return value is null or DBNull ? null : Convert.ToInt64(value);
    }

    private static long WindowRowCount(string path, string scope, int owner, uint goods)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM native_cera_limit_windows WHERE scope=$scope AND owner_id=$owner AND goods_no=$goods";
        command.Parameters.AddWithValue("$scope", scope); command.Parameters.AddWithValue("$owner", owner); command.Parameters.AddWithValue("$goods", goods);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static NativeCeraWallet ReadLedgerDelta(string path, string reference)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT cera_delta,mileage_delta,cera_point_delta FROM native_cera_ledger WHERE reference=$ref";
        command.Parameters.AddWithValue("$ref", reference); using var row = command.ExecuteReader();
        Check(row.Read(), "isolated checkout ledger row exists");
        return new(row.GetInt32(0), row.GetInt32(1), row.GetInt32(2));
    }

    private static void VerifyTransactionGuards(LocalStore store, string path, LocalAccount account,
        LocalCharacter role, CharacterTemplate template, NativePvfArchive archive, NativeCeraGoods goods)
    {
        var valid = new NativeCeraBuyRequest(0, 0, [], [new(0, 0, goods.GoodsNo, [], [])]);
        var wallet = store.GetCeraWallet(account.Id);
        string state = JsonSerializer.Serialize(store.LoadCharacter(account.Id, role.Id, template, archive).State);
        NativeCeraBuyRequest[] invalid =
        [
            valid with { BuyType = 2 }, valid with { Gift = 2 }, valid with { Gift = 1, BuyType = 1, Receiver = [65] },
            valid with { Receiver = [65] }, valid with { Gift = 1 }, valid with { Receiver = null! },
            valid with { Items = [] }, valid with { Items = null! }, valid with { Items = [null!] },
            valid with { Items = [new(0, 0, goods.GoodsNo, null!, [])] },
            valid with { Items = [new(0, 0, goods.GoodsNo, [], [new(7, 1, 2), new(7, 1, 3)])] }
        ];
        for (int i = 0; i < invalid.Length; i++)
        {
            bool rejected = false;
            try { _ = store.BuyCeraItems(account.Id, role.Id, template, archive, invalid[i], $"invalid-{i}"); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, $"transaction boundary rejects malformed purchase {i} before mutation");
        }
        bool creditMismatch = false;
        try { _ = store.CreditCeraWallet(account.Id, wallet with { Cera = wallet.Cera + 1 }, "fixture-0", "isolated selftest credit"); }
        catch (InvalidDataException) { creditMismatch = true; }
        Check(creditMismatch, "billing reference cannot be reused for a changed credit amount");
        bool overflow = false;
        try { _ = store.CreditCeraWallet(account.Id, new(int.MaxValue), "overflow-fixture", "isolated overflow test"); }
        catch (OverflowException) { overflow = true; }
        Check(overflow && CountRows(path, "native_cera_ledger", "credit:overflow-fixture") == 0,
            "overflow credit leaves no wallet change or ledger entry");
        Check(wallet == store.GetCeraWallet(account.Id)
            && state == JsonSerializer.Serialize(store.LoadCharacter(account.Id, role.Id, template, archive).State),
            "invalid inputs preserve both wallet and owned character state");

        // Force the final durable receipt insert to fail after tentative
        // delivery/debits. The surrounding SQL transaction must undo every write.
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "CREATE TRIGGER cera_test_fail_receipt BEFORE INSERT ON native_cera_receipts WHEN NEW.reference='rollback-fixture' BEGIN SELECT RAISE(ABORT,'isolated receipt failure'); END;";
            command.ExecuteNonQuery();
        }
        bool failedCommit = false;
        try { _ = store.BuyCeraItems(account.Id, role.Id, template, archive, valid, "rollback-fixture"); }
        catch (SqliteException) { failedCommit = true; }
        finally
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
            using var command = db.CreateCommand(); command.CommandText = "DROP TRIGGER cera_test_fail_receipt"; command.ExecuteNonQuery();
        }
        Check(failedCommit && wallet == store.GetCeraWallet(account.Id)
            && state == JsonSerializer.Serialize(store.LoadCharacter(account.Id, role.Id, template, archive).State)
            && CountRows(path, "native_cera_receipts", "rollback-fixture") == 0
            && CountRows(path, "native_cera_ledger", $"purchase:{account.Id}:rollback-fixture") == 0,
            "late receipt failure rolls back inventory, balances, ledger and receipt atomically");
    }

    private static int CountRows(string path, string table, string reference)
    {
        if (table is not ("native_cera_receipts" or "native_cera_ledger")) throw new ArgumentException("Unexpected test table.");
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
        using var command = db.CreateCommand(); command.CommandText = $"SELECT COUNT(*) FROM {table} WHERE reference=$ref";
        command.Parameters.AddWithValue("$ref", reference); return Convert.ToInt32(command.ExecuteScalar());
    }

    private static void VerifyWalletStorage(LocalStore store, string path, LocalAccount account,
        LocalCharacter role, CharacterTemplate template, NativePvfArchive archive, NativeCeraBuyRequest request,
        NativeCeraWallet original)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        const string newReference = "invalid-wallet";
        const string savedCredit = "fixture-0";
        const string creditReason = "isolated selftest credit";
        const string walletRow = "WHERE account_id=$account";
        const string creditRow = "WHERE account_id=$account AND reference='credit:fixture-0'";
        const string purchaseRow = "WHERE account_id=$account AND reference='purchase'";
        string before = JsonSerializer.Serialize(store.LoadCharacter(account.Id, role.Id, template, archive).State);

        void Set(string table, string column, string condition, object value)
        {
            using var command = db.CreateCommand();
            command.CommandText = $"UPDATE {table} SET {column}=$value {condition}";
            command.Parameters.AddWithValue("$value", value);
            command.Parameters.AddWithValue("$account", account.Id);
            Check(command.ExecuteNonQuery() == 1, "replace one field in the isolated billing fixture");
        }

        object? Read(string table, string column, string condition)
        {
            using var command = db.CreateCommand();
            command.CommandText = $"SELECT {column} FROM {table} {condition}";
            command.Parameters.AddWithValue("$account", account.Id);
            return command.ExecuteScalar();
        }

        static bool Rejected(Action operation)
        {
            try { operation(); return false; }
            catch (InvalidDataException) { return true; }
        }

        (string Column, string Delta, int Original, object Invalid)[] fixtures =
        [
            ("cera", "cera_delta", original.Cera, original.Cera + 0.5),
            ("mileage", "mileage_delta", original.Mileage, "invalid amount"),
            ("cera_point", "cera_point_delta", original.CeraPoint, (long)int.MaxValue + 1)
        ];
        foreach (var (column, delta, amount, invalid) in fixtures)
        {
            Set("native_cera_wallet", column, walletRow, invalid);
            Check(Rejected(() => store.GetCeraWallet(account.Id))
                && Rejected(() => store.CreditCeraWallet(account.Id, new(1), newReference, creditReason))
                && Rejected(() => store.BuyCeraItems(account.Id, role.Id, template, archive, request, newReference))
                && Rejected(() => store.BuyCeraItems(account.Id, role.Id, template, archive, request, "purchase"))
                && Equals(Read("native_cera_wallet", column, walletRow), invalid),
                $"wallet readers reject a malformed {column} value without replacing it");
            Set("native_cera_wallet", column, walletRow, amount);

            Set("native_cera_ledger", delta, creditRow, invalid);
            Check(Rejected(() => store.CreditCeraWallet(account.Id, original, savedCredit, creditReason))
                && Equals(Read("native_cera_ledger", delta, creditRow), invalid)
                && store.GetCeraWallet(account.Id) == original,
                $"credit replay rejects a malformed {delta} value without changing the ledger or wallet");
            Set("native_cera_ledger", delta, creditRow, amount);
        }
        byte[] blobReason = Encoding.UTF8.GetBytes(creditReason);
        Set("native_cera_ledger", "reason", creditRow, blobReason);
        Check(Rejected(() => store.CreditCeraWallet(account.Id, original, savedCredit, creditReason))
            && Read("native_cera_ledger", "reason", creditRow) is byte[] savedReason && savedReason.SequenceEqual(blobReason)
            && store.GetCeraWallet(account.Id) == original
            && CountRows(path, "native_cera_ledger", $"credit:{savedCredit}") == 1,
            "credit replay rejects the exact reason bytes stored as a BLOB and leaves the original credit intact");
        Set("native_cera_ledger", "reason", creditRow, creditReason);

        string purchaseReference = $"purchase:{account.Id}:purchase";
        var ledgerDelta = ReadLedgerDelta(path, purchaseReference);
        foreach (string column in new[] { "request_hash", "document", "pvf_hash", "created_utc" })
        {
            object saved = Read("native_cera_receipts", column, purchaseRow)
                ?? throw new InvalidDataException("Missing isolated purchase receipt field.");
            object invalid = saved is long timestamp ? timestamp + 0.5 : Encoding.UTF8.GetBytes((string)saved);
            Set("native_cera_receipts", column, purchaseRow, invalid);
            bool rejected = Rejected(() => store.BuyCeraItems(account.Id, role.Id, template, archive, request, "purchase"));
            object? retained = Read("native_cera_receipts", column, purchaseRow);
            bool keptRaw = invalid is byte[] bytes
                ? retained is byte[] raw && raw.SequenceEqual(bytes)
                : Equals(retained, invalid);
            Check(rejected && keptRaw && store.GetCeraWallet(account.Id) == original
                && JsonSerializer.Serialize(store.LoadCharacter(account.Id, role.Id, template, archive).State) == before
                && ReadLedgerDelta(path, purchaseReference) == ledgerDelta
                && CountRows(path, "native_cera_receipts", "purchase") == 1
                && CountRows(path, "native_cera_ledger", purchaseReference) == 1,
                $"purchase replay rejects the malformed SQLite type for {column} without replacing the field or delivering again");
            Set("native_cera_receipts", column, purchaseRow, saved);
        }
        Check(store.CreditCeraWallet(account.Id, original, savedCredit, creditReason) == original
            && store.BuyCeraItems(account.Id, role.Id, template, archive, request, "purchase").Replayed
            && CountRows(path, "native_cera_receipts", newReference) == 0
            && CountRows(path, "native_cera_ledger", $"purchase:{account.Id}:{newReference}") == 0
            && CountRows(path, "native_cera_ledger", $"credit:{newReference}") == 0
            && JsonSerializer.Serialize(store.LoadCharacter(account.Id, role.Id, template, archive).State) == before,
            "restored billing data is usable and rejected operations leave no side effects");
        Console.WriteLine("PASS checkout: wallet reads, purchase replay and credit replay preserve malformed persisted fields");
    }

    private static bool Ordinary(NativeItemCatalog items, int id)
    {
        try
        {
            var item = items.Get(id);
            return item is { Stackable: true, RandomOption: false, PeriodDays: 0 }
                && item.StackableType == "[waste]" && item.InventoryCategory == 2;
        }
        catch (InvalidDataException) { return false; }
    }
    private static void VerifyWire()
    {
        using var writer = new PacketWriter(); writer.U16(0); writer.Byte(0); writer.Byte(1);
        writer.Byte(17); writer.Byte(3); writer.U32(1234); writer.Byte(1); writer.U32(45); writer.Byte(6);
        writer.Byte(1); writer.U32(70); writer.U16(8); writer.U16(9); writer.Byte(0xBC);
        var request = NativeCeraPackets.ReadPurchase(writer.ToArray());
        Check(request.Items.Single() is { SelectType: 17, AvatarSelect: 3, GoodsNo: 1234 }
            && request.Items[0].Options[0] == new NativeCeraOption(45, 6)
            && request.Items[0].Additional[0] == new NativeCeraAdditional(70, 8, 9),
            "CMD64 preserves selection order, cart options and nonzero cipher padding");
        var reader = new PacketReader(NativeCeraPackets.PurchaseResult(new(0, 0, 2, 1234, 1, 1, [])));
        Check(reader.Byte() == 1 && reader.Byte() == 0 && reader.I32() == 2 && reader.U32() == 1234
            && reader.I32() == 1 && reader.I32() == 1 && reader.I32() == -1 && reader.U16() == 0
            && reader.U16() == 0 && reader.I32() == -1 && reader.I32() == 0 && reader.Remaining == 0,
            "current EXE CMD64 success has both output-list counts and the final-cart bonus pair");
        reader = new(NativeCeraPackets.PurchaseResult(new(5002, 0, 2, 1234, 1, 1, [])));
        Check(reader.Byte() == 0 && reader.Byte() == 0 && reader.U16() == 5002 && reader.Byte() == 0
            && reader.I32() == 2 && reader.U32() == 1234 && reader.I32() == 1 && reader.I32() == 1
            && reader.I32() == -1 && reader.Remaining == 0, "CMD64 error retains the 16-bit native billing error");
        reader = new(NativeCeraPackets.Balance(new(11, 22, 33)));
        Check(reader.Byte() == 1 && reader.I32() == 11 && reader.I32() == 22 && reader.I32() == 33
            && reader.Remaining == 0, "NOTI53 current EXE consumes CERA, mileage and CERA points");
    }
    private static void VerifyPvfPrices()
    {
        ScriptToken Int(int value) => new(2, unchecked((uint)value), null);
        ScriptToken Tag(string value) => new(5, 0, value);
        NativeCeraCatalog Parse(int price, params ScriptToken[] extra) => NativeCeraCatalog.Parse([("test-native-cash.etc",
            new ScriptToken[] { Tag("[item]"), Int(99), Int(8), Int(3), Int(price), Int(0), Int(0), new(7,0,"test"),
                Int(0), Int(0), Tag("[/item]"), Tag("[bonus item info]") }.Concat(extra).ToArray())]);
        Check(Parse(17).Goods[99].Gold == 17 && Parse(29).Goods[99].Gold == 29,
            "cash goods parse each archive generation's prices without compiled defaults");
        var ranges = Parse(17, Int(-8), Int(-1), Int(1), Int(8), Int(1), Int(1000),
            Int(2), Int(1), Int(1), Int(8), Int(1), Int(1000),
            new(4, BitConverter.SingleToUInt32Bits(12.9f), null), Int(15), Int(1), Int(8), Int(1), Int(1000));
        Check(!ranges.MayAwardBonus(11) && ranges.MayAwardBonus(12),
            "negative-only and reversed ranges cannot match, and a floating-point active threshold truncates to 12");
        foreach (ScriptToken[] malformed in new ScriptToken[][]
        {
            [Int(0), Int(12), Int(1), Int(8), Int(1)],
            [Int(0), Int(12), Int(1), Int(8), Int(1), Int(999)],
            [new(4, BitConverter.SingleToUInt32Bits(float.PositiveInfinity), null), Int(12), Int(1), Int(8), Int(1), Int(1000)]
        })
        {
            bool rejected = false;
            try { _ = Parse(17, malformed); }
            catch (InvalidDataException error) when (error.Message.Contains("[bonus item info]", StringComparison.Ordinal))
            { rejected = true; }
            Check(rejected, "malformed bonus ranges are rejected with a configuration diagnostic");
        }
    }
    private static void SetState(string path, int character, WorldState state)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
        using var command = db.CreateCommand(); command.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
        command.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state)); command.Parameters.AddWithValue("$id", character);
        Check(command.ExecuteNonQuery() == 1, "isolated test world fixture exists");
    }
    private static void Check(bool valid, string message)
    { if (!valid) throw new InvalidDataException("CERA selftest failed: " + message); }
}
