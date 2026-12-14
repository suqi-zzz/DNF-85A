using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;

namespace Native85Server.Data;

// RDARScriptStringManager resolves a pair of compiled tokens through n_string.lst.
// Keys and values are kept byte-for-byte until the caller chooses a text encoding.
internal sealed class NativeScriptStrings
{
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int, string> _index;
    private readonly ConcurrentDictionary<int, Dictionary<string, byte[]>> _tables = new();
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeScriptStrings> Instances = new();

    private NativeScriptStrings(NativePvfArchive archive)
    {
        _archive = archive;
        _index = NativeCharacterInitialData.Index(archive, "n_string.lst");
    }

    internal static NativeScriptStrings For(NativePvfArchive archive) => Instances.GetValue(archive, a => new(a));

    internal static byte[] ClientText(ReadOnlySpan<byte> text, int limit)
    {
        string decoded = Encoding.GetEncoding(950).GetString(text);
        byte[] bytes = new byte[limit];
        Encoding.UTF8.GetEncoder().Convert(decoded.AsSpan(), bytes, true, out _, out int written, out _);
        return bytes[..written];
    }

    internal ReadOnlyMemory<byte> Lookup(int fileIndex, ReadOnlySpan<byte> key, bool required)
    {
        if (!_index.ContainsKey(fileIndex)) throw new InvalidDataException($"PVF 缺少文本表编号 {fileIndex}。");
        var table = _tables.GetOrAdd(fileIndex, Load);
        if (table.TryGetValue(Encoding.Latin1.GetString(key), out var value)) return value;
        if (required) throw new InvalidDataException($"PVF {_index[fileIndex]} 缺少文本键 {Encoding.Latin1.GetString(key)}。");
        return key.ToArray();
    }

    internal static byte ReadFirstByte(NativePvfArchive archive, IReadOnlyList<ScriptToken> tokens, ref int at, string resource)
    {
        if (tokens[at].Type == 7) return archive.StringFirstByte(tokens[at].Raw);
        var bytes = ReadText(archive, tokens, ref at, resource).Span;
        return bytes.IsEmpty ? (byte)0 : bytes[0];
    }

    internal static ReadOnlyMemory<byte> ReadText(NativePvfArchive archive, IReadOnlyList<ScriptToken> tokens, ref int at, string resource)
    {
        if ((uint)at >= tokens.Count) throw new InvalidDataException($"PVF 文本缺失：{resource}");
        bool lookup = tokens[at].Type == 9;
        int fileIndex = tokens[at].Integer;
        if (lookup && (++at >= tokens.Count || tokens[at].Type != 10) || !lookup && tokens[at].Type != 7)
            throw new InvalidDataException($"PVF 文本引用无效：{resource}");
        var raw = archive.StringBytes(tokens[at].Raw);
        var text = raw.AsMemory(0, Math.Min(1023, raw.Length));
        int nul = text.Span.IndexOf((byte)0);
        if (nul >= 0) text = text[..nul];
        return lookup ? For(archive).Lookup(fileIndex, text.Span, required: false) : text;
    }

    private Dictionary<string, byte[]> Load(int fileIndex)
    {
        string path = _index[fileIndex];
        ReadOnlySpan<byte> contents = _archive.Read(path);
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var range in contents.Split((byte)'\n'))
        {
            var line = contents[range];
            if (line.Length >= 10536) throw new InvalidDataException($"PVF 文本表 {path} 的单行过长。");
            int stop = line.IndexOfAny((byte)0, (byte)'\r');
            if (stop >= 0) line = line[..stop];
            int start = 0;
            while (start < line.Length && line[start] is (byte)' ' or (byte)'\t') start++;
            line = line[start..];
            if (line.IsEmpty || line.StartsWith("//"u8)) continue;
            int separator = line.IndexOf((byte)'>');
            if (separator is < 1 or > 40) throw new InvalidDataException($"PVF 文本表 {path} 的键无效。");
            string key = Encoding.Latin1.GetString(line[..separator]);
            var value = line[(separator + 1)..];
            byte[] bytes = value.IndexOf("\\n"u8) < 0 ? value.ToArray()
                : Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(value).Replace("\\n", "\n", StringComparison.Ordinal));
            if (!result.TryAdd(key, bytes)) throw new InvalidDataException($"PVF 文本表 {path} 的键重复：{key}");
        }
        return result;
    }
}
