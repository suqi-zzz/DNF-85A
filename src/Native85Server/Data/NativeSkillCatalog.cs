using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeSkillDefinition(byte Id, string Resource, bool Active, int Group)
{
    internal NativeSkillLearning Learning { get; init; } = new();
    internal bool CanCustomizeCommand { get; init; }
    internal byte[] DefaultCommand { get; init; } = [];
    internal int[] GuildExperienceRates { get; init; } = [];

    internal bool IsMastered(IReadOnlyDictionary<int, WorldSkill> slots, int level, bool checkExtensionBeforeGroup)
        => FindOwnedSlot(slots,checkExtensionBeforeGroup) is { } owned && owned.Level>=level;

    private WorldSkill? FindIn(IReadOnlyDictionary<int, WorldSkill> slots,int start,int count)
    {
        for (int slot = start; slot < start + count; slot++)
            if (slots.TryGetValue(slot, out var saved) && saved.Id == Id) return saved;
        return null;
    }

    internal WorldSkill? FindInGroup(IReadOnlyDictionary<int, WorldSkill> slots) =>
        Group is >=0 and <=3 ? FindIn(slots,6+48*Group,48) : null;

    internal WorldSkill? FindOwnedSlot(IReadOnlyDictionary<int, WorldSkill> slots, bool checkExtensionBeforeGroup)
    {
        // get_skillslot_no searches a pending purchase buffer and a saved tree
        // in different orders. Both include group 2's reserved tail (138–149).
        WorldSkill? found = FindIn(slots,0,6);
        if (checkExtensionBeforeGroup) found ??= FindIn(slots,198,6);
        found ??= FindInGroup(slots);
        if (!checkExtensionBeforeGroup) found ??= FindIn(slots,198,6);
        return found;
    }

    internal int FindFreeSlot(byte job, IReadOnlySet<int> occupied)
    {
        var storage = Enumerable.Range(6, 192).Where(slot => Group != 4 && NativeSkillCatalog.SlotGroup(slot) == Group);
        var order = Active && job != 9 ? Enumerable.Range(0, 6).Concat(Enumerable.Range(198, 6)).Concat(storage) : storage;
        return order.FirstOrDefault(slot => !occupied.Contains(slot), -1);
    }
}

internal sealed class NativeSkillCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeSkillCatalog> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int, string> _jobLists;
    private readonly Dictionary<string, int> _keyCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<int, IReadOnlyDictionary<int, string>> _indices = [];
    private readonly Dictionary<(byte Job, byte Id), NativeSkillDefinition> _definitions = [];
    private readonly object _gate = new();
    internal static NativeSkillCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));
    internal int GuildExperienceRate(LocalCharacter role)
    {
        if (role.GuildExperienceSkillLevel == 0) return 0;
        var rates = Find(role.Job,201)?.GuildExperienceRates;
        if (rates == null || role.GuildExperienceSkillLevel > rates.Length)
            throw new InvalidDataException($"职业 {role.Job} 的公会技能 201 缺少等级 {role.GuildExperienceSkillLevel} 的经验倍率。");
        return rates[role.GuildExperienceSkillLevel - 1];
    }
    private NativeSkillCatalog(NativePvfArchive archive)
    {
        _archive = archive;
        _jobLists = NativeCharacterInitialData.Index(archive, "skill/skilllist.lst");
        int code = 0;
        foreach (var token in archive.Tokens("skill/rdarkeyindex.dat"))
        {
            if (token.EncodedType == 2) code = token.Integer;
            else if (token.Type == 6) _keyCodes[token.Text!] = code;
        }
    }

    private byte[] DefaultCommand(ScriptToken[] row)
    {
        var units = new List<byte>();
        int? firstKey = null;
        foreach (var token in row)
        {
            if (token.Type == 6 && firstKey == null && _keyCodes.TryGetValue(token.Text!, out int code))
                firstKey = code;
            else if (token.Type == 8)
            {
                if (firstKey.HasValue && !token.Text!.StartsWith('&')) units.Add(unchecked((byte)firstKey.Value));
                firstKey = null;
            }
        }
        if (firstKey.HasValue) units.Add(unchecked((byte)firstKey.Value));
        return units.Count <= 5 ? units.ToArray() : [];
    }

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
            int Scalar(string tag, int fallback) => Row(tag).FirstOrDefault()?.ScanInt(tag) ?? fallback;
            int skillClass = Scalar("[skill class]", 0);
            bool special = Scalar("[feature skill type]", 0) != 0;
            var learning = NativeSkillLearning.Parse(Row, tokens, special, path);
            int fitnessCount = learning.GrowTypes.Length;
            if (type is not ("[active]" or "[passive]") || skillClass is < 0 or > 4)
                throw new InvalidDataException($"技能 {path} 的原生类型或分组无效。");
            int group = special ? 3 : skillClass == 4 ? 2 : fitnessCount <= 2 ? 1 : 0;
            var definition = new NativeSkillDefinition(id, path, type == "[active]", group)
            {
                Learning = learning,
                GuildExperienceRates = id == 201 ? ExperienceRates(Row("[level info]"), path) : [],
                CanCustomizeCommand = Scalar("[command customizing]", 1) != 0,
                DefaultCommand = DefaultCommand(Row("[command]"))
            };
            _definitions.Add((job, id), definition); return definition;
        }
    }
    private static int[] ExperienceRates(ScriptToken[] values, string path)
    {
        if (values.Length == 0) return [];
        int columns = values[0].ScanInt(path);
        if (columns <= 0) return [];
        return Enumerable.Range(0,(values.Length-1)/columns)
            .Select(i => checked((int)values[1+i*columns].ScanFloat(path))).ToArray();
    }
    internal static int SlotGroup(int slot) => slot switch
    {
        < 0 => 6,
        >= 0 and <= 5 or >= 198 and <= 203 => -1,
        <= 53 => 0, <= 101 => 1, <= 137 => 2, <= 149 => 4, <= 197 => 3, _ => 6
    };
}
