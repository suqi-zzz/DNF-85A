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
        var tokens = archive.Tokens("etc/goldlimitbylevel.etc"); var limits = new Dictionary<int, int>();
        foreach (int start in Enumerable.Range(0, tokens.Count).Where(i => tokens[i].Type == 5 && tokens[i].Text == "[gold limit from level]"))
        for (int at = start + 1; at < tokens.Count && tokens[at].Type == 2; at += 2)
        {
            if (at + 1 >= tokens.Count || tokens[at + 1].Type != 2 || tokens[at].Integer < 0 || tokens[at + 1].Integer < 0)
                throw new InvalidDataException("原生金币携带上限记录无效或截断。");
            if (tokens[at].Integer > 200) throw new InvalidDataException("原生金币携带上限等级超出已核验数组范围。");
            limits[tokens[at].Integer] = tokens[at + 1].Integer; // native assignment: a later duplicate wins
        }
        return new(limits);
    }
}
