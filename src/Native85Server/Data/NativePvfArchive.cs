using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Native85Server.Data;

internal sealed record PvfEntry(uint Code, string Path, uint Length, uint Crc, uint Offset);
internal sealed record ScriptToken(byte Type, uint Raw, string? Text)
{
    internal byte EncodedType { get; init; } = Type;
    internal string? SourcePath { get; init; }
    internal int SourceOffset { get; init; } = -1;
    internal int Integer => unchecked((int)Raw);
    internal float Float => BitConverter.Int32BitsToSingle(Integer);
    internal float ScanFloat(string field) => Type switch
    {
        2 or 3 => Integer,
        4 when float.IsFinite(Float) => Float,
        _ => throw new InvalidDataException($"PVF 浮点数无效：{SourcePath} {field}")
    };
    internal int ScanInt(string field) => Type switch
    {
        2 or 3 => Integer,
        4 when (double)Float is >= int.MinValue and <= int.MaxValue => (int)Float,
        _ => throw new InvalidDataException($"PVF 整数无效：{SourcePath} {field}")
    };
}

internal static class NativePvfSections
{
    internal static int FindUnique(IReadOnlyList<ScriptToken> tokens, string resource,
        string tag, bool required = true)
    {
        int match = -1;
        for (int index = 0; index < tokens.Count; index++)
        {
            if (tokens[index].Type != 5 || tokens[index].Text != tag) continue;
            if (match >= 0) throw new InvalidDataException($"PVF 区段重复：{resource} {tag}");
            match = index;
        }
        if (required && match < 0) throw new InvalidDataException($"PVF 缺少区段：{resource} {tag}");
        return match;
    }
}

/// <summary>Original GUID-header PVF; independent of the A21 archive library.</summary>
internal sealed class NativePvfArchive : IDisposable
{
    private static readonly uint[] Crc32Table = BuildCrc32Table();
    private readonly FileStream _file;
    private readonly object _sync = new();
    private readonly Dictionary<string, PvfEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly long _dataOffset;
    private volatile StringTable? _strings;
    private string? _contentHash;
    private readonly ConcurrentDictionary<string, IReadOnlyList<ScriptToken>> _includedScripts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Encoding _text;
    internal string Path { get; }
    internal string Guid { get; }
    internal uint Version { get; }
    internal long Length => _file.Length;
    internal IReadOnlyDictionary<string, PvfEntry> Entries => _entries;
    internal string ContentHash
    {
        get
        {
            lock (_sync)
            {
                if (_contentHash != null) return _contentHash;
                long position = _file.Position;
                try { _file.Position = 0; return _contentHash = Convert.ToHexString(SHA256.HashData(_file)); }
                finally { _file.Position = position; }
            }
        }
    }
    internal void CopySnapshotTo(Stream destination)
    {
        // Copy the already-open immutable handle, not Path: an editor may
        // have atomically replaced that name since this run selected it.
        lock (_sync)
        {
            long position = _file.Position;
            try { _file.Position = 0; _file.CopyTo(destination); }
            finally { _file.Position = position; }
        }
    }

    internal NativePvfArchive(string path)
    {
        Path = System.IO.Path.GetFullPath(path);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        _text = Encoding.GetEncoding(950);
        _file = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try
        {
            if (_file.Length < sizeof(uint)) throw new InvalidDataException("原生 PVF 数据被截断。");
            using var reader = new BinaryReader(_file, Encoding.ASCII, true);
            uint guidLength = reader.ReadUInt32();
            if (guidLength is < 1 or > 256 || guidLength + 20L > _file.Length)
                throw new InvalidDataException("不是原生 GUID 头 PVF；不接受 A21 定制格式。");
            Guid = Encoding.ASCII.GetString(ReadExact(reader, checked((int)guidLength)));
            if (!System.Guid.TryParse(Guid, out _))
                throw new InvalidDataException("原生 PVF GUID 字段无效。");
            Version = reader.ReadUInt32();
            uint treeLength = reader.ReadUInt32();
            uint treeCrc = reader.ReadUInt32();
            uint count = reader.ReadUInt32();
            if (treeLength == 0 || treeLength % 4 != 0 || treeLength > Array.MaxLength
                || treeLength > _file.Length - _file.Position || count > 10_000_000)
                throw new InvalidDataException("原生 PVF 目录大小或条目数无效。");
            var tree = Decrypt(ReadExact(reader, (int)treeLength), treeCrc);
            if (Crc32(count, tree) != treeCrc)
                throw new InvalidDataException("原生 PVF 目录 CRC 校验失败。");
            _dataOffset = _file.Position;
            int at = 0;
            for (uint i = 0; i < count; i++)
            {
                uint code = Word(tree, ref at);
                uint nameLength = Word(tree, ref at);
                if (nameLength is < 1 or > 4096 || nameLength > tree.Length - at)
                    throw new InvalidDataException($"PVF 条目 {i} 的路径长度无效。");
                ReadOnlySpan<byte> rawName = tree.AsSpan(at, (int)nameLength);
                string name = Encoding.UTF8.GetString(rawName).Replace('\\', '/');
                at += (int)nameLength;
                uint size = Word(tree, ref at), crc = Word(tree, ref at), offset = Word(tree, ref at);
                long alignedSize = (size + 3L) & ~3L;
                if (alignedSize > Array.MaxLength || _dataOffset + offset + alignedSize > _file.Length)
                    throw new InvalidDataException($"PVF 文件越界：{name}");
                if (!_entries.TryAdd(name, new PvfEntry(code, name, size, crc, offset)))
                    throw new InvalidDataException($"PVF 路径重复：{name}");
            }
        }
        catch { _file.Dispose(); throw; }
    }

