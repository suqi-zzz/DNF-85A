using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record QuestTarget(int Job, int GrowType, int Awakening);
internal sealed record NativeQuestClearReward(int DungeonId, int Difficulty, int ItemId, int Attempts, int Threshold, int Reserved);
internal sealed record NativeQuestMonsterReward(int MonsterId, int EnemyType, int DungeonId, int Difficulty,
    int ItemId, int Attempts, int Rate, int Maximum);
internal sealed record NativeQuestRewardItem(int ItemId, int Count, int Job = 12, int GrowType = -1)
{
    internal bool Matches(LocalCharacter character) => Job == 12 || Job == character.Job
        && (GrowType == -1 || GrowType == character.FirstGrowType);
}
internal sealed record NativeQuestDefinition(int Id, string Resource, int Grade, int MinimumLevel, int MaximumLevel,
    bool Exposed, QuestTarget[] Targets, int[][] Prerequisites, int[] ExcludedQuests, string TriggerType,
    int TriggerSubtype, int[] Conditions, int[] GivenItems, int[] RewardData, int PvpRank, int QuestType,
    bool CannotGiveUp, bool RequiresExternalEligibility, byte Difficulty, int GoldMultiple, int QuestPoint, int QuestPiece,
    string RewardType, bool IgnoreLevelPenalty, bool Event, NativeQuestMail? Mail)
{
    internal int NpcIndex { get; init; }
    internal int[] AchievementCounts { get; init; } = [];
    internal NativeQuestMail? AchievementMail { get; init; }
    internal int? EquipmentSlotReward { get; init; }
    internal byte BelongToWinningPower { get; init; } = byte.MaxValue;
    internal bool HasUrgentException { get; init; }
    // Class-advance markers. A quest carrying any of these belongs to a growth
    // or awakening chain rather than to character introduction, and the values
    // come straight from the same script row as the rest of the definition.
    internal int JobChangeQuest { get; init; }
    internal int CreatureKind { get; init; }
    internal int CreatureLevel { get; init; }
    internal int RequiredExpertType { get; init; }
    internal int RequiredExpertLevel { get; init; } = -1;
    internal NativeExpertJobCatalog? ExpertJobs { get; init; }
    internal bool RequiresExpertJob => RequiredExpertType != 0 && RequiredExpertLevel != -1;
    internal bool IsClassAdvance => JobChangeQuest != 0 || CreatureKind != 0 || CreatureLevel != 0;
    internal NativeQuestRewardItem[] RewardItems { get; init; } = [];
    internal NativeQuestRewardItem[] SelectableRewards { get; init; } = [];
    internal NativeQuestRewardItem[] SelectableRewardsFor(LocalCharacter character)
        => SelectableRewards.Where(item => item.Matches(character)).ToArray();
    internal NativeQuestRewardItem[] ReplacementRewards { get; init; } = [];
    internal int[] ReplacementQuests { get; init; } = [];
    internal bool AnyReplacementQuest { get; init; }
    internal NativeQuestClearReward[] ClearRewards { get; init; } = [];
    internal NativeQuestMonsterReward[] MonsterRewards { get; init; } = [];
    internal NativeQuestMonsterReward[]? LightMonsterRewards { get; init; }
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
    internal bool ChecksOwnedItemIndex =>
        TriggerSubtype == -1 && (TriggerType is "[get item check index]" or "[get item]");
    internal bool ReportsPvpAction => TriggerType=="[pvp quest]" && TriggerSubtype is 1 or 2 or 3 or 6;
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
    private bool MatchesQuestJob(LocalCharacter character)
    {
        bool jobMatched = false;
        foreach (var target in Targets)
        {
            if (target.Job != NativeJobIds.AllTag && target.Job != character.Job) continue;
            jobMatched = true;
            if (target.GrowType == -1) return true;
            // Quest::check_possible passes -1 for the awakening argument of checkMatchedGrowType.
            if (JobChangeQuest != 1 && target.GrowType == character.FirstGrowType && target.Awakening == -1)
                return true;
        }
        return jobMatched && JobChangeQuest is 10 or 20;
    }
    private bool MeetsNativeConditions(LoadedCharacter loaded)
        => Exposed && QuestType is not (1 or 2) && !RequiresExternalEligibility && MeetsCharacterConditions(loaded);

    internal bool CanSendMail(LoadedCharacter loaded)
        => Mail != null && Grade != 1 && (uint)Id < loaded.State.ClearedQuests.Length
            && loaded.State.ClearedQuests[Id] == 0 && MeetsCharacterConditions(loaded);

    private bool MeetsCharacterConditions(LoadedCharacter loaded)
    {
        var character = loaded.Character; var state = loaded.State;
        bool Cleared(int id) => id > 0 && id < state.ClearedQuests.Length && state.ClearedQuests[id] == 1;
        return PvpRank <= character.PvpRecord.Grade
            && (!RequiresExpertJob || (RequiredExpertType == -1 || RequiredExpertType == state.ExpertJobType)
                && ExpertJobs!.Level(character.Level, state.ExpertJobType, state.ExpertJobExperience) >= RequiredExpertLevel)
            && character.Level >= MinimumLevel && character.Level <= MaximumLevel
            && MatchesQuestJob(character)
            && (Prerequisites.Length == 0 || Prerequisites.Any(group => group.All(Cleared)))
            && !ExcludedQuests.Any(id => id >= state.ClearedQuests.Length || Cleared(id));
    }
}

