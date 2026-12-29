using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Native85Server.Data;

namespace Native85Server.Verification;

/// <summary>Creates real CRC/encryption-valid archive variants in an isolated fixture directory.</summary>
internal static class NativePvfFixture
{
    internal static byte[] StackableAliases(NativePvfArchive source,params int[] ids)
    {
        const string path="stackable/stackable.lst";
        var tokens=source.Tokens(path);
        int example=Enumerable.Range(0,tokens.Count/2).Select(i=>i*2).Single(i=>tokens[i].Integer==8049);
        using var bytes=new MemoryStream();
        bytes.Write(source.Read(path));
        using var writer=new BinaryWriter(bytes);
        foreach(int id in ids)
        {
            if(tokens.Any(t=>t.Type==2 && t.Integer==id)) continue;
            writer.Write((byte)2);writer.Write(id);writer.Write((byte)7);writer.Write(tokens[example+1].Raw);
        }
        return bytes.ToArray();
    }
    internal static void Write(NativePvfArchive source, string destination, IReadOnlyDictionary<string, byte[]> replacements)
    {
        replacements = replacements.ToDictionary(pair => pair.Key.Replace('\\', '/'), pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        if (File.Exists(destination)) throw new IOException("PVF fixture destination already exists.");
        File.Copy(source.Path, destination);
        using var stream = new FileStream(destination, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var reader = new BinaryReader(stream, Encoding.UTF8, true);
        uint guidLength = reader.ReadUInt32(); stream.Position += guidLength;
        _ = reader.ReadUInt32(); uint treeLength = reader.ReadUInt32();
        long crcPosition = stream.Position; uint treeCrc = reader.ReadUInt32(), count = reader.ReadUInt32();
        long treePosition = stream.Position;
        byte[] tree = NativePvfArchive.Decrypt(reader.ReadBytes(checked((int)treeLength)), treeCrc);
        long dataPosition = stream.Position;
        var applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int cursor = 0;
        for (int row = 0; row < count; row++)
        {
            uint code = BinaryPrimitives.ReadUInt32LittleEndian(tree.AsSpan(cursor)); cursor += 4;
            int nameLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(tree.AsSpan(cursor))); cursor += 4;
            string name = Encoding.UTF8.GetString(tree, cursor, nameLength).Replace('\\', '/'); cursor += nameLength;
            if (replacements.TryGetValue(name, out byte[]? value))
            {
                byte[] padded = new byte[(value.Length + 3) & ~3]; value.CopyTo(padded, 0);
                uint crc = Crc(code, padded); stream.Position = stream.Length;
                uint offset = checked((uint)(stream.Position - dataPosition));
                stream.Write(Encrypt(padded, crc));
                BinaryPrimitives.WriteUInt32LittleEndian(tree.AsSpan(cursor), checked((uint)value.Length));
                BinaryPrimitives.WriteUInt32LittleEndian(tree.AsSpan(cursor + 4), crc);
                BinaryPrimitives.WriteUInt32LittleEndian(tree.AsSpan(cursor + 8), offset);
                applied.Add(name);
            }
            cursor += 12;
        }
        if (applied.Count != replacements.Count) throw new InvalidDataException("PVF fixture has an unknown replacement path.");
        uint newTreeCrc = Crc(count, tree);
        stream.Position = crcPosition; using var writer = new BinaryWriter(stream, Encoding.UTF8, true); writer.Write(newTreeCrc);
        stream.Position = treePosition; stream.Write(Encrypt(tree, newTreeCrc));
    }
    internal static byte[] ChangeAfter(NativePvfArchive source, string path, string tag, int valueOffset, uint raw, byte[]? original = null)
    {
        var tokens = source.Tokens(path);
        int index = Enumerable.Range(0, tokens.Count).Single(at => tokens[at].Type == 5 && tokens[at].Text == tag) + valueOffset;
        if (index >= tokens.Count) throw new InvalidDataException("PVF fixture token offset out of range.");
        return ChangeToken(source, path, tokens[index], raw, original);
    }
    internal static byte[] ChangeToken(NativePvfArchive source, string path, ScriptToken value, uint raw, byte[]? original = null)
    {
        if (!string.Equals(value.SourcePath, path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase) || value.SourceOffset < 2)
            throw new InvalidDataException("PVF fixture target belongs to an included resource; edit that actual source instead.");
        byte[] bytes = original ?? source.Read(path);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(value.SourceOffset + 1), raw); return bytes;
    }

