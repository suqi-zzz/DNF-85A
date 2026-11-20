using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeCeraWallet(int Cera = 0, int Mileage = 0, int CeraPoint = 0);
internal sealed record NativeCeraOutput(int ItemId, int Count);
internal sealed record NativeCeraLineResult(ushort Error, byte Gift, int Group, uint GoodsNo,
    int Order, int CartCount, NativeCeraOutput[] Outputs);
internal sealed record NativeCeraPurchaseResult(LoadedCharacter Loaded, NativeCeraWallet Wallet,
    NativeCeraLineResult[] Lines, ItemGrant[] Changed, bool Replayed);
internal sealed record NativeCeraAuditAmounts(int Gold = 0, int Coins = 0, int WinPoints = 0,
    int Cera = 0, int Mileage = 0, int CeraPoint = 0);
internal sealed record NativeCeraCheckoutLine(int Order, uint GoodsNo, int ItemId, int Quantity, ushort Error,
    NativeCeraAuditAmounts? Quoted, NativeCeraAuditAmounts Debited, NativeCeraAuditAmounts Credited,
    NativeCeraAuditAmounts Before, NativeCeraAuditAmounts After);
internal sealed record NativeCeraCheckoutSnapshot(int Version, int AccountId, int CharacterId, string Reference,
    string RequestHash, string PvfHash, long CreatedUtc, ushort BuyType, NativeCeraAuditAmounts Before,
    NativeCeraAuditAmounts After, NativeCeraAuditAmounts Debited, NativeCeraAuditAmounts Credited,
    NativeCeraCheckoutLine[] Lines);
internal sealed record NativeCeraReceipt(NativeCeraLineResult[] Lines, ItemGrant[] Changed)
{
    // Missing on legacy receipts: retain their original result without
    // inventing historical prices or balances from today's configuration.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeCeraCheckoutSnapshot? Checkout { get; init; }
}

