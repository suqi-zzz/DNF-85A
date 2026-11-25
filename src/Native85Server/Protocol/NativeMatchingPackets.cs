namespace Native85Server.Protocol;

internal readonly record struct NativeMatchingRequest(byte Bound, ushort Mode)
{
    // Target 0828 EXE's matching table pairs channel=0 and integrated=1.
    internal const byte Integrated = 1;
}

internal static class NativeMatchingPackets
{
    internal static NativeMatchingRequest ReadRequest(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new NativeMatchingRequest(reader.Byte(), reader.U16());
        reader.EndWithCipherTail();
        return request;
    }

    internal static byte[] Accepted(NativeMatchingRequest request)
    {
        using var writer = new PacketWriter();
        writer.Byte(1);
        writer.Byte(request.Bound);
        writer.U16(request.Mode);
        if (request is { Bound: 0, Mode: 0 }) writer.U16(0);
        return writer.ToArray();
    }

    internal static byte[] Counts(int[] counts)
    {
        using var writer = new PacketWriter();
        writer.I32(0);
        writer.Byte(checked((byte)counts.Length));
        foreach (int count in counts)
        {
            writer.I32(0);
            writer.I32(count);
        }
        return writer.ToArray();
    }

    internal static byte[] Roster(uint token, IReadOnlyList<ushort> uids, ushort mode, int leftSeats)
    {
        using var writer = new PacketWriter();
        writer.U32(token);
        writer.Byte(checked((byte)uids.Count));
        for (int index = 0; index < uids.Count; index++)
        {
            writer.U16(uids[index]);
            writer.Byte(mode == 2 ? (byte)0 : index < leftSeats ? (byte)2 : (byte)1);
        }
        return writer.ToArray();
    }
}
