namespace Native85Server.Data;

internal sealed class NativePvpGrades
{
    internal const string Resource = "etc/pvp_ref.etc";
    internal int RematchLimit { get; }
    private readonly int[] _next;
    // The 85A client names ranks 0..34. The last XP band is shared by the five ranked titles.
    internal const int MaximumDisplayGrade=34;
    internal static int RankBadge(int grade)=>grade is >=30 and <=MaximumDisplayGrade ? grade-29 : 0;
    private readonly Dictionary<int, int> _lossPercent = [];
    private sealed record Promotion(int Id, int Grade, int EndGrade, int MinRate, int EndRate);
    private readonly List<Promotion> _promotions = [];

    internal NativePvpGrades(NativePvfArchive archive)
    {
        var tokens = archive.Tokens(Resource);
        int Integer(int index) => (uint)index < (uint)tokens.Count && tokens[index].Type == 2
            ? tokens[index].Integer : throw new InvalidDataException($"决斗等级表缺少整数：{Resource}");
        int maxAt = NativePvfSections.FindUnique(tokens, Resource, "[pvp experience max grade]");
        RematchLimit = Integer(NativePvfSections.FindUnique(tokens, Resource, "[pvp rematch]") + 1);
        if (RematchLimit <= 0) throw new InvalidDataException($"决斗重赛上限无效：{Resource}");
        int start = NativePvfSections.FindUnique(tokens, Resource, "[pvp experience]");
        int end = NativePvfSections.FindUnique(tokens, Resource, "[/pvp experience]");
        int maximum = Integer(maxAt + 1);
        if (maximum is < 1 or > 37 || maxAt >= start || end - start != maximum * 2 + 1)
            throw new InvalidDataException($"决斗等级表长度无效：{Resource}");
        _next = new int[maximum + 1];
        for (int at = start + 1; at < end; at += 2)
        {
            int grade = Integer(at), points = Integer(at + 1);
            if (grade < 1 || grade > maximum || points <= 0 || _next[grade] != 0)
                throw new InvalidDataException($"决斗等级或经验无效：{Resource}");
            _next[grade] = points;
        }
        const string parameters = "etc/serverparameter.etc";
        var script = archive.Tokens(parameters);
        for (int i = 0; i < script.Count; i++)
        {
            if (script[i].Text != "[pvp exp penalty revision]") continue;
            while (i + 1 < script.Count && script[i + 1].Type is 2 or 4)
            {
                int grade = script[++i].ScanInt(parameters);
                if (++i >= script.Count) throw new InvalidDataException("决斗扣分修正缺少百分比。");
                _lossPercent.TryAdd(grade, script[i].ScanInt(parameters));
            }
        }
        foreach (var (id, name) in NativeCharacterInitialData.Index(archive, "pvp_mission/mission.lst"))
        {
            string path = $"pvp_mission/{name}";
            var mission = archive.Tokens(path);
            int kind = NativePvfSections.FindUnique(mission, path, "[kind]", false);
            if (kind < 0 || Read(kind + 1) != 27) continue;
            int rank = NativePvfSections.FindUnique(mission, path, "[rank range]");
            int rate = NativePvfSections.FindUnique(mission, path, "[rate range]");
            int condition = NativePvfSections.FindUnique(mission, path, "[condition]");
            if (condition + 1 >= mission.Count || mission[condition + 1].Text != "[within]")
                throw new InvalidDataException($"未知的决斗晋级条件：{path}");
            _promotions.Add(new(id, Read(rank + 1), Read(rank + 2), Read(rate + 1), Read(rate + 2)));
            int Read(int i) => i < mission.Count ? mission[i].ScanInt(path) : throw new InvalidDataException($"决斗任务截断：{path}");
        }
    }

    internal (int Current, int Next) Range(int grade)
    {
        // Native grade_ranges reserves slots 0..37 and clamps larger grades to 37.
        int index = RankBadge(grade)>0 && _next.Length==31 ? 30 : Math.Min(grade,37);
        return index <= 0 || index >= _next.Length ? default : (_next[index - 1], _next[index]);
    }

    internal int GradeAt(int points)
    {
        if (points < 0) return 0;
        // RefPvpGrade::GetPvpGrade uses strict lower bounds and excludes last_grade.
        for (int grade = 1; grade < _next.Length - 1; grade++)
            if (_next[grade - 1] < points && points <= _next[grade]) return grade;
        return -1;
    }

    internal int LossPercent(int grade) => _lossPercent.GetValueOrDefault(grade, 100);

    internal int PromotionFor(int grade, int points, int winRate, IReadOnlyList<int> cleared) =>
        points < Range(grade).Next ? 0 : _promotions.FirstOrDefault(p => p.Grade == grade && grade < p.EndGrade &&
            (p.MinRate == -1 || (winRate >= p.MinRate && winRate < p.EndRate)) && !cleared.Contains(p.Id))?.Id ?? 0;
}
