namespace Native85Server.Data;

internal sealed class NativeGoldLimits
{
    private readonly IReadOnlyDictionary<int, int> _limits;
    private NativeGoldLimits(IReadOnlyDictionary<int, int> limits) => _limits = limits;
    internal int AtLevel(int level)
    {
        level = Math.Clamp(level, 1, 200); // native GetMoneyLimitPerLevel normal-character path
        if (_limits.TryGetValue(level, out int limit)) return limit;
        // importGoldLimitByLevel explicitly clears its first100 dwords.
        // Missing records in the supported character range are zero, not
        // an invented last-level limit. The uninitialized upper tail in
        // the supplied source is not used as a runtime fallback.
        if (level < 100) return 0;
        throw new InvalidDataException($"原生金币携带上限未核验等级 {level} 的缺省值。");
    }
    internal static NativeGoldLimits Load(NativePvfArchive archive)
    {
        const string resource = "etc/goldlimitbylevel.etc";
        const string section = "[gold limit from level]";
        var tokens = archive.Tokens(resource);
        var limits = new Dictionary<int, int>();
        foreach (int start in Enumerable.Range(0, tokens.Count).Where(i => tokens[i].Type == 5 && tokens[i].Text == section))
        {
            int at = start + 1;
            int stop = Math.Min(tokens.Count, at + 200);
            for (; at < stop && tokens[at].Type != 5; at += 2)
            {
                int level = ReadInteger(at), amount = ReadInteger(at + 1);
                if (level is < 0 or > 200 || amount < 0)
                    throw InvalidRow(at);
                limits[level] = amount; // native assignment: a later duplicate wins
            }
            // After 100 pairs, ScanType ends the import if another value precedes the next tag.
            if (at == stop && at < tokens.Count && tokens[at].Type != 5) break;
        }
        return new(limits);

        int ReadInteger(int at)
        {
            if (at >= tokens.Count) throw InvalidRow(at);
            var token = tokens[at];
            if (token.Type == 2) return token.Integer;
            if (token.Type == 4 && (double)token.Float is >= int.MinValue and <= int.MaxValue) return (int)token.Float;
            throw InvalidRow(at);
        }

        InvalidDataException InvalidRow(int at) => new($"{resource} 的 {section} 记录无效或截断（token {at}）。");
    }
}
