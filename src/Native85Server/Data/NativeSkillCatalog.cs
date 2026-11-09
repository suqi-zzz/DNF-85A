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
    internal NativeSkillDefinition? Find(byte job, byte id)
    {
        lock (_gate)
        {
            if (id == 0) return null;
            if (!_indices.TryGetValue(job, out var index))
            {
                if (!_jobLists.TryGetValue(job, out var path)) throw new InvalidDataException($"职业 {job} 缺少技能列表。");
                _indices.Add(job, index = NativeCharacterInitialData.Index(_archive, "skill/" + path));
            }
            return index.ContainsKey(id) ? Get(job, id) : null;
        }
    }
    internal NativeSkillDefinition Get(byte job, byte id)
    {
        lock (_gate)
        {
            if (_definitions.TryGetValue((job, id), out var known)) return known;
            if (!_indices.TryGetValue(job, out var index))
            {
                if (!_jobLists.TryGetValue(job, out var path)) throw new InvalidDataException($"职业 {job} 缺少技能列表。");
                _indices.Add(job, index = NativeCharacterInitialData.Index(_archive, "skill/" + path));
            }
            if (id == 0 || !index.TryGetValue(id, out var resource)) throw new InvalidDataException($"职业 {job} 缺少技能 {id}。");
            var tokens = _archive.Tokens("skill/" + resource);
            ScriptToken[] Row(string tag)
            {
                int at = -1;
                for (int i = 0; i < tokens.Count; i++)
                    if (tokens[i].Type == 5 && tokens[i].Text == tag) { at = i; break; }
                if (at < 0) return [];
                int end = at + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
                return tokens.Skip(at + 1).Take(end - at - 1).ToArray();
            }
            string? type = Row("[type]").FirstOrDefault(token => token.Type == 7)?.Text;
            int skillClass = Row("[skill class]").FirstOrDefault(token => token.Type == 2)?.Integer ?? 0;
            int fitnessCount = Row("[skill fitness growtype]").Count(token => token.Type == 2);
            bool special = (Row("[feature skill type]").FirstOrDefault(token => token.Type == 2)?.Integer ?? 0) != 0;
            if (type is not ("[active]" or "[passive]") || skillClass is < 0 or > 4)
                throw new InvalidDataException($"技能 {resource} 的原生类型或分组无效。");
            int group = special ? 3 : skillClass == 4 ? 2 : fitnessCount <= 2 ? 1 : 0;
            var definition = new NativeSkillDefinition(id, "skill/" + resource, type == "[active]", group)
            { Learning = NativeSkillLearning.Parse(Row, tokens, special, resource) };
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