internal sealed class NativeQuestCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeQuestCatalog> Catalogs = new();
    private readonly IReadOnlyDictionary<int, NativeQuestDefinition> _quests;
    private readonly NativeQuestDefinition[] _offers;
    private readonly NativeQuestDefinition[] _urgent;
    private readonly NativeQuestDefinition[] _daily;
    internal IReadOnlyList<NativeQuestDefinition> LevelMailQuests { get; }

    private NativeQuestCatalog(IReadOnlyDictionary<int, NativeQuestDefinition> quests,
        NativeQuestDefinition[] loadOrder)
    {
        _quests = quests;
        // NPC order is shared by every selector, including NPCs first seen in a different grade.
        var byNpc = loadOrder.Where(q => q.NpcIndex != 0).GroupBy(q => q.NpcIndex);
        var byGrade = byNpc.SelectMany(group => group).ToLookup(q => q.Grade);
        int[] selectorGrades = [0, 5, 4, 3, 1, 2, 6];
        // NOTI21 uses U16 and CMD31/32 address the 30000-byte clear record. Do not alias 90001 to 24465.
        var offers=selectorGrades.SelectMany(grade=>byGrade[grade]).ToArray();
        foreach(var unsupported in offers.Where(q=>q.Id is <=0 or >=30000))
            Console.Error.WriteLine($"QUEST_OFFER unsupported id={unsupported.Id} expected=1..29999 resource={unsupported.Resource}");
        _offers = offers.Where(q=>q.Id is >0 and <30000).ToArray();
        _urgent = byGrade[8].ToArray();
        _daily = byGrade[3].ToArray();
        LevelMailQuests = loadOrder.Where(q => q.Mail is { Timing: 0 }).ToArray();
        // 0x859CCE0 distinguishes clear cube fragments (3037) from other material consumption.
        ClearCubeTitle=loadOrder.SingleOrDefault(q=>q is {Grade:7,TriggerType:"[use item]",Conditions:[1,3037,1]});
        if(ClearCubeTitle is {AchievementCounts:not [>0 and <=ushort.MaxValue]} invalid)
            throw new InvalidDataException($"无色晶块称号计数无效：{invalid.Resource}");
    }
    internal NativeQuestDefinition? ClearCubeTitle {get;}
    internal IReadOnlyDictionary<int, NativeQuestDefinition> Quests => _quests;
    internal NativeQuestDefinition? Find(int id) => _quests.GetValueOrDefault(id);
    internal WorldState ResetQuestPoints(WorldState state)
    {
        var completed = Quests.Values.Where(q => q.Grade == 0 && q.NpcIndex != 0
            && (uint)q.Id < state.ClearedQuests.Length && state.ClearedQuests[q.Id] == 1).ToArray();
        return state with { QuestShopPurchases = [], QuestPoints = completed.Sum(q => Math.Max(0,q.QuestPoint)),
            QuestPieces = completed.Sum(q => Math.Max(0,q.QuestPiece)) };
    }
    internal byte[] ResetDailyCompletions(byte[] completion)
    {
        byte[] result = completion;
        foreach (var quest in _daily)
        {
            if ((uint)quest.Id >= completion.Length || completion[quest.Id] == 0)
                continue;
            if (ReferenceEquals(result, completion)) result = (byte[])completion.Clone();
            result[quest.Id] = 0;
        }
        return result;
    }
    internal NativeQuestDefinition? WaitingUrgentQuest(WorldState state) =>
        state.UrgentQuestIndex is int id && Find(id) is { Grade: 8 } urgent ? urgent : null;
    internal IReadOnlyList<NativeQuestDefinition> Available(LoadedCharacter loaded) =>
        _offers.Where(quest => quest.CanAppearInNpcList(loaded, selectorRepeatsCleared: quest.Grade == 4)).ToArray();

    internal LoadedCharacter CompleteJumpingQuests(LoadedCharacter owner)
    {
        // Arad jumping uses the character job and strict lower level, not the enhanced voucher's NPC list.
        var state=owner.State;
        var flags=(byte[])state.ClearedQuests.Clone();
        int points=state.QuestPoints,pieces=state.QuestPieces;
        foreach(var quest in _offers)
        {
            if(quest.Grade!=0 || quest.MinimumLevel>=owner.Character.Level || quest.Id is >=3588 and <=3592 ||
                flags[quest.Id]!=0 || !quest.Targets.Any(t=>t.Job==NativeJobIds.AllTag || t.Job==owner.Character.Job)) continue;
            flags[quest.Id]=1;
            points=checked(points+Math.Max(0,quest.QuestPoint));
            pieces=checked(pieces+Math.Max(0,quest.QuestPiece));
        }
        return ResetUrgentQuestWaitingList(owner with {State=state with {ClearedQuests=flags,
            ActiveQuests=state.ActiveQuests.Where(q=>flags[q.QuestId]==0).ToArray(),QuestPoints=points,QuestPieces=pieces}});
    }

    internal LoadedCharacter CompleteTicketQuests(LoadedCharacter before,LoadedCharacter upgraded,
        LevelTicketQuests mode,NativeQuestRewardRules rewards)
    {
        bool jump=mode==LevelTicketQuests.EpicThroughTarget;
        int level=jump ? upgraded.Character.Level : before.Character.Level;
        var state=upgraded.State;
        var flags=(byte[])state.ClearedQuests.Clone();
        var eligible=before with {Character=before.Character with {Level=(byte)level},State=before.State with {ClearedQuests=flags}};
        int money=state.Money,points=state.QuestPoints;
        int capacity=rewards.MoneyLimit(upgraded.Character.Level);
        // Re-evaluate after each pass: PVF order need not put prerequisites first.
        var candidates=_offers.Where(q=>(q.Grade==0 || !jump && q.Grade==5) && !q.Event && !q.IsClassAdvance &&
            q.RewardType=="[item]" && q.MinimumLevel<=level && flags[q.Id]==0).ToArray();
        bool changed;
        do
        {
            changed=false;
            foreach(var quest in candidates)
            {
                if(flags[quest.Id]!=0 || !quest.CanAppearInNpcList(eligible,false)) continue;
                if(quest.RewardsFor(eligible).Any(r=>r.ItemId==0))
                {
                    int gold=rewards.Calculate(quest,level,state.HelpControlRatio).Gold;
                    money+=Math.Min(gold,Math.Max(0,capacity-money));
                }
                points=checked(points+Math.Max(0,quest.QuestPoint));
                flags[quest.Id]=1;
                changed=true;
            }
        } while(changed);
        return ResetUrgentQuestWaitingList(upgraded with {State=state with {
            Money=money,QuestPoints=points,ClearedQuests=flags,
            ActiveQuests=state.ActiveQuests.Where(q=>flags[q.QuestId]==0).ToArray()
        }});
    }

    internal IReadOnlyList<NativeQuestDefinition> UrgentCandidates(LoadedCharacter loaded) =>
        _urgent.Where(quest => quest.CanAppearAsUrgent(loaded)).ToArray();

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
    internal void ValidateMonsterRewards(NativeItemCatalog items, bool lightRealm)
    {
        foreach (var quest in _quests.Values)
        {
            var rewards = lightRealm ? quest.LightMonsterRewards ?? quest.MonsterRewards : quest.MonsterRewards;
            foreach (var reward in rewards)
                if (items.Get(reward.ItemId).StackableType != "[quest]")
                    throw new InvalidDataException($"任务击杀奖励须为任务物品：{quest.Resource} {reward.ItemId}");
        }
    }
    private static NativeQuestCatalog LoadCore(NativePvfArchive archive)
    {
        static int Job(string value) => NativeJobIds.FromTag(value);
        bool lightRealm = NativePvfResources.ReadServerParameters(archive).LightGroups.Contains(ChannelCatalog.ActiveServerGroup);
        var index = NativeCharacterInitialData.Index(archive, "n_quest/quest.lst");
        var quests = new Dictionary<int, NativeQuestDefinition>();
        var loadOrder = new List<NativeQuestDefinition>(index.Count);
        foreach (var (id, relative) in index)
        {
            string resource = ("n_quest/" + relative).Replace('\\', '/');
            var tokens = archive.Tokens(resource);
            var blocks = new Dictionary<string, List<ScriptToken[]>>();
            NativeQuestMonsterReward[] monsterRewards = [];
            NativeQuestMonsterReward[]? lightMonsterRewards = null;
            for (int at = 0; at < tokens.Count; at++)
            {
                if (tokens[at].Type != 5 || tokens[at].Text is not { } tag) continue;
                int end = at + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
                if (!blocks.TryGetValue(tag, out var rows)) blocks.Add(tag, rows = []);
                var fields = tokens.Skip(at + 1).Take(end - at - 1).ToArray();
                rows.Add(fields); at = end - 1;
                if (tag is "[monster reward item]" or "[enemy reward item]" or "[light monster reward item]" or "[light enemy reward item]")
                {
                    bool enemy = tag.Contains("enemy", StringComparison.Ordinal);
                    int width = enemy ? 8 : 7;
                    if (fields.Length % width != 0) throw new InvalidDataException($"任务击杀物品记录截断：{resource} {tag}");
                    var rewards = new NativeQuestMonsterReward[fields.Length / width];
                    for (int row = 0, pos = 0; row < rewards.Length; row++)
                    {
                        int Next() => fields[pos++].ScanInt(tag);
                        var reward = new NativeQuestMonsterReward(Next(), enemy ? Next() : 1, Next(), Next(),
                            Next(), Next(), Next(), Next());
                        rewards[row] = reward;
                    }
                    if (tag.StartsWith("[light ", StringComparison.Ordinal)) lightMonsterRewards = rewards;
                    else monsterRewards = rewards;
                }
            }
            ScriptToken[] Row(string tag) => blocks.TryGetValue(tag, out var rows) ? rows[^1] : [];
            int ReadNumber(ScriptToken token) => token.Type switch
            {
                2 => token.Integer,
                4 when (double)token.Float is >= int.MinValue and <= int.MaxValue => (int)token.Float,
                _ => throw new InvalidDataException($"任务数值无效：{resource}")
            };
            int Int(string tag, int fallback) => Row(tag) is [var first, ..] ? ReadNumber(first) : fallback;
            string Text(string tag, string fallback) => Row(tag).FirstOrDefault(token => token.Type == 7)?.Text ?? fallback;
            byte difficultyKey = 0;
            if (blocks.TryGetValue("[difficulty]", out var difficultyRows))
                foreach (var row in difficultyRows)
                {
                    if (row.Length == 0) continue;
                    int difficultyAt = 0;
                    byte key = NativeScriptStrings.ReadFirstByte(archive, row, ref difficultyAt, resource);
                    if (key != 0) difficultyKey = key is >= (byte)'a' and <= (byte)'z' ? (byte)(key - 32) : key;
                }
            int[] NumberList(ScriptToken[] row) =>
                row.TakeWhile(token => token.Type is 2 or 4).Select(ReadNumber).ToArray();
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
                    if (at >= row.Length) throw new InvalidDataException($"任务奖励整数记录截断：{relative}");
                    return ReadNumber(row[at++]);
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
            var targets = new List<QuestTarget>();
            foreach (var targetRow in blocks.GetValueOrDefault("[target character]", []))
            {
                if (targetRow.Length % 3 != 0) throw new InvalidDataException($"任务职业记录截断：{relative}");
                for (int at = 0; at < targetRow.Length; at += 3)
                {
                    if (targetRow[at].Type != 7)
                        throw new InvalidDataException($"任务职业记录类型错误：{relative}");
                    targets.Add(new(Job(targetRow[at].Text!), ReadNumber(targetRow[at + 1]), ReadNumber(targetRow[at + 2])));
                }
            }
            var singleTarget = new QuestTarget(Job(Text("[job]", "[all]")), Int("[grow type]", -1), Int("[awakening type]", -1));
            if ((targets.Count == 0 || singleTarget.Job != NativeJobIds.AllTag || singleTarget.GrowType != -1)
                && !targets.Contains(singleTarget)) targets.Add(singleTarget);
            string RealmTag(string standard, string light) => lightRealm && blocks.ContainsKey(light) ? light : standard;
            var levels = Row(RealmTag("[level]", "[light level]")).Take(2).Select(ReadNumber).ToArray();
            if (levels.Length != 0 && levels.Length != 2) throw new InvalidDataException($"任务等级范围截断：{relative}");
            var prerequisites = blocks.GetValueOrDefault("[pre required quest]", []).Select(NumberList)
                .Where(row => row.Length != 0).ToArray();
            string rewardType = Text("[reward type]", "[item]");
            NativeQuestRewardItem[] basicRewards = [], selectableRewards = [], replacements = [];
            int[] replacementQuests = []; bool anyReplacement = false;
            var clearRows = Row("[clear reward item]"); var clearRewards = new List<NativeQuestClearReward>();
            if (clearRows.Length % 6 != 0 || clearRows.Any(token => token.Type is not (2 or 4)))
                throw new InvalidDataException($"任务通关物品的六列记录截断或类型无效：{relative}");
            for (int at = 0; at < clearRows.Length; at += 6)
                clearRewards.Add(new(ReadNumber(clearRows[at]), ReadNumber(clearRows[at + 1]),
                    ReadNumber(clearRows[at + 2]), ReadNumber(clearRows[at + 3]),
                    ReadNumber(clearRows[at + 4]), ReadNumber(clearRows[at + 5])));
            if (rewardType is "[item]" or "[event creature evolution]")
            {
                basicRewards = RewardItems(Row("[reward int data]"));
                selectableRewards = RewardItems(Row("[reward selection int data]"));
                var collision = Row("[collision reward int data]");
                if (collision.Length != 0)
                {
                    int sentinel = Array.FindIndex(collision, token => token.Type is 2 or 4 && ReadNumber(token) == -1);
                    if (sentinel < 0 || sentinel + 1 >= collision.Length || collision[sentinel + 1].Type != 7
                        || collision[sentinel + 1].Text is not ("[and]" or "[or]")
                        || collision.Take(sentinel).Any(token => token.Type is not (2 or 4)
                            || ReadNumber(token) is <= 0 or >= 30000))
                        throw new InvalidDataException($"任务条件奖励记录无效：{relative}");
                    replacementQuests = collision.Take(sentinel).Select(ReadNumber).ToArray();
                    anyReplacement = collision[sentinel + 1].Text == "[or]";
                    replacements = RewardItems(collision.Skip(sentinel + 2).ToArray());
                }
            }
            var expert = Row("[expertjob level]").Take(2).Select(ReadNumber).ToArray();
            if (expert.Length is not (0 or 2))
                throw new InvalidDataException($"任务副职业条件需要类型和等级：{relative}");
            var definition = new NativeQuestDefinition(id, resource, grade,
                levels.Length == 0 ? 0 : levels[0], levels.Length == 0 ? 0 : levels[1],
                Int(RealmTag("[exposed by npc]", "[light exposed by npc]"), 1) == 1, targets.ToArray(), prerequisites, NumberList(Row("[collision quest]")),
                Text("[type]", "[seeking]"), Int("[sub type]", 0), NumberList(Row(RealmTag("[int data]", "[light int data]"))), NumberList(Row("[depend give item]")),
                Row("[reward int data]").Where(token => token.Type is 2 or 4).Select(ReadNumber).ToArray(), Int("[PVP RANK]", 0), Int("[quest type]", 3), Int("[cant giveup]", 0) != 0,
                grade == 1 || blocks.ContainsKey("[schedule]"),
                difficultyKey, Int("[gold multiple]", 100), Int("[quest point]", 0), Int("[quest piece]", 0),
                rewardType, Int("[ignore quest level 4 exp]", 0) != 0, Int("[event]", 0) == 1,
                NativeQuestMail.Read(archive, resource, unchecked((sbyte)Int("[mail time]", -1)), Row))
            {
                NpcIndex = Int("[npc index]", 0),
                EquipmentSlotReward = rewardType == "[slot expansion]" ? Int("[reward int data]", 0) : null,
                AchievementCounts = grade == 7 ? NumberList(Row("[check count]")) : [],
                AchievementMail = grade == 7 ? NativeAchievement.ReadMail(archive,resource,Row("[send postal]")) : null,
                RequiredExpertType = expert.Length == 0 ? 0 : expert[0],
                RequiredExpertLevel = expert.Length == 0 ? -1 : expert[1],
                ExpertJobs = expert.Length == 0 ? null : NativeExpertJobCatalog.For(archive),
                BelongToWinningPower = unchecked((byte)Int("[belong to winning power]", byte.MaxValue)),
                HasUrgentException = HasUrgentException(),
                RewardItems = basicRewards, SelectableRewards = selectableRewards, ReplacementRewards = replacements,
                ReplacementQuests = replacementQuests, AnyReplacementQuest = anyReplacement, ClearRewards = clearRewards.ToArray(),
                JobChangeQuest = Int("[job change quest]", 0), CreatureKind = Int("[creature kind]", 0),
                MonsterRewards = monsterRewards, LightMonsterRewards = lightMonsterRewards,
                CreatureLevel = Int("[creature level]", 0)
            };
            quests.Add(id, definition);
            loadOrder.Add(definition);
        }
        return new(quests, loadOrder.ToArray());
    }
}