    internal byte[] Read(string path)
    {
        if (!_entries.TryGetValue(path.Replace('\\', '/'), out var entry))
            throw new FileNotFoundException($"原生 85A PVF 缺少文件：{path}");
        lock (_sync)
        {
            _file.Position = _dataOffset + entry.Offset;
            int alignedLength = checked((int)((entry.Length + 3L) & ~3L));
            var encrypted = new byte[alignedLength];
            _file.ReadExactly(encrypted);
            var plain = Decrypt(encrypted, entry.Crc);
            // The first index dword is the path-directory hash passed as the
            // CRC seed by IndexEntry::get_content(code, crc_, crc_, ...).
            // It is independent of the display name bytes and must not be
            // recomputed from the decoded path (which is not always UTF-8).
            if (Crc32(entry.Code, plain) != entry.Crc)
                throw new InvalidDataException($"原生 PVF 文件 CRC 校验失败：{entry.Path}");
            Array.Resize(ref plain, (int)entry.Length);
            return plain;
        }
    }

    internal int VerifyAllEntries()
    {
        int verified = 0;
        foreach (var entry in _entries.Values)
        {
            _ = Read(entry.Path);
            verified++;
        }
        return verified;
    }

    internal string String(uint index)
    {
        // ScriptStringManager imports text through a 1024-byte C string buffer.
        const int maximumTextBytes = 1023;
        ReadOnlySpan<byte> bytes = StringRange(index);
        bytes = bytes[..Math.Min(bytes.Length, maximumTextBytes)];
        int terminator = bytes.IndexOf((byte)0);
        return _text.GetString(terminator < 0 ? bytes : bytes[..terminator]);
    }

    private ReadOnlySpan<byte> StringRange(uint index)
    {
        var table = _strings ?? LoadStringTable();
        if (index >= table.Count) throw new InvalidDataException("PVF 字符串表索引越界。");
        int at = checked((int)((index + 1L) * sizeof(int)));
        int start = BinaryPrimitives.ReadInt32LittleEndian(table.Bytes.AsSpan(at));
        int end = BinaryPrimitives.ReadInt32LittleEndian(table.Bytes.AsSpan(at + sizeof(int)));
        int dataStart = checked((int)(table.DataStart + ((long)start - table.Origin)));
        int length = checked((int)((long)end - start));
        return table.Bytes.AsSpan(dataStart, length);
    }

