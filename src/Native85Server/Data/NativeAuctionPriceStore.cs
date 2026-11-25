using Microsoft.Data.Sqlite;
using System.Buffers.Binary;
using System.Text.Json;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeGoldSearchRow(NativeAuctionListing Listing, int Average, int UnitPrice, int AddInfo);
internal sealed record NativeGoldSearchResult(uint Total, IReadOnlyList<NativeGoldSearchRow> Rows);

internal sealed partial class LocalStore
{
    internal (int Average, NativeGoldSearchResult Search) SearchGoldItems(NativeGoldItemSearch request, NativeAuctionCatalog catalog,
        NativeGoldPriceRequest? quote = null, NativeGoldCategorySearch? category = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        int quotedPrice = -1;
        if (quote != null && quote.Categories.All(code => code == 0))
        {
            cmd.CommandText = "SELECT published FROM native_gold_auction_prices WHERE item_id=$item AND upgrade=$upgrade AND refine=$refine";
            cmd.Parameters.AddWithValue("$item", quote.ItemId);
            cmd.Parameters.AddWithValue("$upgrade", quote.Upgrade);
            cmd.Parameters.AddWithValue("$refine", quote.Refine);
            if (cmd.ExecuteScalar() is long value) quotedPrice = checked((int)value);
            cmd.Parameters.Clear();
        }
        if (request.MinRefine > 0 || request.Options.Any(code => code != 0) || category == null && request.Items.Length == 0)
            return (quotedPrice, new(0, []));
        var parameters = new List<string>();
        foreach (int id in request.Items.Distinct())
        {
            byte[] bytes = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, id);
            string parameter = "$id" + parameters.Count;
            cmd.Parameters.AddWithValue(parameter, bytes);
            parameters.Add(parameter);
        }
        string selector = category != null ? "" : $"WHERE substr(l.item_data,2,4) IN ({string.Join(',',parameters)})";
        cmd.CommandText = $"""
            SELECT l.auction_id,l.price,l.instant_price,s.name,l.expires_utc,l.item_data,r.request,l.rowid
            FROM native_gold_auction_listings l JOIN characters s ON s.id=l.seller_id
            JOIN native_gold_auction_registrations r ON r.auction_id=l.auction_id {selector}
            """;
        var candidates = new List<(int Item, int Category, int Upgrade, int Level, int SortPrice, long Order, NativeGoldSearchRow Row)>();
        bool levels = category is { MinLevel: > 0, MaxLevel: > 0 };
        using (var found = cmd.ExecuteReader())
        {
            while (found.Read())
            {
                byte[] display = (byte[])found[5];
                int id = BinaryPrimitives.ReadInt32LittleEndian(display.AsSpan(1));
                int upgrade = display[5] & 31;
                if (upgrade < request.MinUpgrade || upgrade > request.MaxUpgrade || !catalog.Items.TryGetValue(id, out var prototype)) continue;
                if (category != null && (prototype.Category < request.Category || prototype.Category > NativeAuctionCatalog.CategoryEnd(request.Category)
                    || category.Rarity != 6 && prototype.Rarity != category.Rarity
                    || levels && (prototype.Level < category.MinLevel || prototype.Level > category.MaxLevel))) continue;
                var registration = JsonSerializer.Deserialize<NativeGoldListingRequest>(found.GetString(6))
                    ?? throw new InvalidDataException("拍卖检索缺少上架记录。");
                var listing = new NativeAuctionListing((byte[])found[0], found.GetInt32(1), found.GetInt32(2),
                    (byte[])found[3], found.GetInt64(4), display);
                int add = BinaryPrimitives.ReadInt32LittleEndian(display.AsSpan(6));
                int sortPrice = listing.InstantPrice == -1 ? int.MaxValue : listing.InstantPrice;
                if (listing.InstantPrice != -1 && add > 1 && NativeAuctionCatalog.StackableCategory(prototype.Category)) sortPrice /= add;
                candidates.Add((id, prototype.Category, upgrade, levels ? prototype.Level : 0, sortPrice, found.GetInt64(7),
                    new(listing, -1, registration.UnitPrice, add)));
            }
        }
        var ordered = category == null
            ? request.Items.SelectMany(id => candidates.Where(row => row.Item == id)
                .OrderBy(row => row.Upgrade).ThenBy(row => row.SortPrice).ThenBy(row => row.Order))
            : candidates.OrderBy(row => row.Category).ThenBy(row => row.Upgrade).ThenBy(row => row.Level)
                .ThenBy(row => row.SortPrice).ThenBy(row => row.Order).AsEnumerable();
        var groups = ordered.GroupBy(row => (Key: category == null ? row.Item : row.Category, row.Upgrade, row.Level));
        var rows = new List<NativeGoldSearchRow>();
        uint total = 0, skip = request.Start;
        foreach (var group in groups)
        {
            if (request.Start == 0) total = checked(total + (uint)group.Count());
            foreach (var row in group)
            {
                if (skip != 0) { skip--; continue; }
                if (rows.Count == 60) break;
                cmd.CommandText = "SELECT published FROM native_gold_auction_prices WHERE item_id=$item AND upgrade=$upgrade AND refine=0";
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("$item",row.Item); cmd.Parameters.AddWithValue("$upgrade",row.Upgrade);
                int published = cmd.ExecuteScalar() is long price ? checked((int)price) : -1;
                rows.Add(row.Row with { Average = published });
            }
            if (rows.Count == 60 && (request.Start != 0 || total >= 10000)) break;
        }
        return (quotedPrice, new(total,rows));
    }

    private static void RecordGoldSalePrice(SqliteConnection db, SqliteTransaction tx, int itemId, int upgrade, int price, bool stacked)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$item", itemId);
        cmd.Parameters.AddWithValue("$upgrade", upgrade);
        cmd.Parameters.AddWithValue("$price", price);
        cmd.CommandText = """
            SELECT average FROM native_gold_auction_prices WHERE item_id=$item AND upgrade=$upgrade AND refine=0
            """;
        if (cmd.ExecuteScalar() is not long average)
        {
            cmd.CommandText = """
                INSERT INTO native_gold_auction_prices(item_id,upgrade,refine,average,published) VALUES($item,$upgrade,0,$price,$price)
                """;
        }
        else
        {
            // The native ordinary-item accumulator starts at 15 observations, uses
            // a sixteenth observation for an accepted sample, then caps its weight at 15.
            bool sample = NativeLibcRandom.Shared.NextInt31() % (stacked ? 10 : 5) == 0;
            long minimum = (long)(average * (stacked ? 1.0 / 3 : 0.2));
            if (!sample || price <= minimum || price >= average * 3) return;
            cmd.CommandText = """
                UPDATE native_gold_auction_prices SET average=(average*15+$price)/16
                WHERE item_id=$item AND upgrade=$upgrade AND refine=0
                """;
        }
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("普通物品拍卖均价写入失败。");
    }

    internal void PublishGoldAuctionPrices()
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            UPDATE native_gold_auction_prices SET published=average
            WHERE published<>average AND average<published*3 AND average>CAST(published*0.01 AS INTEGER)
            """;
        cmd.ExecuteNonQuery();
    }
}
