using Native85Server.Data;

namespace Native85Server.Protocol;

internal sealed record PlayerDropRequest(ushort X, ushort Y, byte Space, ushort Slot, int Count)
{
    internal static PlayerDropRequest Read(byte[] body)
    {
        var r = new PacketReader(body);
        var request = new PlayerDropRequest(r.U16(), r.U16(), r.Byte(), r.U16(), r.I32());
        r.Byte();
        r.EndWithCipherTail();
        return request;
    }

    internal byte[] Notification(ushort actor, NativeGroundDrop drop)
    {
        WorldItem item = drop.Item;
        using var w = new PacketWriter();
        w.U16(actor); w.U16(X); w.U16(Y); w.U16(drop.UniqueId);
        w.I32(item.ItemId); w.Byte(item.Attributes); w.I32(item.WireAddInfo);
        w.U16(checked((ushort)item.Durability)); w.I32(item.Enchantment);
        w.Byte(item.DisplayAmplifyType); w.U16(item.DisplayAmplifyValue);
        WorldPackets.ItemTail(w, item);
        w.Byte(1); // player drops are excluded from party dice
        return w.ToArray();
    }

    internal byte[] Reply(byte error)
    {
        if (error != 0) return [0, error, Space];
        using var w = new PacketWriter();
        w.Byte(1); w.Byte(Space); w.U16(Slot); w.I32(Count);
        return w.ToArray();
    }
}
