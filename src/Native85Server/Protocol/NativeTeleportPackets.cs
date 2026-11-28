namespace Native85Server.Protocol;

internal readonly record struct NativeTeleportRequest(ushort Slot, uint RequestItemToken, byte ItemSpace, byte Village)
{
    internal NativeStackableUseRequest StackableUse => new(Slot, ItemSpace, -1, -1, 0);
}

internal static class NativeTeleportPackets
{
    internal static NativeTeleportRequest Read(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new NativeTeleportRequest(reader.U16(), reader.U32(), reader.Byte(), reader.Byte());
        reader.EndWithCipherTail();
        return request;
    }

    internal static byte[] Success(ushort slot, int itemId)
    {
        using var writer = new PacketWriter();
        writer.Byte(1);
        writer.U16(slot);
        writer.U32(checked((uint)itemId));
        return writer.ToArray();
    }

    internal static byte[] Position(ushort uid, ushort x, ushort y)
    {
        using var writer = new PacketWriter();
        writer.U16(uid);
        writer.U16(x);
        writer.U16(y);
        writer.Byte(0);
        return writer.ToArray();
    }
}
