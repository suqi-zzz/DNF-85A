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
}

/// <summary>Original GUID-header PVF; independent of the A21 archive library.</summary>
internal sealed class NativePvfArchive : IDisposable
{
    private static readonly uint[] Crc32Table = BuildCrc32Table();
    private readonly FileStream _file;
    private readonly object _sync = new();
    private readonly Dictionary<string, PvfEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly long _dataOffset;
    private byte[]? _strings;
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
            if (treeLength == 0 || treeLength % 4 != 0 || treeLength > int.MaxValue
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
                if (size > int.MaxValue || _dataOffset + offset + alignedSize > _file.Length)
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
        _strings ??= Read("stringtable.bin");
        if (_strings.Length < 8) throw new InvalidDataException("PVF 字符串表过短。");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(_strings);
        if (index >= count || 4L + (count + 1L) * 4 > _strings.Length)
            throw new InvalidDataException("PVF 字符串表索引越界。");
        int at = checked(4 + (int)index * 4);
        uint start = BinaryPrimitives.ReadUInt32LittleEndian(_strings.AsSpan(at));
        uint end = BinaryPrimitives.ReadUInt32LittleEndian(_strings.AsSpan(at + 4));
        if (end < start || 4L + end > _strings.Length)
            throw new InvalidDataException("PVF 字符串区间无效。");
        return _text.GetString(_strings, checked(4 + (int)start), checked((int)(end - start))).TrimEnd('\0');
    }

    internal IReadOnlyList<ScriptToken> Tokens(string path)
    {
        return ReadCompiled(path.Replace('\\', '/'), false, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    private IReadOnlyList<ScriptToken> ReadCompiled(string path, bool included, HashSet<string> ancestors)
    {
        if (included && _includedScripts.TryGetValue(path, out var cached)) return cached;
        if (!ancestors.Add(path)) throw new InvalidDataException($"原生脚本包含循环引用：{path}");
        try
        {
            byte[] bytes = Read(path);
            bool hasHeader = bytes.Length >= 2 && bytes[0] == 0xB0 && bytes[1] == 0xD0;
            // DNFLexWrapper chooses the compiled reader from the root magic.
            // CompiledDNFLex::PushInputStream accepts an included token stream
            // with or without the same optional magic, and resumes its parent
            // after the child reaches its physical end.
            if (!hasHeader && !included) throw new InvalidDataException($"不是有效的原生编译脚本：{path}");
            var tokens = new List<ScriptToken>();
            for (int at = hasHeader ? 2 : 0; at < bytes.Length;)
            {
                int offset = at; byte type = bytes[at++];
                if (type == 0)
                {
                    if (at != bytes.Length) throw new InvalidDataException($"原生脚本EOF之后仍有未读取内容：{path}");
                    break;
                }
                if (type is 1 or > 11) throw new InvalidDataException($"原生脚本包含未知或错误token：{path} @{offset}");
                if (type == 11)
                {
                    // DNF_TOK_INCLUDE is one byte, followed by STRING + u32.
                    // Treating it as an ordinary five-byte value misaligns
                    // the remaining parent script, including equipment type.
                    if (at + 5 > bytes.Length || bytes[at++] != 7)
                        throw new InvalidDataException($"原生脚本include路径截断：{path} @{offset}");
                    uint name = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)); at += 4;
                    string child = String(name).Replace('\\', '/');
                    if (string.IsNullOrWhiteSpace(child)) throw new InvalidDataException($"原生脚本include路径为空：{path}");
                    tokens.AddRange(ReadCompiled(child, true, ancestors));
                    continue;
                }
                if (at + 4 > bytes.Length) throw new InvalidDataException($"原生编译脚本数值截断：{path} @{offset}");
                uint raw = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)); at += 4;
                string? text = type is 5 or 6 or 7 or 8 or 10 ? String(raw) : null;
                // ScanInt/ScanFloat both accept hexadecimal integers. Keep
                // the encoded kind for evidence while exposing their common
                // integer value to typed data readers.
                tokens.Add(new ScriptToken(type == 3 ? (byte)2 : type, raw, text)
                { EncodedType = type, SourcePath = path, SourceOffset = offset });
            }
            var result = tokens.ToArray();
            if (included) _includedScripts.TryAdd(path, result);
            return result;
        }
        finally { ancestors.Remove(path); }
    }

    // Some native data structures, such as maze greed paths, encode a byte
    // grid in a type-7 string rather than numeric script tokens. Preserve the
    // verified CP950 string table semantics while reading only that record.
    internal byte[] StringBytes(uint index)
    {
        _strings ??= Read("stringtable.bin");
        if (_strings.Length < 8) throw new InvalidDataException("PVF 字符串表过短。");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(_strings);
        if (index >= count || 4L + (count + 1L) * 4 > _strings.Length)
            throw new InvalidDataException("PVF 字符串表索引越界。");
        int at = checked(4 + (int)index * 4);
        uint start = BinaryPrimitives.ReadUInt32LittleEndian(_strings.AsSpan(at));
        uint end = BinaryPrimitives.ReadUInt32LittleEndian(_strings.AsSpan(at + 4));
        if (end < start || 4L + end > _strings.Length)
            throw new InvalidDataException("PVF 字符串区间无效。");
        return _strings.AsSpan(checked(4 + (int)start), checked((int)(end - start))).ToArray();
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
        if (bytes.Length != count) throw new EndOfStreamException("原生 PVF 数据被截断。");
        return bytes;
    }

    public void Dispose() => _file.Dispose();
}
