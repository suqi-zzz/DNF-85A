using Native85Server.Data;

namespace Native85Server.Protocol;

internal sealed record NativeGoldListingRequest(byte Space, short Slot, int ItemId, int Count, int Price,
    int InstantPrice, int UnitPrice, byte[] Categories);
internal sealed record NativeGoldBidRequest(int Money, byte[] AuctionId, byte[] DisplayedSeller);
internal sealed record NativeGoldPartialRequest(int Money, int Count, byte[] AuctionId, byte[] DisplayedSeller);
internal sealed record NativeGoldPriceRequest(int ItemId, byte Upgrade, byte Refine, short[] Categories);
internal sealed record NativeGoldItemSearch(uint Start, byte MinUpgrade, byte MaxUpgrade, ushort Category,
    int[] Items, short[] Options, byte MinRefine, byte MaxRefine);
internal sealed record NativeGoldCategorySearch(NativeGoldItemSearch Search, byte Rarity, byte MinLevel, byte MaxLevel);

internal static class NativeAuctionPackets
{
    internal static NativeGoldCategorySearch ReadCategorySearch(byte[] body)
    {
        var r = new PacketReader(body);
        if (r.Byte() != 0) throw new InvalidDataException("金币分类检索支付类型无效。");
        uint start = r.U32(); ushort category = r.U16();
        byte rarity = r.Byte(), minUpgrade = r.Byte(), maxUpgrade = r.Byte(), minLevel = r.Byte(), maxLevel = r.Byte();
        short[] options = [unchecked((short)r.U16()), unchecked((short)r.U16()), unchecked((short)r.U16())];
        byte minRefine = r.Byte(), maxRefine = r.Byte(); r.EndWithCipherTail();
        return new(new(start,minUpgrade,maxUpgrade,category,[],options,minRefine,maxRefine),rarity,minLevel,maxLevel);
    }
    internal static NativeGoldPartialRequest ReadPartialPurchase(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new NativeGoldPartialRequest(reader.I32(), reader.I32(), reader.Bytes(8), reader.Bytes(13));
        reader.EndWithCipherTail();
        return request;
    }
    internal static NativeGoldPriceRequest ReadPrice(byte[] body)
    {
        var r = new PacketReader(body);
        if (r.Byte() != 0) throw new InvalidDataException("金币均价支付类型无效。");
        int item = r.I32(); byte upgrade = r.Byte();
        var options = new short[3];
        for (int i = 0; i < options.Length; i++)
        {
            r.Byte(); options[i] = unchecked((short)r.U16()); r.Byte();
        }
        byte refine = r.Byte(); r.EndWithCipherTail();
        return new(item, upgrade, refine, options);
    }

    internal static NativeGoldItemSearch ReadItemSearch(byte[] body)
    {
        var r = new PacketReader(body);
        if (r.Byte() != 0) throw new InvalidDataException("金币检索支付类型无效。");
        uint start = r.U32(); byte min = r.Byte(), max = r.Byte(), count = r.Byte();
        ushort category = r.U16();
        if (count > 20) throw new InvalidDataException("拍卖检索物品数量超限。");
        int[] items = new int[count];
        for (int i = 0; i < count; i++) items[i] = r.I32();
        short[] options = [unchecked((short)r.U16()), unchecked((short)r.U16()), unchecked((short)r.U16())];
        byte minRefine = r.Byte(), maxRefine = r.Byte(); r.EndWithCipherTail();
        return new(start, min, max, category, items, options, minRefine, maxRefine);
    }

    internal static byte[] Price(int average, IReadOnlyList<NativeGoldSearchRow> lowest)
    {
        using var w = new PacketWriter(); w.Byte(1); w.Byte(0); w.I32(average);
        for (int i = 0; i < 3; i++) w.I32(i < lowest.Count ? lowest[i].UnitPrice : 0);
        for (int i = 0; i < 3; i++) w.I32(i < lowest.Count ? lowest[i].AddInfo : 0);
        return w.ToArray();
    }

    internal static byte[] Search(NativeGoldSearchResult result, long now)
    {
        using var w = new PacketWriter();
        w.Byte(1); w.Byte(0); w.U32(result.Total); w.U16(checked((ushort)result.Rows.Count));
        foreach (var row in result.Rows)
        {
            var listing = row.Listing;
            w.Bytes(listing.AuctionId); w.I32(listing.Price); w.I32(listing.InstantPrice); w.I32(row.Average);
            Name(w,listing.CounterpartyName); w.Double(0.0); w.Byte(Hours(listing.ExpiresUtc,now));
            w.Bytes(listing.ItemData); w.U32(0); w.I32(row.UnitPrice);
        }
        return w.ToArray();
    }

    private static void Name(PacketWriter writer, byte[] bytes)
    {
        int length = Math.Min(bytes.Length,12);
        writer.Bytes(bytes[..length]); writer.Zeros(13-length);
    }

    private static byte Hours(long end, long now)
    {
        long remaining = end-now;
        return remaining <= 3600 ? (byte)1 : unchecked((byte)(remaining/3600+1));
    }
    internal static NativeGoldBidRequest ReadGoldBid(byte[] body)
    {
        var reader = new PacketReader(body);
        if (reader.Byte() != 0) throw new InvalidDataException("金币竞价支付类型无效。");
        var request = new NativeGoldBidRequest(reader.I32(),reader.Bytes(8),reader.Bytes(13));
        reader.EndWithCipherTail();
        return request;
    }
    internal static NativeGoldListingRequest ReadGoldListing(byte[] body)
    {
        var reader = new PacketReader(body);
        if (reader.Byte() != 0) throw new InvalidDataException("金币挂单支付类型无效。");
        var request = new NativeGoldListingRequest(reader.Byte(), unchecked((short)reader.U16()), reader.I32(),
            reader.I32(), reader.I32(), reader.I32(), reader.I32(), reader.Bytes(9));
        reader.EndWithCipherTail();
        return request;
    }

    internal static byte[] ListingRestriction(NativeAuctionLimit limit)
    {
        using var writer = new PacketWriter();
        writer.Byte(0); writer.Byte(7); writer.I32(limit.ItemId); writer.I32(limit.StartUtc); writer.I32(limit.EndUtc);
        return writer.ToArray();
    }

    internal static byte[] ReadGoldCancellation(byte[] body)
    {
        var reader = new PacketReader(body);
        if (reader.Byte() != 0) throw new InvalidDataException("金币撤单的支付类型无效。");
        byte[] key = reader.Bytes(8);
        reader.EndWithCipherTail();
        return key;
    }

    // 0x566930 reads u8 count and 117-byte rows; 0x566AF0 reads u16 and 125-byte rows.
    internal static byte[] Listings(IReadOnlyList<NativeAuctionListing> listings, long now, bool bidding)
    {
        using var writer = new PacketWriter();
        writer.Byte(1); writer.Byte(0);
        if (bidding) writer.U16(checked((ushort)listings.Count));
        else writer.Byte(checked((byte)listings.Count));
        foreach (var listing in listings)
        {
            writer.Bytes(listing.AuctionId);
            writer.I32(listing.Price); writer.I32(listing.InstantPrice);
            Name(writer,listing.CounterpartyName);
            // GetBiddingInfo sets the seller reliability to IEEE-754 double 1.0.
            if (bidding) writer.Double(1.0);
            writer.Byte(Hours(listing.ExpiresUtc,now));
            writer.Bytes(listing.ItemData);
        }
        return writer.ToArray();
    }
}