internal sealed partial class LocalStore
{
    private static void InitializeCeraSchema(SqliteConnection db, SqliteTransaction migration)
    {
        using var command = db.CreateCommand();
        command.Transaction = migration;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS native_cera_wallet(account_id INTEGER PRIMARY KEY REFERENCES accounts(id),
              cera INTEGER NOT NULL DEFAULT 0 CHECK(cera>=0), mileage INTEGER NOT NULL DEFAULT 0 CHECK(mileage>=0),
              cera_point INTEGER NOT NULL DEFAULT 0 CHECK(cera_point>=0));
            CREATE TABLE IF NOT EXISTS native_cera_ledger(reference TEXT PRIMARY KEY, account_id INTEGER NOT NULL REFERENCES accounts(id),
              cera_delta INTEGER NOT NULL,mileage_delta INTEGER NOT NULL,cera_point_delta INTEGER NOT NULL,
              reason TEXT NOT NULL,created_utc INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS native_cera_receipts(account_id INTEGER NOT NULL REFERENCES accounts(id),
              reference TEXT NOT NULL, character_id INTEGER NOT NULL REFERENCES characters(id), request_hash TEXT NOT NULL,
              pvf_hash TEXT NOT NULL,document TEXT NOT NULL,created_utc INTEGER NOT NULL,PRIMARY KEY(account_id,reference));
            CREATE TABLE IF NOT EXISTS native_cera_featured(account_id INTEGER NOT NULL REFERENCES accounts(id),
              featured INTEGER NOT NULL,character_id INTEGER NOT NULL REFERENCES characters(id),created_utc INTEGER NOT NULL,
              PRIMARY KEY(account_id,featured));
            CREATE TABLE IF NOT EXISTS native_cera_limits(scope TEXT NOT NULL,owner_id INTEGER NOT NULL,
              goods_no INTEGER NOT NULL,count INTEGER NOT NULL CHECK(count>=0),PRIMARY KEY(scope,owner_id,goods_no));
            CREATE TABLE IF NOT EXISTS native_cera_limit_windows(scope TEXT NOT NULL,owner_id INTEGER NOT NULL,
              goods_no INTEGER NOT NULL,begin_utc INTEGER NOT NULL,count INTEGER NOT NULL CHECK(count>=0),
              PRIMARY KEY(scope,owner_id,goods_no,begin_utc));
            CREATE INDEX IF NOT EXISTS native_cera_limits_goods ON native_cera_limits(goods_no);
            CREATE INDEX IF NOT EXISTS native_cera_limit_windows_activity ON native_cera_limit_windows(goods_no,begin_utc);
            CREATE TABLE IF NOT EXISTS native_cera_legacy_limit_binding(scope TEXT NOT NULL,owner_id INTEGER NOT NULL,
              goods_no INTEGER NOT NULL,begin_utc INTEGER NOT NULL,PRIMARY KEY(scope,owner_id,goods_no));
            CREATE TABLE IF NOT EXISTS native_cera_limit_schedules(scope TEXT NOT NULL,goods_no INTEGER NOT NULL,
              activity_begin_utc INTEGER NOT NULL,interval_days INTEGER NOT NULL CHECK(interval_days>=0),
              reset_hour INTEGER NOT NULL,
              CHECK((interval_days=0 AND reset_hour=-1) OR (interval_days>0 AND reset_hour BETWEEN 0 AND 23)),
              PRIMARY KEY(goods_no,activity_begin_utc));
            CREATE TABLE IF NOT EXISTS native_cera_recurring_limit_windows(scope TEXT NOT NULL,owner_id INTEGER NOT NULL,
              goods_no INTEGER NOT NULL,activity_begin_utc INTEGER NOT NULL,window_begin_utc INTEGER NOT NULL,
              count INTEGER NOT NULL CHECK(count>=0),PRIMARY KEY(scope,owner_id,goods_no,activity_begin_utc,window_begin_utc));
            CREATE INDEX IF NOT EXISTS native_cera_recurring_limit_windows_activity
              ON native_cera_recurring_limit_windows(goods_no,activity_begin_utc);
            """;
        command.ExecuteNonQuery();
    }

    internal NativeCeraWallet GetCeraWallet(int accountId)
    {
        lock (_gate)
        {
            using var db = Open(); using var command = db.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM accounts WHERE id=$id";
            command.Parameters.AddWithValue("$id", accountId);
            if (Convert.ToInt32(command.ExecuteScalar()) != 1) throw new InvalidDataException("CERA wallet owner does not exist.");
            return ReadCeraWallet(db, null, accountId);
        }
    }

    // Deliberate operator/billing credit, with caller-supplied external reference.
    // No login, character creation, or purchase path automatically credits money.
    internal NativeCeraWallet CreditCeraWallet(int accountId, NativeCeraWallet credit, string reference, string reason)
    {
        if (accountId <= 0 || credit == null || credit.Cera < 0 || credit.Mileage < 0 || credit.CeraPoint < 0
            || credit.Cera == 0 && credit.Mileage == 0 && credit.CeraPoint == 0
            || string.IsNullOrWhiteSpace(reference) || reference.Length > 160
            || string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
            throw new InvalidDataException("Audited CERA credit is invalid.");
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT COUNT(*) FROM accounts WHERE id=$id";
            command.Parameters.AddWithValue("$id", accountId);
            if (Convert.ToInt32(command.ExecuteScalar()) != 1)
                throw new InvalidDataException("CERA credit account does not exist.");
            command.Parameters.Clear();
            command.CommandText = "SELECT account_id,cera_delta,mileage_delta,cera_point_delta,reason FROM native_cera_ledger WHERE reference=$ref";
            command.Parameters.AddWithValue("$ref", "credit:" + reference);
            using (var row = command.ExecuteReader())
                if (row.Read())
                {
                    if (row.GetValue(0) is not long owner || owner != accountId
                        || ReadCeraAmount(row, 1, accountId) != credit.Cera
                        || ReadCeraAmount(row, 2, accountId) != credit.Mileage
                        || ReadCeraAmount(row, 3, accountId) != credit.CeraPoint
                        || row.GetValue(4) is not string savedReason || savedReason != reason)
                        throw new InvalidDataException("CERA credit reference was reused for different billing data.");
                    row.Close(); return ReadCeraWallet(db, transaction, accountId);
                }
            var before = ReadCeraWallet(db, transaction, accountId);
            var after = new NativeCeraWallet(checked(before.Cera + credit.Cera), checked(before.Mileage + credit.Mileage),
                checked(before.CeraPoint + credit.CeraPoint));
            WriteCeraWallet(db, transaction, accountId, after);
            AddCeraLedger(db, transaction, accountId, "credit:" + reference, credit, reason,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            transaction.Commit(); return after;
        }
    }

    internal NativeCeraPurchaseResult BuyCeraItems(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeCeraBuyRequest request, string reference, DateTimeOffset? now = null, int? resetHour = null)
    {
        ValidateCeraPurchaseInput(accountId, characterId, request, reference);
        if (resetHour is < 0 or > 23) throw new InvalidDataException("Checkout reset hour must be an explicit hour from 0 through 23.");
        long checkoutUtc = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        if (template == null || archive == null) throw new InvalidDataException("CERA purchase resources are required.");
        string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request))));
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            // Ownership, initialization and balances share this write
            // transaction with the ledger and receipt, including when another
            // LocalStore instance targets the same database file.
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            command.CommandText = "SELECT character_id,request_hash,document,pvf_hash,created_utc FROM native_cera_receipts WHERE account_id=$account AND reference=$ref";
            command.Parameters.AddWithValue("$account", accountId); command.Parameters.AddWithValue("$ref", reference);
            using (var row = command.ExecuteReader())
                if (row.Read())
                {
                    if (row.GetValue(0) is not long savedCharacter || savedCharacter != characterId
                        || row.GetValue(1) is not string savedFingerprint || savedFingerprint != fingerprint)
                        throw new InvalidDataException("CERA purchase reference was replayed with a different character/cart.");
                    if (row.GetValue(2) is not string document || row.GetValue(3) is not string pvfHash
                        || row.GetValue(4) is not long createdUtc)
                        throw new InvalidDataException("CERA receipt metadata has an invalid SQLite type.");
                    NativeCeraReceipt receipt;
                    try
                    {
                        receipt = JsonSerializer.Deserialize<NativeCeraReceipt>(document)
                            ?? throw new InvalidDataException("CERA receipt is corrupt.");
                    }
                    catch (JsonException error)
                    { throw new InvalidDataException("CERA receipt document is corrupt.", error); }
                    ValidateCeraCheckout(receipt, request, accountId, characterId, reference, fingerprint, pvfHash, createdUtc);
                    row.Close();
                    if (receipt.Checkout is { } replayCheckout) ValidateCeraPurchaseLedger(db, transaction, replayCheckout);
                    var replayWallet = ReadCeraWallet(db, transaction, accountId);
                    transaction.Commit();
                    return new(loaded, replayWallet, receipt.Lines, [], true);
                }
            var wallet = ReadCeraWallet(db, transaction, accountId); var originalWallet = wallet;
            var catalog = NativeCeraCatalog.For(archive); var items = NativeItemCatalog.For(archive);
            // Only successful CERA payments contribute. Some lines may fail,
            // so eligibility must consider any spend from zero to this bound.
            long maximumCeraSpend = request.BuyType == 0
                ? Math.Min(wallet.Cera, request.Items.Sum(item =>
                    (long)Math.Max(0, catalog.Goods.GetValueOrDefault(item.GoodsNo)?.Cera ?? 0)))
                : 0;
            bool mayAwardBonus = catalog.MayAwardBonus(maximumCeraSpend);
            var state = loaded.State; var changes = new Dictionary<int, ItemGrant>();
            var results = new List<NativeCeraLineResult>(); var featured = new HashSet<int>();
            var checkoutLines = new List<NativeCeraCheckoutLine>();
            var checkoutBefore = CeraAuditBalances(state, wallet);
            command.CommandText = "SELECT featured FROM native_cera_featured WHERE account_id=$account";
            command.Parameters.RemoveAt("$ref");
            using (var row = command.ExecuteReader()) while (row.Read()) featured.Add(row.GetInt32(0));
            var duplicates = request.Items.GroupBy(item => item.GoodsNo).Where(group => group.Count() > 1)
                .Select(group => group.Key).ToHashSet();
            for (int index = 0; index < request.Items.Length; index++)
            {
                var selection = request.Items[index];
                catalog.Goods.TryGetValue(selection.GoodsNo, out var goods);
                catalog.BuyLimits.TryGetValue(selection.GoodsNo, out var limit);
                NativeCeraLimitPeriod limitPeriod = default;
                bool hasLimitSchedule = false, bindLegacyLimit = false;
                NativeCeraLineResult Result(ushort error) => new(error, request.Gift, goods?.Group ?? -1,
                    selection.GoodsNo, index + 1, request.Items.Length, []);
                var lineBefore = CeraAuditBalances(state, wallet);
                NativeCeraAuditAmounts? quote = goods == null ? null : new(Gold: goods.Gold, WinPoints: goods.WinPoint,
                    Cera: request.BuyType == 0 ? goods.Cera : 0, Mileage: goods.Mileage,
                    CeraPoint: request.BuyType == 1 ? goods.Cera : 0);
                void CompleteLine(ushort resultError)
                {
                    results.Add(Result(resultError));
                    var after = CeraAuditBalances(state, wallet);
                    var debit = resultError == 0 ? quote! : new NativeCeraAuditAmounts();
                    var credit = CeraAuditCredits(lineBefore, after, debit);
                    checkoutLines.Add(new(index + 1, selection.GoodsNo, goods?.ItemId ?? 0, goods?.Count ?? 0,
                        resultError, quote, debit, credit, lineBefore, after));
                }
                ushort error = 0;
                if (goods == null) error = 21;
                else if (goods.Sticker == 99 || goods.GiftOnly && request.Gift == 0
                    || request.Gift == 1 && goods.GiftDisallowed) error = 8;
                else if (!goods.StackBuy && duplicates.Contains(goods.GoodsNo) || goods.CartDisallowed && request.Items.Length > 1) error = 1;
                else if (request.Gift == 1) error = 17; // mail-owner integration must precede charging gifts
                else if (goods.Featured != 0 && featured.Contains(goods.Featured)) error = 20;
                else if (limit != null
                    && !CeraWithinPurchaseLimit(db, transaction, accountId, characterId, limit, checkoutUtc,
                        resetHour, out limitPeriod, out hasLimitSchedule, out bindLegacyLimit)) error = 113;
                else if (request.BuyType == 1 && goods.PointDisallowed) error = 5003;
                else if (selection.Options.Length != 0 || selection.Additional.Length != 0 || mayAwardBonus) error = 17;
                else if (goods.Group == 1 && goods.ItemId == 1)
                {
                    if (goods.Count > 100000 - state.Coins) error = 79;
                }
                else if (goods.Group is 2 or 9 or 11)
                {
                    if (!items.Contains(goods.ItemId)) error = 17;
                    else
                    {
                        try
                        {
                            var definition = items.Get(goods.ItemId);
                            if (catalog.PremiumItems.Contains(goods.ItemId) || !CanDeliverCeraOrdinary(goods, definition)
                                || HasConflictingItemKind(state.Items, definition)) error = 17;
                        }
                        catch (Exception errorReadingProduct) when (errorReadingProduct is InvalidDataException or FileNotFoundException)
                        { error = 17; }
                    }
                }
                else error = 17;
                if (error == 0 && goods != null)
                {
                    if ((request.BuyType == 0 ? wallet.Cera : wallet.CeraPoint) < goods.Cera)
                        error = request.BuyType == 0 ? (ushort)11 : (ushort)5002;
                    else if (state.Money < goods.Gold) error = 10;
                    else if (state.WinPoints < goods.WinPoint) error = 12;
                    else if (wallet.Mileage < goods.Mileage) error = 1005;
                }
                if (error != 0 || goods == null)
                {
                    if (error == 113 && bindLegacyLimit && limit != null)
                        BindCeraLegacyLimit(db, transaction, accountId, characterId, limit, limitPeriod.ActivityBeginUtc);
                    CompleteLine(error);
                    continue;
                }
                WorldState delivered;
                if (goods.Group == 1) delivered = state with { Coins = checked(state.Coins + goods.Count) };
                else
                {
                    if (!TryInsertNativeItems(state, [(goods.ItemId, goods.Count)], items, out var inserted,
                            equipAddInfo: goods.Count))
                    { CompleteLine(4); continue; }
                    delivered = inserted.State;
                    foreach (var change in inserted.Changed)
                        changes[change.Slot] = change with { Count = change.Count + (changes.GetValueOrDefault(change.Slot)?.Count ?? 0) };
                }
                state = delivered with { Money = delivered.Money - goods.Gold, WinPoints = delivered.WinPoints - goods.WinPoint };
                wallet = wallet with { Cera = wallet.Cera - (request.BuyType == 0 ? goods.Cera : 0),
                    CeraPoint = wallet.CeraPoint - (request.BuyType == 1 ? goods.Cera : 0), Mileage = wallet.Mileage - goods.Mileage };
                if (goods.Featured != 0)
                {
                    featured.Add(goods.Featured); command.Parameters.Clear();
                    command.CommandText = "INSERT INTO native_cera_featured(account_id,featured,character_id,created_utc) VALUES($account,$featured,$character,$now)";
                    command.Parameters.AddWithValue("$account", accountId); command.Parameters.AddWithValue("$featured", goods.Featured);
                    command.Parameters.AddWithValue("$character", characterId); command.Parameters.AddWithValue("$now", checkoutUtc);
                    RequireCeraWrite(command, "featured usage");
                }
                if (limit != null)
                    CommitCeraLimit(db, transaction, accountId, characterId, limit, limitPeriod, hasLimitSchedule, bindLegacyLimit);
                CompleteLine(0);
            }
            ValidateWorldState(loaded.Character, state);
            SaveWorldAndItems(db, transaction, characterId, state);
            WriteCeraWallet(db, transaction, accountId, wallet);
            AddCeraLedger(db, transaction, accountId, $"purchase:{accountId}:{reference}",
                new(wallet.Cera - originalWallet.Cera, wallet.Mileage - originalWallet.Mileage,
                    wallet.CeraPoint - originalWallet.CeraPoint), $"character={characterId};pvf={archive.ContentHash};cart={fingerprint}",
                checkoutUtc);
            command.Parameters.Clear();
            command.CommandText = "INSERT INTO native_cera_receipts(account_id,reference,character_id,request_hash,pvf_hash,document,created_utc) VALUES($account,$ref,$character,$request,$pvf,$document,$now)";
            command.Parameters.AddWithValue("$account", accountId); command.Parameters.AddWithValue("$ref", reference);
            command.Parameters.AddWithValue("$character", characterId); command.Parameters.AddWithValue("$request", fingerprint);
            command.Parameters.AddWithValue("$pvf", archive.ContentHash);
            var changed = changes.Values.OrderBy(value => value.Slot).ToArray(); var lines = results.ToArray();
            long committedUtc = checkoutUtc;
            var checkout = new NativeCeraCheckoutSnapshot(1, accountId, characterId, reference, fingerprint,
                archive.ContentHash, committedUtc, request.BuyType, checkoutBefore, CeraAuditBalances(state, wallet),
                SumCeraAuditAmounts(checkoutLines.Select(line => line.Debited)),
                SumCeraAuditAmounts(checkoutLines.Select(line => line.Credited)), checkoutLines.ToArray());
            var committedReceipt = new NativeCeraReceipt(lines, changed) { Checkout = checkout };
            ValidateCeraCheckout(committedReceipt, request, accountId, characterId, reference, fingerprint,
                archive.ContentHash, committedUtc);
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(committedReceipt));
            command.Parameters.AddWithValue("$now", committedUtc);
            RequireCeraWrite(command, "purchase receipt");
            transaction.Commit(); return new(loaded with { State = state }, wallet, lines, changed, false);
        }
    }

    private static NativeCeraAuditAmounts CeraAuditBalances(WorldState state, NativeCeraWallet wallet) =>
        new(state.Money, state.Coins, state.WinPoints, wallet.Cera, wallet.Mileage, wallet.CeraPoint);

    private static void ValidateCeraPurchaseLedger(SqliteConnection db, SqliteTransaction transaction,
        NativeCeraCheckoutSnapshot checkout)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT account_id,cera_delta,mileage_delta,cera_point_delta,created_utc
            FROM native_cera_ledger WHERE reference=$ref
            """;
        command.Parameters.AddWithValue("$ref", $"purchase:{checkout.AccountId}:{checkout.Reference}");
        using var row = command.ExecuteReader();
        if (!row.Read()) throw new InvalidDataException("CERA checkout ledger entry is missing.");
        if (row.GetValue(0) is not long account || account != checkout.AccountId
            || row.GetValue(1) is not long cera || cera != (long)checkout.After.Cera - checkout.Before.Cera
            || row.GetValue(2) is not long mileage || mileage != (long)checkout.After.Mileage - checkout.Before.Mileage
            || row.GetValue(3) is not long points || points != (long)checkout.After.CeraPoint - checkout.Before.CeraPoint
            || row.GetValue(4) is not long timestamp || timestamp != checkout.CreatedUtc)
            throw new InvalidDataException("CERA checkout ledger entry does not reconcile with the receipt.");
    }

    private static NativeCeraAuditAmounts SumCeraAuditAmounts(IEnumerable<NativeCeraAuditAmounts> amounts)
    {
        var total = new NativeCeraAuditAmounts();
        foreach (var amount in amounts)
            total = new(CeraAuditInt32((long)total.Gold + amount.Gold), CeraAuditInt32((long)total.Coins + amount.Coins),
                CeraAuditInt32((long)total.WinPoints + amount.WinPoints), CeraAuditInt32((long)total.Cera + amount.Cera),
                CeraAuditInt32((long)total.Mileage + amount.Mileage), CeraAuditInt32((long)total.CeraPoint + amount.CeraPoint));
        return total;
    }

    private static NativeCeraAuditAmounts CeraAuditCredits(NativeCeraAuditAmounts before,
        NativeCeraAuditAmounts after, NativeCeraAuditAmounts debited) =>
        new(CeraAuditInt32((long)after.Gold - before.Gold + debited.Gold), CeraAuditInt32((long)after.Coins - before.Coins + debited.Coins),
            CeraAuditInt32((long)after.WinPoints - before.WinPoints + debited.WinPoints), CeraAuditInt32((long)after.Cera - before.Cera + debited.Cera),
            CeraAuditInt32((long)after.Mileage - before.Mileage + debited.Mileage), CeraAuditInt32((long)after.CeraPoint - before.CeraPoint + debited.CeraPoint));

    private static int CeraAuditInt32(long value) => value is >= int.MinValue and <= int.MaxValue
        ? (int)value : throw new InvalidDataException("CERA checkout snapshot amount is out of range.");

    private static void ValidateCeraCheckout(NativeCeraReceipt receipt, NativeCeraBuyRequest request,
        int accountId, int characterId, string reference, string requestHash, string pvfHash, long createdUtc)
    {
        if (receipt.Lines == null || receipt.Changed == null || receipt.Lines.Length != request.Items.Length)
            throw new InvalidDataException("CERA receipt result is corrupt.");
        for (int index = 0; index < receipt.Lines.Length; index++)
        {
            var result = receipt.Lines[index];
            if (result == null || result.Order != index + 1 || result.CartCount != receipt.Lines.Length
                || result.Gift != request.Gift || result.GoodsNo != request.Items[index].GoodsNo
                || result.Outputs == null || result.Outputs.Length > ushort.MaxValue || result.Outputs.Any(output => output == null))
                throw new InvalidDataException($"CERA receipt line {index + 1} is corrupt.");
        }
        var checkout = receipt.Checkout;
        if (checkout == null) return; // Legacy receipt stays readable and is never repriced.
        bool Nonnegative(NativeCeraAuditAmounts? amount) => amount != null && amount.Gold >= 0 && amount.Coins >= 0
            && amount.WinPoints >= 0 && amount.Cera >= 0 && amount.Mileage >= 0 && amount.CeraPoint >= 0;
        var zero = new NativeCeraAuditAmounts();
        if (checkout.Version != 1 || checkout.AccountId != accountId || checkout.CharacterId != characterId
            || checkout.Reference != reference || checkout.RequestHash != requestHash || checkout.PvfHash != pvfHash
            || checkout.CreatedUtc <= 0 || checkout.CreatedUtc != createdUtc || checkout.BuyType != request.BuyType || checkout.Lines == null
            || checkout.Lines.Length != receipt.Lines.Length || !Nonnegative(checkout.Before) || !Nonnegative(checkout.After)
            || !Nonnegative(checkout.Debited) || !Nonnegative(checkout.Credited))
            throw new InvalidDataException("CERA checkout snapshot identity or totals are corrupt.");
        var previous = checkout.Before;
        for (int index = 0; index < checkout.Lines.Length; index++)
        {
            var line = checkout.Lines[index]; var result = receipt.Lines[index];
            if (line == null || result.Order != line.Order || result.GoodsNo != line.GoodsNo || result.Error != line.Error
                || line.Quantity < 0 || line.ItemId < 0 || line.Before != previous
                || !Nonnegative(line.Before) || !Nonnegative(line.After) || !Nonnegative(line.Debited) || !Nonnegative(line.Credited)
                || line.Quoted != null && !Nonnegative(line.Quoted)
                || line.Error == 0 && (line.ItemId == 0 || line.Quantity == 0 || line.Quoted == null || line.Debited != line.Quoted)
                || line.Error != 0 && (line.Debited != zero || line.Credited != zero || line.Before != line.After)
                || CeraAuditCredits(line.Before, line.After, line.Debited) != line.Credited)
                throw new InvalidDataException("CERA checkout snapshot line does not reconcile.");
            previous = line.After;
        }
        if (previous != checkout.After || SumCeraAuditAmounts(checkout.Lines.Select(line => line.Debited)) != checkout.Debited
            || SumCeraAuditAmounts(checkout.Lines.Select(line => line.Credited)) != checkout.Credited
            || CeraAuditCredits(checkout.Before, checkout.After, checkout.Debited) != checkout.Credited)
            throw new InvalidDataException("CERA checkout snapshot totals do not reconcile.");
    }

    private static void ValidateCeraPurchaseInput(int accountId, int characterId,
        NativeCeraBuyRequest request, string reference)
    {
        if (accountId <= 0 || characterId <= 0 || request == null
            || string.IsNullOrWhiteSpace(reference) || reference.Length > 160)
            throw new InvalidDataException("CERA purchase requires valid owners and a bounded unique request reference.");
        // Validate at the transaction boundary as well as the wire reader.
        // A mode other than 0/1 must never select one wallet for validation
        // and then bypass both supported debit branches.
        if (request.BuyType > 1 || request.Gift > 1 || request.Gift == 1 && request.BuyType == 1
            || request.Receiver == null || request.Receiver.Length > 30 || request.Receiver.Contains((byte)0)
            || request.Gift == 0 && request.Receiver.Length != 0 || request.Gift == 1 && request.Receiver.Length == 0
            || request.Items == null || request.Items.Length is < 1 or > 35)
            throw new InvalidDataException("CERA purchase mode, recipient or cart is invalid.");
        foreach (var item in request.Items)
        {
            if (item == null || item.GoodsNo == 0 || item.Options == null || item.Options.Length > 35
                || item.Additional == null || item.Additional.Length > 35
                || item.Options.Any(value => value == null || value.ItemId == 0)
                || item.Additional.Any(value => value == null || value.ItemId == 0))
                throw new InvalidDataException("CERA purchase selection is invalid.");
            if (item.Additional.Select(value => (value.ItemId, value.FirstOption)).Distinct().Count() != item.Additional.Length)
                throw new InvalidDataException("CERA purchase additional selection is duplicated.");
        }
    }

    private static bool CanDeliverCeraOrdinary(NativeCeraGoods goods, NativeItemDefinition item)
    {
        // The original IsSpecialItem table below is executable business dispatch,
        // not a product/price override. Those IDs must never be inserted as plain items.
        if (goods.Group == 9 || goods.Expiry != 0 || item.RandomOption || NativeCeraSpecialIds.Contains(item.Id)
            || item.Id is >= 57 and <= 62 || item.InventoryCategory is not (1 or 2 or 3 or 4 or 9 or 10)
            || item.StackableType is "[cera package]" or "[cera booster]" or "[booster]" or "[booster random]"
                or "[booster selection]" or "[contract]" || !item.Stackable && goods.Count != 1) return false;
        return true;
    }

    private static readonly HashSet<int> NativeCeraSpecialIds =
    [5,6,9,11,16,17,18,19,20,22,23,29,30,31,32,33,34,35,43,44,45,46,47,50,68,110,137,193,194,195,196,197,198,200,
     720,741,742,743,744,820,821,920,2660012,2660013,2660050,2660051,2660235,2660236,2660239,2660290,2660296,2660297,
     2660358,2660401,2660402,2660408,2660409,2660410,2660411,2660543,2660544,2660545,2660546,2660703,2670009,
     2670266,2675025,2675026,2675028,2675057,2675058,10000387,10000388,10000389,10000390,10000391,
     690000221,690000222,690000223,690000224,690000225];

    private static bool CeraWithinPurchaseLimit(SqliteConnection db, SqliteTransaction transaction,
        int account, int character, NativeCeraBuyLimit limit, long now, int? resetHour,
        out NativeCeraLimitPeriod period, out bool hasSchedule, out bool bindLegacyLimit)
    {
        hasSchedule = false;
        bindLegacyLimit = false;
        if (!NativeCeraLimitSchedule.TryResolve(limit, now, resetHour, out period)) return false;
        using var command = db.CreateCommand(); command.Transaction = transaction;
        BindCeraLimit(command, account, character, limit, period.ActivityBeginUtc);
        // A committed schedule is stable for every owner of this activity.
        // Prices, allowances and end dates may change without changing the
        // period identity; cadence/reset changes require an explicit migration.
        command.CommandText = """
            SELECT scope,interval_days,reset_hour FROM native_cera_limit_schedules
            WHERE goods_no=$goods AND activity_begin_utc=$begin
            """;
        using (var row = command.ExecuteReader())
        {
            hasSchedule = row.Read();
            if (hasSchedule)
            {
                if (row.GetValue(0) is not string scope || scope is not ("account" or "character")
                    || row.GetValue(1) is not long interval || interval is < 0 or > int.MaxValue
                    || row.GetValue(2) is not long hour || (interval == 0 ? hour != -1 : hour is < 0 or > 23))
                    throw new InvalidDataException($"CERA goods {limit.GoodsNo} has an invalid stored limit schedule.");
                if (scope != (limit.AccountScope ? "account" : "character")
                    || interval != period.IntervalDays || hour != period.ResetHour) return false;
            }
        }
        if (!hasSchedule)
        {
            command.CommandText = """
                SELECT 1 FROM native_cera_recurring_limit_windows WHERE goods_no=$goods AND activity_begin_utc=$begin LIMIT 1
                """;
            if (command.ExecuteScalar() != null)
                throw new InvalidDataException($"CERA goods {limit.GoodsNo} has recurring limit usage without a stored limit schedule.");
        }

        // Whole-activity counts can carry forward only under the same scope.
        // Recurring periods cannot safely assign these counts to a window.
        // Check every owner because the schedule applies to the entire activity.
        command.Parameters.AddWithValue("$recurring", period.Recurring ? 1 : 0);
        command.CommandText = """
            WITH historical_counts AS (
              SELECT count, 0 AS invalid_binding FROM native_cera_limit_windows
                WHERE goods_no=$goods AND begin_utc=$begin AND ($recurring=1 OR scope<>$scope)
              UNION ALL
              SELECT legacy.count, typeof(bound.begin_utc) NOT IN ('null','integer') AS invalid_binding
                FROM native_cera_limits legacy
                LEFT JOIN native_cera_legacy_limit_binding bound USING(scope,owner_id,goods_no)
                WHERE legacy.goods_no=$goods AND (typeof(bound.begin_utc) NOT IN ('null','integer')
                  OR (($recurring=1 OR legacy.scope<>$scope) AND (bound.begin_utc IS NULL OR bound.begin_utc=$begin)))
            )
            SELECT COALESCE(MAX(CASE WHEN invalid_binding THEN 3 WHEN typeof(count)<>'integer' OR count<0 THEN 2
              WHEN count>0 THEN 1 ELSE 0 END),0)
              FROM historical_counts
            """;
        long incompatibleHistory = (long)command.ExecuteScalar()!;
        if (incompatibleHistory == 3)
            throw new InvalidDataException($"CERA goods {limit.GoodsNo} has an invalid historical limit binding.");
        if (incompatibleHistory == 2)
            throw new InvalidDataException($"CERA goods {limit.GoodsNo} has an invalid historical limit count.");
        if (incompatibleHistory == 1) return false;

        if (period.Recurring)
        {
            command.Parameters.AddWithValue("$window", period.WindowBeginUtc);
            command.CommandText = """
                SELECT count FROM native_cera_recurring_limit_windows
                WHERE scope=$scope AND owner_id=$owner AND goods_no=$goods
                  AND activity_begin_utc=$begin AND window_begin_utc=$window
                """;
            return ReadCeraLimitCount(command.ExecuteScalar() ?? 0L, limit.GoodsNo, "recurring window") < limit.Limit;
        }
        // Count unbound history against this activity without writing during preflight.
        command.CommandText = """
            SELECT CASE WHEN active_window.goods_no IS NULL THEN 0 ELSE active_window.count END,
              CASE WHEN legacy.goods_no IS NOT NULL AND (bound.begin_utc IS NULL OR bound.begin_utc=$begin)
                THEN legacy.count ELSE 0 END,
              bound.begin_utc
            FROM (SELECT 1)
            LEFT JOIN native_cera_limit_windows active_window ON active_window.scope=$scope AND active_window.owner_id=$owner
              AND active_window.goods_no=$goods AND active_window.begin_utc=$begin
            LEFT JOIN native_cera_limits legacy ON legacy.scope=$scope AND legacy.owner_id=$owner AND legacy.goods_no=$goods
            LEFT JOIN native_cera_legacy_limit_binding bound ON bound.scope=legacy.scope AND bound.owner_id=legacy.owner_id
              AND bound.goods_no=legacy.goods_no
            """;
        using var counts = command.ExecuteReader();
        if (!counts.Read()) throw new InvalidDataException("CERA limit counts are unavailable.");
        long currentCount = ReadCeraLimitCount(counts.GetValue(0), limit.GoodsNo, "whole activity");
        long legacyCount = ReadCeraLimitCount(counts.GetValue(1), limit.GoodsNo, "historical");
        if (currentCount >= limit.Limit) return false;
        // Attach positive unbound history only on success or when that
        // history itself exhausted the allowance for this activity.
        bindLegacyLimit = legacyCount > 0 && counts.IsDBNull(2);
        return legacyCount < limit.Limit - currentCount;
    }

    private static long ReadCeraLimitCount(object value, uint goodsNo, string source)
    {
        if (value is long count and >= 0) return count;
        throw new InvalidDataException($"CERA goods {goodsNo} has an invalid {source} limit count.");
    }

    private static void CommitCeraLimit(SqliteConnection db, SqliteTransaction transaction, int account,
        int character, NativeCeraBuyLimit limit, NativeCeraLimitPeriod period, bool hasSchedule, bool bindLegacyLimit)
    {
        using var command = db.CreateCommand(); command.Transaction = transaction;
        BindCeraLimit(command, account, character, limit, period.ActivityBeginUtc);
        // This runs only after successful delivery and debit, within their
        // write transaction. Insufficient funds/capacity never lock a schedule.
        if (!hasSchedule)
        {
            command.Parameters.AddWithValue("$interval", period.IntervalDays);
            command.Parameters.AddWithValue("$hour", period.ResetHour);
            command.CommandText = """
                INSERT INTO native_cera_limit_schedules(scope,goods_no,activity_begin_utc,interval_days,reset_hour)
                VALUES($scope,$goods,$begin,$interval,$hour)
                """;
            RequireCeraWrite(command, "limit schedule");
            command.Parameters.RemoveAt("$interval");
            command.Parameters.RemoveAt("$hour");
        }
        if (period.Recurring)
        {
            command.Parameters.AddWithValue("$window", period.WindowBeginUtc);
            command.CommandText = """
                INSERT INTO native_cera_recurring_limit_windows(scope,owner_id,goods_no,activity_begin_utc,window_begin_utc,count)
                VALUES($scope,$owner,$goods,$begin,$window,1)
                ON CONFLICT(scope,owner_id,goods_no,activity_begin_utc,window_begin_utc) DO UPDATE SET count=count+1
                """;
        }
        else
        {
            if (bindLegacyLimit) BindCeraLegacyLimit(db, transaction, account, character, limit, period.ActivityBeginUtc);
            command.CommandText = """
                INSERT INTO native_cera_limit_windows(scope,owner_id,goods_no,begin_utc,count)
                VALUES($scope,$owner,$goods,$begin,1)
                ON CONFLICT(scope,owner_id,goods_no,begin_utc) DO UPDATE SET count=count+1
                """;
        }
        RequireCeraWrite(command, "limit usage");
    }

    private static void BindCeraLegacyLimit(SqliteConnection db, SqliteTransaction transaction, int account,
        int character, NativeCeraBuyLimit limit, long activityBeginUtc)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        BindCeraLimit(command, account, character, limit, activityBeginUtc);
        command.CommandText = """
            INSERT INTO native_cera_legacy_limit_binding(scope,owner_id,goods_no,begin_utc)
            VALUES($scope,$owner,$goods,$begin)
            """;
        RequireCeraWrite(command, "historical limit binding");
    }

