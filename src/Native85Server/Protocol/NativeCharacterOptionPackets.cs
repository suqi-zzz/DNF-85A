namespace Native85Server.Protocol;

internal sealed record NativeCharacterOptionRequest(byte[] Value);

/// <summary>Native CharacterOption is an opaque 512-byte per-character document.</summary>
internal static class NativeCharacterOptionPackets
{
    internal const int Capacity = 0x200;

    // CharacterOption::CharacterOption @ 0x822ABEC uses 0xff, including
    // the two independent 64-entry skill-command lock lists in its tail.
    internal static byte[] Defaults() => Enumerable.Repeat((byte)0xff, Capacity).ToArray();

    internal static NativeCharacterOptionRequest ReadSave(byte[] body)
    {
        var reader = new PacketReader(body);
        uint size = reader.U32();
        if (size > Capacity) throw new InvalidDataException("原生角色选项长度超过512字节。");
        byte[] value = Defaults();
        reader.Bytes(checked((int)size)).CopyTo(value, 0);
        reader.EndWithCipherTail();
        return new(value);
    }

    internal static byte[] Notification(byte[] value)
    {
        if (value.Length != Capacity) throw new InvalidDataException("持久化角色选项长度无效。");
        using var writer = new PacketWriter();
        writer.I32(Capacity); writer.Bytes(value); return writer.ToArray();
    }
}
