using Native85Server.Data;

namespace Native85Server.Protocol;

internal sealed record NativeCeraOption(uint ItemId, byte Selected);
internal sealed record NativeCeraAdditional(uint ItemId, ushort FirstOption, ushort SecondOption);
internal sealed record NativeCeraCartItem(byte SelectType, byte AvatarSelect, uint GoodsNo,
    NativeCeraOption[] Options, NativeCeraAdditional[] Additional);
internal sealed record NativeCeraBuyRequest(ushort BuyType, byte Gift, byte[] Receiver,
    NativeCeraCartItem[] Items);

internal static class NativeCeraPackets
{
    internal static NativeCeraBuyRequest ReadLimitedPurchase(byte[] body)
    {
        var r=new PacketReader(body);
        uint goods=r.U32(); byte select=r.Byte(); int count=r.Byte();
        if(count>35) throw new InvalidDataException("限量商城选项数量无效。");
        var options=new NativeCeraOption[count];
        for(int i=0;i<count;i++) options[i]=new(r.U32(),r.Byte());
        count=r.Byte(); if(count>35) throw new InvalidDataException("限量商城附加物品数量无效。");
        var extras=new NativeCeraAdditional[count];
        for(int i=0;i<count;i++) extras[i]=new(r.U32(),r.U16(),r.U16());
        if(extras.Select(e=>(e.ItemId,e.FirstOption)).Distinct().Count()!=count) throw new InvalidDataException("限量商品附加选项重复。");
        r.EndWithCipherTail();
        return new(0,0,[],[new(select,0,goods,options,extras)]);
    }
    // DisPatcher_BuyCeraShopItem::dispatch_sig: select_type precedes avatar_select.
    internal static NativeCeraBuyRequest ReadPurchase(byte[] body)
    {
        var reader = new PacketReader(body);
        ushort type = reader.U16(); byte gift = reader.Byte();
        if (type > 1 || gift > 1 || gift == 1 && type == 1)
            throw new InvalidDataException("CERA purchase mode is invalid.");
        byte[] receiver = gift == 1 ? reader.Dstr(30) : [];
        if (gift == 1 && (receiver.Length == 0 || receiver.Contains((byte)0)))
            throw new InvalidDataException("CERA gift recipient is invalid.");
        int count = reader.Byte();
        if (count is < 1 or > 35) throw new InvalidDataException("CERA cart must contain 1..35 products.");
        var items = new NativeCeraCartItem[count];
        for (int i = 0; i < count; i++)
        {
            byte select = reader.Byte(), avatar = reader.Byte(); uint goods = reader.U32();
            int optionCount = reader.Byte();
            if (optionCount > 35) throw new InvalidDataException("CERA option count is invalid.");
            var options = new NativeCeraOption[optionCount];
            for (int k = 0; k < options.Length; k++) options[k] = new(reader.U32(), reader.Byte());
            int additionalCount = reader.Byte();
            if (additionalCount > 35) throw new InvalidDataException("CERA additional count is invalid.");
            var additional = new NativeCeraAdditional[additionalCount];
            for (int k = 0; k < additional.Length; k++) additional[k] = new(reader.U32(), reader.U16(), reader.U16());
            if (additional.Select(value => (value.ItemId, value.FirstOption)).Distinct().Count() != additional.Length)
                throw new InvalidDataException("CERA additional selection is duplicated.");
            items[i] = new(select, avatar, goods, options, additional);
        }
        reader.EndWithCipherTail();
        return new(type, gift, receiver, items);
    }

    // Current EXE 0x5AD7E0 consumes CERA, mileage, then CERA points.
    internal static byte[] Balance(NativeCeraWallet balance)
    {
        using var writer = new PacketWriter(); writer.Byte(1);
        writer.I32(balance.Cera); writer.I32(balance.Mileage); writer.I32(balance.CeraPoint);
        return writer.ToArray();
    }

    internal static byte[] PurchaseResult(NativeCeraLineResult result)
    {
        using var writer = new PacketWriter();
        if (result.Error != 0)
        {
            writer.Byte(0); writer.Byte(0); writer.U16(result.Error);
        }
        else writer.Byte(1);
        writer.Byte(result.Gift); writer.I32(result.Group); writer.U32(result.GoodsNo);
        writer.I32(result.Order); writer.I32(result.CartCount); writer.I32(result.CreatureItemId ?? -1);
        if (result.Error == 0)
        {
            writer.U16(checked((ushort)result.Outputs.Length));
            foreach (var output in result.Outputs) { writer.I32(output.ItemId); writer.I32(output.Count); }
            // Current EXE 0x5770C0 reads a second independent output list.
            // This field is absent in the older recovered Linux serializer.
            writer.U16(0);
            if (result.Order == result.CartCount) { writer.I32(result.Bonus?.ItemId ?? -1); writer.I32(result.Bonus?.Count ?? 0); }
        }
        return writer.ToArray();
    }
    internal static byte[] CapacityChanged(NativeCeraCapacity change, WorldState state)
    {
        using var w = new PacketWriter();
        w.U16(change.SpecialType); w.U16(change.Current(state)); return w.ToArray();
    }
}
