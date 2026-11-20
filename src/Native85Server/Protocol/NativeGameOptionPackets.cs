namespace Native85Server.Protocol;

internal readonly record struct NativeGameEtcOptionRequest(short[] Values);
internal readonly record struct NativeQuickChatRequest(byte Type, byte[] Text);

internal static class NativeGameOptionPackets
{
    internal const int Count = 38;
    internal const int PayloadBytes = Count * sizeof(short);
    internal const int QuickChatBytes = 0x12c;
    internal const byte CharacterBaseVisible = 1;
    internal const byte GrowAvatarVisibleFlag = 2;

    internal static short[] Defaults() => Enumerable.Repeat(unchecked((short)0x7fff), Count).ToArray();

    internal static NativeGameEtcOptionRequest ReadEtc(byte[] body)
    {
        var reader = new PacketReader(body);
        if (reader.U32() != PayloadBytes) throw new InvalidDataException("CMD197 设置长度不符合当前85A结构。");
        var values = new short[Count];
        for (int index = 0; index < values.Length; index++) values[index] = unchecked((short)reader.U16());
        reader.EndWithCipherTail();
        return new(values);
    }

    internal static byte[] LoginNotification(short[] values)
        => LoginNotification(values, new byte[QuickChatBytes * 2]);

    internal static byte[] LoginNotification(short[] values, byte[] quickChat)
    {
        if (values.Length != Count || quickChat.Length != QuickChatBytes * 2)
            throw new InvalidDataException("账号游戏设置数量无效。");
        using var writer = new PacketWriter();
        writer.I32(PayloadBytes);
        foreach (short value in values) writer.U16(unchecked((ushort)value));
        for (int index = 0; index < 2; index++)
        {
            writer.I32(QuickChatBytes);
            writer.Bytes(quickChat.AsSpan(index * QuickChatBytes, QuickChatBytes).ToArray());
        }
        return writer.ToArray();
    }

    internal static NativeQuickChatRequest ReadQuickChat(byte[] body)
    {
        var reader = new PacketReader(body);
        byte type = reader.Byte(); uint length = reader.U32();
        if (length > QuickChatBytes) throw new InvalidDataException("快捷聊天分段长度超出原生缓冲区。");
        byte[] text = new byte[QuickChatBytes];
        reader.Bytes(checked((int)length)).CopyTo(text, 0);
        reader.EndWithCipherTail();
        return new(type, text);
    }

    internal static byte[] QuickChatOptions(short[] etcOptions, byte[] quickChat)
    {
        _ = LoginNotification(etcOptions, quickChat);
        return (byte[])quickChat.Clone();
    }

    internal static (byte[] Options, bool Changed, bool Flush) ApplyQuickChat(
        byte[] current, NativeQuickChatRequest request, bool changedSinceFlush)
    {
        var update = ApplyQuickChat(current, request, changedSinceFlush ? (byte)3 : (byte)0);
        return (update.Options, !update.Flush && update.DirtySegments != 0, update.Flush);
    }

    // Keep the pending segment mask until the durable merge has succeeded.
    // A failed final flush can then retry without losing either staged part.
    internal static (byte[] Options, byte DirtySegments, bool Flush) ApplyQuickChat(
        byte[] current, NativeQuickChatRequest request, byte dirtySegments)
    {
        if (current.Length != QuickChatBytes * 2) throw new InvalidDataException("快捷聊天持久化长度无效。");
        if ((dirtySegments & ~3) != 0) throw new InvalidDataException("快捷聊天待保存分段掩码无效。");
        if (request.Type > 1) return (current, dirtySegments, false);
        if (request.Text.Length != QuickChatBytes) throw new InvalidDataException("快捷聊天分段长度无效。");
        int offset = request.Type * QuickChatBytes;
        bool changed = !current.AsSpan(offset, QuickChatBytes).SequenceEqual(request.Text);
        byte[] updated = current;
        if (changed)
        {
            updated = (byte[])current.Clone();
            request.Text.CopyTo(updated, offset);
            dirtySegments |= checked((byte)(1 << request.Type));
        }
        return (updated, dirtySegments, request.Type == 1 && dirtySegments != 0);
    }

    internal static bool GrowAvatarVisible(short[] values)
    {
        if (values.Length != Count) throw new InvalidDataException("账号游戏设置数量无效。");
        return values[1] != 0;
    }

    internal static byte[] GrowAvatarNotification(bool visible) => [visible ? (byte)1 : (byte)0];

    internal static byte[] VisibleValuesNotification(ushort uid, byte visibleValues)
    {
        using var writer = new PacketWriter(); writer.U16(uid); writer.Byte(visibleValues); return writer.ToArray();
    }
}
