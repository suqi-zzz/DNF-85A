using System.Buffers.Binary;

namespace Native85Server.Protocol;

internal readonly record struct NativeChatEmoticonSlot(byte[] Text, ushort IconId);
internal readonly record struct NativeChatEmoticonChange(ushort Slot, byte[] Text);

internal static class NativeChatEmoticonPackets
{
    internal const int SlotCount = 24;
    internal const int TextBytes = 20;
    internal const int RowBytes = TextBytes + sizeof(ushort);
    internal const int ConfigurationBytes = SlotCount * RowBytes;

    internal static NativeChatEmoticonChange[] ReadChange(byte[] body)
    {
        var reader = new PacketReader(body);
        ushort count = reader.U16();
        if (count > SlotCount) throw new InvalidDataException("CMD470 表情槽位数超过原生配置。");
        var changes = new NativeChatEmoticonChange[count];
        for (int index = 0; index < count; index++)
        {
            ushort slot = reader.U16();
            int length = reader.I32();
            if (slot >= SlotCount || length is < 0 or > TextBytes)
                throw new InvalidDataException("CMD470 表情槽位或文本长度无效。");
            changes[index] = new(slot, reader.Bytes(length));
        }
        reader.EndWithCipherTail();
        return changes;
    }

    internal static byte[] ApplyChange(byte[] configuration, IReadOnlyList<NativeChatEmoticonChange> changes)
    {
        ValidateConfiguration(configuration);
        var rows = ReadConfiguration(configuration).ToArray();
        foreach (var change in changes)
        {
            byte[] text = new byte[TextBytes];
            int nul = Array.IndexOf(change.Text, (byte)0);
            int length = nul < 0 ? change.Text.Length : nul;
            change.Text.AsSpan(0, length).CopyTo(text);
            rows[change.Slot] = rows[change.Slot] with { Text = text };
        }
        return WriteConfiguration(rows);
    }

    internal static byte[] Notification(byte[] configuration)
    {
        ValidateConfiguration(configuration);
        using var writer = new PacketWriter();
        var rows = ReadConfiguration(configuration);
        writer.U16(SlotCount);
        for (int slot = 0; slot < SlotCount; slot++)
        {
            byte[] text = rows[slot].Text;
            int nul = Array.IndexOf(text, (byte)0);
            int length = nul < 0 ? TextBytes : nul;
            writer.U16((ushort)slot);
            writer.U16(rows[slot].IconId);
            writer.I32(length);
            writer.Bytes(text.AsSpan(0, length).ToArray());
        }
        return writer.ToArray();
    }

    internal static NativeChatEmoticonSlot[] ReadConfiguration(byte[] configuration)
    {
        ValidateConfiguration(configuration);
        var rows = new NativeChatEmoticonSlot[SlotCount];
        for (int slot = 0; slot < SlotCount; slot++)
        {
            int offset = slot * RowBytes;
            rows[slot] = new(configuration.AsSpan(offset, TextBytes).ToArray(),
                BinaryPrimitives.ReadUInt16LittleEndian(configuration.AsSpan(offset + TextBytes)));
        }
        return rows;
    }

    internal static byte[] WriteConfiguration(IReadOnlyList<NativeChatEmoticonSlot> rows)
    {
        if (rows.Count != SlotCount || rows.Any(row => row.Text.Length != TextBytes))
            throw new InvalidDataException("原生表情配置必须包含 24 个 22 字节槽位。");
        byte[] result = new byte[ConfigurationBytes];
        for (int slot = 0; slot < SlotCount; slot++)
        {
            int offset = slot * RowBytes;
            rows[slot].Text.CopyTo(result, offset);
            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(offset + TextBytes), rows[slot].IconId);
        }
        return result;
    }

    internal static void ValidateConfiguration(byte[] configuration)
    {
        if (configuration.Length != ConfigurationBytes)
            throw new InvalidDataException("持久化表情配置长度必须为原生 528 字节。");
    }
}