    private static void BindCeraLimit(SqliteCommand command, int account, int character, NativeCeraBuyLimit limit,
        long activityBeginUtc)
    {
        command.Parameters.AddWithValue("$scope", limit.AccountScope ? "account" : "character");
        command.Parameters.AddWithValue("$owner", limit.AccountScope ? account : character);
        command.Parameters.AddWithValue("$goods", limit.GoodsNo);
        command.Parameters.AddWithValue("$begin", activityBeginUtc);
    }

    private static NativeCeraWallet ReadCeraWallet(SqliteConnection db, SqliteTransaction? transaction, int account)
    {
        using var command = db.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "SELECT cera,mileage,cera_point FROM native_cera_wallet WHERE account_id=$id";
        command.Parameters.AddWithValue("$id", account); using var row = command.ExecuteReader();
        return row.Read()
            ? new(ReadCeraAmount(row, 0, account), ReadCeraAmount(row, 1, account), ReadCeraAmount(row, 2, account))
            : new();
    }

    private static int ReadCeraAmount(SqliteDataReader row, int column, int account)
    {
        if (row.GetValue(column) is long amount and >= 0 and <= int.MaxValue) return (int)amount;
        throw new InvalidDataException($"CERA account {account} has an invalid stored value for {row.GetName(column)}.");
    }
    private static void WriteCeraWallet(SqliteConnection db, SqliteTransaction transaction, int account, NativeCeraWallet wallet)
    {
        using var command = db.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "INSERT INTO native_cera_wallet(account_id,cera,mileage,cera_point) VALUES($id,$cera,$mileage,$point) ON CONFLICT(account_id) DO UPDATE SET cera=$cera,mileage=$mileage,cera_point=$point";
        command.Parameters.AddWithValue("$id", account); command.Parameters.AddWithValue("$cera", wallet.Cera);
        command.Parameters.AddWithValue("$mileage", wallet.Mileage); command.Parameters.AddWithValue("$point", wallet.CeraPoint);
        RequireCeraWrite(command, "wallet balance");
    }
    private static void AddCeraLedger(SqliteConnection db, SqliteTransaction transaction, int account, string reference,
        NativeCeraWallet delta, string reason, long createdUtc)
    {
        using var command = db.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "INSERT INTO native_cera_ledger(reference,account_id,cera_delta,mileage_delta,cera_point_delta,reason,created_utc) VALUES($ref,$id,$cera,$mileage,$point,$reason,$now)";
        command.Parameters.AddWithValue("$ref", reference); command.Parameters.AddWithValue("$id", account);
        command.Parameters.AddWithValue("$cera", delta.Cera); command.Parameters.AddWithValue("$mileage", delta.Mileage);
        command.Parameters.AddWithValue("$point", delta.CeraPoint); command.Parameters.AddWithValue("$reason", reason);
        command.Parameters.AddWithValue("$now", createdUtc);
        RequireCeraWrite(command, "ledger entry");
    }

    private static void RequireCeraWrite(SqliteCommand command, string record)
    {
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidDataException($"CERA {record} write did not affect exactly one row.");
    }
}
