using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeCeraWallet(int Cera = 0, int Mileage = 0, int CeraPoint = 0);
internal sealed record NativeCeraOutput(int ItemId, int Count);
internal sealed record NativeCeraCapacity(ushort SpecialType, ushort Capacity)
{
    internal static NativeCeraCapacity? Required(int itemId) => itemId switch
    {
        // 85A CCeraShop::_CheckBuyingCondition / IsSpecialItem, not goods numbers or prices.
        50 => new(7, 8),
        >= 57 and <= 62 => new(7, (ushort)(24 + 16 * (itemId - 57))),
        2660235 => new(7, 120), 2660236 => new(7, 136),
        2660296 => new(11, 0), 2660297 => new(11, 8),
        _ => null
    };
    internal ushort Current(WorldState state) => SpecialType == 7 ? state.CargoCapacity : state.InventoryCapacity;
    internal WorldState Apply(WorldState state) => SpecialType == 7
        ? state with { CargoCapacity = checked((ushort)(Capacity + 16)) }
        : state with { InventoryCapacity = checked((ushort)(Capacity + 8)) };
}
internal enum CeraCartAction { Reply, Aggregate, Suppress, Abort }
internal sealed record NativeCeraLineResult(ushort Error, byte Gift, int Group, uint GoodsNo,
    int Order, int CartCount, NativeCeraOutput[] Outputs)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeCeraOutput? Bonus { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public CeraCartAction CartAction { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeCeraCapacity? CapacityChange { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? ExpandedCharacterSlots { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UnlockedSkillStyle { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? CreatureItemId { get; init; }
}
internal sealed record NativeCeraPurchaseResult(LoadedCharacter Loaded, NativeCeraWallet Wallet,
    NativeCeraLineResult[] Lines, ItemGrant[] Changed, bool Replayed)
{
    internal IEnumerable<NativeCeraLineResult> Replies()
    {
        foreach (var line in Lines)
            if (line.CartAction is CeraCartAction.Reply or CeraCartAction.Abort) yield return line;
        if (Array.Find(Lines, line => line.CartAction == CeraCartAction.Aggregate) is { } failure)
            yield return new(failure.Error, failure.Gift, -1, failure.Error == 1 ? Lines[0].GoodsNo : 0, 1, 1, []);
    }
    internal List<NativePremiumTime> ActivatedContracts { get; init; } = [];
    internal bool NewMail { get; init; }
    internal uint? AvatarCoins { get; init; }
    internal NativeMailRecipient? GiftDelivery { get; init; }
    internal ushort RecipientError { get; init; }
    internal IReadOnlyList<int> CreatureSlots { get; init; } = [];
    internal IReadOnlyList<int> AvatarSlots { get; init; } = [];
}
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
    private sealed record CeraOffer(NativeCeraGoods? Goods, ushort Error, int? DeliveryGroup,
        NativeCeraCapacity? Expansion, bool ExtendCharacterSlots, byte CurrentSlotLimit, NativeItemDefinition? Feed,
        NativeCeraBuyLimit? Limit, NativeCeraLimitPeriod LimitPeriod, bool HasLimitSchedule, bool BindLegacyLimit)
    {
        internal bool SkillStyle => Goods?.UnlocksSkillStyle == true;
        internal NativeCeraPackagePart[]? Package { get; init; }
        internal NativeCeraOutput? DirectPremium {get;init;}
    }

    internal uint AvatarCoins(int accountId)
    {
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT avatar_coin FROM member_avatar_coin WHERE m_id=$account";
        cmd.Parameters.AddWithValue("$account", accountId);
        return cmd.ExecuteScalar() switch
        {
            null => 0,
            long value when value is >= 0 and <= uint.MaxValue => (uint)value,
            _ => throw new InvalidDataException("账号的时装币存档数值无效。")
        };
    }

    private static uint AddAvatarCoins(SqliteConnection db, SqliteTransaction tx, int accountId, int count)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO member_avatar_coin(m_id,avatar_coin) VALUES ($account,$count)
            ON CONFLICT(m_id) DO UPDATE SET avatar_coin = (avatar_coin + excluded.avatar_coin) & 4294967295
            RETURNING avatar_coin
            """;
        cmd.Parameters.AddWithValue("$account", accountId);
        cmd.Parameters.AddWithValue("$count", (long)checked((uint)count));
        return cmd.ExecuteScalar() is long value ? checked((uint)value) : throw new InvalidDataException("时装币入账失败。");
    }


    private static int? LoadEventParameter(SqliteConnection db, SqliteTransaction migration, int eventType, long? timestamp = null)
        => LoadEventWords(db,migration,eventType,timestamp)?.First;

    private static (int First,int Second)? LoadEventWords(SqliteConnection db, SqliteTransaction migration, int eventType,long? timestamp)
    {
        using var command = db.CreateCommand();
        command.Transaction = migration;
        command.CommandText = """
            SELECT parameter1, parameter2 FROM dnf_event_log
            WHERE event_type=$event AND end_time=0 AND server_id IN (0,$realm) AND start_time<=$now
            ORDER BY start_time,log_id LIMIT 2
            """;
        command.Parameters.AddWithValue("$realm", ChannelCatalog.ActiveServerGroup);
        command.Parameters.AddWithValue("$event", eventType);
        command.Parameters.AddWithValue("$now", timestamp ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        using var rows = command.ExecuteReader();
        // StartSnapshotRows rejects duplicate active rows and out-of-word parameters.
        if (!rows.Read() || rows.GetValue(0) is not long first || first is < 0 or > ushort.MaxValue
            || rows.GetValue(1) is not long second || second is < 0 or > ushort.MaxValue || rows.Read()) return null;
        return ((int)first,(int)second);
    }
    private static void InitializeCeraSchema(SqliteConnection db, SqliteTransaction migration)
    {
        using var command = db.CreateCommand();
        command.Transaction = migration;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS dnf_event_log(log_id INTEGER PRIMARY KEY,
              event_type INTEGER NOT NULL, server_id INTEGER NOT NULL, start_time INTEGER NOT NULL,
              end_time INTEGER NOT NULL, parameter1 INTEGER NOT NULL, parameter2 INTEGER NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS native_cera_wallet(account_id INTEGER PRIMARY KEY REFERENCES accounts(id),
              cera INTEGER NOT NULL DEFAULT 0 CHECK(cera>=0), mileage INTEGER NOT NULL DEFAULT 0 CHECK(mileage>=0),
              cera_point INTEGER NOT NULL DEFAULT 0 CHECK(cera_point>=0));
            CREATE TABLE IF NOT EXISTS native_cera_received_gifts(account_id INTEGER PRIMARY KEY REFERENCES accounts(id),
              gift_cnt INTEGER NOT NULL, last_gift_time INTEGER NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS event_purchase_cnt(m_id INTEGER PRIMARY KEY REFERENCES accounts(id),
              purchase_cnt INTEGER NOT NULL CHECK(purchase_cnt BETWEEN 0 AND 65535)) STRICT;
            CREATE TABLE IF NOT EXISTS native_cera_ledger(reference TEXT PRIMARY KEY, account_id INTEGER NOT NULL REFERENCES accounts(id),
              cera_delta INTEGER NOT NULL,mileage_delta INTEGER NOT NULL,cera_point_delta INTEGER NOT NULL,
              reason TEXT NOT NULL,created_utc INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS native_cera_receipts(account_id INTEGER NOT NULL REFERENCES accounts(id),
              reference TEXT NOT NULL, character_id INTEGER NOT NULL REFERENCES characters(id), request_hash TEXT NOT NULL,
              pvf_hash TEXT NOT NULL,document TEXT NOT NULL,created_utc INTEGER NOT NULL,PRIMARY KEY(account_id,reference));
            CREATE TABLE IF NOT EXISTS native_character_contract_cube(character_id INTEGER PRIMARY KEY REFERENCES characters(id) ON DELETE CASCADE,
              enabled INTEGER NOT NULL CHECK(enabled IN (0,1)), cube INTEGER NOT NULL CHECK(cube BETWEEN 0 AND 255)) STRICT;
            CREATE TABLE IF NOT EXISTS native_account_contracts(account_id INTEGER NOT NULL REFERENCES accounts(id),
              realm INTEGER NOT NULL, type INTEGER NOT NULL, start_utc INTEGER NOT NULL, end_utc INTEGER NOT NULL,
              restrict_code INTEGER NOT NULL, PRIMARY KEY(account_id,realm,type)) STRICT;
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

    internal (NativeMailRecipient? Role, byte Count) QueryGiftRecipient(byte[] name, int sender, DateTimeOffset now)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var role = FindMailRecipient(db, tx, name);
        if (role == null || role.Character.Id == sender) return (role, 0);
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT gift_cnt,last_gift_time FROM native_cera_received_gifts WHERE account_id=$id";
        cmd.Parameters.AddWithValue("$id", role.Character.AccountId);
        long count = 0, last = 0;
        using (var row = cmd.ExecuteReader())
            if (row.Read()) { count = row.GetInt64(0); last = row.GetInt64(1); }
        var zone = TimeSpan.FromHours(8);
        if (count != 0 && DateTimeOffset.FromUnixTimeSeconds(last).ToOffset(zone).Month != now.ToOffset(zone).Month)
        {
            cmd.CommandText = "UPDATE native_cera_received_gifts SET gift_cnt=0,last_gift_time=$now WHERE account_id=$id";
            cmd.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
            RequireCeraWrite(cmd, "gift counter reset");
            count = 0;
        }
        tx.Commit();
        return (role, unchecked((byte)count));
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
        NativePvfArchive archive, NativeCeraBuyRequest request, string reference, DateTimeOffset? now = null,
        int? resetHour = null,LocalAccount? editionBuyer=null,int editionGroup=0,bool mileageShopOpen=true)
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
                    if (receipt.Lines.Any(line => line.ExpandedCharacterSlots.HasValue))
                    {
                        byte current = ReadSlotCounts(db, transaction, accountId).Limit;
                        for (int i = 0; i < receipt.Lines.Length; i++)
                            if (receipt.Lines[i].ExpandedCharacterSlots.HasValue)
                                receipt.Lines[i] = receipt.Lines[i] with { ExpandedCharacterSlots = current };
                    }
                    transaction.Commit();
                    return new(loaded, replayWallet, receipt.Lines, [], true);
                }
            var wallet = ReadCeraWallet(db, transaction, accountId); var originalWallet = wallet;
            LimitedShopRow? edition=null;
            if(editionBuyer!=null)
            {
                if(editionBuyer.Id!=accountId || request.Items.Length!=1 || request.Gift!=0 || request.BuyType!=0)
                    throw new InvalidDataException("限量购买的账号或订单无效。");
                edition=LimitedShopRows(db,transaction,editionGroup,checkoutUtc).FirstOrDefault(r=>r.Number==request.Items[0].GoodsNo);
                byte denied=edition?.Check(loaded,editionBuyer.CreatedUtc) ?? 22;
                if(denied!=0) return new(loaded,wallet,[new(denied,0,-1,request.Items[0].GoodsNo,1,1,[])],[],false);
            }
            int availableMileage = wallet.Mileage;
            var catalog = NativeCeraCatalog.For(archive); var items = NativeItemCatalog.For(archive);
            bool newMail = false;
            NativeMailRecipient? giftRecipient = null;
            int deliveredGifts = 0;
            if (request.Gift == 1)
            {
                // The standalone launcher grants GM to the entire account, including its other gift recipients.
                byte recipientError = CheckMailRecipient(db, transaction, characterId, request.Receiver, out giftRecipient, accountId);
                if (recipientError != 0)
                    return new(loaded, wallet, [], [], false) { RecipientError = recipientError };
            }
            var activatedContracts = new List<NativePremiumTime>();
            var creatureSlots = new HashSet<int>();
            var avatarSlots = new List<int>();
            var state = loaded.State; var changes = new Dictionary<int, ItemGrant>();
            uint? avatarCoins = null;
            var results = new List<NativeCeraLineResult>(); var featured = new HashSet<int>();
            var checkoutLines = new List<NativeCeraCheckoutLine>();
            var checkoutBefore = CeraAuditBalances(state, wallet);
            int weekday=(int)DateTimeOffset.FromUnixTimeSeconds(checkoutUtc).ToOffset(TimeSpan.FromHours(8)).DayOfWeek;
            int discount=0;
            foreach(var active in ActiveContracts(db,transaction,accountId,checkoutUtc))
                if(catalog.ContractsByType.TryGetValue(active.Type,out var entitlement) &&
                    (entitlement.ApplyWeekdays.Length==0 || entitlement.ApplyWeekdays.Contains(weekday)))
                    discount=Math.Max(discount,entitlement.DiscountPercent);
            int Price(int amount)=>amount-(int)((long)amount*discount/100);
            command.CommandText = "SELECT featured FROM native_cera_featured WHERE account_id=$account";
            command.Parameters.RemoveAt("$ref");
            using (var row = command.ExecuteReader()) while (row.Read()) featured.Add(row.GetInt32(0));
            CeraOffer Inspect(NativeCeraCartItem selection, int reserved)
            {
                catalog.Goods.TryGetValue(selection.GoodsNo, out var goods);
                if(edition!=null)
                    goods=new(edition.Number,10,edition.Item,edition.Count,edition.Gold,0,edition.Cera,0,0,0,edition.Featured,"limited_shop_manager");
                int? deliveryGroup = goods?.Group == 11 ? goods.MileageSubgroup : goods?.Group;
                if(edition!=null)
                {
                    deliveryGroup=edition.Item==1 ? 1 : 2;
                    if(edition.Item!=1 && items.Contains(edition.Item) && items.Get(edition.Item).Avatar is { } limitedAvatar)
                    {
                        deliveryGroup=0;
                        int period=edition.Period==byte.MaxValue ?
                            limitedAvatar.Options.FindIndex(option=>option.Sockets.Length>0) : edition.Period;
                        goods=goods! with { Expiry=period };
                    }
                }
                var expansion = goods?.Group == 2 ? NativeCeraCapacity.Required(goods.ItemId) : null;
                bool extendCharacterSlots = goods is { Group: 2, ItemId: 2660239 };
                byte currentSlotLimit = 0;
                NativeItemDefinition? feed = null;
                NativeCeraPackagePart[]? packageParts=null;
                NativeCeraOutput? directPremium=null;
                bool packageBuy=giftRecipient==null && goods!=null && (goods.Group is 7 or 9 || edition!=null) &&
                    items.Contains(goods.ItemId) && items.Get(goods.ItemId).StackableType=="[cera package]";
                catalog.BuyLimits.TryGetValue(selection.GoodsNo, out var limit);
                if(edition!=null) limit=null;
                NativeCeraLimitPeriod limitPeriod = default;
                bool hasLimitSchedule = false, bindLegacyLimit = false;
                ushort error = 0;
                if (goods == null) error = 21;
                else if(goods.Group==11 && !mileageShopOpen) error=21;
                else if (edition!=null && !packageBuy && (selection.Options.Length!=0 || selection.Additional.Length!=0 || deliveryGroup!=0 && selection.SelectType!=0))
                    error=7;
                else if (goods.Sticker == 99 || goods.GiftOnly && request.Gift == 0
                    || request.Gift == 1 && goods.GiftDisallowed) error = 8;
                else if (goods.CartDisallowed && request.Items.Length > 1) error = 1;
                else if (giftRecipient != null && (goods.Group is not (1 or 2 or 3 or 7 or 9) || expansion != null || extendCharacterSlots))
                    error = 17;
                else if (limit != null
                    && !CeraWithinPurchaseLimit(db, transaction, accountId, characterId, limit, checkoutUtc,
                        resetHour, out limitPeriod, out hasLimitSchedule, out bindLegacyLimit, reserved)) error = 113;
                else if (packageBuy)
                {
                    packageParts=NativeCeraPackage.Select(archive,items.Get(goods.ItemId),selection);
                    if (packageParts==null || goods.ItemId==27 || NativeCeraSpecialIds.Contains(goods.ItemId)) error=17;
                    else
                    {
                        long count=0;
                        foreach(var part in packageParts)
                        {
                            if(part.Item == 1)
                            {
                                if (part.Ability != 0 || part.Count > 100000 - state.Coins) { error=79; break; }
                                count++;
                                continue;
                            }
                            if(!items.Contains(part.Item)) {error=17;break;}
                            var item=items.Get(part.Item);
                            if (catalog.Contracts.TryGetValue(part.Item, out var componentContract))
                            {
                                if (part.Ability != 0 || !componentContract.SupportsCheckout) {error=17;break;}
                            }
                            else if (item.Avatar is { } suit)
                            {
                                if(part.Ability!=0 && !suit.AbilityKeys.Contains(part.Ability)) {error=17;break;}
                            }
                            else if (part.Ability!=0 || catalog.PremiumItems.Contains(part.Item) ||
                                item.StackableType is not ("[booster]" or "[booster selection]") && !CanDeliverCeraItem(item)
                                || item.Stackable && part.Count>item.StackLimit || HasConflictingItemKind(state.Items,item))
                            {error=17;break;}
                            count+=item.Stackable ? 1 : part.Count;
                        }
                        if(count>ushort.MaxValue) error=17;
                    }
                }
                else if (selection.Options.Length != 0 || selection.Additional.Length != 0) error = 17;
                else if (goods.Group == 0 || edition != null && deliveryGroup == 0)
                {
                    var avatar = items.Get(goods.ItemId).Avatar;
                    int period = edition==null ? selection.AvatarSelect : goods.Expiry;
                    if (avatar == null || selection.SelectType > 99 || period <= 0 ||
                        period >= avatar.Options.Count || period != goods.Expiry) error = edition==null ? (ushort)23 : (ushort)7;
                    else
                    {
                        var option = avatar.Options[period];
                        if (period != 4 && option.Sockets.Length > 0) error = edition==null ? (ushort)23 : (ushort)7;
                        else if (edition==null) goods = goods with { Gold=option.Gold, WinPoint=option.WinPoints, Cera=option.Cera };
                    }
                }
                else if (catalog.Contracts.TryGetValue(goods.ItemId, out var contract))
                {
                    if (goods.Group is not (2 or 7 or 9) || !contract.SupportsCheckout
                        || !items.Contains(goods.ItemId)) error = 17;
                    // CCeraShop routes gift orders to _processItemGift. The receiver activates the term on claim.
                    else if (giftRecipient != null && (goods.Expiry!=0 || !items.Get(goods.ItemId).Stackable ||
                        goods.Count>items.Get(goods.ItemId).StackLimit)) error=17;
                }
                else if(goods.ItemId==195)
                {
                    byte flag=state.SkillTreeIndex==1 ? state.OneDayLetheSecondState : state.OneDayLetheState;
                    if(giftRecipient!=null || goods.Count!=1 ||
                        !ActiveContracts(db,transaction,accountId,checkoutUtc).Any(row=>row.Type==33) ||
                        flag is not (1 or 2)) error=17;
                }
                else if (goods.ItemId==195)
                {
                    if (giftRecipient!=null || goods.Count!=1 ||
                        !ActiveContracts(db,transaction,accountId,checkoutUtc).Any(row=>row.Type==33)) error=17;
                    else if(state.OneDayLetheState is not (1 or 2) && state.OneDayLetheSecondState is not (1 or 2)) error=17;
                }
                else if (goods.UnlocksSkillStyle)
                {
                    if (!items.Contains(goods.ItemId) || catalog.PremiumItems.Contains(goods.ItemId)) error = 17;
                    else if (giftRecipient == null && state.SkillTreeIndex != -1) error = 8;
                }
                else if (extendCharacterSlots)
                {
                    currentSlotLimit = ReadSlotCounts(db, transaction, accountId).Limit;
                    if (!items.Contains(goods.ItemId) || catalog.PremiumItems.Contains(goods.ItemId)) error = 17;
                    else if (currentSlotLimit > 20) error = 8;
                }
                else if (expansion != null)
                {
                    if (!items.Contains(goods.ItemId) || catalog.PremiumItems.Contains(goods.ItemId)) error = 17;
                    else if (expansion.Current(loaded.State) != expansion.Capacity || expansion.Current(state) != expansion.Capacity)
                        error = 8;
                }
                else if (deliveryGroup == 1 && goods.ItemId == 1)
                {
                    int maximum = goods.Group == 11 ? int.MaxValue : 100000;
                    if (giftRecipient == null && goods.Count > maximum - state.Coins) error = 79;
                }
                else if (deliveryGroup is 2 or 3 or 9 || deliveryGroup == 7 && (giftRecipient != null || goods.Group == 11 ||
                    items.Contains(goods.ItemId) && items.Get(goods.ItemId).StackableType=="[usable cera package]"))
                {
                    if (!items.Contains(goods.ItemId)) error = 17;
                    else
                    {
                        try
                        {
                            var definition = items.Get(goods.ItemId);
                            if (deliveryGroup == 3)
                            {
                                if (definition.IsSupportedCreatureSupply && definition.Id != 26
                                    && goods.Count <= definition.StackLimit
                                    && (giftRecipient != null || !HasConflictingItemKind(state.Items, definition)))
                                    feed = definition;
                                else error = 17;
                            }
                            else if (giftRecipient != null)
                            {
                                if (catalog.PremiumItems.Contains(goods.ItemId) || goods.Expiry != 0
                                    || !CanDeliverCeraItem(definition) || goods.Count > definition.StackLimit)
                                    error = 17;
                            }
                            else if(deliveryGroup==9 && definition.StackableType=="[booster]")
                            {
                                var box=NativeBooster.Read(archive,definition);
                                if(box.Pools is [{Draws:1,Rewards:[var single]}] &&
                                    catalog.Contracts.TryGetValue(single.Item.ItemId,out var product) && product.Type==12)
                                    directPremium=single.Item;
                                if(goods.Expiry!=0 || goods.Count>definition.StackLimit || !box.Consume || box.Pools.Count==0 ||
                                    directPremium==null && HasConflictingItemKind(state.Items,definition) || box.Pools.SelectMany(pool=>pool.Rewards)
                                        .Any(row=>!catalog.Contracts.TryGetValue(row.Item.ItemId,out var term) || !term.SupportsCheckout))
                                    error=17;
                            }
                            else if (catalog.PremiumItems.Contains(goods.ItemId) ||
                                !(deliveryGroup==7 && definition.StackableType=="[usable cera package]" && goods.Count<=definition.StackLimit) &&
                                !CanDeliverCeraOrdinary(goods, definition)
                                || HasConflictingItemKind(state.Items, definition)) error = 17;
                        }
                        catch (Exception errorReadingProduct) when (errorReadingProduct is InvalidDataException or FileNotFoundException)
                        { error = 17; }
                    }
                }
                else error = 17;
                if (error == 0 && request.BuyType == 1 && goods!.PointDisallowed) error = 5003;
                if(error==0 && discount>0)
                    goods=goods! with {Gold=Price(goods.Gold),WinPoint=Price(goods.WinPoint),Cera=Price(goods.Cera),Mileage=Price(goods.Mileage)};
                return new(goods, error, deliveryGroup, expansion, extendCharacterSlots, currentSlotLimit,
                    feed, limit, limitPeriod, hasLimitSchedule, bindLegacyLimit) {Package=packageParts,DirectPremium=directPremium};
            }

            var offers = new CeraOffer[request.Items.Length];
            var pendingLimits = new Dictionary<uint, int>();
            int pointRefusal = -1;
            long totalCash = 0, totalGold = 0, totalWinPoints = 0, totalMileage = 0;
            for (int index = 0; index < offers.Length; index++)
            {
                var selection = request.Items[index];
                int reserved = pendingLimits.GetValueOrDefault(selection.GoodsNo);
                if (pointRefusal >= 0)
                {
                    catalog.Goods.TryGetValue(selection.GoodsNo, out var skipped);
                    offers[index] = new(skipped, 5003, null, null, false, 0, null, null, default, false, false);
                    continue;
                }
                var offer = offers[index] = Inspect(selection, reserved);
                if (offer.Error == 5003) pointRefusal = index;
                if (offer.Error != 0 || offer.Goods == null) continue;
                if (offer.Limit != null) pendingLimits[selection.GoodsNo] = reserved + 1;
                totalCash += offer.Goods.Cera;
                totalGold += offer.Goods.Gold;
                totalWinPoints += offer.Goods.WinPoint;
                totalMileage += offer.Goods.Mileage;
            }
            ushort cartError = 0;
            if (pointRefusal >= 0) cartError = 5003;
            else if (InvalidCeraCartCount(offers, catalog)) cartError = 1;
            else if (request.BuyType == 1)
            {
                if (wallet.CeraPoint < totalCash) cartError = 5002;
            }
            else if (wallet.Cera < totalCash) cartError = 11;
            else if (state.Money < totalGold) cartError = 10;
            else if (state.WinPoints < totalWinPoints) cartError = 12;
            else if (availableMileage < totalMileage) cartError = 1005;

            for (int index = 0; index < offers.Length; index++)
            {
                var selection = request.Items[index];
                var (goods, error, deliveryGroup, expansion, extendCharacterSlots, currentSlotLimit,
                    feed, limit, limitPeriod, hasLimitSchedule, bindLegacyLimit) = offers[index];
                var action = CeraCartAction.Reply;
                var packageParts=offers[index].Package;
                var packageOutputs=new List<NativeCeraOutput>();
                if (pointRefusal >= 0)
                {
                    if (index == pointRefusal) action = CeraCartAction.Abort;
                    else if (index > pointRefusal || error == 0) action = CeraCartAction.Suppress;
                }
                else if (cartError != 0 && error == 0) action = CeraCartAction.Aggregate;
                NativeCeraLineResult Result(ushort error) => new(error, request.Gift, packageParts!=null && error==0 ? 7 : edition!=null ? -1 : goods?.Group ?? -1,
                    selection.GoodsNo, index + 1, request.Items.Length, packageOutputs.ToArray()) { CartAction = action };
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
                if (action != CeraCartAction.Reply) error = cartError;
                // A previous accepted line can change capacity, coin totals, slot limits or scoped limits.
                if (error == 0 && index > 0 && (limit != null || expansion != null || extendCharacterSlots || offers[index].SkillStyle || deliveryGroup == 1))
                {
                    (goods, error, deliveryGroup, expansion, extendCharacterSlots, currentSlotLimit,
                        feed, limit, limitPeriod, hasLimitSchedule, bindLegacyLimit) = Inspect(selection, 0);
                }
                if (error == 0 && goods != null)
                {
                    if ((request.BuyType == 0 ? wallet.Cera : wallet.CeraPoint) < goods.Cera)
                        error = request.BuyType == 0 ? (ushort)11 : (ushort)5002;
                    if (state.Money < goods.Gold) error = 10;
                    if (state.WinPoints < goods.WinPoint) error = 12;
                    if (availableMileage < goods.Mileage) error = 1005;
                    if (goods.Featured != 0 && featured.Contains(goods.Featured)) error = 20;
                }
                if (error != 0 || goods == null)
                {
                    if (error == 113 && bindLegacyLimit && limit != null
                        && !CeraWithinPurchaseLimit(db, transaction, accountId, characterId, limit, checkoutUtc,
                            resetHour, out limitPeriod, out _, out bindLegacyLimit, 0) && bindLegacyLimit)
                        BindCeraLegacyLimit(db, transaction, accountId, characterId, limit, limitPeriod.ActivityBeginUtc);
                    CompleteLine(error);
                    continue;
                }
                WorldState delivered;
                if (giftRecipient != null)
                {
                    // _processCoinGift carries the paid-coin kind in avatar_select and quantity in add_info.
                    var gift = goods.Group == 1 ? new WorldItem("mail", 0, 1, goods.Count, 2, true, ushort.MaxValue)
                        : NativeItemFactory.Standalone.CreateDefault(items.Get(goods.ItemId), goods.Count, 0, goods.Count);
                    InsertMail(db, transaction, giftRecipient.Character.Id, characterId, loaded.Character.Name,
                        CashShopMailText(archive, loaded.Character.Name), 0,
                        gift with { Location = feed == null ? "mail" : "creature" }, checkoutUtc, 0);
                    deliveredGifts++;
                    delivered = state;
                }
                else if(offers[index].DirectPremium is {} premium)
                {
                    ActivatePackageContract(db,transaction,accountId,catalog,premium.ItemId,
                        checked(goods.Count*premium.Count),checkoutUtc,activatedContracts);
                    delivered=state;
                }
                else if (packageParts!=null)
                {
                    foreach(var part in packageParts)
                    {
                        if (part.Item == 1)
                        {
                            state=state.CreditPaidCoins(part.Count);
                            packageOutputs.Add(new(part.Item,part.Count));
                            continue;
                        }
                        if (catalog.Contracts.ContainsKey(part.Item))
                        {
                            ActivatePackageContract(db,transaction,accountId,catalog,part.Item,part.Count,checkoutUtc,activatedContracts);
                            packageOutputs.Add(new(part.Item,part.Count));
                            continue;
                        }
                        var item=items.Get(part.Item);
                        int copies=item.Stackable ? 1 : part.Count;
                        for(int copy=0;copy<copies;copy++)
                        {
                            if(item.Avatar is { } suit)
                            {
                                var sockets=suit.Options.FirstOrDefault(option=>option.Sockets.Length>0)?.Sockets ?? [];
                                int slot=Enumerable.Range(0,105).FirstOrDefault(s=>!state.Items.Any(i=>i.Location=="avatar" && i.Slot==s),-1);
                                var outfit=CreateAvatar(db,transaction,item,characterId,Math.Max(slot,0),part.Ability,
                                    new(item.PeriodDays,0,0,0,sockets),checkoutUtc);
                                if (slot>=0) { state=state with {Items=[..state.Items,outfit]}; avatarSlots.Add(slot); }
                                else
                                {
                                    InsertMail(db,transaction,characterId,characterId,loaded.Character.Name,CashShopMailText(archive),
                                        0,outfit,checkoutUtc,0);
                                    newMail=true;
                                }
                                packageOutputs.Add(new(item.Id,Runtime.NativeLibcRandom.Shared.NextInt31()));
                            }
                            else
                            {
                                int quantity=item.Stackable ? part.Count : 1;
                                var component=NativeItemFactory.Standalone.CreateDefaultForInventoryAttempt(item,quantity);
                                state=DeliverShopItem(component,0);
                                packageOutputs.Add(new(item.Id,component.WireAddInfo));
                            }
                        }
                    }
                    delivered=state;
                }
                else if (goods.Group == 0 || edition != null && deliveryGroup == 0)
                {
                    var definition = items.Get(goods.ItemId);
                    var occupied = state.Items.Where(i=>i.Location=="avatar").Select(i=>i.Slot).ToHashSet();
                    var available = new Queue<int>(Enumerable.Range(0,105).Where(slot=>!occupied.Contains(slot)));
                    if (edition==null && available.Count==0) { CompleteLine(4); continue; }
                    int quantity=edition?.Count??1;
                    var inventory=state.Items.ToList();
                    for(int copy=0;copy<quantity;copy++)
                    {
                        bool fits=available.TryDequeue(out int slot);
                        var avatar=CreateAvatar(db,transaction,definition,characterId,slot,selection.SelectType,
                            definition.Avatar!.Options[goods.Expiry],checkoutUtc);
                        if (fits) { inventory.Add(avatar); avatarSlots.Add(slot); }
                        else
                        {
                            InsertMail(db,transaction,characterId,characterId,loaded.Character.Name,CashShopMailText(archive),
                                0,avatar,checkoutUtc,0);
                            newMail=true;
                        }
                    }
                    delivered=state with {Items=inventory.ToArray()};
                }
                else if (deliveryGroup == 1) delivered = state.CreditPaidCoins(goods.Count);
                else if (catalog.Contracts.TryGetValue(goods.ItemId, out var contract))
                {
                    var remaining = ActivateContract(db, transaction, accountId, contract, checkoutUtc, goods.Count,
                        catalog.RestrictCodes.GetValueOrDefault(contract.TargetItem));
                    activatedContracts.Add(remaining);
                    delivered = state;
                }
                else if(goods.ItemId==195)
                {
                    loaded=ConfirmLethePurchase(db,transaction,accountId,loaded with {State=state},archive);
                    state=loaded.State;
                    activatedContracts.Add(new NativePremiumTime(33,0));
                    delivered=state;
                }
                else if (goods.ItemId==195)
                {
                    loaded=ConfirmLethePurchase(db,transaction,accountId,loaded with {State=state},archive);
                    state=loaded.State;
                    activatedContracts.Add(new NativePremiumTime(33,0));
                    delivered=state;
                }
                else if (offers[index].SkillStyle)
                    delivered = NativeCharacterSkillGrants.For(archive).ActivateSkillStyle(loaded with { State = state }, template);
                else if (extendCharacterSlots)
                {
                    using var extend = db.CreateCommand();
                    extend.Transaction = transaction;
                    extend.CommandText = "UPDATE accounts SET slot_limit=slot_limit+1 WHERE id=$account AND slot_limit=$limit";
                    extend.Parameters.AddWithValue("$account", accountId);
                    extend.Parameters.AddWithValue("$limit", currentSlotLimit);
                    RequireCeraWrite(extend, "character slot expansion");
                    delivered = state;
                }
                else if (expansion != null) delivered = expansion.Apply(state);
                else if (feed != null)
                {
                    var food = NativeItemFactory.Standalone.CreateDefault(feed, goods.Count, 0);
                    if (TryInsertCreatureSupply(state, food, feed, out delivered, out int slot)) creatureSlots.Add(slot);
                    else
                    {
                        InsertMail(db, transaction, characterId, characterId, loaded.Character.Name, CashShopMailText(archive),
                            0, food with { Location = "creature" }, checkoutUtc, 0);
                        newMail = true;
                    }
                }
                else
                {
                    var product = NativeItemFactory.Standalone.CreateDefaultForInventoryAttempt(items.Get(goods.ItemId),
                        goods.Count, goods.Count);
                    delivered = DeliverShopItem(product, 0);
                }
                state = delivered with { Money = delivered.Money - goods.Gold, WinPoints = delivered.WinPoints - goods.WinPoint };
                availableMileage -= goods.Mileage;
                wallet = wallet with { Cera = wallet.Cera - (request.BuyType == 0 ? goods.Cera : 0),
                    CeraPoint = wallet.CeraPoint - (request.BuyType == 1 ? goods.Cera : 0),
                    Mileage = CeraAuditInt32((long)wallet.Mileage - goods.Mileage + catalog.EarnedMileage(goods)) };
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
                if (goods.Group != 11 && catalog.PurchaseRewards.TryGetValue(goods.GoodsNo, out var thresholds))
                {
                    int count = IncrementCeraPurchaseCount(db, transaction, accountId);
                    // The native search keeps the last qualifying row in script order.
                    var reward = Array.FindLast(thresholds, row => row.Threshold <= count);
                    if (reward?.ItemId == 1) state = state.CreditPaidCoins(reward.Value);
                    else if (reward?.ItemId == 5)
                        wallet = wallet with { Mileage = CeraAuditInt32(wallet.Mileage + (long)goods.Cera * reward.Value / 1000) };
                    else if (reward != null && items.Contains(reward.ItemId))
                    {
                        var definition = items.Get(reward.ItemId);
                        if (definition.InventoryCategory is not (5 or 6 or 7 or 8))
                        {
                            var item = NativeItemFactory.Standalone.CreateDefaultForInventoryAttempt(definition,
                                definition.Stackable ? reward.Value : 1, reward.Value);
                            state = DeliverShopItem(item, MailExpiration(DateTimeOffset.FromUnixTimeSeconds(checkoutUtc)));
                        }
                    }
                }
                NativeCeraOutput? bonus = null;
                if (goods.Group != 11 && index + 1 == request.Items.Length && CeraBonusRate is int rate)
                {
                    // ProcessBuyRequestEx resets used CERA at the start of each cart.
                    bonus = catalog.DrawBonus(originalWallet.Cera - wallet.Cera, rate, Runtime.NativeLibcRandom.Shared.GetRandInt);
                    if (bonus != null)
                    {
                        if (bonus.ItemId != 1 && bonus.ItemId == catalog.AvatarCoinItem)
                            avatarCoins = AddAvatarCoins(db, transaction, accountId, bonus.Count);
                        else
                        {
                            state = DeliverCeraBonus(db, transaction, loaded.Character, state, changes, archive, catalog,
                                bonus, checkoutUtc, out bool mailedBonus);
                            newMail |= mailedBonus;
                        }
                    }
                }
                CompleteLine(0);
                if (offers[index].SkillStyle && giftRecipient == null) results[index] = results[index] with { UnlockedSkillStyle = true };
                if (extendCharacterSlots)
                    results[index] = results[index] with { ExpandedCharacterSlots = checked((byte)(currentSlotLimit + 1)) };
                if (bonus != null || expansion != null || feed != null)
                    results[index] = results[index] with { Bonus = bonus, CreatureItemId = giftRecipient == null ? feed?.Id : null,
                        CapacityChange = expansion == null ? null : expansion with { Capacity = expansion.Current(state) } };
            }
            WorldState DeliverShopItem(WorldItem item, long mailExpiry)
            {
                if (item.ItemId == catalog.AvatarCoinItem)
                {
                    avatarCoins = AddAvatarCoins(db, transaction, accountId, item.WireAddInfo);
                    return state;
                }
                if (TryInsertPreparedItems(state, [item], items, out var inserted))
                {
                    foreach (var change in inserted.Changed)
                        changes[change.Slot] = change with { Count = change.Count + (changes.GetValueOrDefault(change.Slot)?.Count ?? 0) };
                    return inserted.State;
                }
                InsertMail(db, transaction, characterId, characterId, loaded.Character.Name, CashShopMailText(archive),
                    0, item with { Location = "cashshop" }, checkoutUtc, mailExpiry);
                newMail = true;
                return state;
            }
            if (activatedContracts.Count > 0)
            {
                loaded = ReconcileContractSkills(db,transaction,loaded with { State = state },archive);
                state = loaded.State;
            }
            ValidateWorldState(loaded.Character, state);
            SaveWorldAndItems(db, transaction, characterId, state);
            WriteCeraWallet(db, transaction, accountId, wallet);
            if (deliveredGifts > 0)
            {
                using var gifts = db.CreateCommand();
                gifts.Transaction = transaction;
                gifts.CommandText = """
                    INSERT INTO native_cera_received_gifts(account_id,gift_cnt,last_gift_time) VALUES($owner,$count,$now)
                    ON CONFLICT(account_id) DO UPDATE SET gift_cnt=gift_cnt+excluded.gift_cnt,last_gift_time=excluded.last_gift_time
                    """;
                gifts.Parameters.AddWithValue("$owner", giftRecipient!.Character.AccountId);
                gifts.Parameters.AddWithValue("$count", deliveredGifts);
                gifts.Parameters.AddWithValue("$now", checkoutUtc);
                RequireCeraWrite(gifts, "gift count");
            }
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
            if(edition!=null && lines[0].Error==0)
            {
                command.Parameters.Clear();
                command.CommandText="""
                    UPDATE limited_shop_manager SET sell_cnt=sell_cnt+1 WHERE server_id=$group AND ipg_no=$no
                    AND sell_cnt=$sold AND (total_cnt=-1 OR sell_cnt<total_cnt)
                    """;
                command.Parameters.AddWithValue("$group",editionGroup); command.Parameters.AddWithValue("$no",(long)edition.Number);
                command.Parameters.AddWithValue("$sold",edition.Sold);
                RequireCeraWrite(command,"limited shop inventory");
            }
            transaction.Commit();
            return new(loaded with { State = state }, wallet, lines, changed, false)
            { ActivatedContracts = activatedContracts, NewMail = newMail, CreatureSlots = creatureSlots.Order().ToArray(), AvatarSlots=avatarSlots, AvatarCoins = avatarCoins,
                GiftDelivery = deliveredGifts > 0 ? giftRecipient : null };
        }
    }

    private static bool InvalidCeraCartCount(CeraOffer[] offers, NativeCeraCatalog catalog)
    {
        var restrictedGoods = new HashSet<uint>();
        var specialTypes = new HashSet<ushort>();
        var packageIds = new HashSet<int>();
        bool contiguous = true;
        foreach (var offer in offers)
        {
            if (offer.Error != 0 || offer.Goods is not { } goods)
            {
                contiguous = false;
                continue;
            }
            if ((!goods.StackBuy || catalog.RestrictedItems.Contains(goods.ItemId)) && !restrictedGoods.Add(goods.GoodsNo))
                return true;
            // The native special-type and item-ID loops end at the first absent preflight row.
            if (!contiguous) continue;
            if (packageIds.Contains(goods.ItemId)) return true;
            if (goods.Group == 7) packageIds.Add(goods.ItemId);
            ushort specialType = offer.Expansion?.SpecialType ?? (offer.ExtendCharacterSlots ? (ushort)8 : offer.SkillStyle ? (ushort)10 : (ushort)0);
            if (specialType != 0 && !specialTypes.Add(specialType)) return true;
        }
        return false;
    }

    private static int IncrementCeraPurchaseCount(SqliteConnection db, SqliteTransaction tx, int accountId)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            INSERT INTO event_purchase_cnt(m_id,purchase_cnt) VALUES($account,1)
            ON CONFLICT(m_id) DO UPDATE SET purchase_cnt=(purchase_cnt+1) & 65535
            RETURNING purchase_cnt
            """;
        command.Parameters.AddWithValue("$account", accountId);
        return command.ExecuteScalar() is long count and >= 0 and <= ushort.MaxValue
            ? (int)count : throw new InvalidDataException("商城累计购买次数写入失败。");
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
                || result.Outputs == null || result.Outputs.Length > ushort.MaxValue || result.Outputs.Any(output => output == null)
                || result.ExpandedCharacterSlots.HasValue && (result.Error != 0 || result.Group != 2 || result.ExpandedCharacterSlots is 0 or > 21)
                || result.UnlockedSkillStyle && (result.Error != 0 || result.Gift != 0 || result.Group is not (2 or 7 or 9))
                || result.Bonus is { } bonus && (result.Error != 0 || result.Order != result.CartCount || bonus.ItemId <= 0
                    || bonus.Count is <= 0 or > ushort.MaxValue))
                throw new InvalidDataException($"CERA receipt line {index + 1} is corrupt.");
        }
        if (receipt.Lines.Any(line => !Enum.IsDefined(line.CartAction)))
            throw new InvalidDataException("Unrecognized CERA cart disposition.");
        if (Array.Find(receipt.Lines, line => line.CartAction == CeraCartAction.Aggregate) is { } cartFailure
            && (cartFailure.Error is not (1 or 10 or 11 or 12 or 1005 or 5002)
                || receipt.Lines.Any(line => line.Error == 0 || line.CartAction != CeraCartAction.Reply
                    && (line.CartAction != CeraCartAction.Aggregate || line.Error != cartFailure.Error))))
            throw new InvalidDataException("CERA cart budget failure receipt is inconsistent.");
        var aborts = receipt.Lines.Where(line => line.CartAction == CeraCartAction.Abort).ToArray();
        if (aborts.Length > 1 || aborts.Length == 0 && receipt.Lines.Any(line => line.CartAction == CeraCartAction.Suppress))
            throw new InvalidDataException("Missing or repeated CERA payment policy refusal.");
        if (aborts.Length == 1 && (aborts[0].Error != 5003 || request.BuyType != 1
            || receipt.Lines.Any(line => line.Error == 0 || line.CartAction == CeraCartAction.Suppress && line.Error != 5003
                || line.Order > aborts[0].Order && line.CartAction != CeraCartAction.Suppress)))
            throw new InvalidDataException("Inconsistent CERA point payment refusal.");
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
                || result.UnlockedSkillStyle && line.ItemId != 821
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

    private static WorldState DeliverCeraBonus(SqliteConnection db, SqliteTransaction transaction,
        LocalCharacter character, WorldState state, Dictionary<int, ItemGrant> changes, NativePvfArchive archive,
        NativeCeraCatalog catalog, NativeCeraOutput bonus, long checkoutUtc, out bool newMail)
    {
        newMail = false;
        if (bonus.ItemId <= 0 || bonus.Count is <= 0 or > ushort.MaxValue)
            throw new InvalidDataException("商城活动赠品的物品或数量无效。");
        if (bonus.ItemId == 1)
        {
            if (state.Coins > int.MaxValue - bonus.Count) throw new InvalidDataException("活动复活币超出存档范围。");
            return state.CreditPaidCoins(bonus.Count);
        }
        var items = NativeItemCatalog.For(archive);
        var item = items.Get(bonus.ItemId);
        bool directStack = item.Stackable && item.StackableType is "[booster]" or "[booster selection]";
        if (!directStack && (catalog.PremiumItems.Contains(item.Id) || !CanDeliverCeraItem(item)))
            throw new InvalidDataException($"商城活动赠品 {item.Id} 需要专用发放流程。");
        if (item.Id is 29147 or 29392 or 29741 or 30038 or 30305)
            throw new InvalidDataException($"商城活动赠品 {item.Id} 需要强化装备发放流程。");

        int remaining = bonus.Count;
        byte[]? mailText = null;
        while (remaining > 0)
        {
            int count = Math.Min(remaining, item.StackLimit);
            if (count <= 0) throw new InvalidDataException($"商城活动赠品 {item.Id} 的堆叠上限无效。");
            if (TryInsertNativeItems(state, [(item.Id, count)], items, out var inserted, equipAddInfo: bonus.Count))
            {
                state = inserted.State;
                foreach (var change in inserted.Changed)
                    changes[change.Slot] = change with { Count = change.Count + (changes.GetValueOrDefault(change.Slot)?.Count ?? 0) };
            }
            else
            {
                mailText ??= directStack ? [] : CashShopMailText(archive);
                var attachment = NativeItemFactory.Standalone.CreateDefault(item, count, 0, bonus.Count) with { Location = "mail" };
                InsertMail(db, transaction, character.Id, character.Id, character.Name, mailText, 0, attachment, checkoutUtc, 0);
                newMail = true;
            }
            remaining -= count;
        }
        return state;
    }

    private static byte[] CashShopMailText(NativePvfArchive archive, byte[]? giftSender = null)
    {
        var key = giftSender == null ? "game_server_msg_104"u8 : "game_server_msg_02"u8;
        var source = NativeScriptStrings.For(archive).Lookup(4, key, required: true);
        ReadOnlySpan<byte> message = Encoding.UTF8.GetBytes(Encoding.GetEncoding(950).GetString(source.Span));
        if (giftSender != null)
        {
            int at = message.IndexOf("%s"u8);
            if (at < 0 || message[(at + 2)..].IndexOf("%s"u8) >= 0 || message.Length - 2 + giftSender.Length > 255)
                throw new InvalidDataException("PVF 商城赠礼正文格式无效。");
            return [..message[..at], ..giftSender, ..message[(at + 2)..]];
        }
        if (message.Length > 511) throw new InvalidDataException("PVF 商城邮件文本超出协议范围。");
        return message.ToArray();
    }

    private static bool CanDeliverCeraOrdinary(NativeCeraGoods goods, NativeItemDefinition item) =>
        goods.Group != 9 && goods.Expiry == 0 && (item.Stackable || goods.Count == 1) && CanDeliverCeraItem(item);

    private static bool CanDeliverCeraItem(NativeItemDefinition item)
    {
        // The original IsSpecialItem table below is executable business dispatch,
        // not a product/price override. Those IDs must never be inserted as plain items.
        if (item.RandomOption || NativeCeraSpecialIds.Contains(item.Id)
            || item.Id is >= 57 and <= 62 || item.InventoryCategory is not (1 or 2 or 3 or 4 or 9 or 10)
            || item.StackableType is "[cera package]" or "[cera booster]" or "[booster]" or "[booster random]"
                or "[booster selection]" or "[contract]") return false;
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
        out NativeCeraLimitPeriod period, out bool hasSchedule, out bool bindLegacyLimit, int reserved)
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
            return ReadCeraLimitCount(command.ExecuteScalar() ?? 0L, limit.GoodsNo, "recurring window") < limit.Limit - reserved;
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
        return legacyCount < limit.Limit - currentCount - reserved;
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