    private StringTable LoadStringTable()
    {
        lock (_sync)
        {
            if (_strings is { } loaded) return loaded;
            const string resource = "stringtable.bin";
            byte[] bytes = Read(resource);
            if (bytes.Length < 2 * sizeof(int)) throw new InvalidDataException($"PVF 字符串表过短：{resource}。");
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            long dataStart = (count + 2L) * sizeof(int);
            if (dataStart > bytes.Length) throw new InvalidDataException($"PVF 字符串偏移表被截断：{resource}。");

            // The native importer walks the data after the offset table and
            // uses offset differences for lengths regardless of their origin.
            int origin = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(sizeof(int)));
            int previous = origin;
            for (int at = 2 * sizeof(int); at < dataStart; at += sizeof(int))
            {
                int offset = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at));
                if (offset < previous || (long)offset - origin > bytes.Length - dataStart)
                    throw new InvalidDataException($"PVF 字符串区间无效：{resource}，索引 {at / sizeof(int) - 2}。");
                previous = offset;
            }
            return _strings = new(bytes, count, checked((int)dataStart), origin);
        }
    }

    private sealed record StringTable(byte[] Bytes, uint Count, int DataStart, int Origin);

    // LoadStreamFromPack tries the literal entry before findFileWithServerToken.
    // Raw extraction and CRC verification keep addressing physical entries.
    internal string? ResolveServerScript(string path)
    {
        string normalized = path.Replace('\\', '/');
        if (_entries.ContainsKey(normalized)) return normalized;
        int slash = normalized.LastIndexOf('/');
        if (slash < 0) return null;
        string serverPath = normalized.Insert(slash + 1, "(r)");
        return _entries.ContainsKey(serverPath) ? serverPath : null;
    }

    internal IReadOnlyList<ScriptToken> Tokens(string path)
    {
        string root = ResolveServerScript(path) ?? throw new FileNotFoundException($"原生 85A PVF 缺少脚本：{path}");
        var ancestors = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
        var streams = new Stack<CompiledScript>();
        streams.Push(OpenCompiled(root, included: false));
        while (true)
        {
            var script = streams.Peek();
            byte[] bytes = script.Bytes;
            int offset = script.Offset;
            if (offset == bytes.Length)
            {
                ScriptToken[] result = script.Tokens.ToArray();
                streams.Pop();
                if (streams.Count == 0) return result;
                ancestors.Remove(script.Path);
                _includedScripts.TryAdd(script.Path, result);
                streams.Peek().Tokens.AddRange(result);
                continue;
            }

            byte type = bytes[script.Offset++];
            if (type == 0)
            {
                if (script.Offset != bytes.Length)
                    throw new InvalidDataException($"原生脚本EOF之后仍有未读取内容：{script.Path}");
                continue;
            }
            if (type is 1 or > 11)
                throw new InvalidDataException($"原生脚本包含未知或错误token：{script.Path} @{offset}");
            if (type == 11)
            {
                // DNF_TOK_INCLUDE is one byte, followed by STRING + u32.
                if (bytes.Length - script.Offset < 5 || bytes[script.Offset++] != 7)
                    throw new InvalidDataException($"原生脚本include路径截断：{script.Path} @{offset}");
                uint name = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(script.Offset));
                script.Offset += 4;
                string requested = String(name);
                if (string.IsNullOrWhiteSpace(requested))
                    throw new InvalidDataException($"原生脚本include路径为空：{script.Path}");
                string child = ResolveServerScript(requested) ?? throw new FileNotFoundException($"原生 85A PVF 缺少脚本：{requested}");
                if (_includedScripts.TryGetValue(child, out var cached)) script.Tokens.AddRange(cached);
                else
                {
                    if (!ancestors.Add(child)) throw new InvalidDataException($"原生脚本包含循环引用：{child}");
                    streams.Push(OpenCompiled(child, included: true));
                }
                continue;
            }
            if (bytes.Length - script.Offset < 4)
                throw new InvalidDataException($"原生编译脚本数值截断：{script.Path} @{offset}");
            uint raw = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(script.Offset));
            script.Offset += 4;
            string? value = type is 5 or 6 or 7 or 8 or 10 ? String(raw) : null;
            // ScanInt/ScanFloat both accept hexadecimal integers. Keep the
            // encoded kind alongside the value exposed to typed data readers.
            script.Tokens.Add(new ScriptToken(type == 3 ? (byte)2 : type, raw, value)
            { EncodedType = type, SourcePath = script.Path, SourceOffset = offset });
        }
    }

    private CompiledScript OpenCompiled(string path, bool included)
    {
        byte[] bytes = Read(path);
        bool hasHeader = bytes.Length >= 2 && bytes[0] == 0xB0 && bytes[1] == 0xD0;
        // Only the root needs the compiled header. An included stream saves
        // the parent's cursor until the child reaches its physical end.
        if (!hasHeader && !included) throw new InvalidDataException($"不是有效的原生编译脚本：{path}");
        return new(path, bytes, hasHeader ? 2 : 0);
    }

    private sealed class CompiledScript(string path, byte[] bytes, int offset)
    {
        internal string Path { get; } = path;
        internal byte[] Bytes { get; } = bytes;
        internal int Offset = offset;
        internal List<ScriptToken> Tokens { get; } = [];
    }

    // Raw entry extraction preserves the complete physical string-table record.
    internal byte[] StringBytes(uint index) => StringRange(index).ToArray();
    internal byte StringFirstByte(uint index)
    {
        var bytes = StringRange(index);
        return bytes.IsEmpty ? (byte)0 : bytes[0];
    }

    internal static byte[] Decrypt(ReadOnlySpan<byte> encrypted, uint crc)
    {
        if (encrypted.Length % 4 != 0) throw new InvalidDataException("PVF 加密块没有四字节对齐。");
        var plain = new byte[encrypted.Length];
        uint key = crc ^ 0x81A79011u;
        for (int at = 0; at < plain.Length; at += 4)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(encrypted[at..]);
            BinaryPrimitives.WriteUInt32LittleEndian(plain.AsSpan(at), BitOperations.RotateRight(word ^ key, 6));
        }
        return plain;
    }

    private static uint Crc32(uint seed, ReadOnlySpan<byte> bytes)
    {
        uint crc = ~seed;
        foreach (byte value in bytes)
            crc = (crc >> 8) ^ Crc32Table[(byte)(crc ^ value)];
        return ~crc;
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint index = 0; index < table.Length; index++)
        {
            uint value = index;
            for (int bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? (value >> 1) ^ 0xEDB88320u : value >> 1;
            table[index] = value;
        }
        return table;
    }

    private static uint Word(byte[] bytes, ref int at)
    {
        if (bytes.Length - at < 4) throw new InvalidDataException("PVF 目录记录被截断。");
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
        at += 4;
        return value;
    }

    private static byte[] ReadExact(BinaryReader reader, int count)
    {
        byte[] bytes = reader.ReadBytes(count);
        if (bytes.Length != count) throw new InvalidDataException("原生 PVF 数据被截断。");
        return bytes;
    }

    public void Dispose() => _file.Dispose();
}
