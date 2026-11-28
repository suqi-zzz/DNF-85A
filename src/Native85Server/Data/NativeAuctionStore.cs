using Microsoft.Data.Sqlite;
using System.Buffers.Binary;
using System.Text.Json;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeAuctionListing(byte[] AuctionId, int Price, int InstantPrice,
    byte[] CounterpartyName, long ExpiresUtc, byte[] ItemData);
internal sealed record NativeAuctionCancellation(byte Error, int BuyerAccount = 0, int BuyerCharacter = 0);
internal sealed record NativeGoldListingResult(LoadedCharacter Loaded, byte Error,
    NativeAuctionLimit? Restricted = null, bool Replay = false);

internal sealed partial class LocalStore
{
    private static void CreateAuctionSchema(SqliteConnection db, SqliteTransaction migration)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = migration;
        // Use the native eight bytes as the identifier, including keys above SQLite's signed range.
        // The final 87 bytes are DnfItemInfo, avatar emblems and expansion data in display form.
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS native_gold_auction_listings(
              auction_id BLOB NOT NULL UNIQUE CHECK(length(auction_id)=8),
              seller_id INTEGER NOT NULL REFERENCES characters(id),
              buyer_id INTEGER REFERENCES characters(id),
              price INTEGER NOT NULL, instant_price INTEGER NOT NULL,
              expires_utc INTEGER NOT NULL, item_data BLOB NOT NULL CHECK(length(item_data)=87)
            ) STRICT;
            CREATE INDEX IF NOT EXISTS native_gold_auction_seller ON native_gold_auction_listings(seller_id);
            CREATE INDEX IF NOT EXISTS native_gold_auction_buyer ON native_gold_auction_listings(buyer_id) WHERE buyer_id IS NOT NULL;
            CREATE INDEX IF NOT EXISTS native_gold_auction_item ON native_gold_auction_listings(substr(item_data,2,4));
            CREATE INDEX IF NOT EXISTS native_gold_auction_expiry ON native_gold_auction_listings(expires_utc) WHERE buyer_id IS NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS native_gold_auction_owner_key ON native_gold_auction_listings(auction_id,seller_id);
            CREATE TABLE IF NOT EXISTS native_gold_auction_escrow(
              auction_id BLOB PRIMARY KEY NOT NULL, seller_id INTEGER NOT NULL,
              item_document TEXT NOT NULL, deposit INTEGER NOT NULL CHECK(deposit>=0 AND deposit<=2147483647),
              sender_name BLOB NOT NULL CHECK(length(sender_name) BETWEEN 1 AND 29),
              expiry_text BLOB NOT NULL CHECK(length(expiry_text)<=511),
              FOREIGN KEY(auction_id,seller_id) REFERENCES native_gold_auction_listings(auction_id,seller_id) ON DELETE CASCADE
            ) STRICT;
            CREATE TABLE IF NOT EXISTS native_gold_auction_expirations(
              auction_id BLOB PRIMARY KEY NOT NULL CHECK(length(auction_id)=8),
              seller_id INTEGER NOT NULL REFERENCES characters(id),
              expires_utc INTEGER NOT NULL, settled_utc INTEGER NOT NULL,
              final_price INTEGER NOT NULL, item_data BLOB NOT NULL CHECK(length(item_data)=87),
              item_document TEXT NOT NULL, deposit INTEGER NOT NULL,
              seller_postal_id INTEGER NOT NULL
            ) STRICT;
            CREATE TABLE IF NOT EXISTS native_gold_auction_terms(
              auction_id BLOB PRIMARY KEY NOT NULL REFERENCES native_gold_auction_escrow(auction_id) ON DELETE CASCADE,
              item_name TEXT NOT NULL, category INTEGER NOT NULL CHECK(category BETWEEN 0 AND 65535),
              trade_limited INTEGER NOT NULL CHECK(trade_limited IN (0,1))
            ) STRICT;
            CREATE TABLE IF NOT EXISTS native_gold_auction_bid_escrow(
              auction_id BLOB PRIMARY KEY REFERENCES native_gold_auction_listings(auction_id) ON DELETE CASCADE,
              buyer_id INTEGER NOT NULL REFERENCES characters(id),
              reserved_gold INTEGER NOT NULL CHECK(reserved_gold>0 AND reserved_gold<=2147483647)
            ) STRICT;
            CREATE TABLE IF NOT EXISTS native_gold_auction_registrations(
              seller_id INTEGER NOT NULL REFERENCES characters(id), reference TEXT NOT NULL,
              auction_id BLOB NOT NULL UNIQUE CHECK(length(auction_id)=8),
              request TEXT NOT NULL, PRIMARY KEY(seller_id,reference)
            ) STRICT;
            CREATE TABLE IF NOT EXISTS native_gold_auction_bids(
              buyer_id INTEGER NOT NULL REFERENCES characters(id), reference TEXT NOT NULL, request TEXT NOT NULL,
              auction_id BLOB NOT NULL CHECK(length(auction_id)=8), price INTEGER NOT NULL,
              previous_buyer_id INTEGER, previous_refund_postal_id INTEGER,
              PRIMARY KEY(buyer_id,reference)
            ) STRICT;
            CREATE TABLE IF NOT EXISTS native_gold_auction_sales(
              auction_id BLOB PRIMARY KEY NOT NULL CHECK(length(auction_id)=8), seller_id INTEGER NOT NULL, buyer_id INTEGER NOT NULL,
              instant INTEGER NOT NULL CHECK(instant IN (0,1)), settled_utc INTEGER NOT NULL,
              price INTEGER NOT NULL, deposit INTEGER NOT NULL, commission INTEGER NOT NULL,
              seller_postal_id INTEGER NOT NULL, buyer_postal_id INTEGER NOT NULL,
              item_data BLOB NOT NULL, item_document TEXT NOT NULL
            ) STRICT;
            CREATE TABLE IF NOT EXISTS native_gold_auction_partial_sales(
              buyer_id INTEGER NOT NULL REFERENCES characters(id), reference TEXT NOT NULL, request TEXT NOT NULL,
              auction_id BLOB NOT NULL CHECK(length(auction_id)=8), seller_id INTEGER NOT NULL,
              settled_utc INTEGER NOT NULL, quantity INTEGER NOT NULL, price INTEGER NOT NULL,
              deposit INTEGER NOT NULL, commission INTEGER NOT NULL, buyer_postal_id INTEGER NOT NULL, seller_postal_id INTEGER NOT NULL,
              PRIMARY KEY(buyer_id,reference)
            ) STRICT;
            CREATE TABLE IF NOT EXISTS native_gold_auction_prices(
              item_id INTEGER NOT NULL, upgrade INTEGER NOT NULL, refine INTEGER NOT NULL,
              average INTEGER NOT NULL, published INTEGER NOT NULL, PRIMARY KEY(item_id,upgrade,refine)
            ) STRICT;
            CREATE TABLE IF NOT EXISTS native_gold_auction_cancellations(
              auction_id BLOB PRIMARY KEY NOT NULL CHECK(length(auction_id)=8),
              seller_id INTEGER NOT NULL REFERENCES characters(id), buyer_id INTEGER REFERENCES characters(id),
              settled_utc INTEGER NOT NULL, final_price INTEGER NOT NULL,
              item_data BLOB NOT NULL CHECK(length(item_data)=87), item_document TEXT NOT NULL,
              seller_postal_id INTEGER NOT NULL, buyer_postal_id INTEGER
            ) STRICT;
            """;
        cmd.ExecuteNonQuery();
    }

    private static void SaveGoldAuctionTerms(SqliteCommand cmd, byte[] key, GoldAuctionTerms terms)
    {
        cmd.CommandText = """
            INSERT INTO native_gold_auction_terms(auction_id,item_name,category,trade_limited)
            VALUES($key,$name,$category,$limited)
            ON CONFLICT(auction_id) DO UPDATE SET item_name=excluded.item_name, category=excluded.category,
                                                 trade_limited=excluded.trade_limited
            """;
        cmd.Parameters.Clear();
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$name", terms.Name);
        cmd.Parameters.AddWithValue("$category", terms.Category);
        cmd.Parameters.AddWithValue("$limited", terms.TradeLimited);
        cmd.ExecuteNonQuery();
    }

    internal void BindLegacyGoldAuctionTerms(NativePvfResources settings, Action<string> log)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT e.auction_id,l.item_data,e.item_document FROM native_gold_auction_escrow e
            JOIN native_gold_auction_listings l USING(auction_id)
            LEFT JOIN native_gold_auction_terms t USING(auction_id) WHERE t.auction_id IS NULL
            """;
        var missing = new List<(byte[] Key, byte[] Display, string Document)>();
        using (var rows = cmd.ExecuteReader())
            while (rows.Read())
                missing.Add(((byte[])rows[0], (byte[])rows[1], rows.GetString(2)));
        foreach (var (key, display, document) in missing)
        {
            try
            {
                var item = ReadAuctionAttachment(display, document);
                if (CurrentGoldTerms(settings, item) is { } terms)
                    SaveGoldAuctionTerms(cmd, key, terms);
                else
                    log($"AUCTION_MIGRATION deferred listing={Convert.ToHexString(key)} item={item.ItemId}");
            }
            catch (Exception error) when (error is InvalidDataException or JsonException)
            {
                log($"AUCTION_MIGRATION deferred listing={Convert.ToHexString(key)} reason={error.Message}");
            }
        }
        tx.Commit();
    }

    internal NativeGoldListingResult RegisterGoldAuction(int account, int character, NativeGoldListingRequest request,
        CharacterTemplate template, NativePvfResources settings, NativeAuctionLetters letters, long now, string reference)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var loaded = LoadCharacter(db, tx, account, character, template, settings.Archive);
        var state = loaded.State;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        string document = JsonSerializer.Serialize(request);
        cmd.Parameters.AddWithValue("$seller", character);
        cmd.Parameters.AddWithValue("$reference", reference);
        cmd.CommandText = "SELECT request FROM native_gold_auction_registrations WHERE seller_id=$seller AND reference=$reference";
        if (cmd.ExecuteScalar() is string previous) return previous == document ? new(loaded, 0, Replay:true) : new(loaded, 145);
        if (!settings.Auction.Items.TryGetValue(request.ItemId, out var auctionItem)) return new(loaded,145);
        if (settings.Auction.Blocked(request.ItemId, now) is { } limit) return new(loaded, 7, limit);
        var definition = NativeItemCatalog.For(settings.Archive).Get(request.ItemId);
        if (request.Price < -1 || request.InstantPrice < -1 || request.InstantPrice != -1 && request.Price >= request.InstantPrice ||
            definition.Stackable && ((long)request.Price * request.Count > int.MaxValue || (long)request.InstantPrice * request.Count > int.MaxValue))
            return new(loaded,152);
        cmd.CommandText = "SELECT COUNT(*) FROM native_gold_auction_listings WHERE seller_id=$seller";
        bool auctionContract = ActiveContracts(db, tx, account, now).Any(row => row.Type == 29);
        if ((long)cmd.ExecuteScalar()! >= (auctionContract ? 30 : NativeAuctionCatalog.OrdinaryListingLimit)) return new(loaded,151);
        if (state.Money < NativeAuctionCatalog.RegistrationDeposit) return new(loaded,144);
        if (request.Space is not (0 or 7) || request.ItemId == 4332) return new(loaded,145);
        bool feed = request.Space == 7;
        var owned = state.Items.SingleOrDefault(item => item.Location == (feed ? "creature" : "main") && item.Slot == request.Slot);
        if (owned == null || owned.ItemId != request.ItemId) return new(loaded,145);
        if (owned.UnlockAtUtc.HasValue) return new(loaded,213);
        if (feed)
        {
            if (definition.StackableType != "[feed]" || !owned.Stackable || owned.Identity != null ||
                request.Slot is < 189 or > 237) return new(loaded,145);
        }
        else if (definition.InventoryCategory is not (1 or 2 or 3 or 4 or 9 or 10) || request.Slot < 3 ||
            request.Slot > 8 && !definition.StorageSlots(state.InventoryCapacity).Contains(request.Slot)) return new(loaded,145);
        if (request.Count <= 0 || request.Count > owned.Count || !owned.Stackable && request.Count != 1) return new(loaded,146);
        if (!auctionContract && definition.CashPrice != 0 && !definition.AuctionFree) return new(loaded,149);
        if (owned.Stackable != definition.Stackable || !definition.Packagable || definition.AttachType is "[account]" or "[trade]" or "[trade delete]" ||
            definition.AttachType == "[sealing]" && owned.SealState != 1 || definition.RandomOption ||
            definition.PeriodDays != 0 || definition.ExpirationDate != 0 || definition.InventoryCategory is 5 or 6 or 8 ||
            definition.InventoryCategory == 7 && definition.StackableType != "[feed]") return new(loaded,145);
        if (definition.Stackable && definition.AttachType == "[trade limit]" && (owned.Attributes >> 5) == 0)
            return new(loaded,114);
        if (owned.Identity != null && request.Count != owned.Count) return new(loaded,146);

        var item = owned with { Location=feed ? "creature" : "auction", Slot=0, Count=request.Count };
        var display = new byte[87];
        display[0] = item.SealState; display[5] = item.Attributes;
        BinaryPrimitives.WriteInt32LittleEndian(display.AsSpan(1), item.ItemId);
        BinaryPrimitives.WriteInt32LittleEndian(display.AsSpan(6), item.WireAddInfo);
        BinaryPrimitives.WriteUInt16LittleEndian(display.AsSpan(10), checked((ushort)item.Durability));
        display[16] = item.AmplifyType;
        BinaryPrimitives.WriteUInt16LittleEndian(display.AsSpan(17), item.AmplifyValue);
        if (item.Identity is { } identity)
        {
            BinaryPrimitives.WriteInt32LittleEndian(display.AsSpan(19), identity.ServerId);
            BinaryPrimitives.WriteInt32LittleEndian(display.AsSpan(23), identity.CreatedUtc);
            BinaryPrimitives.WriteUInt16LittleEndian(display.AsSpan(27), identity.Sequence);
        }
        cmd.CommandText = """
            SELECT auction_id FROM native_gold_auction_registrations UNION ALL SELECT auction_id FROM native_gold_auction_listings
            UNION ALL SELECT auction_id FROM native_gold_auction_expirations UNION ALL SELECT auction_id FROM native_gold_auction_cancellations
            UNION ALL SELECT auction_id FROM native_gold_auction_sales
            """;
        ulong maximum = 0;
        using (var rows = cmd.ExecuteReader())
            while (rows.Read()) maximum = Math.Max(maximum, BinaryPrimitives.ReadUInt64LittleEndian((byte[])rows[0]));
        byte[] key = new byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(key, checked(maximum + 1));
        cmd.Parameters.AddWithValue("$key", key); cmd.Parameters.AddWithValue("$price", request.Price);
        cmd.Parameters.AddWithValue("$instant", request.InstantPrice); cmd.Parameters.AddWithValue("$end", checked(now + NativeAuctionCatalog.LifetimeSeconds));
        cmd.Parameters.AddWithValue("$display", display);
        cmd.CommandText = """
            INSERT INTO native_gold_auction_listings(auction_id,seller_id,price,instant_price,expires_utc,item_data)
            VALUES($key,$seller,$price,$instant,$end,$display)
            """;
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("金币挂单写入失败。");
        cmd.Parameters.AddWithValue("$item", JsonSerializer.Serialize(item));
        cmd.Parameters.AddWithValue("$deposit", NativeAuctionCatalog.RegistrationDeposit);
        cmd.Parameters.AddWithValue("$sender", letters.Sender);
        cmd.Parameters.AddWithValue("$letter", letters.ItemLetter(3, auctionItem.Name));
        cmd.CommandText = """
            INSERT INTO native_gold_auction_escrow(auction_id,seller_id,item_document,deposit,sender_name,expiry_text)
            VALUES($key,$seller,$item,$deposit,$sender,$letter)
            """;
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("金币挂单托管失败。");
        var items = state.Items.ToList();
        if (request.Count == owned.Count) items.Remove(owned);
        else items[items.IndexOf(owned)] = owned with { Count=owned.Count-request.Count };
        var updated = state with { Money=state.Money-NativeAuctionCatalog.RegistrationDeposit, Items=items.ToArray() };
        ValidateWorldState(loaded.Character, updated);
        SaveWorldAndItems(db, tx, character, updated);
        cmd.Parameters.AddWithValue("$request", document);
        cmd.CommandText = "INSERT INTO native_gold_auction_registrations(seller_id,reference,auction_id,request) VALUES($seller,$reference,$key,$request)";
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("金币挂单回执失败。");
        SaveGoldAuctionTerms(cmd, key, new(auctionItem.Name, auctionItem.Category,
            item.Stackable && definition.AttachType == "[trade limit]"));
        tx.Commit();
        return new(loaded with { State=updated },0);
    }

    internal IReadOnlyList<byte[]> DueUnbidGoldAuctions(long now) => DueGoldAuctions(now,false);

    internal IReadOnlyList<byte[]> DueGoldAuctions(long now, bool hasBid)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"""
            SELECT l.auction_id FROM native_gold_auction_listings l
            JOIN native_gold_auction_escrow e USING(auction_id,seller_id)
            WHERE l.buyer_id IS {(hasBid ? "NOT NULL" : "NULL")} AND l.expires_utc < $now ORDER BY l.expires_utc,l.rowid
            """;
        cmd.Parameters.AddWithValue("$now", now);
        var due = new List<byte[]>();
        using var rows = cmd.ExecuteReader();
        while (rows.Read()) due.Add((byte[])rows[0]);
        return due;
    }

    internal (int Account, int Character, int PostalId)? ReturnExpiredGoldAuction(byte[] key, long now)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT s.account_id,l.seller_id,l.item_data,e.item_document,e.deposit,e.sender_name,e.expiry_text
            FROM native_gold_auction_listings l JOIN native_gold_auction_escrow e USING(auction_id,seller_id)
            JOIN characters s ON s.id=l.seller_id
            WHERE l.auction_id=$key AND l.buyer_id IS NULL AND l.expires_utc < $now
            """;
        cmd.Parameters.AddWithValue("$key", key); cmd.Parameters.AddWithValue("$now", now);
        int account, character, deposit;
        byte[] sender, message;
        WorldItem item;
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read()) return null;
            account = row.GetInt32(0); character = row.GetInt32(1);
            item = ReadAuctionAttachment((byte[])row[2], row.GetString(3));
            deposit = row.GetInt32(4); sender = (byte[])row[5]; message = (byte[])row[6];
        }
        long nextHour = checked((now / 3600 + 1) * 3600);
        int mail = InsertMail(db, tx, character, 0, sender, message, deposit, item, nextHour, 0);
        // Keep the native expiry history even after the recipient removes the letter.
        cmd.CommandText = """
            INSERT INTO native_gold_auction_expirations(
                auction_id,seller_id,expires_utc,settled_utc,final_price,item_data,item_document,deposit,seller_postal_id)
            SELECT l.auction_id,l.seller_id,l.expires_utc,$now,l.price,l.item_data,e.item_document,e.deposit,$mail
            FROM native_gold_auction_listings l JOIN native_gold_auction_escrow e USING(auction_id,seller_id)
            WHERE l.auction_id=$key AND l.buyer_id IS NULL AND l.expires_utc < $now
            """;
        cmd.Parameters.AddWithValue("$mail", mail);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("流拍结算记录写入失败。");
        cmd.CommandText = "DELETE FROM native_gold_auction_listings WHERE auction_id=$key AND buyer_id IS NULL AND expires_utc < $now";
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("流拍挂单删除失败。");
        tx.Commit();
        return (account, character, mail);
    }

    private static WorldItem ReadAuctionAttachment(byte[] display, string document)
    {
        var item = JsonSerializer.Deserialize<WorldItem>(document)
            ?? throw new InvalidDataException("拍卖托管记录缺少物品。");
        if (display.Length != 87 || item.ItemId <= 0 || item.Count <= 0 || item.Count > item.StackLimit ||
            !item.Stackable && item.Count != 1 || item.Durability is < 0 or > ushort.MaxValue || item.Identity is { Sequence: > 0xEA5F } ||
            BinaryPrimitives.ReadInt32LittleEndian(display.AsSpan(1)) != item.ItemId ||
            BinaryPrimitives.ReadInt32LittleEndian(display.AsSpan(6)) != item.WireAddInfo ||
            display[5] != item.Attributes || display[0] != item.SealState ||
            display[16] != item.AmplifyType || BinaryPrimitives.ReadUInt16LittleEndian(display.AsSpan(17)) != item.AmplifyValue ||
            BinaryPrimitives.ReadUInt16LittleEndian(display.AsSpan(10)) != item.Durability ||
            BinaryPrimitives.ReadInt32LittleEndian(display.AsSpan(19)) != (item.Identity?.ServerId ?? 0) ||
            BinaryPrimitives.ReadInt32LittleEndian(display.AsSpan(23)) != (item.Identity?.CreatedUtc ?? 0) ||
            BinaryPrimitives.ReadUInt16LittleEndian(display.AsSpan(27)) != (item.Identity?.Sequence ?? 0))
            throw new InvalidDataException("拍卖托管物品与挂单不一致。");
        return item with { Location = item.Location == "creature" ? "creature" : "mail", Slot = 0 };
    }

    internal NativeAuctionCancellation CancelGoldAuction(int accountId, int characterId, byte[] key,
        NativeAuctionCatalog catalog, NativeAuctionLetters letters, long now)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT s.account_id,l.seller_id,l.item_data,e.item_document,l.price,l.buyer_id,b.account_id,f.buyer_id,f.reserved_gold,
                   t.item_name,e.expiry_text
            FROM native_gold_auction_listings l JOIN characters s ON s.id=l.seller_id
            LEFT JOIN native_gold_auction_escrow e USING(auction_id,seller_id)
            LEFT JOIN native_gold_auction_terms t USING(auction_id)
            LEFT JOIN characters b ON b.id=l.buyer_id LEFT JOIN native_gold_auction_bid_escrow f ON f.auction_id=l.auction_id
            WHERE l.auction_id=$key
            """;
        cmd.Parameters.AddWithValue("$key", key);
        int buyer = 0, buyerAccount = 0, price;
        WorldItem item;
        string itemName;
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read()) return new(150);
            if (row.GetInt32(0) != accountId || row.GetInt32(1) != characterId) return new(154);
            if (row.IsDBNull(3)) throw new InvalidDataException("挂单缺少原物品。");
            item = ReadAuctionAttachment((byte[])row[2], row.GetString(3));
            itemName = !row.IsDBNull(9) ? row.GetString(9) : letters.NameFromExpiryLetter((byte[])row[10])
                ?? catalog.Items.GetValueOrDefault(item.ItemId)?.Name
                ?? throw new InvalidDataException($"旧挂单缺少物品 {item.ItemId} 的名称。");
            price = row.GetInt32(4);
            if (!row.IsDBNull(5))
            {
                buyer = row.GetInt32(5); buyerAccount = row.GetInt32(6);
                if (row.IsDBNull(7) || row.GetInt32(7) != buyer || row.GetInt32(8) != price)
                    throw new InvalidDataException("竞价与托管金额不符。");
            }
            else if (!row.IsDBNull(7)) throw new InvalidDataException("无买家的挂单仍有竞价托管。");
        }
        long nextHour = checked((now / 3600 + 1) * 3600);
        int? refund = buyer == 0 ? null : InsertMail(db, tx, buyer, 0, letters.Sender,
            letters.ItemLetter(4, itemName), price, null, nextHour, 0);
        int returned = InsertMail(db, tx, characterId, 0, letters.Sender,
            letters.ItemLetter(5, itemName), 0, item, nextHour, 0);
        cmd.CommandText = """
            INSERT INTO native_gold_auction_cancellations(
              auction_id,seller_id,buyer_id,settled_utc,final_price,item_data,item_document,seller_postal_id,buyer_postal_id)
            SELECT l.auction_id,l.seller_id,l.buyer_id,$now,l.price,l.item_data,e.item_document,$returned,$refund
            FROM native_gold_auction_listings l JOIN native_gold_auction_escrow e USING(auction_id,seller_id)
            WHERE l.auction_id=$key
            """;
        cmd.Parameters.AddWithValue("$now", now);
        cmd.Parameters.AddWithValue("$returned", returned);
        cmd.Parameters.AddWithValue("$refund", (object?)refund ?? DBNull.Value);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("拍卖撤单记录写入失败。");
        cmd.CommandText = "DELETE FROM native_gold_auction_listings WHERE auction_id=$key";
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("拍卖撤单失败。");
        tx.Commit();
        return new(0, buyerAccount, buyer);
    }

    internal IReadOnlyList<NativeAuctionListing> GoldAuctionListings(int accountId, int characterId, bool bidding = false)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        int limit = bidding ? 60 : 30;
        cmd.CommandText = $"""
            SELECT l.auction_id,l.price,l.instant_price,{(bidding ? "s.name" : "b.name")},l.expires_utc,l.item_data
            FROM native_gold_auction_listings l
            JOIN characters s ON s.id=l.seller_id
            LEFT JOIN characters b ON b.id=l.buyer_id
            WHERE {(bidding ? "b.account_id=$account AND b.id=$character AND b.slot>=0" : "s.account_id=$account AND s.id=$character AND s.slot>=0")}
            ORDER BY l.rowid LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$account", accountId);
        cmd.Parameters.AddWithValue("$character", characterId);
        cmd.Parameters.AddWithValue("$limit", limit + 1);
        using var rows = cmd.ExecuteReader();
        var result = new List<NativeAuctionListing>();
        while (rows.Read())
        {
            if (rows.GetValue(0) is not byte[] { Length: 8 } id ||
                rows.GetValue(1) is not long bid || bid is < int.MinValue or > int.MaxValue ||
                rows.GetValue(2) is not long buyNow || buyNow is < int.MinValue or > int.MaxValue ||
                rows.GetValue(5) is not byte[] { Length: 87 } item || result.Count == limit)
                throw new InvalidDataException("金币拍卖挂单超出原生列表范围。");
            result.Add(new(id, (int)bid, (int)buyNow, rows.IsDBNull(3) ? [] : (byte[])rows[3], rows.GetInt64(4), item));
        }
        return result;
    }
}
