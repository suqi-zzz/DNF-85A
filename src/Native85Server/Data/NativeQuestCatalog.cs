using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record QuestTarget(int Job, int GrowType, int Awakening);
internal sealed record NativeQuestClearReward(int DungeonId, int Difficulty, int ItemId, int Attempts, int Threshold, int Reserved);
internal sealed record NativeQuestRewardItem(int ItemId, int Count, int Job = 12, int GrowType = -1)
{
    internal bool Matches(LocalCharacter character) => Job == 12 || Job == character.Job
        && (GrowType == -1 || GrowType == character.FirstGrowType);
}
internal sealed record NativeQuestDefinition(int Id, string Resource, int Grade, int MinimumLevel, int MaximumLevel,
    bool Exposed, QuestTarget[] Targets, int[][] Prerequisites, int[] ExcludedQuests, string TriggerType,
    int TriggerSubtype, int[] Conditions, int[] GivenItems, int[] RewardData, int PvpRank, int QuestType,
    bool CannotGiveUp, bool RequiresExternalEligibility, string Difficulty, int GoldMultiple, int QuestPoint, int QuestPiece,
    string RewardType, bool IgnoreLevelPenalty, bool Event, bool HasComplexReward)
{
    internal int NpcIndex { get; init; }
    internal byte BelongToWinningPower { get; init; } = byte.MaxValue;
    internal bool HasUrgentException { get; init; }
    // Class-advance markers. A quest carrying any of these belongs to a growth
    // or awakening chain rather than to character introduction, and the values
    // come straight from the same script row as the rest of the definition.
    internal int JobChangeQuest { get; init; }
    internal int CreatureKind { get; init; }
    internal int CreatureLevel { get; init; }
    internal bool IsClassAdvance => JobChangeQuest != 0 || CreatureKind != 0 || CreatureLevel != 0;
    internal NativeQuestRewardItem[] RewardItems { get; init; } = [];
    internal NativeQuestRewardItem[] SelectableRewards { get; init; } = [];
    internal NativeQuestRewardItem[] SelectableRewardsFor(LocalCharacter character)
        => SelectableRewards.Where(item => item.Matches(character)).ToArray();
    internal NativeQuestRewardItem[] ReplacementRewards { get; init; } = [];
    internal int[] ReplacementQuests { get; init; } = [];
    internal bool AnyReplacementQuest { get; init; }
    internal NativeQuestClearReward[] ClearRewards { get; init; } = [];
    internal bool HasClearReward(int dungeonId, int difficulty) => ClearRewards.Any(reward => reward.DungeonId == dungeonId
        && (reward.Difficulty == -1 || reward.Difficulty == difficulty));
    internal IReadOnlyList<NativeQuestRewardItem> RewardsFor(LoadedCharacter loaded)
    {
        bool Completed(int id) => id is > 0 and < 30000 && loaded.State.ClearedQuests[id] == 1;
        bool replace = ReplacementQuests.Length != 0
            && (AnyReplacementQuest ? ReplacementQuests.Any(Completed) : ReplacementQuests.All(Completed));
        return (replace ? ReplacementRewards : RewardItems).Where(item => item.Matches(loaded.Character)).ToArray();
    }
    internal bool Repeatable => Grade is 4 or 8;
    internal int InitialTrigger()
    {
        if (TriggerType is "[hunt monster]" or "[hunt enemy]")
        {
            int width = TriggerType == "[hunt enemy]" || (Conditions.FirstOrDefault() == -2) ? 5 : 4;
            if (Conditions.Length == 0 || Conditions.Length % width != 0) throw new InvalidDataException($"任务狩猎记录截断：{Id}");
            int result = 0;
            for (int row = 0; row < Math.Min(3, Conditions.Length / width); row++)
            {
                int count = Conditions[row * width + width - 1];
                if (count is < 0 or > 511) throw new InvalidDataException($"任务触发计数超出原生九位范围：{Id}");
                result |= count << (9 * row);
            }
            return result;
        }
        if (TriggerType == "[seek n meet npc]") return 1 | (1 << 9);
        if (TriggerType == "[condition under clear]" && TriggerSubtype == 6 && Conditions.Length == 3 && Conditions[2] > 0)
            return Conditions[2];
        return 1;
    }
    internal bool CanAccept(LoadedCharacter loaded)
    {
        if (QuestType is 1 or 2) return false; // Revenge-dungeon and schedule owners are not available in this runtime.
        if (Id == 1016) return true; // Native checkAcceptableQuest's opening-quest exception.
        var character = loaded.Character; var state = loaded.State;
        bool Cleared(int id) => id > 0 && id < state.ClearedQuests.Length && state.ClearedQuests[id] == 1;
        return MeetsNativeConditions(loaded)
            && (Repeatable || !Cleared(Id));
    }
    internal bool CanAppearInNpcList(LoadedCharacter loaded, bool selectorRepeatsCleared)
    {
        var state = loaded.State;
        bool Cleared(int id) => id > 0 && id < state.ClearedQuests.Length && state.ClearedQuests[id] == 1;
        return Grade is >= 0 and <= 6 && MeetsNativeConditions(loaded)
            && (selectorRepeatsCleared || !Cleared(Id));
    }
    internal bool CanAppearAsUrgent(LoadedCharacter loaded)
        => Grade == 8 && BelongToWinningPower == byte.MaxValue && MeetsNativeConditions(loaded);
    internal bool IsEpicBlockerForUrgent(LoadedCharacter loaded)
        => Grade == 0 && !HasUrgentException && MinimumLevel + 12 > loaded.Character.Level
            && CanAppearInNpcList(loaded, selectorRepeatsCleared: false);
    private bool MeetsNativeConditions(LoadedCharacter loaded)
    {
        var character = loaded.Character; var state = loaded.State;
        bool Cleared(int id) => id > 0 && id < state.ClearedQuests.Length && state.ClearedQuests[id] == 1;
        return Exposed && QuestType is not (1 or 2) && !RequiresExternalEligibility && PvpRank <= 0
            && character.Level >= MinimumLevel && character.Level <= MaximumLevel
            && Targets.Any(target => (target.Job == 12 || target.Job == character.Job)
                && (target.GrowType == -1 || target.GrowType == character.FirstGrowType)
                && (target.Awakening == -1 || target.Awakening == character.SecondGrowType))
            && (Prerequisites.Length == 0 || Prerequisites.Any(group => group.All(Cleared)))
            && !ExcludedQuests.Any(Cleared);
    }
}