    internal static byte[] ChangeTokenType(NativePvfArchive source, string path, ScriptToken value,
        byte type, uint raw, byte[]? original = null)
    {
        if (!string.Equals(value.SourcePath, path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)
            || value.SourceOffset < 2 || type is not (2 or 3 or 4))
            throw new InvalidDataException("PVF fixture token type target or value is invalid.");
        byte[] bytes = original ?? source.Read(path);
        bytes[value.SourceOffset] = type;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(value.SourceOffset + 1), raw);
        return bytes;
    }
    internal static byte[] ChangeStringAfter(NativePvfArchive source, string path, string tag, int offset, string value, byte[]? original = null) =>
        ChangeAfter(source, path, tag, offset, StringIndex(source, value), original);

    internal static byte[] AppendStringSections(NativePvfArchive source, string path, string tag,
        IReadOnlyList<string[]> sections, byte[]? original = null)
    {
        byte[] bytes = original ?? source.Read(path);
        using var records = new MemoryStream(); using var writer = new BinaryWriter(records, Encoding.UTF8, true);
        uint tagIndex = StringIndex(source, tag);
        foreach (var section in sections)
        {
            writer.Write((byte)5); writer.Write(tagIndex);
            foreach (string value in section)
            { writer.Write((byte)7); writer.Write(StringIndex(source, value)); }
        }
        int insertAt = TokenStreamEnd(bytes);
        return bytes.Take(insertAt).Concat(records.ToArray()).Concat(bytes.Skip(insertAt)).ToArray();
    }

    internal static byte[] AppendNumericSetting(NativePvfArchive source, string path, string tag,
        byte type, uint raw, byte[]? original = null)
        => AppendNumericSetting(original ?? source.Read(path), StringIndex(source, tag), type, raw);

    internal static byte[] AppendNumericSetting(byte[] bytes, uint tagIndex, byte type, uint raw)
    {
        if (type is not (2 or 3 or 4)) throw new InvalidDataException("PVF fixture numeric token type is invalid.");
        using var record = new MemoryStream(); using var writer = new BinaryWriter(record, Encoding.UTF8, true);
        writer.Write((byte)5); writer.Write(tagIndex); writer.Write(type); writer.Write(raw);
        int insertAt = TokenStreamEnd(bytes);
        return bytes.Take(insertAt).Concat(record.ToArray()).Concat(bytes.Skip(insertAt)).ToArray();
    }

    internal static byte[] AppendCopiedSection(NativePvfArchive source, string path, string tag,
        IReadOnlyList<ScriptToken> values, byte[] original)
    {
        using var record = new MemoryStream(); using var writer = new BinaryWriter(record, Encoding.UTF8, true);
        writer.Write((byte)5); writer.Write(StringIndex(source, tag));
        foreach (var token in values)
        {
            writer.Write(token.EncodedType);
            writer.Write(token.Raw);
        }
        int insertAt = TokenStreamEnd(original);
        return original.Take(insertAt).Concat(record.ToArray()).Concat(original.Skip(insertAt)).ToArray();
    }

    private static int TokenStreamEnd(byte[] bytes)
    {
        if (bytes.Length < 2 || bytes[0] != 0xB0 || bytes[1] != 0xD0)
            throw new InvalidDataException("PVF fixture resource is not a compiled token stream.");
        int at = 2;
        while (at < bytes.Length)
        {
            byte type = bytes[at];
            if (type == 0)
            {
                if (at != bytes.Length - 1) throw new InvalidDataException("PVF fixture EOF is not the final token.");
                return at;
            }
            int size = type == 11 ? 6 : 5;
            if (type > 11 || type == 1 || at + size > bytes.Length
                || type == 11 && bytes[at + 1] != 7)
                throw new InvalidDataException("PVF fixture token stream is truncated or malformed.");
            at += size;
        }
        return bytes.Length;
    }

    internal static byte[] SetIntegerTags(NativePvfArchive source, string path, IReadOnlyDictionary<string, int> values, byte[]? original = null)
    {
        byte[] bytes = original ?? source.Read(path); var tokens = source.Tokens(path);
        using var additions = new MemoryStream(); using var writer = new BinaryWriter(additions, Encoding.UTF8, true);
        foreach (var (tag, number) in values)
        {
            int at = tokens.Select((token, at) => (token, at)).Where(pair => pair.token.Type == 5 && pair.token.Text == tag)
                .Select(pair => pair.at).SingleOrDefault(-1);
            if (at >= 0)
            {
                if (at + 1 >= tokens.Count || tokens[at + 1].Type != 2) throw new InvalidDataException("PVF fixture integer tag has no actual value.");
                bytes = ChangeToken(source, path, tokens[at + 1], unchecked((uint)number), bytes);
            }
            else
            {
                writer.Write((byte)5); writer.Write(StringIndex(source, tag)); writer.Write((byte)2); writer.Write(number);
            }
        }
        return bytes.Take(2).Concat(additions.ToArray()).Concat(bytes.Skip(2)).ToArray();
    }
    internal static byte[] PrependIntegerTag(NativePvfArchive source, string path, string tag, int value)
        => PrependIntegerList(source, path, tag, [value]);

    internal static byte[] PrependAvatarDrop(NativePvfArchive source, string path,
        float[] partRates, float[] gradeRates, int baseRate, int dropCount,
        IReadOnlyList<(int ItemId, int Weight, int Part)> items)
    {
        if (partRates.Length != 4 || gradeRates.Length != 5)
            throw new InvalidDataException("PVF fixture avatar-drop dimensions are invalid.");
        using var tokenStream = new MemoryStream(); using var writer = new BinaryWriter(tokenStream, Encoding.UTF8, true);
        void Tag(string tag) { writer.Write((byte)5); writer.Write(StringIndex(source, tag)); }
        void Integer(int value) { writer.Write((byte)2); writer.Write(value); }
        void Float(float value) { writer.Write((byte)4); writer.Write(BitConverter.SingleToInt32Bits(value)); }
        Tag("[drop avatar item]");
        foreach (float value in partRates) Float(value);
        foreach (float value in gradeRates) Float(value);
        Integer(baseRate); Integer(dropCount);
        foreach (var item in items) { Integer(item.ItemId); Integer(item.Weight); Integer(item.Part); }
        byte[] original = source.Read(path);
        return original.Take(2).Concat(tokenStream.ToArray()).Concat(original.Skip(2)).ToArray();
    }

    internal static byte[] PrependMonsterDropList(NativePvfArchive source, string path, string tag,
        IReadOnlyList<(int ItemId, float Weight)> items)
    {
        if (tag is not ("[item]" or "[common champion drop item]" or "[super champion drop item]" or "[boss drop item]"))
            throw new InvalidDataException("PVF fixture monster drop tag is not one of the native weighted-pair tables.");
        using var tokenStream = new MemoryStream(); using var writer = new BinaryWriter(tokenStream, Encoding.UTF8, true);
        writer.Write((byte)5); writer.Write(StringIndex(source, tag));
        foreach (var (itemId, weight) in items)
        {
            writer.Write((byte)2); writer.Write(itemId);
            writer.Write((byte)4); writer.Write(BitConverter.SingleToInt32Bits(weight));
        }
        byte[] original = source.Read(path);
        return original.Take(2).Concat(tokenStream.ToArray()).Concat(original.Skip(2)).ToArray();
    }

    internal static byte[] PrependMonsterSpecificRate(NativePvfArchive source, string path,
        int totalRate, IReadOnlyList<(int ItemId, int Weight)> items)
    {
        using var tokenStream = new MemoryStream(); using var writer = new BinaryWriter(tokenStream, Encoding.UTF8, true);
        writer.Write((byte)5); writer.Write(StringIndex(source, "[specific gen rate item]"));
        writer.Write((byte)2); writer.Write(totalRate);
        foreach (var (item, weight) in items)
        { writer.Write((byte)2); writer.Write(item); writer.Write((byte)2); writer.Write(weight); }
        byte[] original = source.Read(path);
        return original.Take(2).Concat(tokenStream.ToArray()).Concat(original.Skip(2)).ToArray();
    }

    internal static byte[] RemoveSections(NativePvfArchive source, string path, params string[] sectionTags)
    {
        var tokens = source.Tokens(path);
        var ranges = new List<(int Start, int End)>();
        foreach (string sectionTag in sectionTags)
        {
            int index = tokens.Select((token, at) => (token, at)).Single(pair =>
                pair.token.Type == 5 && pair.token.Text == sectionTag
                && string.Equals(pair.token.SourcePath, path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)).at;
            int end = index + 1;
            while (end < tokens.Count && !(tokens[end].Type == 5
                && string.Equals(tokens[end].SourcePath, path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))) end++;
            if (end >= tokens.Count) throw new InvalidDataException("PVF fixture section removal requires a following same-file section.");
            ranges.Add((tokens[index].SourceOffset, tokens[end].SourceOffset));
        }
        byte[] bytes = source.Read(path);
        foreach (var range in ranges.OrderByDescending(range => range.Start))
            bytes = bytes.Take(range.Start).Concat(bytes.Skip(range.End)).ToArray();
        return bytes;
    }

    internal static void AppendIntegerSetting(NativePvfArchive source, Dictionary<string, byte[]> replacements,
        string path, string tag, int value)
    {
        byte[] bytes = replacements.GetValueOrDefault(path) ?? source.Read(path);
        if (source.Tokens(path).Any(token => token.Type == 5 && token.Text == tag))
        {
            replacements[path] = ChangeAfter(source, path, tag, 1, unchecked((uint)value), bytes); return;
        }
        replacements[path] = AppendIntegerSection(bytes, EnsureString(source, replacements, tag), value);
    }

    internal static uint EnsureString(NativePvfArchive source, Dictionary<string, byte[]> replacements, string tag)
    {
        // A setting absent from this archive can also be absent from its
        // string table. Extend that real table without renumbering any old
        // token, rather than replacing an unrelated existing tag.
        byte[] strings = replacements.GetValueOrDefault("stringtable.bin") ?? source.Read("stringtable.bin");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(strings), index = count;
        byte[] text = Encoding.GetEncoding(950).GetBytes(tag);
        for (uint at = 0; at < count; at++)
        {
            int first = checked(4 + (int)BinaryPrimitives.ReadUInt32LittleEndian(strings.AsSpan(4 + (int)at * 4)));
            int last = checked(4 + (int)BinaryPrimitives.ReadUInt32LittleEndian(strings.AsSpan(8 + (int)at * 4)));
            while (last > first && strings[last - 1] == 0) last--;
            if (strings.AsSpan(first, last - first).SequenceEqual(text)) { index = at; break; }
        }
        if (index == count)
        {
            int oldHeader = checked(4 + ((int)count + 1) * 4);
            uint oldEnd = BinaryPrimitives.ReadUInt32LittleEndian(strings.AsSpan(4 + (int)count * 4));
            int logicalEnd = checked(4 + (int)oldEnd);
            byte[] expanded = new byte[checked(logicalEnd + 4 + text.Length)];
            BinaryPrimitives.WriteUInt32LittleEndian(expanded, count + 1);
            for (int at = 0; at <= count; at++)
                BinaryPrimitives.WriteUInt32LittleEndian(expanded.AsSpan(4 + at * 4),
                    checked(BinaryPrimitives.ReadUInt32LittleEndian(strings.AsSpan(4 + at * 4)) + 4));
            BinaryPrimitives.WriteUInt32LittleEndian(expanded.AsSpan(8 + (int)count * 4), checked(oldEnd + 4 + (uint)text.Length));
            strings.AsSpan(oldHeader, logicalEnd - oldHeader).CopyTo(expanded.AsSpan(oldHeader + 4));
            text.CopyTo(expanded, logicalEnd + 4); replacements["stringtable.bin"] = expanded;
        }
        return index;
    }

    internal static byte[] PrependIntegerList(NativePvfArchive source, string path, string tag, int[] values, byte[]? original = null)
    {
        if (source.Tokens(path).Any(token => token.Type == 5 && token.Text == tag))
            throw new InvalidDataException("PVF fixture tag already exists; edit its actual value instead.");
        uint index = StringIndex(source, tag);
        original ??= source.Read(path);
        byte[] record = new byte[checked(5 + values.Length * 5)]; record[0] = 5;
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(1), index);
        for (int at = 0; at < values.Length; at++)
        {
            record[5 + at * 5] = 2;
            BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(6 + at * 5), values[at]);
        }
        return original.Take(2).Concat(record).Concat(original.Skip(2)).ToArray();
    }
    internal static uint StringIndex(NativePvfArchive source, string value)
    {
        byte[] strings = source.Read("stringtable.bin"), wanted = Encoding.GetEncoding(950).GetBytes(value);
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(strings); uint? index = null;
        for (uint at = 0; at < count; at++)
        {
            int offset = checked(4 + (int)at * 4);
            int start = checked(4 + (int)BinaryPrimitives.ReadUInt32LittleEndian(strings.AsSpan(offset)));
            int end = checked(4 + (int)BinaryPrimitives.ReadUInt32LittleEndian(strings.AsSpan(offset + 4)));
            while (end > start && strings[end - 1] == 0) end--;
            if (strings.AsSpan(start, end - start).SequenceEqual(wanted)) { index = at; break; }
        }
        if (index == null) throw new InvalidDataException("PVF fixture tag is absent from the real string table.");
        return index.Value;
    }

    internal static (byte[] Table, uint Index) AppendTableString(NativePvfArchive archive, string value)
    {
        byte[] source = archive.Read("stringtable.bin");
        int count = BinaryPrimitives.ReadInt32LittleEndian(source);
        int body = checked((count + 2) * 4);
        int origin = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(4));
        int end = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(body - 4));
        byte[] addition = Encoding.GetEncoding(950).GetBytes(value);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(count + 1);
        for (int at = 4; at < body; at += 4)
            writer.Write(checked(BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(at)) + 4));
        writer.Write(checked(end + 4 + addition.Length));
        writer.Write(source, body, end - origin);
        writer.Write(addition);
        writer.Write(source.AsSpan(body + end - origin));
        return (stream.ToArray(), (uint)count);
    }

    internal static byte[] AppendIntegerSection(byte[] original, uint tagIndex, params int[] values)
    {
        byte[] section = new byte[checked(5 + values.Length * 5)];
        section[0] = 5;
        BinaryPrimitives.WriteUInt32LittleEndian(section.AsSpan(1), tagIndex);
        for (int index = 0; index < values.Length; index++)
        {
            section[5 + index * 5] = 2;
            BinaryPrimitives.WriteInt32LittleEndian(section.AsSpan(6 + index * 5), values[index]);
        }
        int at = TokenStreamEnd(original);
        return original.AsSpan(0, at).ToArray().Concat(section)
            .Concat(original.AsSpan(at).ToArray()).ToArray();
    }
    private static uint Crc(uint seed, byte[] bytes)
    {
        uint value = ~seed;
        foreach (byte data in bytes)
        {
            value ^= data;
            for (int bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? (value >> 1) ^ 0xEDB88320 : value >> 1;
        }
        return ~value;
    }
    private static byte[] Encrypt(byte[] bytes, uint crc)
    {
        var result = new byte[bytes.Length];
        for (int at = 0; at < result.Length; at += 4)
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(at), BitOperations.RotateLeft(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)), 6) ^ (crc ^ 0x81A79011));
        return result;
    }
}
