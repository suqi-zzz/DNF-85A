using Native85Server.Runtime;

namespace Native85Server.Data;

/// <summary>Native RankSystemInfo tables; score thresholds are distinct from grade ordinals.</summary>
internal sealed class NativeDungeonRankRules
{
    private readonly Dictionary<(int Dungeon, int Members), int[]> _averages;
    private readonly (int Threshold, int Bonus)[] _bonuses;
    private readonly int[] _grades;
    internal IReadOnlyList<int> Grades => _grades;
    private HashSet<int> UltimateDungeons { get; init; } = [];
    internal byte UnlockedDifficulty(NativeDungeonResult result, bool qualifiedMember,bool special=false)
        => result.Difficulty switch
        {
            0 => 1,
            1 when result.GradeScore >= _grades[2] => 2,
            2 when qualifiedMember && result.GradeScore >= _grades[special ? 1 : 0] && UltimateDungeons.Contains(result.DungeonId) => 3,
            _ => 0
        };
    private NativeDungeonRankRules(Dictionary<(int, int), int[]> averages, (int, int)[] bonuses, int[] grades)
    { _averages = averages; _bonuses = bonuses; _grades = grades; }
    internal static NativeDungeonRankRules Load(NativePvfArchive archive)
    {
        const string resource = "etc/ranksysteminfo.etc";
        var tokens = archive.Tokens(resource);
        var averages = new Dictionary<(int, int), int[]>();
        var bonuses = new List<(int, int)>();
        int[] grades = new int[9];
        int gradeCount = 0;
        bool foundTimes = false, foundBonuses = false;
        for (int at = 0; at < tokens.Count;)
        {
            var tag = tokens[at++];
            if (tag.Type != 5) continue;
            int begin = at;
            while (at < tokens.Count && tokens[at].Type != 5) at++;
            int count = at - begin;
            int Read(int index) => tokens[index].ScanInt(resource);
            switch (tag.Text)
            {
                case "[dungeon clear time average]":
                    foundTimes = true;
                    if (count % 7 != 0) throw new InvalidDataException("原生结算平均时间记录截断。");
                    for (int i = begin; i < at; i += 7)
                        if (!averages.TryAdd((Read(i), Read(i + 1)),
                            [Read(i + 2), Read(i + 3), Read(i + 4), Read(i + 5), Read(i + 6)]))
                            throw new InvalidDataException("原生结算平均时间键重复。");
                    break;
                case "[dungeon clear time reduction bonus]":
                    foundBonuses = true;
                    if (count % 2 != 0) throw new InvalidDataException("原生结算时间奖励记录截断。");
                    for (int i = begin; i < at; i += 2) bonuses.Add((Read(i), Read(i + 1)));
                    break;
                case "[rank grade]":
                    // Each section writes from index zero into the same native nine-word array.
                    int written = Math.Min(count, grades.Length);
                    for (int i = 0; i < written; i++) grades[i] = unchecked((ushort)Read(begin + i));
                    gradeCount = Math.Max(gradeCount, written);
                    break;
            }
        }
        if (!foundTimes || !foundBonuses || gradeCount < 8)
            throw new InvalidDataException("原生结算评级阈值不完整。");
        const string ultimateResource = "etc/ultimatedungeonlist.etc";
        var ultimate = new HashSet<int>();
        bool inList = false;
        foreach (var token in archive.Tokens(ultimateResource))
        {
            if (token.Type == 5)
            {
                if (token.Text == "[/apply ultimate]") break;
                inList = token.Text == "[apply ultimate]";
            }
            else if (inList && token.Type is 2 or 3 or 4) ultimate.Add(token.ScanInt(ultimateResource));
            else inList = false;
        }
        return new(averages, bonuses.ToArray(), grades[..gradeCount]) { UltimateDungeons = ultimate };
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
