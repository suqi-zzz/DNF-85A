using Microsoft.Data.Sqlite;
using System.Buffers.Binary;
using System.Text.Json;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeGoldBidResult(LoadedCharacter Loaded, byte Error, bool Replay = false,
    IReadOnlyList<(int Account, int Character)>? Mail = null);

internal sealed partial class LocalStore
{
    private sealed record GoldAuctionTerms(string Name, ushort Category, bool TradeLimited);
    private sealed record GoldLot(int Seller, int SellerAccount, int Buyer, int BuyerAccount, int Price, int Instant,
        int Deposit, WorldItem Item, byte[] Display, string Document, long End, GoldAuctionTerms? Terms);

    private static GoldAuctionTerms? CurrentGoldTerms(NativePvfResources settings, WorldItem item)
    {
        if (!settings.Auction.Items.TryGetValue(item.ItemId, out var auctionItem)) return null;
        var catalog = NativeItemCatalog.For(settings.Archive);
        if (!catalog.Contains(item.ItemId)) return null;
        var definition = catalog.Get(item.ItemId);
        if (definition.Stackable != item.Stackable) return null;
        return new(auctionItem.Name, auctionItem.Category, item.Stackable && definition.AttachType == "[trade limit]");
    }

    private static GoldLot? GetGoldLot(SqliteCommand cmd)
    {
        cmd.CommandText = """
            SELECT l.seller_id,s.account_id,l.buyer_id,b.account_id,l.price,l.instant_price,e.deposit,
                   l.item_data,e.item_document,l.expires_utc,f.buyer_id,f.reserved_gold,t.item_name,t.category,t.trade_limited
            FROM native_gold_auction_listings l JOIN characters s ON s.id=l.seller_id
            LEFT JOIN characters b ON b.id=l.buyer_id LEFT JOIN native_gold_auction_escrow e USING(auction_id,seller_id)
            LEFT JOIN native_gold_auction_terms t USING(auction_id)
            LEFT JOIN native_gold_auction_bid_escrow f ON f.auction_id=l.auction_id WHERE l.auction_id=$key
            """;
        using var row = cmd.ExecuteReader();
        if (!row.Read()) return null;
        if (row.IsDBNull(8)) throw new InvalidDataException("挂单缺少原物品。");
        bool hasBuyer = !row.IsDBNull(2);
        if (hasBuyer != !row.IsDBNull(10) || hasBuyer &&
            (row.GetInt32(2) != row.GetInt32(10) || row.GetInt32(4) != row.GetInt32(11)))
            throw new InvalidDataException("竞价与托管金额不符。");
        byte[] display = (byte[])row[7];
        string document = row.GetString(8);
        var item = ReadAuctionAttachment(display, document);
        GoldAuctionTerms? terms = null;
        if (!row.IsDBNull(12))
            terms = new(row.GetString(12), checked((ushort)row.GetInt32(13)), row.GetBoolean(14));
        return new(row.GetInt32(0), row.GetInt32(1), hasBuyer ? row.GetInt32(2) : 0, hasBuyer ? row.GetInt32(3) : 0,
            row.GetInt32(4), row.GetInt32(5), row.GetInt32(6), item, display,document,row.GetInt64(9), terms);
    }

