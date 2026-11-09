namespace Native85Server.Data;

/// <summary>Native RankSystemInfo tables; score thresholds are distinct from grade ordinals.</summary>
internal sealed class NativeDungeonRankRules
{
    private readonly Dictionary<(int Dungeon, int Members), int[]> _averages;
    private readonly (int Threshold, int Bonus)[] _bonuses;
    private readonly int[] _grades;
    internal IReadOnlyList<int> Grades => _grades;
    private NativeDungeonRankRules(Dictionary<(int, int), int[]> averages, (int, int)[] bonuses, int[] grades)
    { _averages = averages; _bonuses = bonuses; _grades = grades; }
    internal static NativeDungeonRankRules Load(NativePvfArchive archive)
    {
        var tokens = archive.Tokens("etc/ranksysteminfo.etc");
        int[] Row(string tag)
        {
            int at = tokens.Select((token, index) => (token, index)).Where(pair => pair.token.Type == 5 && pair.token.Text == tag)
                .Select(pair => pair.index).SingleOrDefault(-1);
            if (at < 0) throw new InvalidDataException($"原生结算参数缺少 {tag}。");
            int end = at + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
            return tokens.Skip(at + 1).Take(end - at - 1).Select(token => token.Type == 2 ? token.Integer
                : throw new InvalidDataException($"原生结算参数 {tag} 不是整数表。")).ToArray();
        }
        var averages = new Dictionary<(int, int), int[]>(); int[] times = Row("[dungeon clear time average]");
        if (times.Length % 7 != 0) throw new InvalidDataException("原生结算平均时间记录截断。");
        for (int at = 0; at < times.Length; at += 7)
            if (!averages.TryAdd((times[at], times[at + 1]), times.Skip(at + 2).Take(5).ToArray()))
                throw new InvalidDataException("原生结算平均时间键重复。");
        int[] bonusValues = Row("[dungeon clear time reduction bonus]");
        if (bonusValues.Length % 2 != 0) throw new InvalidDataException("原生结算时间奖励记录截断。");
        var bonuses = new List<(int, int)>();
        for (int at = 0; at < bonusValues.Length; at += 2) bonuses.Add((bonusValues[at], bonusValues[at + 1]));
        int[] grades = Row("[rank grade]");
        if (grades.Length < 8 || grades.Any(grade => grade is < 0 or > ushort.MaxValue))
            throw new InvalidDataException("原生结算评级阈值不完整。");
        return new(averages, bonuses.ToArray(), grades);
    }
    internal IReadOnlyList<int> AverageColumns(int dungeon, int members) => _averages.GetValueOrDefault((dungeon, members), []);
    internal int AverageTime(int dungeon, int members, int difficulty)
    {
        // The recovered native getter supports difficulty0..3. Retain all five
        // PVF columns above; do not silently invent the newer fifth getter.
        return difficulty is >= 0 and <= 3 && _averages.TryGetValue((dungeon, members), out var values) ? values[difficulty] : 0;
    }
    internal int TimeBonus(int averageTime, int clearTime)
    {
        if (averageTime == 0 || clearTime == 0) return 0;
        long difference = (long)averageTime - clearTime; int previous = 0;
        foreach (var (threshold, bonus) in _bonuses)
        {
            if (threshold > difference) return previous;
            previous = bonus;
        }
        return previous;
    }
    internal int GradeScore(int points)
    {
        for (int grade = 0; grade < 8; grade++) if (_grades[grade] <= points) return _grades[grade];
        return 0;
    }
    internal int GradeOrdinal(int points)
    {
        for (int grade = 0; grade < 8; grade++) if (_grades[grade] <= points) return grade;
        return 8;
    }
    internal int RewardBonusIndex(int points)
    {
        for (int grade = 0; grade < 5; grade++) if (_grades[grade] <= points) return 4 - grade;
        return -1;
    }
}
