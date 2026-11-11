using Native85Server.Data;

namespace Native85Server.Protocol;

internal readonly record struct NativeShopBuyRequest(uint ItemId, uint CountOrSeed, uint ShopId);
internal readonly record struct NativeSellRequest(byte Space, short Slot, short Count, uint Checksum);
internal readonly record struct NativeRepairRequest(byte Space, short Slot, ushort TicketSlot);
internal readonly record struct NativeCeraPurchaseRequest(byte Gift, uint FirstGoodsNo);
internal readonly record struct NativeUpgradeRequest(byte Mode, short TargetSlot, uint TargetItemId,
    short MaterialSlot, ushort TicketSlot, byte[] GuildItemName);

internal static class NativeTownEconomyPackets
{
    internal static NativeShopBuyRequest ReadBuy(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new NativeShopBuyRequest(reader.U32(), reader.U32(), reader.U32());
        reader.EndWithCipherTail();
        return request;
    }

    internal static NativeSellRequest ReadSell(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new NativeSellRequest(reader.Byte(), unchecked((short)reader.U16()),
            unchecked((short)reader.U16()), reader.U32());
        reader.EndWithCipherTail();
        return request;
    }

    internal static NativeRepairRequest ReadRepair(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new NativeRepairRequest(reader.Byte(), unchecked((short)reader.U16()), reader.U16());
        reader.EndWithCipherTail();
        return request;
    }

    internal static NativeCeraPurchaseRequest ReadCeraPurchase(byte[] body)
    {
        var reader = new PacketReader(body);
        ushort buyType = reader.U16();
        byte gift = reader.Byte();
        if (buyType >= 2 || gift > 1) throw new InvalidDataException("CERA 商城购买模式无效。");
        if (gift != 0)
        {
            int receiverLength = reader.I32();
            if (receiverLength is < 0 or > 30) throw new InvalidDataException("商城收件人长度无效。");
            reader.Bytes(receiverLength);
            if (buyType == 1) throw new InvalidDataException("当前商城不支持赠送购买模式。");
        }
        byte itemCount = reader.Byte();
        if (itemCount is 0 or > 35) throw new InvalidDataException("CERA 商城商品数量无效。");
        uint firstGoods = 0;
        for (int itemIndex = 0; itemIndex < itemCount; itemIndex++)
        {
            _ = reader.Byte();
            _ = reader.Byte();
            uint goodsNo = reader.U32();
            if (itemIndex == 0) firstGoods = goodsNo;
            byte optionCount = reader.Byte();
            if (optionCount > 35) throw new InvalidDataException("CERA 商城选项数量无效。");
            for (int option = 0; option < optionCount; option++) { _ = reader.U32(); _ = reader.Byte(); }
            byte additionalCount = reader.Byte();
            if (additionalCount > 35) throw new InvalidDataException("CERA 商城附加商品数量无效。");
            for (int additional = 0; additional < additionalCount; additional++)
            { _ = reader.U32(); _ = reader.U16(); _ = reader.U16(); }
        }
        reader.EndWithCipherTail();
        return new(gift, firstGoods);
    }

    internal static NativeUpgradeRequest ReadUpgrade(byte[] body)
    {
        var reader = new PacketReader(body);
        byte mode = reader.Byte(); short targetSlot = unchecked((short)reader.U16()); uint targetItemId = reader.U32();
        short materialSlot = unchecked((short)reader.U16()); ushort ticketSlot = reader.U16();
        uint nameLength = reader.U32();
        if (nameLength > 32) throw new InvalidDataException("强化装备显示名称过长。");
        byte[] name = reader.Bytes((int)nameLength); reader.EndWithCipherTail();
        return new(mode, targetSlot, targetItemId, materialSlot, ticketSlot, name);
    }

    internal static byte[] BuyResult(NativeShopBuyResult result)
    {
        if (result.Error != 0) return [0, result.Error];
        if (result.Purchased == null) throw new InvalidDataException("NPC 店铺购买结果缺少已提交物品。");
        var item = result.Purchased;
        using var writer = new PacketWriter();
        writer.Byte(1);
        writer.I32(result.Loaded.State.Money);
        writer.I32(result.Loaded.State.WinPoints);
        writer.I32(0); // the local profile has no separate finish-point wallet
        writer.I32(0); // no external CERA wallet is configured
        writer.U16(checked((ushort)result.Slot));
        writer.I32(item.ItemId);
        writer.I32(item.WireAddInfo);
        writer.U16(checked((ushort)item.Durability));
        writer.Byte(0); writer.U16(0);
        WriteItem(writer, item);
        writer.I32(-1); writer.I32(0);
        return writer.ToArray();
    }

    internal static byte[] SellResult(NativeSellRequest request, LoadedCharacter loaded, byte error)
    {
        if (error != 0) return [0, error];
        using var writer = new PacketWriter();
        writer.Byte(1); writer.I32(loaded.State.Money); writer.Byte(request.Space);
        writer.U16(unchecked((ushort)request.Slot)); writer.U16(unchecked((ushort)request.Count));
        return writer.ToArray();
    }

    internal static byte[] RepairResult(NativeRepairRequest request, LoadedCharacter loaded,
        byte error, ushort repairedValue)
    {
        if (error != 0) return [0, error];
        using var writer = new PacketWriter();
        writer.Byte(1); writer.I32(loaded.State.Money); writer.Byte(request.Space);
        writer.U16(unchecked((ushort)request.Slot)); writer.U16(repairedValue);
        return writer.ToArray();
    }

    internal static byte[] CeraPurchaseUnavailable(NativeCeraPurchaseRequest request) =>
        [0, 0, 0x15, 0, request.Gift, 0, 0, 0, 0,
         (byte)request.FirstGoodsNo, (byte)(request.FirstGoodsNo >> 8),
         (byte)(request.FirstGoodsNo >> 16), (byte)(request.FirstGoodsNo >> 24),
         1, 0, 0, 0, 1, 0, 0, 0, 0xff, 0xff, 0xff, 0xff];

    internal static byte[] UpgradeUnavailable(byte error) => [0, 0, error, 0];

    private static void WriteItem(PacketWriter writer, WorldItem item)
    {
        writer.I32(item.ItemId); writer.I32(item.WireAddInfo); writer.Byte(item.Attributes);
        writer.U16(checked((ushort)item.Durability)); writer.Byte(item.SealState);
        writer.I32(0); writer.Byte(0); writer.U16(0); writer.Byte(0);
        writer.I32(0); writer.Byte(0); writer.Byte(0); writer.Byte(0); writer.U16(0); writer.Byte(0);
    }
}