    internal NativeGoldBidResult BidGoldAuction(int account, int character, NativeGoldBidRequest request, CharacterTemplate template,
        NativePvfResources settings, NativeAuctionLetters letters, long now, string reference)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        var loaded = LoadCharacter(db,tx,account,character,template,settings.Archive);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$key",request.AuctionId);
        cmd.Parameters.AddWithValue("$buyer",character);
        cmd.Parameters.AddWithValue("$reference",reference);
        string document = JsonSerializer.Serialize(request);
        cmd.CommandText = "SELECT request FROM native_gold_auction_bids WHERE buyer_id=$buyer AND reference=$reference";
        if (cmd.ExecuteScalar() is string previous)
            return previous == document ? new(loaded,0,Replay:true) : new(loaded,153);
        if (request.Money < 1) return new(loaded,153);
        if (loaded.State.Money < request.Money) return new(loaded,144);
        var lot = GetGoldLot(cmd);
        if (lot == null) return new(loaded,150);
        if (lot.Seller == character) return new(loaded,155);
        bool instant = lot.Instant == request.Money;
        if (lot.Buyer == character && !instant) return new(loaded,156);
        if (lot.Price == -1 && !instant) return new(loaded,157);
        if (lot.Price != -1)
        {
            long minimum = Math.Max((long)(lot.Price * 1.05), (long)lot.Price + 1);
            if (lot.Instant != -1)
            {
                if (request.Money > lot.Instant) return new(loaded,153);
                minimum = Math.Min(minimum, lot.Instant);
            }
            if (request.Money < minimum) return new(loaded,157);
        }
        if (CurrentGoldTerms(settings, lot.Item) is not { } definition) return new(loaded, 154);
        if (definition.TradeLimited && (lot.Item.Attributes >> 5) == 0) return new(loaded, 114);
        var publications = new List<(int,int)>();
        int? refund = null;
        if (lot.Buyer != 0)
        {
            refund = InsertMail(db,tx,lot.Buyer,0,letters.Sender,letters.Outbid(definition.Name),lot.Price,null,(now/3600+1)*3600,0);
            publications.Add((lot.BuyerAccount,lot.Buyer));
        }
        cmd.Parameters.AddWithValue("$price",request.Money);
        cmd.CommandText = "UPDATE native_gold_auction_listings SET price=$price,buyer_id=$buyer WHERE auction_id=$key";
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("竞价写入失败。");
        cmd.CommandText = """
            INSERT INTO native_gold_auction_bid_escrow(auction_id,buyer_id,reserved_gold) VALUES($key,$buyer,$price)
            ON CONFLICT(auction_id) DO UPDATE SET buyer_id=excluded.buyer_id,reserved_gold=excluded.reserved_gold
            """;
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("竞价托管写入失败。");
        if (instant)
        {
            var sold = lot with { Price=request.Money,Buyer=character,BuyerAccount=account,Terms=definition };
            FinishGoldSale(db,tx,sold,request.AuctionId,letters,now,true);
            publications.Add((lot.SellerAccount,lot.Seller));
            publications.Add((account,character));
        }
        else
        {
            using var termsCommand = db.CreateCommand();
            termsCommand.Transaction = tx;
            SaveGoldAuctionTerms(termsCommand, request.AuctionId, definition);
        }
        var updated = loaded.State with { Money=loaded.State.Money-request.Money };
        SaveWorldAndItems(db,tx,character,updated);
        cmd.Parameters.AddWithValue("$request",document);
        cmd.Parameters.AddWithValue("$previous",lot.Buyer==0 ? DBNull.Value : lot.Buyer);
        cmd.Parameters.AddWithValue("$refund",(object?)refund ?? DBNull.Value);
        cmd.CommandText = """
            INSERT INTO native_gold_auction_bids(buyer_id,reference,request,auction_id,price,previous_buyer_id,previous_refund_postal_id)
            VALUES($buyer,$reference,$request,$key,$price,$previous,$refund)
            """;
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("竞价回执写入失败。");
        tx.Commit();
        return new(loaded with { State=updated },0,Mail:publications);
    }

    private static void FinishGoldSale(SqliteConnection db, SqliteTransaction tx, GoldLot lot, byte[] key,
        NativeAuctionLetters letters, long now, bool instant)
    {
        var definition = lot.Terms ?? throw new InvalidDataException("旧挂单缺少成交物品的原始定义。");
        int commission = checked((int)(lot.Price / 100.0 * NativeAuctionCatalog.OrdinaryCommission));
        int payment = checked(lot.Price - commission + lot.Deposit);
        long mailTime = checked((now/3600+1)*3600);
        var item = lot.Item;
        if (definition.TradeLimited)
        {
            if ((item.Attributes >> 5)==0) throw new InvalidDataException("物品可交易次数不足。");
            item = item with { Attributes=(byte)(item.Attributes-32) };
        }
        int buyerLetter = InsertMail(db,tx,lot.Buyer,0,letters.Sender,letters.ItemLetter(2,definition.Name),0,item,mailTime,0);
        int sellerLetter = InsertMail(db,tx,lot.Seller,0,letters.Sender,
            letters.Sold(definition.Name,lot.Price,lot.Deposit,commission,payment),payment,null,mailTime,0);
        using var cmd = db.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText = """
            INSERT INTO native_gold_auction_sales(auction_id,seller_id,buyer_id,instant,settled_utc,price,deposit,commission,
                seller_postal_id,buyer_postal_id,item_data,item_document)
            VALUES($key,$seller,$buyer,$instant,$now,$price,$deposit,$fee,$sellerMail,$buyerMail,$display,$document)
            """;
        cmd.Parameters.AddWithValue("$key",key); cmd.Parameters.AddWithValue("$seller",lot.Seller);
        cmd.Parameters.AddWithValue("$buyer",lot.Buyer); cmd.Parameters.AddWithValue("$instant",instant);
        cmd.Parameters.AddWithValue("$now",now); cmd.Parameters.AddWithValue("$price",lot.Price);
        cmd.Parameters.AddWithValue("$deposit",lot.Deposit); cmd.Parameters.AddWithValue("$fee",commission);
        cmd.Parameters.AddWithValue("$sellerMail",sellerLetter); cmd.Parameters.AddWithValue("$buyerMail",buyerLetter);
        cmd.Parameters.AddWithValue("$display",lot.Display); cmd.Parameters.AddWithValue("$document",lot.Document);
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("成交记录写入失败。");
        bool stacked = NativeAuctionCatalog.StackableCategory(definition.Category);
        int unit = stacked && item.WireAddInfo > 0 ? Math.Max(1,lot.Price / item.WireAddInfo) : lot.Price;
        RecordGoldSalePrice(db, tx, item.ItemId, item.Attributes & 31, unit, stacked);
        cmd.CommandText = "DELETE FROM native_gold_auction_listings WHERE auction_id=$key";
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("成交挂单删除失败。");
    }

    internal IReadOnlyList<(int Account,int Character)> SettleExpiredGoldBid(byte[] key, long now,
        NativePvfResources settings, NativeAuctionLetters letters)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        using var cmd = db.CreateCommand(); cmd.Transaction=tx;
        cmd.Parameters.AddWithValue("$key",key);
        var lot = GetGoldLot(cmd);
        if (lot == null || lot.End>=now || lot.Buyer==0) return [];
        if (lot.Terms == null) lot = lot with { Terms = CurrentGoldTerms(settings, lot.Item) };
        FinishGoldSale(db,tx,lot,key,letters,now,false);
        tx.Commit();
        return [(lot.SellerAccount,lot.Seller),(lot.BuyerAccount,lot.Buyer)];
    }

    internal NativeGoldBidResult BuyGoldAuctionQuantity(int account, int character, NativeGoldPartialRequest request,
        CharacterTemplate template, NativePvfResources settings, NativeAuctionLetters letters, long now, string reference)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var loaded = LoadCharacter(db,tx,account,character,template,settings.Archive);
        string document = JsonSerializer.Serialize(request);
        cmd.Parameters.AddWithValue("$buyer", character);
        cmd.Parameters.AddWithValue("$reference", reference);
        cmd.Parameters.AddWithValue("$key", request.AuctionId);
        cmd.CommandText = "SELECT request FROM native_gold_auction_partial_sales WHERE buyer_id=$buyer AND reference=$reference";
        if (cmd.ExecuteScalar() is string previous)
            return previous == document ? new(loaded,0,Replay:true) : new(loaded,153);
        if (request.Money > loaded.State.Money) return new(loaded,144);
        var lot = GetGoldLot(cmd);
        if (lot == null) return new(loaded,150);
        if (request.Money <= 0 || request.Count <= 0) return new(loaded,152);
        if (lot.Seller == character) return new(loaded,155);
        if (lot.Instant == -1) return new(loaded,152);
        cmd.CommandText = "SELECT request FROM native_gold_auction_registrations WHERE auction_id=$key";
        if (cmd.ExecuteScalar() is not string registrationText ||
            JsonSerializer.Deserialize<NativeGoldListingRequest>(registrationText) is not { } registration)
            throw new InvalidDataException("分件购买缺少上架价格记录。");
        if ((long)registration.UnitPrice * request.Count != request.Money) return new(loaded,152);
        if (request.Count > lot.Item.Count) return new(loaded,157);
        if (lot.Buyer != 0 || lot.Price != -1) return new(loaded,156);
        if (CurrentGoldTerms(settings, lot.Item) is not { } definition || !lot.Item.Stackable ||
            !NativeAuctionCatalog.StackableCategory(definition.Category)) return new(loaded,154);
        bool entire = lot.Item.Count == request.Count;
        if (!entire && (lot.Item.Identity != null || lot.Instant <= request.Money)) return new(loaded,153);
        int fee = (int)(request.Money / 100.0 * NativeAuctionCatalog.OrdinaryCommission);
        int deposit = entire ? lot.Deposit : 0;
        int proceeds = checked(request.Money - fee + deposit);
        long mailTime = checked((now/3600+1)*3600);
        var delivery = lot.Item with { Count=request.Count };
        if (definition.TradeLimited)
        {
            if ((delivery.Attributes >> 5)==0) return new(loaded,114);
            delivery = delivery with { Attributes=(byte)(delivery.Attributes-32) };
        }
        int buyerMail = InsertMail(db,tx,character,0,letters.Sender,letters.ItemLetter(2,definition.Name),0,delivery,mailTime,0);
        int sellerMail = InsertMail(db,tx,lot.Seller,0,letters.Sender,
            letters.Sold(definition.Name,request.Money,deposit,fee,proceeds,request.Count),proceeds,null,mailTime,0);
        if (entire)
        {
            cmd.CommandText = "DELETE FROM native_gold_auction_listings WHERE auction_id=$key";
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("最终分件挂单删除失败。");
        }
        else
        {
            var remaining = lot.Item with { Count=lot.Item.Count-request.Count,
                Location=lot.Item.Location == "creature" ? "creature" : "auction" };
            BinaryPrimitives.WriteInt32LittleEndian(lot.Display.AsSpan(6),remaining.Count);
            cmd.Parameters.AddWithValue("$remaining",lot.Instant-request.Money);
            cmd.Parameters.AddWithValue("$display",lot.Display);
            cmd.CommandText = "UPDATE native_gold_auction_listings SET instant_price=$remaining,item_data=$display WHERE auction_id=$key";
            if (cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("分件挂单更新失败。");
            cmd.Parameters.AddWithValue("$item",JsonSerializer.Serialize(remaining));
            cmd.CommandText = "UPDATE native_gold_auction_escrow SET item_document=$item WHERE auction_id=$key";
            if (cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("分件物品托管更新失败。");
        }
        RecordGoldSalePrice(db,tx,delivery.ItemId,delivery.Attributes & 31,registration.UnitPrice,true);
        var updated = loaded.State with { Money=loaded.State.Money-request.Money };
        SaveWorldAndItems(db,tx,character,updated);
        cmd.Parameters.AddWithValue("$doc",document); cmd.Parameters.AddWithValue("$seller",lot.Seller);
        cmd.Parameters.AddWithValue("$now",now); cmd.Parameters.AddWithValue("$count",request.Count);
        cmd.Parameters.AddWithValue("$price",request.Money); cmd.Parameters.AddWithValue("$deposit",deposit);
        cmd.Parameters.AddWithValue("$fee",fee); cmd.Parameters.AddWithValue("$buyerMail",buyerMail);
        cmd.Parameters.AddWithValue("$sellerMail",sellerMail);
        cmd.CommandText = """
            INSERT INTO native_gold_auction_partial_sales(buyer_id,reference,request,auction_id,seller_id,settled_utc,
                quantity,price,deposit,commission,buyer_postal_id,seller_postal_id)
            VALUES($buyer,$reference,$doc,$key,$seller,$now,$count,$price,$deposit,$fee,$buyerMail,$sellerMail)
            """;
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("分件成交记录写入失败。");
        tx.Commit();
        return new(loaded with { State=updated },0,Mail:[(account,character),(lot.SellerAccount,lot.Seller)]);
    }
}
