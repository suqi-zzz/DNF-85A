using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeSkillDefinition(byte Id, string Resource, bool Active, int Group)
{
    internal NativeSkillLearning Learning { get; init; } = new();
}

internal sealed class NativeSkillCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeSkillCatalog> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int, string> _jobLists;
    private readonly Dictionary<int, IReadOnlyDictionary<int, string>> _indices = [];
    private readonly Dictionary<(byte Job, byte Id), NativeSkillDefinition> _definitions = [];
    private readonly object _gate = new();
    internal static NativeSkillCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));
    private NativeSkillCatalog(NativePvfArchive archive)
    { _archive = archive; _jobLists = NativeCharacterInitialData.Index(archive, "skill/skilllist.lst"); }

    internal void ValidateJobs(IEnumerable<byte> jobs)
    {
        lock (_gate)
        {
            foreach (byte job in jobs)
            {
                var index = IndexForJob(job);
                foreach (int id in index.Keys)
                {
                    if (id is < 1 or > byte.MaxValue or (>= 200 and <= 208)) continue;
                    var definition = Get(job, (byte)id);
                    foreach (var prerequisite in definition.Learning.Prerequisites)
                        if (!index.ContainsKey(prerequisite.Skill))
                            throw new InvalidDataException($"技能 {definition.Resource} 缺少职业 {job} 的前置技能 {prerequisite.Skill}。");
                }
            }
        }
    }

    private IReadOnlyDictionary<int, string> IndexForJob(byte job)
    {
        if (_indices.TryGetValue(job, out var index)) return index;
        if (!_jobLists.TryGetValue(job, out var path))
            throw new InvalidDataException($"skill/skilllist.lst 缺少职业 {job} 的技能列表。");
        index = NativeCharacterInitialData.Index(_archive, "skill/" + path);
        _indices.Add(job, index);
        return index;
    }

    internal NativeSkillDefinition? Find(byte job, byte id)
    {
        lock (_gate)
        {
            return id != 0 && IndexForJob(job).ContainsKey(id) ? Get(job, id) : null;
        }
    }
    internal NativeSkillDefinition Get(byte job, byte id)
    {
        lock (_gate)
        {
            if (_definitions.TryGetValue((job, id), out var known)) return known;
            if (!IndexForJob(job).TryGetValue(id, out var resource) || id == 0)
                throw new InvalidDataException($"职业 {job} 缺少技能 {id}。");
            string path = "skill/" + resource;
            var tokens = _archive.Tokens(path);
            ScriptToken[] Row(string tag)
            {
                // The native importer replaces these scalar and table fields in script order.
                for (int at = tokens.Count - 1; at >= 0; at--)
                {
                    if (tokens[at].Type != 5 || tokens[at].Text != tag) continue;
                    int end = at + 1;
                    while (end < tokens.Count && tokens[end].Type != 5) end++;
                    return tokens.Skip(at + 1).Take(end - at - 1).ToArray();
                }
                return [];
            }
            string? type = Row("[type]").FirstOrDefault(token => token.Type == 7)?.Text;
            int skillClass = Row("[skill class]").FirstOrDefault(token => token.Type == 2)?.Integer ?? 0;
            int fitnessCount = Row("[skill fitness growtype]").Count(token => token.Type == 2);
            bool special = (Row("[feature skill type]").FirstOrDefault(token => token.Type == 2)?.Integer ?? 0) != 0;
            if (type is not ("[active]" or "[passive]") || skillClass is < 0 or > 4)
                throw new InvalidDataException($"技能 {path} 的原生类型或分组无效。");
            int group = special ? 3 : skillClass == 4 ? 2 : fitnessCount <= 2 ? 1 : 0;
            var definition = new NativeSkillDefinition(id, path, type == "[active]", group)
            { Learning = NativeSkillLearning.Parse(Row, tokens, special, path) };
            _definitions.Add((job, id), definition); return definition;
        }
    }
    internal static int SlotGroup(int slot) => slot switch
    {
        < 0 => 6,
        >= 0 and <= 5 or >= 198 and <= 203 => -1,
        <= 53 => 0, <= 101 => 1, <= 137 => 2, <= 149 => 4, <= 197 => 3, _ => 6
    };
}