internal sealed class NativeQuestCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeQuestCatalog> Catalogs = new();
    private readonly IReadOnlyDictionary<int, NativeQuestDefinition> _quests;
    private readonly NativeQuestDefinition[] _loadOrder;
    private NativeQuestCatalog(IReadOnlyDictionary<int, NativeQuestDefinition> quests,
        NativeQuestDefinition[] loadOrder)
    { _quests = quests; _loadOrder = loadOrder; }
    internal IReadOnlyDictionary<int, NativeQuestDefinition> Quests => _quests;
    internal NativeQuestDefinition? Find(int id) => _quests.GetValueOrDefault(id);
    internal NativeQuestDefinition? WaitingUrgentQuest(WorldState state) =>
        state.UrgentQuestIndex is int id && Find(id) is { Grade: 8 } urgent ? urgent : null;
    internal IReadOnlyList<NativeQuestDefinition> Available(LoadedCharacter loaded)
    {
        // QuestList::select_quest walks each distinct NPC index, then the
        // source selector order 0,1,2,7,3,4,5 (grade mapping 0,5,4,3,1,2,6).
        int[] selectorGrades = [0, 5, 4, 3, 1, 2, 6];
        // QuestList::insert_NPC skips zero, but preserves negative sentinel
        // values from imported PVF rows like any other nonzero NPC key.
        var npcOrder = _loadOrder.Select(quest => quest.NpcIndex).Where(npc => npc != 0).Distinct().ToArray();
        var result = new List<NativeQuestDefinition>();
        foreach (int npc in npcOrder)
        foreach (int grade in selectorGrades)
        foreach (var quest in _loadOrder)
        {
            if (quest.NpcIndex != npc || quest.Grade != grade) continue;
            // Native selector 2 (grade4) and selector7 (grade3) explicitly
            // request repeatable_quest=true. Daily training grade1 is gated
            // by a date-randomized TrainingQuestScript owner not implemented
            // in this server, so keep it out until that PVF owner is loaded.
            bool selectorRepeatsCleared = grade is 3 or 4;
            if (quest.CanAppearInNpcList(loaded, selectorRepeatsCleared))
                result.Add(quest);
        }
        return result;
    }

    internal IReadOnlyList<NativeQuestDefinition> UrgentCandidates(LoadedCharacter loaded)
    {
        var npcOrder = _loadOrder.Select(quest => quest.NpcIndex).Where(npc => npc != 0).Distinct().ToArray();
        var result = new List<NativeQuestDefinition>();
        foreach (int npc in npcOrder)
        foreach (var quest in _loadOrder)
            if (quest.NpcIndex == npc && quest.CanAppearAsUrgent(loaded)) result.Add(quest);
        return result;
    }

    internal LoadedCharacter ResetUrgentQuestWaitingList(LoadedCharacter loaded)
    {
        if (loaded.State.UrgentQuestIndex == null) return loaded;
        LoadedCharacter ClearIndex() => loaded with { State = loaded.State with { UrgentQuestIndex = null } };
        var urgent = WaitingUrgentQuest(loaded.State);
        if (urgent == null) return ClearIndex();
        if (loaded.State.ActiveQuests.Any(active => Find(active.QuestId)?.Grade == 8)) return loaded;
        if (Available(loaded).Any(quest => quest.IsEpicBlockerForUrgent(loaded))) return ClearIndex();
        int maximumLevel = Math.Min(urgent.MaximumLevel, 85);
        return loaded.Character.Level + 1 > maximumLevel ? ClearIndex() : loaded;
    }

    internal static NativeQuestCatalog Load(NativePvfArchive archive) => Catalogs.GetValue(archive, LoadCore);
    private static NativeQuestCatalog LoadCore(NativePvfArchive archive)
    {
        static int Job(string value) => NativeJobIds.FromTag(value);
        var index = NativeCharacterInitialData.Index(archive, "n_quest/quest.lst");
        var quests = new Dictionary<int, NativeQuestDefinition>();
        var loadOrder = new List<NativeQuestDefinition>(index.Count);
        foreach (var (id, relative) in index)
        {
            string resource = ("n_quest/" + relative).Replace('\\', '/');
            var tokens = archive.Tokens(resource);
            var blocks = new Dictionary<string, List<ScriptToken[]>>();
            for (int at = 0; at < tokens.Count; at++)
            {
                if (tokens[at].Type != 5 || tokens[at].Text is not { } tag) continue;
                int end = at + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
                if (!blocks.TryGetValue(tag, out var rows)) blocks.Add(tag, rows = []);
                rows.Add(tokens.Skip(at + 1).Take(end - at - 1).ToArray()); at = end - 1;
            }
            ScriptToken[] Row(string tag) => blocks.TryGetValue(tag, out var rows) ? rows[^1] : [];
            int Int(string tag, int fallback) => Row(tag).FirstOrDefault(token => token.Type == 2)?.Integer ?? fallback;
            string Text(string tag, string fallback) => Row(tag).FirstOrDefault(token => token.Type == 7)?.Text ?? fallback;
            int[] Ints(string tag) => Row(tag).Where(token => token.Type == 2).Select(token => token.Integer).ToArray();
            bool HasUrgentException()
            {
                for (int at = 0; at < tokens.Count; at++)
                {
                    if (tokens[at].Type != 5 || tokens[at].Text != "[exception quest]") continue;
                    for (int index = at + 1; index < tokens.Count; index++)
                    {
                        if (tokens[index].Type == 5 && tokens[index].Text == "[/exception quest]") break;
                        if (tokens[index].Type == 5 && tokens[index].Text == "[urgent]") return true;
                    }
                }
                return false;
            }
            NativeQuestRewardItem[] RewardItems(ScriptToken[] row)
            {
                var rewards = new List<NativeQuestRewardItem>();
                int at = 0;
                int ReadInt()
                {
                    if (at >= row.Length || row[at].Type != 2) throw new InvalidDataException($"任务奖励整数记录截断：{relative}");
                    return row[at++].Integer;
                }
                while (at < row.Length)
                {
                    int item = ReadInt(), job = 12, grow = -1;
                    if (at < row.Length && row[at].Type == 7)
                    {
                        string marker = row[at++].Text!;
                        if (marker == "[job]") { job = ReadInt(); grow = ReadInt(); }
                    }
                    int count = ReadInt();
                    if (item < 0 || count < 0 || job is < 0 or > 12) throw new InvalidDataException($"任务奖励物品/数量/职业无效：{relative}");
                    rewards.Add(new(item, count, job, grow));
                }
                return rewards.ToArray();
            }
            int grade = Text("[grade]", "[normaly repeat]") switch
            {
                "[epic]" => 0, "[training]" => 1, "[achievement]" => 2,
                "[daily]" or "[daily random]" or "[special daily]" => 3,
                "[normaly repeat]" => 4, "[common unique]" => 5, "[special]" => 6,
                "[title]" => 7, "[urgent]" => 8,
                _ => throw new InvalidDataException($"原生任务品级未知：{relative}")
            };
            var targets = new List<QuestTarget>(); var targetRow = Row("[target character]");
            if (targetRow.Length != 0)
            {
                if (targetRow.Length % 3 != 0) throw new InvalidDataException($"任务职业记录截断：{relative}");
                for (int at = 0; at < targetRow.Length; at += 3)
                {
                    if (targetRow[at].Type != 7 || targetRow[at + 1].Type != 2 || targetRow[at + 2].Type != 2)
                        throw new InvalidDataException($"任务职业记录类型错误：{relative}");
                    targets.Add(new(Job(targetRow[at].Text!), targetRow[at + 1].Integer, targetRow[at + 2].Integer));
                }
            }
            else targets.Add(new(Job(Text("[job]", "[all]")), Int("[grow type]", -1), Int("[awakening type]", -1)));
            var levels = Ints("[level]");
            if (levels.Length != 0 && levels.Length != 2) throw new InvalidDataException($"任务等级范围截断：{relative}");
            var prerequisites = blocks.GetValueOrDefault("[pre required quest]", []).Select(row =>
                row.Where(token => token.Type == 2).Select(token => token.Integer).ToArray()).Where(row => row.Length != 0).ToArray();
            string rewardType = Text("[reward type]", "[item]");
            NativeQuestRewardItem[] basicRewards = [], selectableRewards = [], replacements = [];
            int[] replacementQuests = []; bool anyReplacement = false;
            var clearRows = Row("[clear reward item]"); var clearRewards = new List<NativeQuestClearReward>();
            if (clearRows.Length % 6 != 0 || clearRows.Any(token => token.Type != 2))
                throw new InvalidDataException($"任务通关物品的六列记录截断或类型无效：{relative}");
            for (int at = 0; at < clearRows.Length; at += 6)
                clearRewards.Add(new(clearRows[at].Integer, clearRows[at + 1].Integer, clearRows[at + 2].Integer,
                    clearRows[at + 3].Integer, clearRows[at + 4].Integer, clearRows[at + 5].Integer));
            if (rewardType is "[item]" or "[event creature evolution]")
            {
                basicRewards = RewardItems(Row("[reward int data]"));
                selectableRewards = RewardItems(Row("[reward selection int data]"));
                var collision = Row("[collision reward int data]");
                if (collision.Length != 0)
                {
                    int sentinel = Array.FindIndex(collision, token => token.Type == 2 && token.Integer == -1);
                    if (sentinel < 0 || sentinel + 1 >= collision.Length || collision[sentinel + 1].Type != 7
                        || collision[sentinel + 1].Text is not ("[and]" or "[or]")
                        || collision.Take(sentinel).Any(token => token.Type != 2 || token.Integer is <= 0 or >= 30000))
                        throw new InvalidDataException($"任务条件奖励记录无效：{relative}");
                    replacementQuests = collision.Take(sentinel).Select(token => token.Integer).ToArray();
                    anyReplacement = collision[sentinel + 1].Text == "[or]";
                    replacements = RewardItems(collision.Skip(sentinel + 2).ToArray());
                }
            }
            var definition = new NativeQuestDefinition(id, resource, grade,
                levels.Length == 0 ? 0 : levels[0], levels.Length == 0 ? 0 : levels[1],
                Int("[exposed by npc]", 1) == 1, targets.ToArray(), prerequisites, Ints("[collision quest]"),
                Text("[type]", "[seeking]"), Int("[sub type]", 0), Ints("[int data]"), Ints("[depend give item]"),
                Ints("[reward int data]"), Int("[PVP RANK]", 0), Int("[quest type]", 3), Int("[cant giveup]", 0) != 0,
                grade == 1 || blocks.ContainsKey("[schedule]") || Ints("[expertjob level]").FirstOrDefault() != 0,
                Text("[difficulty]", ""), Int("[gold multiple]", 100), Int("[quest point]", 0), Int("[quest piece]", 0),
                rewardType, Int("[ignore quest level 4 exp]", 0) != 0, Int("[event]", 0) == 1,
                blocks.ContainsKey("[light reward int data]") || Int("[mail time]", 0) != 0)
            {
                NpcIndex = Int("[npc index]", 0),
                BelongToWinningPower = unchecked((byte)Int("[belong to winning power]", byte.MaxValue)),
                HasUrgentException = HasUrgentException(),
                RewardItems = basicRewards, SelectableRewards = selectableRewards, ReplacementRewards = replacements,
                ReplacementQuests = replacementQuests, AnyReplacementQuest = anyReplacement, ClearRewards = clearRewards.ToArray(),
                JobChangeQuest = Int("[job change quest]", 0), CreatureKind = Int("[creature kind]", 0),
                CreatureLevel = Int("[creature level]", 0)
            };
            quests.Add(id, definition);
            loadOrder.Add(definition);
        }
        return new(quests, loadOrder.ToArray());
    }
}
