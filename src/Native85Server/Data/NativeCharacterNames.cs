using System.Text;

namespace Native85Server.Data;

internal sealed class NativeCharacterNames
{
    private static readonly UTF8Encoding WireEncoding = new(false, true);
    private readonly List<(int First, int Last)> _allowed = [];
    private readonly bool[] _invalidBytes = new bool[256];
    private readonly bool[] _invalidBoardBytes = new bool[256];
    private readonly List<byte[]> _mergePrefixes = [];

    internal NativeCharacterNames(NativePvfArchive archive)
    {
        var parameters = archive.Tokens("etc/serverparameter.etc");
        for (int at = 0; at < parameters.Count; at++)
        {
            if (parameters[at] is not { Type: 5, Text: "[unify server prefix]" }) continue;
            _mergePrefixes.Clear();
            if (++at >= parameters.Count || parameters[at] is not { Type: 2, Integer: >= 0 } size)
                throw new InvalidDataException("合服名称前缀缺少数量。");
            for (int i = 0; i < size.Integer; i++)
            {
                if (++at >= parameters.Count || parameters[at] is not { Type: 7, Text: { Length: > 0 } prefix })
                    throw new InvalidDataException("合服名称前缀缺少内容。");
                _mergePrefixes.Add(WireEncoding.GetBytes(prefix));
            }
        }
        const string path = "etc/restrictnameunicoderangetable.etc";
        var tokens = archive.Tokens(path);
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at] is not { Type: 5, Text: "[allow unicode range]" }) continue;
            _allowed.Clear();
            for (++at; at < tokens.Count && tokens[at].Text != "[/allow unicode range]"; at++)
            {
                if (tokens[at] is not { Type: 5, Text: "[range]" }) continue;
                if (at + 2 >= tokens.Count || tokens[at + 1].Type != 2 || tokens[at + 2].Type != 2)
                    throw new InvalidDataException($"角色名范围缺少边界：{path}");
                _allowed.Add((tokens[at + 1].Integer, tokens[at + 2].Integer));
                at += 2;
            }
            if (at == tokens.Count) throw new InvalidDataException($"角色名范围未闭合：{path}");
        }
        // This build's CDataManager::_isOneByteCharacter returns 1 for every input byte.
        tokens = archive.Tokens("etc/invalidname.etc");
        for (int at = 0; at < tokens.Count; at++)
        {
            string? tag = tokens[at].Text;
            if (tokens[at].Type != 5 || tag is not ("[one byte]" or "[one byte range]")) continue;
            while (at + 1 < tokens.Count && tokens[at + 1].Type == 2)
            {
                int first = unchecked((byte)tokens[++at].Integer);
                int last = first;
                if (tag == "[one byte range]")
                {
                    if (at + 1 >= tokens.Count || tokens[at + 1].Type != 2)
                        throw new InvalidDataException("角色名禁用字节范围缺少上界。");
                    last = unchecked((byte)tokens[++at].Integer);
                }
                for (int value = first; value <= last; value++)
                {
                    _invalidBytes[value] = true;
                    if (tag == "[one byte]" || value < last) _invalidBoardBytes[value] = true;
                }
            }
        }
    }

    internal bool HasInvalidByte(byte[] name) => name.Any(b => _invalidBytes[b]);
    internal bool HasInvalidBoardByte(byte[] text) => text.Any(b => _invalidBoardBytes[b]);
    internal bool HasMergePrefix(byte[] name) => _mergePrefixes.Any(prefix => name.AsSpan().StartsWith(prefix));

    internal bool AllowsCreation(byte[] name)
    {
        if (name.Length is < 4 or > 18 || name.Contains((byte)0) || HasInvalidByte(name)) return false;
        return InAllowedRange(name);
    }

    internal bool InAllowedRange(byte[] name)
    {
        try
        {
            foreach (var rune in WireEncoding.GetString(name).EnumerateRunes())
                if (!_allowed.Any(range => rune.Value >= range.First && rune.Value <= range.Last)) return false;
            return true;
        }
        catch (DecoderFallbackException) { return false; }
    }
}
