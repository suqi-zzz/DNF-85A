using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal readonly record struct NativeSkillReturn(byte Skill, int Levels, int Sp, int Sfp);
internal sealed record NativeTreeRefund(byte Tree, List<NativeSkillReturn> Rows);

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
                    while (cursor < tokens.Count && tokens[cursor].Type != 5)
                    {
                        if (cursor + 1 >= tokens.Count)
                            throw new InvalidDataException($"{path} 的 {tag} 技能赠送记录无效（token {cursor}）。");
                        int id = tokens[cursor].ScanInt(tag);
                        int level = tokens[cursor + 1].ScanInt(tag);
                        if (id is <= 0 or > byte.MaxValue || level < 0)
                            throw new InvalidDataException($"{path} 的 {tag} 技能赠送记录无效（token {cursor}）。");
                        values.Add(((byte)id, level));
                        cursor += 2;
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

    internal IReadOnlyList<InitialSkill> StartingSkills(byte job, string resource)
    {
        var grants = GetGroups(job).GetValueOrDefault((0, 0));
        if (grants is not { Length: > 0 })
            throw new InvalidDataException($"{resource} 的职业 {job} 未读取到初始技能。");
        var catalog = NativeSkillCatalog.For(_archive);
        var seen = new HashSet<byte>();
        var result = new List<InitialSkill>(grants.Length);
        foreach (var (id, level) in grants)
        {
            if (level is <= 0 or > byte.MaxValue)
                throw new InvalidDataException($"{resource} 的 [skill] 技能 {id} 等级 {level} 超出1..255范围。");
            if (!seen.Add(id))
                throw new InvalidDataException($"{resource} 的 [skill] 初始技能ID {id} 重复。");
            var definition = catalog.Get(job, id);
            result.Add(new InitialSkill(id, (byte)level, definition.Active, definition.Group, definition.Resource));
        }
        return result;
    }

    internal IReadOnlyDictionary<byte, int> Mandatory(LoadedCharacter loaded)
    {
        var result = new Dictionary<byte,int>();
        foreach (var (id,level) in GrantedSkills(loaded.Character,includeInitial:true))
            result[id] = Math.Max(level,result.GetValueOrDefault(id));
        return result;
    }

    private IEnumerable<(byte Id,int Level)> GrantedSkills(LocalCharacter character,bool includeInitial)
    {
        byte job = character.Job;
        var groups = GetGroups(job);
        int first = character.FirstGrowType, second = character.SecondGrowType;
        if (first is < 0 or > 5 || second is < 0 or > 2) throw new InvalidDataException("角色转职/觉醒类型超出原生技能表范围。");
        var selected = new List<(byte Id, int Level)>();
        if (includeInitial) selected.AddRange(groups.GetValueOrDefault((0, 0), []));
        selected.AddRange(groups.GetValueOrDefault((first + 1, 0), []));
        for (int stage = 1; stage <= second; stage++) selected.AddRange(groups.GetValueOrDefault((first + 1, stage), []));
        var firstAwakening = groups.GetValueOrDefault((first + 1, 1), []).Select(pair => pair.Id).ToHashSet();
        var skills = NativeSkillCatalog.For(_archive);
        foreach (var (id, givenLevel) in selected)
        {
            int level = givenLevel;
            if (second > 0 && firstAwakening.Contains(id))
            {
                var skill = skills.Find(job, id);
                if (skill?.Active == true && skill.Learning.FixedLevel != null)
                    level = skill.Learning.FixedGiveLevel(character, givenLevel);
            }
            yield return (id,level);
        }
    }

    internal WorldState ReconcileAwakening(LocalCharacter character, WorldState state)
    {
        int awake = character.SecondGrowType;
        if (awake == 0) return state;
        int grow = character.FirstGrowType;
        if (!GetGroups(character.Job).TryGetValue((grow + 1, 1), out var grants)) return state;
        var other = state.InactiveSkillTree ?? state.ActiveSkillTree();
        var activeSkills = ApplyGrants(character, state.Skills, grants, fixedAwakeningOnly: true);
        var inactiveSkills = ApplyGrants(character, other.Skills, grants, fixedAwakeningOnly: true);
        if (ReferenceEquals(activeSkills, state.Skills) && ReferenceEquals(inactiveSkills, other.Skills)) return state;
        return state with { Skills = activeSkills, InactiveSkillTree = other with { Skills = inactiveSkills } };
    }

    internal WorldState ReconcileOwnedSkills(LocalCharacter character, WorldState state, List<NativeTreeRefund>? refunds)
    {
        // A fixed awakening rank granted by a contract never cost SP. Normalize it before paid refunds.
        state = ReconcileAwakening(character,state);
        var catalog = NativeSkillCatalog.For(_archive);
        var profession = NativeExpertJobCatalog.For(_archive);
        int expertLevel = profession.Level(character.Level, state.ExpertJobType, state.ExpertJobExperience);
        var minimums = Mandatory(new(character, state));
        var initial = GetGroups(character.Job)[(0, 0)];
        int first = character.FirstGrowType, second = character.SecondGrowType;
        WorldSkillTree Reconcile(byte index)
        {
            var tree = state.GetSkillTree(index);
            var slots = tree.Skills.ToDictionary(s => (int)s.Slot);
            var rows = new List<NativeSkillReturn>();
            int sp = tree.Sp, sfp = tree.Sfp;
            foreach (var owned in tree.Skills.OrderBy(s => s.Slot))
            {
                var skill = catalog.Find(character.Job, owned.Id);
                // Native checkOverLevelSkill ends this tree at an unknown definition.
                if (skill == null) break;
                var rules = skill.Learning;
                int cap = rules.OwnedMaximum(character.Level + character.ContractSkillLevels, first, second);
                if (cap == -1) { slots.Remove(owned.Slot); continue; }
                if (!profession.IsGivenSkill(state.ExpertJobType, owned.Id)
                    && rules.Prerequisites.Any(p => catalog.Get(character.Job, p.Skill)
                        .IsMastered(slots, p.Level, checkExtensionBeforeGroup: true) == false))
                    cap = 0;
                cap = Math.Max(cap, minimums.GetValueOrDefault(owned.Id));
                if (owned.Level <= cap) continue;
                int returned = RankCost(rules,cap,owned.Level,character);
                var row = new NativeSkillReturn(owned.Id, owned.Level - cap, rules.Special ? 0 : returned, rules.Special ? returned : 0);
                rows.Add(row);
                sp = checked(sp + row.Sp); sfp = checked(sfp + row.Sfp);
                if (cap == 0) slots.Remove(owned.Slot);
                else slots[owned.Slot] = owned with { Level = checked((byte)cap) };
            }
            var skills = slots.Values.OrderBy(s => s.Slot).ToArray();
            skills = ApplyGrants(character, skills, initial.Where(g =>
                catalog.Get(character.Job,g.Id).FindOwnedSlot(slots,checkExtensionBeforeGroup:true)==null));
            skills = ApplyGrants(character, skills, profession.GivenSkills(state.ExpertJobType).Select(id => (id, expertLevel)));
            if (sp > tree.Sp || sfp > tree.Sfp) refunds?.Add(new(index, rows));
            return sp == tree.Sp && sfp == tree.Sfp && tree.Skills.SequenceEqual(skills) ? tree : new(skills, sp, sfp);
        }
        var zero = Reconcile(0); var one = Reconcile(1);
        var active = state.SkillTreeIndex == 1 ? one : zero;
        var other = state.SkillTreeIndex == 1 ? zero : one;
        if (!ReferenceEquals(active.Skills, state.Skills) || state.InactiveSkillTree != other)
            state = state with { Skills = active.Skills, Sp = active.Sp, Sfp = active.Sfp, InactiveSkillTree = other };
        return ReconcileAwakening(character, state);
    }

    internal WorldState ActivateSkillStyle(LoadedCharacter owner, CharacterTemplate template)
    {
        var first = owner.State.GetSkillTree(0);
        return owner.State with { SkillTreeIndex = 0, Sp = first.Sp, Sfp = first.Sfp, Skills = first.Skills,
            InactiveSkillTree = InitialDungeonTree(owner,template) };
    }

    private static int RankCost(NativeSkillLearning rules,int freeLevel,int level,LocalCharacter character)
    {
        int spent = 0;
        for (int rank = freeLevel + 1; rank <= level; rank++)
        {
            int cost = rules.Cost(rank - 1,rank,character.FirstGrowType,character.SecondGrowType);
            if (cost < 0) break;
            spent = checked(spent + cost);
        }
        return spent;
    }

    internal WorldSkillTree RestoreLetheTree(LocalCharacter character,WorldState state,int index)
    {
        byte flag = index == 0 ? state.OneDayLetheState : state.OneDayLetheSecondState;
        var current = state.GetSkillTree(index);
        if (flag is not (1 or 2)) return current;
        var backup = (index == 0 ? state.OneDayLetheBackup : state.OneDayLetheSecondBackup)
            ?? throw new InvalidDataException($"遗忘契约恢复技能树 {index} 缺少状态 {flag} 的备份。");
        var fair=state.DungeonSkillData==null ? null : NativeFairSkillRules.For(_archive);
        var minimums = fair==null ? Mandatory(new(character,state)) : fair.FreeLevels(character);
        var catalog = NativeSkillCatalog.For(_archive);
        int sp = fair==null ? BaseSp(character.Level) : fair.Tree(new(character,state),_archive,true).Sp;
        int sfp = fair==null && character.Level>49 ? character.Level-49 : current.Sfp;
        // calcUsedSP returns before visiting any slot when get_give_skill has no fair job/growth row.
        if(minimums==null) return backup with {Sp=sp,Sfp=sfp};
        foreach (var owned in backup.Skills.OrderBy(s=>s.Slot))
        {
            // calcUsedSP stops at the first removed skill; master_new_skills still restores every saved slot.
            var skill=catalog.Find(character.Job,owned.Id);
            if(skill==null) break;
            var rules = skill.Learning;
            int spent = RankCost(rules,minimums.GetValueOrDefault(owned.Id),owned.Level,character);
            if (rules.Special) sfp = Math.Max(0,sfp-spent);
            else sp = Math.Max(0,sp-spent);
        }
        var restored = backup with { Sp=sp, Sfp=sfp };
        if (fair!=null || character.FirstGrowType == 0 && character.SecondGrowType == 0) return restored;
        var slots = backup.Skills.ToDictionary(skill => (int)skill.Slot);
        var occupied = slots.Keys.ToHashSet();
        foreach (var (id,level) in GrantedSkills(character,includeInitial:false))
        {
            var skill = catalog.Get(character.Job,id);
            if (level == 0 || skill.IsMastered(slots,1,checkExtensionBeforeGroup:true)) continue;
            int slot = skill.FindFreeSlot(character.Job,occupied);
            if (slot < 0) continue;
            slots.Add(slot,new WorldSkill((byte)slot,id,checked((byte)level)));
            occupied.Add(slot);
        }
        return slots.Count == backup.Skills.Length ? restored : restored with { Skills=slots.Values.OrderBy(s=>s.Slot).ToArray() };
    }

    private int BaseSp(int level) =>
        Enumerable.Range(1,level).Sum(rank => NativeCharacterInitialData.SpAtLevelUp(_archive,rank));

    internal WorldSkillTree InitialDungeonTree(LoadedCharacter owner, CharacterTemplate template)
    {
        var character = owner.Character;
        var groups = GetGroups(character.Job);
        var skills = LocalStore.StartingSkillSlots(template);
        int group = character.FirstGrowType + 1;
        for (int stage = 0; stage <= character.SecondGrowType; stage++)
            if (groups.TryGetValue((group, stage), out var entries))
                skills = ApplyGrants(character, skills, entries);
        if (character.SecondGrowType > 0 && groups.TryGetValue((group, 1), out var awakening))
            skills = ApplyGrants(character, skills, awakening, fixedAwakeningOnly: true);
        var profession = NativeExpertJobCatalog.For(_archive);
        int professionLevel = profession.Level(character.Level, owner.State.ExpertJobType, owner.State.ExpertJobExperience);
        var expertGrants = profession.GivenSkills(owner.State.ExpertJobType).Select(id => (id, professionLevel));
        skills = ApplyGrants(character, skills, expertGrants);
        int sp = BaseSp(character.Level);
        return new(skills,sp,Math.Max(0,character.Level-49));
    }

    internal WorldState SetProfession(LocalCharacter character, WorldState state, int type)
    {
        var expert = NativeExpertJobCatalog.For(_archive);
        WorldSkillTree Change(int index)
        {
            var tree = state.GetSkillTree(index);
            var skills = tree.Skills.Where(s => !expert.IsGivenSkill(state.ExpertJobType,s.Id)).ToArray();
            if (type != 0) skills = ApplyGrants(character,skills,expert.Grants(type));
            return tree with { Skills = skills };
        }
        var zero = Change(0); var one = Change(1);
        return state with { ExpertJobType = type, ExpertJobExperience = 0, LearnedRecipeSlots = [], DisjointGrade = 0, DisjointEndurance = expert.MachineEndurance(type),
            Skills = (state.SkillTreeIndex == 1 ? one : zero).Skills, InactiveSkillTree = state.SkillTreeIndex == 1 ? zero : one };
    }

    internal bool HasGrowthStage(byte job, int first, int second) =>
        GetGroups(job).ContainsKey((first + 1, second));

    internal WorldState ChangeGrowth(LocalCharacter character, CharacterTemplate template, WorldState state)
    {
        int stage = character.SecondGrowType;
        var grants = GetGroups(character.Job).GetValueOrDefault((character.FirstGrowType+1,stage),[]);
        WorldSkillTree Change(int index)
        {
            var tree = state.GetSkillTree(index);
            if (stage == 0)
            {
                int sp = Enumerable.Range(1,character.Level).Sum(level => NativeCharacterInitialData.SpAtLevelUp(_archive,level));
                tree = new(LocalStore.StartingSkillSlots(template),sp,Math.Max(0,character.Level-49));
            }
            var skills = ApplyGrants(character,tree.Skills,grants);
            return tree with { Skills = skills };
        }
        var zero = Change(0);
        var one = Change(1);
        var active = state.SkillTreeIndex == 1 ? one : zero;
        var updated = state with { Skills = active.Skills, Sp = active.Sp, Sfp = active.Sfp,
            InactiveSkillTree = state.SkillTreeIndex == 1 ? zero : one };
        if (stage == 0)
        {
            updated = NativeQuestCatalog.Load(_archive).ResetQuestPoints(updated) with
                { Stats = NativeCharacterInitialData.CharacterStatBytes(template,character.Level,character.FirstGrowType,0) };
        }
        return ReconcileAwakening(character,updated);
    }

    internal WorldSkill[] ApplyGrants(LocalCharacter character, WorldSkill[] original,
        IEnumerable<(byte Id, int Level)> grants, bool fixedAwakeningOnly = false)
    {
        var slots = original.ToDictionary(s=>(int)s.Slot);
        bool changed=false;
        var catalog = NativeSkillCatalog.For(_archive);
        foreach (var (id, minimum) in grants)
        {
            var definition = catalog.Find(character.Job, id);
            if (definition == null || (fixedAwakeningOnly && (!definition.Active || definition.Learning.FixedLevel == null))) continue;
            byte target = checked((byte)(fixedAwakeningOnly ? definition.Learning.FixedGiveLevel(character, minimum) : minimum));
            var owned = definition.FindOwnedSlot(slots,checkExtensionBeforeGroup:true);
            if ((owned?.Level ?? 0) == target) continue;
            if (owned != null)
            {
                if(target==0) slots.Remove(owned.Slot);
                else slots[owned.Slot]=owned with {Level=target};
                changed=true;
                continue;
            }
            int slot = definition.FindFreeSlot(character.Job, slots.Keys.ToHashSet());
            if (slot >= 0) {slots.Add(slot,new((byte)slot,id,target));changed=true;}
        }
        return changed ? slots.Values.OrderBy(s=>s.Slot).ToArray() : original;
    }
}
