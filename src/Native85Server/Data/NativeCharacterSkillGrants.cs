using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed class NativeCharacterSkillGrants
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeCharacterSkillGrants> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int, string> _characters;
    private readonly Dictionary<byte, Dictionary<(int Grow, int Awake), (byte Id, int Level)[]>> _grants = [];
    private readonly object _gate = new();
    internal static NativeCharacterSkillGrants For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));
    private NativeCharacterSkillGrants(NativePvfArchive archive)
    { _archive = archive; _characters = NativeCharacterInitialData.Index(archive, "character/character.lst"); }

    internal void ValidateJobs(IEnumerable<byte> jobs)
    {
        foreach (byte job in jobs) _ = GetGroups(job);
    }

    private Dictionary<(int Grow, int Awake), (byte Id, int Level)[]> GetGroups(byte job)
    {
        lock (_gate)
        {
            if (_grants.TryGetValue(job, out var groups)) return groups;
            if (!_characters.TryGetValue(job, out string? resource))
                throw new InvalidDataException($"character/character.lst 缺少职业 {job} 的技能赠送表。");
            string path = "character/" + resource;
            var tokens = _archive.Tokens(path);
            groups = []; int grow = 0, awake = 0;
            for (int at = 0; at < tokens.Count; at++)
            {
                if (tokens[at].Type != 5 || tokens[at].Text is not { } tag) continue;
                if (tag == "[initial value]") { grow = 0; awake = 0; }
                else if (tag is "[growtype 1]" or "[growtype 2]" or "[growtype 3]" or "[growtype 4]" or "[growtype 5]" or "[growtype 6]")
                {
                    grow = tag[^2] - '0';
                    awake = 0;
                }
                else if (tag is "[awakening 1]" or "[awakening 2]") awake = tag[^2] - '0';
                else if (tag is "[skill]" or "[awakening skill]")
                {
                    var values = new List<(byte, int)>(); int cursor = at + 1;
                    while (cursor < tokens.Count && tokens[cursor].Type == 2)
                    {
                        if (cursor + 1 >= tokens.Count || tokens[cursor + 1].Type != 2
                            || tokens[cursor].Integer is <= 0 or > byte.MaxValue || tokens[cursor + 1].Integer < 0)
                            throw new InvalidDataException($"{path} 的 {tag} 技能赠送记录无效（token {cursor}）。");
                        values.Add(((byte)tokens[cursor].Integer, tokens[cursor + 1].Integer)); cursor += 2;
                    }
                    string closing = tag == "[skill]" ? "[/skill]" : "[/awakening skill]";
                    if (cursor >= tokens.Count || tokens[cursor].Type != 5 || tokens[cursor].Text != closing)
                        throw new InvalidDataException($"{path} 的 {tag} 技能赠送记录未闭合。");
                    groups[(grow, awake)] = values.ToArray(); at = cursor;
                }
            }
            _grants.Add(job, groups);
            return groups;
        }
    }

    internal IReadOnlyDictionary<byte, int> Mandatory(LoadedCharacter loaded)
    {
        byte job = loaded.Character.Job;
        var groups = GetGroups(job);
        int first = loaded.Character.FirstGrowType, second = loaded.Character.SecondGrowType;
        if (first is < 0 or > 5 || second is < 0 or > 2) throw new InvalidDataException("角色转职/觉醒类型超出原生技能表范围。");
        var selected = new List<(byte Id, int Level)>();
        selected.AddRange(groups.GetValueOrDefault((0, 0), []));
        selected.AddRange(groups.GetValueOrDefault((first + 1, 0), []));
        for (int stage = 1; stage <= second; stage++) selected.AddRange(groups.GetValueOrDefault((first + 1, stage), []));
        var firstAwakening = groups.GetValueOrDefault((first + 1, 1), []).Select(pair => pair.Id).ToHashSet();
        var result = new Dictionary<byte, int>(); var skills = NativeSkillCatalog.For(_archive);
        foreach (var (id, givenLevel) in selected)
        {
            int level = givenLevel;
            if (second > 0 && firstAwakening.Contains(id))
            {
                var skill = skills.Find(job, id);
                if (skill?.Active == true && skill.Learning.FixedLevel != null)
                    level = skill.Learning.FixedGiveLevel(loaded.Character.Level, first, second, givenLevel);
            }
            result[id] = Math.Max(level, result.GetValueOrDefault(id));
        }
        return result;
    }
}
