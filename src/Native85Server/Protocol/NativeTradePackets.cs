using Native85Server.Data;

namespace Native85Server.Protocol;

internal static class NativeTradePackets
{
    internal static byte[] Offer(int slot, WorldItem? item, int quantity)
    {
        using var w = new PacketWriter();
        w.U16(checked((ushort)slot)); w.I32(quantity == 0 ? -1 : item?.ItemId ?? 0);
        w.I32(item is { Stackable: false } ? item.WireAddInfo : quantity);
        w.Byte(item?.Attributes ?? 0); w.U16(checked((ushort)(item?.Durability ?? 0))); w.I32(item?.Enchantment ?? 0);
        w.Byte(item?.DisplayAmplifyType ?? 0); w.U16(item?.DisplayAmplifyValue ?? 0);
        WorldPackets.ItemTail(w, item);
        return w.ToArray();
    }

    internal static byte[] Result(NativeTradeReceipt result)
    {
        using var w = new PacketWriter(); w.U16(checked((ushort)result.Slots.Count));
        foreach (var row in result.Slots) { w.U16((ushort)row.Trade); w.U16((ushort)row.Main); }
        return w.ToArray();
    }
}
