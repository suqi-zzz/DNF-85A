using Native85Server.Data;

namespace Native85Server.Protocol;

internal readonly record struct NativeShopBuyRequest(uint ItemId, uint CountOrSeed, uint ShopId);
internal readonly record struct NativeSellRequest(byte Space, short Slot, short Count, uint Checksum);
internal readonly record struct NativeRepairRequest(byte Space, short Slot, ushort TicketSlot);
internal readonly record struct NativeCeraPurchaseRequest(byte Gift, uint FirstGoodsNo);
internal readonly record struct NativeUpgradeRequest(byte Mode, short TargetSlot, uint TargetItemId,
    short MaterialSlot, ushort TicketSlot, byte[] GuildItemName);
internal readonly record struct NativeAmplifyRequest(byte? InvestMode, ushort TargetSlot, uint TargetId,
    ushort MaterialSlot, uint MaterialId, byte SelectedAbility);

internal static class NativeTownEconomyPackets
{
    internal static NativeAmplifyRequest ReadPurify(byte[] body) => ReadAmplify(body, false);
    internal static NativeAmplifyRequest ReadInvest(byte[] body) => ReadAmplify(body, true);
    private static NativeAmplifyRequest ReadAmplify(byte[] body, bool invest)
    {
        var reader = new PacketReader(body);
        byte? mode = invest ? reader.Byte() : null;
        var request = new NativeAmplifyRequest(mode, reader.U16(), reader.U32(), reader.U16(), reader.U32(),
            invest ? reader.Byte() : (byte)0);
        if (mode > 2 || request.SelectedAbility > 4) throw new InvalidDataException("增幅选项无效。");
        if (mode == 2) _ = reader.Dstr(128);
        reader.EndWithCipherTail();
        return request;
    }

    internal static byte[] AmplifyResult(NativeAmplifyRequest request, NativeAmplifyResult result)
    {
        if (result.Error != 0) return [0, result.Error];
        var item = result.Target ?? throw new InvalidDataException("增幅结果缺少目标物品。");
        using var writer = new PacketWriter();
        writer.Byte(1);
        if (request.InvestMode is byte mode) writer.Byte(mode);
        writer.U16(request.MaterialSlot); writer.I32(result.Remaining);
        writer.U16(request.TargetSlot); writer.Byte(item.DisplayAmplifyType); writer.U16(item.DisplayAmplifyValue);
        if (request.InvestMode == 2) writer.Byte((byte)(item.Attributes & 31));
        return writer.ToArray();
    }
    internal static NativeShopBuyRequest ReadLimitedBuy(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new NativeShopBuyRequest(reader.U32(), 1, reader.U32());
        reader.EndWithCipherTail();
        return request;
    }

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

    internal static byte[] BuyResult(NativeShopBuyResult result, bool limited = false)
    {
        if (result.Error != 0) return [0, result.Error];
        if (result.Purchased == null) throw new InvalidDataException("NPC 店铺购买结果缺少已提交物品。");
        var item = result.Purchased;
        using var writer = new PacketWriter();
        writer.Byte(1);
        if (limited) writer.Byte(0); // direct delivery to inventory
        else
        {
            writer.I32(result.Loaded.State.Money);
            writer.I32(result.Loaded.State.WinPoints);
            writer.I32(0); // the local profile has no separate finish-point wallet
            writer.I32(result.CeraBalance);
        }
        writer.U16(checked((ushort)result.Slot));
        writer.I32(item.ItemId);
        writer.I32(item.WireAddInfo);
        writer.U16(checked((ushort)item.Durability));
        writer.Byte(item.DisplayAmplifyType); writer.U16(item.DisplayAmplifyValue);
        WriteItem(writer, item);
        writer.I32(result.MaterialId); writer.I32(result.RemainingMaterial);
        return writer.ToArray();
    }

    internal static byte[] SaleMoneyFull()
    {
        using var writer = new PacketWriter();
        writer.Byte(3); writer.U32(0); writer.U32(0);
        return writer.ToArray();
    }

    internal static byte[] RedeemList(WorldRedeemItem[] rows)
    {
        using var writer = new PacketWriter();
        writer.Byte(checked((byte)rows.Length));
        foreach (var row in rows)
        {
            writer.I32(row.Price);
            WriteItem(writer, row.Item);
        }
        return writer.ToArray();
    }

    internal static byte ReadRedeemIndex(byte[] body)
    {
        var reader = new PacketReader(body);
        byte index = reader.Byte();
        reader.EndWithCipherTail();
        return index;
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

    // The common failure reader consumes two bytes before CMD80 reads the detailed error.
    internal static byte[] UpgradeUnavailable(ushort error) => [0, 0, (byte)error, (byte)(error >> 8)];

    internal static byte[] UpgradeResult(NativeEquipmentUpgradeResult result, NativeUpgradeRequest request)
    {
        if (result.Error != 0) return UpgradeUnavailable(result.Error);
        using var writer = new PacketWriter();
        writer.Byte(1);
        writer.Byte(request.Mode);
        writer.U16(checked((ushort)result.MaterialSlot));
        writer.I32(result.RemainingMaterial);
        writer.U16(unchecked((ushort)result.TicketSlot));
        writer.Byte(result.FixedLevelTicket ? (byte)1 : (byte)0);
        writer.Byte(checked((byte)result.OldUpgrade));
        if (!result.Destroyed || result.Penalty != 3)
        {
            writer.Byte(checked((byte)result.Penalty));
            writer.Byte(checked((byte)result.NewUpgrade));
            writer.U16(checked((ushort)request.TargetSlot));
        }
        else
        {
            writer.Byte(3); // _ProcPenalty penalty type for equipment destruction.
            writer.Byte(0);
            writer.U16(checked((ushort)request.TargetSlot));
            var rewards = result.Rewards ?? [];
            writer.Byte(checked((byte)rewards.Count));
            foreach (var reward in rewards)
            {
                writer.U16(checked((ushort)reward.Slot));
                writer.I32(reward.ItemId);
                writer.I32(reward.Count);
            }
        }
        return writer.ToArray();
    }

    private static void WriteItem(PacketWriter writer, WorldItem item)
    {
        writer.I32(item.ItemId); writer.I32(item.WireAddInfo); writer.Byte(item.Attributes);
        writer.U16(checked((ushort)item.Durability)); writer.Byte(item.SealState);
        writer.I32(0); writer.Byte(item.DisplayAmplifyType); writer.U16(item.DisplayAmplifyValue); writer.Byte(0);
        writer.I32(0); writer.Byte(0); writer.Byte(0); writer.Byte(0); writer.U16(0); writer.Byte(0);
    }
}
