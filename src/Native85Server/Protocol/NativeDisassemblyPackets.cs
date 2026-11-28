using Native85Server.Data;

namespace Native85Server.Protocol;

internal readonly record struct NativeDisassemblyRequest(short Slot, byte Space, ushort MaterialSlot);
internal static class NativeDisassemblyPackets
{
    internal static NativeDisassemblyRequest Read(byte[] body)
    {
        var r = new PacketReader(body);
        var req = new NativeDisassemblyRequest(unchecked((short)r.U16()), r.Byte(), r.U16());
        r.EndWithCipherTail(); return req;
    }

    internal static byte[] Result(NativeDisassemblyRequest request, NativeDisassembly result)
    {
        if (result.Error != 0) return [0, result.Error];
        using var w = new PacketWriter();
        w.Byte(1); w.U16(checked((ushort)request.Slot)); w.Byte(request.Space);
        w.Byte(checked((byte)result.Output.Count));
        foreach (var item in result.Output)
        { w.U16(checked((ushort)item.Slot)); w.I32(item.ItemId); w.I32(item.Count); }
        return w.ToArray();
    }
}
