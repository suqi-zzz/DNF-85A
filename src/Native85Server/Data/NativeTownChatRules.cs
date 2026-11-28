namespace Native85Server.Data;

internal sealed class NativeTownChatRules
{
    internal int Maximum { get; private set; }
    internal int DuplicateMultiplier { get; private set; } = 1;
    private readonly List<(int UpperLevel, int Count)> _counts = [];

    internal int Increment(byte level)
    {
        foreach (var row in _counts)
            if (level <= row.UpperLevel) return row.Count;
        return _counts.Count == 0 ? 0 : _counts[^1].Count;
    }

    internal static NativeTownChatRules Load(NativePvfArchive archive)
    {
        const string path = "etc/serverparameter.etc";
        var tokens = archive.Tokens(path);
        var rules = new NativeTownChatRules();
        int Read(ref int i) => ++i < tokens.Count ? tokens[i].ScanInt(path)
            : throw new InvalidDataException("区域发言配置截断。");
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type != 5) continue;
            switch (tokens[i].Text)
            {
                case "[max clean chatting count]": rules.Maximum = Read(ref i); break;
                case "[clean chatting duplication]": rules.DuplicateMultiplier = Read(ref i); break;
                case "[clean chatting count]":
                    while (i + 1 < tokens.Count && tokens[i + 1].Type != 5)
                    {
                        Read(ref i);
                        rules._counts.Add((Read(ref i), Read(ref i)));
                    }
                    break;
            }
        }
        return rules;
    }
}
