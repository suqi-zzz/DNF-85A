using System.Text;

namespace Native85Server.Data;

internal sealed class NativeCharacterNames
{
    private static readonly UTF8Encoding WireEncoding = new(false, true);
    private readonly List<(int First, int Last)> _allowed = [];
    private readonly bool[] _invalidBytes = new bool[256];

    internal NativeCharacterNames(NativePvfArchive archive)
    {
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
                for (int value = first; value <= last; value++) _invalidBytes[value] = true;
            }
        }
    }

    internal bool HasInvalidByte(byte[] name) => name.Any(b => _invalidBytes[b]);

    internal bool AllowsCreation(byte[] name)
    {
        if (name.Length is < 4 or > 18 || name.Contains((byte)0) || HasInvalidByte(name)) return false;
        try
        {
            foreach (var rune in WireEncoding.GetString(name).EnumerateRunes())
                if (!_allowed.Any(range => rune.Value >= range.First && rune.Value <= range.Last)) return false;
            return true;
        }
        catch (DecoderFallbackException) { return false; }
    }
}
