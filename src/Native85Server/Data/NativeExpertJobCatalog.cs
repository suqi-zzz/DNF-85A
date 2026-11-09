using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed class NativeExpertJobCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeExpertJobCatalog> Catalogs = new();
    private readonly Dictionary<int, int[]> _experience = [];
    private readonly Dictionary<int, int> _limits = [];
    private readonly Dictionary<int, HashSet<byte>> _skills = [];
    internal static NativeExpertJobCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));
    private NativeExpertJobCatalog(NativePvfArchive archive)
    {
        foreach (var (job, path) in NativeCharacterInitialData.Index(archive, "character/expertjob.lst"))
        {
            var tokens = archive.Tokens("character/" + path);
            int at = tokens.Select((token, index) => (token, index))
                .Where(pair => pair.token.Type == 5 && pair.token.Text == "[expertness exp]")
                .Select(pair => pair.index).SingleOrDefault(-1);
            if (at < 0) throw new InvalidDataException($"专业职业 {job} 缺少经验表。");
            var thresholds = new List<int>();
            for (at++; at < tokens.Count && tokens[at].Type != 5;)
            {
                if (at + 2 >= tokens.Count || tokens[at].Type != 2 || tokens[at + 1].Type != 2
                    || tokens[at].Integer < 0 || thresholds.Count > 0 && tokens[at].Integer < thresholds[^1])
                    throw new InvalidDataException($"专业职业 {job} 经验记录无效。");
                thresholds.Add(tokens[at].Integer); at += 2;
                if (tokens[at].Type == 7) at++;
                else if (at + 1 < tokens.Count && tokens[at].Type == 9 && tokens[at + 1].Type == 10) at += 2;
                else throw new InvalidDataException($"专业职业 {job} 经验描述缺失。");
            }
            if (thresholds.Count == 0) throw new InvalidDataException($"专业职业 {job} 经验表为空。");
            _experience.Add(job, thresholds.ToArray());
            var given = new HashSet<byte>();
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Type != 5 || tokens[i].Text != "[skill]") continue;
                given.Clear(); // ImportExpertJobScript replaces the vector at each [skill] block
                for (int cursor = i + 1; cursor < tokens.Count && tokens[cursor].Type == 2; cursor += 2)
                {
                    if (cursor + 1 >= tokens.Count || tokens[cursor + 1].Type != 2 || tokens[cursor].Integer is <= 0 or > byte.MaxValue)
                        throw new InvalidDataException($"专业职业 {job} 技能记录无效。");
                    given.Add((byte)tokens[cursor].Integer);
                }
            }
            _skills.Add(job, given);
        }
        var limits = archive.Tokens("character/expertjob.etc");
        int start = limits.Select((token, index) => (token, index))
            .Where(pair => pair.token.Type == 5 && pair.token.Text == "[expertjob level limit]")
            .Select(pair => pair.index).SingleOrDefault(-1);
        if (start < 0) throw new InvalidDataException("专业职业缺少角色等级边界表。");
        for (int at = start + 1; at < limits.Count && limits[at].Type != 5; at += 2)
        {
            if (at + 1 >= limits.Count || limits[at].Type != 2 || limits[at + 1].Type != 2
                || !_limits.TryAdd(limits[at].Integer, limits[at + 1].Integer))
                throw new InvalidDataException("专业职业角色等级边界记录无效。");
        }
    }
    internal bool IsGivenSkill(int type, byte skill) => type != 0 && _skills.TryGetValue(type, out var given) && given.Contains(skill);
    internal int Level(int characterLevel, int type, int experience)
    {
        if (type == 0) return 0;
        if (experience < 0 || !_experience.TryGetValue(type, out var thresholds))
            throw new InvalidDataException("专业职业类型或经验无效。");
        int firstGreater = Array.FindIndex(thresholds, threshold => threshold > experience);
        int level = firstGreater >= 0 ? firstGreater + 1 : thresholds.Length;
        // CUser::GetCurExpertJobLevel applies the character-level gate only at
        // an exact EXP boundary; STExpertJobScript::GetLevel alone is insufficient.
        if (thresholds.Contains(experience) && !(_limits.TryGetValue(level, out int required) && required <= characterLevel)) level--;
        return level;
    }
}
