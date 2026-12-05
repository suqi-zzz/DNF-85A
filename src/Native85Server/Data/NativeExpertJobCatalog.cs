using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record ExpertRecipe(int Index,int Book,int Product,int Level);
internal sealed record ExpertCompoundRate(int Boundary,int Chance,int MinimumExp,int MaximumExp);
internal enum ExpertProgress { None, Experience, Level }

internal sealed class NativeExpertJobCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeExpertJobCatalog> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly Dictionary<int, int[]> _experience = [];
    private readonly Dictionary<int, int> _portableDisjoint = [];
    internal int PortableDisjointLevel(int index) => _portableDisjoint.GetValueOrDefault(index, -1);
    private readonly Dictionary<int, byte> _shopDollSlots = [];
    private readonly Dictionary<int,int> _unsealLevels=[];
    internal int UnsealLevel(int id) => _unsealLevels.GetValueOrDefault(id,-1);
    internal int ShopDollSlots(int index) => _shopDollSlots.GetValueOrDefault(index);
    private readonly Dictionary<int, int> _limits = [];
    private readonly Dictionary<int, HashSet<byte>> _skills = [];
    private readonly Dictionary<int,(byte Id,int Level)[]> _granted = [];
    private readonly Dictionary<int,int[]> _giveupCosts = [];
    private readonly Dictionary<int,int[]> _clearQuests = [];
    private readonly Dictionary<int,int> _machineEndurance = [];
    internal NativeCardBindRules? CardBinding { get; }
    internal int QuestPotionBonus { get; }
    internal const int ReinforcementPotion = 2600025;
    internal int ReinforcementPotionBonus { get; }
    internal static bool IsQuestDropPotion(int item) => item is 2600018 or 8078;
    private readonly Dictionary<int, NativeExtractionRules> _extraction = [];
    internal NativeExtractionRules? Extraction(int profession) => _extraction.GetValueOrDefault(profession);
    internal IReadOnlyList<(byte Id,int Level)> Grants(int job) => _granted[job];
    internal int[] GiveupCosts(int job) => _giveupCosts.GetValueOrDefault(job) ?? [];
    internal int[] ClearQuests(int job) => _clearQuests.GetValueOrDefault(job) ?? [];
    internal int MachineEndurance(int job) => _machineEndurance.GetValueOrDefault(job);
    internal List<(int FullRepair,int Maximum)> MachineRepairs { get; } = [];
    internal List<int> MachineUpgrades { get; } = [];
    internal int? RequiredCharacterLevel(int level) => _limits.TryGetValue(level,out int required) ? required : null;
    private readonly Dictionary<int,Dictionary<int,ExpertRecipe>> _recipes = [];
    private readonly Dictionary<int,List<ExpertCompoundRate>> _rates = [];
    internal ExpertRecipe? Recipe(int job,int book) => _recipes.GetValueOrDefault(job)?.GetValueOrDefault(book);
    internal IEnumerable<ExpertRecipe> Recipes(int job) => _recipes.TryGetValue(job,out var recipes) ? recipes.Values : [];
    internal ExpertCompoundRate? Rate(int job,int difference) => _rates.TryGetValue(job,out var rates)
        ? rates.FirstOrDefault(r => r.Boundary >= difference) ?? rates.LastOrDefault() : null;
    internal static NativeExpertJobCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));
    private NativeExpertJobCatalog(NativePvfArchive archive)
    {
        _archive=archive;
        int? questPotionBonus = null;
        int? reinforcementPotionBonus = null;
        foreach (var (job, path) in NativeCharacterInitialData.Index(archive, "character/expertjob.lst"))
        {
            string resource = "character/" + path;
            var tokens = archive.Tokens(resource);
            if (job == 2)
            {
                int firstPotion = NativePvfSections.FindUnique(tokens,resource,"[potion info]")+1;
                for (int i=firstPotion;i<tokens.Count && tokens[i].Type!=5;i+=2)
                {
                    int item = tokens[i].ScanInt(resource);
                    if (i+1>=tokens.Count || tokens[i+1].Type==5)
                        throw new InvalidDataException($"{resource} 的 [potion info] 缺少物品 {item} 的加成。");
                    int value = tokens[i+1].ScanInt(resource);
                    // The 85A importer assigns these rows to the same quest-drop rate, in file order.
                    if (IsQuestDropPotion(item) || item is 10000410 or 10000525 or 690000190 or 10000517) questPotionBonus=value;
                    else if (item==ReinforcementPotion) reinforcementPotionBonus=value;
                    else throw new InvalidDataException($"{resource} 的 [potion info] 包含未知物品 {item}。");
                }
            }
            if (job == 1) CardBinding = new NativeCardBindRules(tokens, resource);
            if (job is 1 or 2 or 4) _extraction.Add(job, new(job, tokens, resource));
            int at = NativePvfSections.FindUnique(tokens, resource, "[expertness exp]");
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
            var recipes = new Dictionary<int,ExpertRecipe>(); _recipes.Add(job,recipes);
            var rates = new List<ExpertCompoundRate>(); _rates.Add(job,rates);
            List<(byte Id,int Level)> grants = [];
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Type == 5 && tokens[i].Text is "[items]" or "[compound rate]")
                {
                    bool list = tokens[i].Text == "[items]";
                    if (list) recipes.Clear(); else rates.Clear();
                    while (i+1 < tokens.Count && tokens[i+1].Type is 2 or 3 or 4)
                    {
                        if (i+4 >= tokens.Count) throw new InvalidDataException($"副职业配方记录截断：{resource}");
                        int first=tokens[++i].ScanInt(resource), second=tokens[++i].ScanInt(resource);
                        int third=tokens[++i].ScanInt(resource), fourth=tokens[++i].ScanInt(resource);
                        if (list)
                        {
                            if (first is < 0 or > 239) throw new InvalidDataException($"副职业配方索引无效：{resource}");
                            recipes.TryAdd(second,new(first,second,third,fourth));
                        }
                        else rates.Add(new(first,second,third,fourth));
                    }
                    continue;
                }
                if (tokens[i].Type == 5 && tokens[i].Text is "[clear quests]" or "[giveup cost]")
                {
                    string tag = tokens[i].Text!;
                    var values = new List<int>();
                    while (i+1 < tokens.Count && tokens[i+1].Type is 2 or 3 or 4)
                        values.Add(tokens[++i].ScanInt(resource));
                    if (tag == "[clear quests]") _clearQuests[job] = values.ToArray();
                    else
                    {
                        if (values.Count > 9 || values.Any(v => v < 0)) throw new InvalidDataException($"副职业放弃费用无效：{resource}");
                        _giveupCosts[job] = values.ToArray();
                    }
                    continue;
                }
                if (tokens[i] is { Type: 5, Text: "[endurance initial value]" })
                {
                    if (++i >= tokens.Count) throw new InvalidDataException($"分解机初始耐久截断：{resource}");
                    _machineEndurance[job] = tokens[i].ScanInt(resource);
                    continue;
                }
                if (job == 3 && tokens[i].Type == 5 && tokens[i].Text is "[endurance repair cost]" or "[upgrade cost]")
                {
                    bool repair = tokens[i].Text == "[endurance repair cost]";
                    if (repair) MachineRepairs.Clear(); else MachineUpgrades.Clear();
                    while (i+1 < tokens.Count && tokens[i+1].Type is 2 or 3 or 4)
                    {
                        int first = tokens[++i].ScanInt(resource);
                        if (++i >= tokens.Count) throw new InvalidDataException($"分解机费用截断：{resource}");
                        int second = tokens[i].ScanInt(resource);
                        if (repair && first >= 0 && second > 0) MachineRepairs.Add((first,second));
                        else if (!repair && first == MachineUpgrades.Count+1 && second >= 0) MachineUpgrades.Add(second);
                        else throw new InvalidDataException($"分解机费用或等级无效：{resource}");
                    }
                    continue;
                }
                if (job == 2 && tokens[i] is { Type:5,Text:"[unseal scroll level limit info]" })
                {
                    while(i+1<tokens.Count && tokens[i+1].Type!=5)
                    {
                        int key=tokens[++i].ScanInt(resource);
                        if(++i>=tokens.Count || tokens[i].Type==5)
                            throw new InvalidDataException($"{resource} 的解封卷轴索引 {key} 缺少适用等级。");
                        int level=unchecked((ushort)tokens[i].ScanInt(resource));
                        if(!_unsealLevels.TryAdd(key,level))
                            throw new InvalidDataException($"{resource} 的解封卷轴索引 {key} 重复。");
                    }
                }
                if (job == 4 && tokens[i] is { Type: 5, Text: "[shop doll info]" })
                {
                    while (i + 1 < tokens.Count && tokens[i + 1].Type is 2 or 3 or 4)
                    {
                        int key = tokens[++i].ScanInt(resource);
                        if (++i >= tokens.Count || !_shopDollSlots.TryAdd(key, unchecked((byte)tokens[i].ScanInt(resource))))
                            throw new InvalidDataException($"摆摊人偶格数记录无效：{resource}");
                    }
                    continue;
                }
                if (job == 3 && tokens[i] is { Type: 5, Text: "[portable disjoint info]" })
                {
                    while (i + 1 < tokens.Count && tokens[i + 1].Type is 2 or 3 or 4)
                    {
                        int key = tokens[++i].ScanInt(resource);
                        if (++i >= tokens.Count || !_portableDisjoint.TryAdd(key, unchecked((ushort)tokens[i].ScanInt(resource))))
                            throw new InvalidDataException($"便携分解表记录无效：{resource}");
                    }
                    continue;
                }
                if (tokens[i].Type != 5 || tokens[i].Text != "[skill]") continue;
                given.Clear(); // ImportExpertJobScript replaces the vector at each [skill] block
                grants.Clear();
                for (int cursor = i + 1; cursor < tokens.Count && tokens[cursor].Type == 2; cursor += 2)
                {
                    if (cursor + 1 >= tokens.Count || tokens[cursor + 1].Type != 2 || tokens[cursor].Integer is <= 0 or > byte.MaxValue)
                        throw new InvalidDataException($"专业职业 {job} 技能记录无效。");
                    given.Add((byte)tokens[cursor].Integer);
                    grants.Add(((byte)tokens[cursor].Integer, tokens[cursor+1].ScanInt(resource)));
                }
            }
            _skills.Add(job, given);
            _granted.Add(job,grants.ToArray());
        }
        QuestPotionBonus = questPotionBonus ?? throw new InvalidDataException("character/expertjob.lst 的炼金脚本缺少 [potion info] 任务掉落加成。");
        ReinforcementPotionBonus = reinforcementPotionBonus ?? throw new InvalidDataException($"character/expertjob.lst 的炼金脚本缺少 [potion info] 强化药剂 {ReinforcementPotion} 的加成。");
        const string limitsResource = "character/expertjob.etc";
        var limits = archive.Tokens(limitsResource);
        int start = NativePvfSections.FindUnique(limits, limitsResource, "[expertjob level limit]");
        for (int at = start + 1; at < limits.Count && limits[at].Type != 5; at += 2)
        {
            if (at + 1 >= limits.Count || limits[at].Type != 2 || limits[at + 1].Type != 2
                || !_limits.TryAdd(limits[at].Integer, limits[at + 1].Integer))
                throw new InvalidDataException("专业职业角色等级边界记录无效。");
        }
    }
    internal IEnumerable<byte> GivenSkills(int type) => _skills.TryGetValue(type, out var given) ? given : [];
    internal bool IsGivenSkill(int type, byte skill) => type != 0 && _skills.TryGetValue(type, out var given) && given.Contains(skill);
    internal WorldState AwardExperience(LocalCharacter character,WorldState state,long gain,out ExpertProgress progress)
    {
        var thresholds=_experience[state.ExpertJobType];
        int previous=state.ExpertJobExperience;
        int total=checked((int)Math.Min(previous+gain,thresholds[^1]));
        int current=Level(character.Level,state.ExpertJobType,previous);
        int requested=Level(character.Level,state.ExpertJobType,total);
        // IncreaseExpertJobExp also refreshes an exact EXP boundary at a character-level gate, except at native rank 11.
        bool levelUp=current!=requested
            ? _limits.TryGetValue(requested,out int required) && character.Level>=required
            : current!=11 && thresholds.Contains(total) && _limits.ContainsValue(character.Level);
        if(!levelUp) total=Math.Min(total,thresholds[current-1]);
        progress=levelUp ? ExpertProgress.Level : total!=previous ? ExpertProgress.Experience : ExpertProgress.None;
        if(progress==ExpertProgress.None) return state;
        state=state with {ExpertJobExperience=total};
        if(!levelUp) return state;
        var skills=Grants(state.ExpertJobType).Select(skill=>(skill.Id,requested)).ToArray();
        var grants=NativeCharacterSkillGrants.For(_archive);
        var other=state.GetSkillTree(state.SkillTreeIndex==1 ? 0 : 1);
        return state with {Skills=grants.ApplyGrants(character,state.Skills,skills),
            InactiveSkillTree=other with {Skills=grants.ApplyGrants(character,other.Skills,skills)}};
    }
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
