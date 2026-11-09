namespace Native85Server.Protocol;

internal readonly record struct NativeHotkeyOptionRequest(byte[] Text);

internal static class NativeHotkeyOptionPackets
{
    internal const int Capacity = 0x500;

    internal static byte KeyTypeForJob(byte job) => job == 10 ? (byte)1 : (byte)0;

    internal static NativeHotkeyOptionRequest Read(byte[] body)
    {
        var reader = new PacketReader(body);
        uint declaredLength = reader.U32();
        if (declaredLength > Capacity) throw new InvalidDataException("热键选项长度超出原生缓冲区。");
        byte[] text = reader.Bytes(checked((int)declaredLength));
        reader.EndWithCipherTail();
        if (text.Length != 0 && !IsValidText(text))
            throw new InvalidDataException("热键选项文本不符合原生键位记录格式。");
        return new(text);
    }

    internal static byte[] Notification(byte keyType, byte[] text)
    {
        if (keyType > 1 || text.Length > Capacity || text.Length != 0 && !IsValidText(text))
            throw new InvalidDataException("持久化热键选项无效。");
        using var writer = new PacketWriter();
        writer.Byte(keyType); writer.I32(text.Length); writer.Bytes(text);
        return writer.ToArray();
    }

    internal static bool IsValidText(ReadOnlySpan<byte> text)
    {
        if (text.Length is 0 or > Capacity || text[^1] != (byte)'\n') return false;
        Span<bool> seen = stackalloc bool[94];
        int records = 0, cursor = 0;
        while (cursor < text.Length)
        {
            int labelBegin = cursor;
            while (cursor < text.Length && text[cursor] != (byte)'\t')
            {
                byte value = text[cursor++];
                if (value < 0x20 || value > 0x7e || value == (byte)'\n') return false;
            }
            if (cursor == text.Length || cursor - labelBegin != 3) return false;

            byte prefix = text[labelBegin], tens = text[labelBegin + 1], ones = text[labelBegin + 2];
            int keyIndex = 94;
            if (prefix == (byte)'I' && tens is >= (byte)'0' and <= (byte)'9' && ones is >= (byte)'0' and <= (byte)'9')
            {
                int number = (tens - (byte)'0') * 10 + ones - (byte)'0';
                if (number is >= 1 and <= 90) keyIndex = number - 1;
            }
            else if (tens == (byte)'0' && ones is (byte)'0' or (byte)'1')
            {
                if (prefix == (byte)'C') keyIndex = ones == (byte)'0' ? 90 : 93;
                else if (prefix == (byte)'J') keyIndex = ones == (byte)'0' ? 91 : 92;
            }
            if (keyIndex >= seen.Length || seen[keyIndex]) return false;
            seen[keyIndex] = true;
            cursor++;

            bool negative = cursor < text.Length && text[cursor] == (byte)'-';
            if (negative) cursor++;
            int digitsBegin = cursor;
            uint magnitude = 0, limit = negative ? 32768u : 32767u;
            while (cursor < text.Length && text[cursor] != (byte)'\n')
            {
                byte value = text[cursor++];
                if (value is < (byte)'0' or > (byte)'9') return false;
                uint digit = (uint)(value - (byte)'0');
                if (magnitude > (limit - digit) / 10u) return false;
                magnitude = magnitude * 10u + digit;
            }
            if (cursor == digitsBegin || cursor == text.Length || ++records > 94) return false;
            cursor++;
        }
        return records != 0;
    }
}
