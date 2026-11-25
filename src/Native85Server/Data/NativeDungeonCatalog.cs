using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeDungeonClearCondition(string Kind, int Target, int Count);
internal sealed record NativeDungeonItemRate(int ItemId, int Rate);
internal sealed record NativeDungeonAssignedObjectItems(int DungeonLevel,
    IReadOnlyList<NativeDungeonItemRate> Items);
internal sealed record NativeDungeonMaze(int Index, int Width, int Height,
    IReadOnlyDictionary<(int X, int Y), int> Grids,
    IReadOnlyList<(int X, int Y)> Starts, IReadOnlyList<(int X, int Y)> Bosses,
    IReadOnlyDictionary<(int X, int Y), int[]> Maps,
    IReadOnlyDictionary<(int X, int Y), int[]> BossMaps,
    IReadOnlyDictionary<(int X, int Y), int[]> LayeredMaps,
    int QuestType, int QuestId, int QuestMinimumDifficulty, int SealMap, int SealX, int SealY,
    IReadOnlyList<NativeDungeonClearCondition> ClearConditions)
{
    internal void RequireCoordinateLayout()
    {
        if (Width is < 1 or > 255 || Height is < 1 or > 255 || Grids.Count != checked(Width * Height)
            || Starts.Count == 0 || Bosses.Count == 0
            || Starts.Concat(Bosses).Any(cell => !Grids.TryGetValue(cell, out int grid) || grid == 0))
            throw new InvalidDataException($"原生迷宫 {Index} 没有完整的普通房间坐标结构。");
    }
}

internal sealed record NativeDungeonDefinition(int Id, string Resource, int MinimumRequiredLevel, int BasisLevel,
    float ExperienceWeight, bool NoFatigue, int? FixedDifficulty, int MaximumPartyMembers,
    (int Id, int Count, bool Consume)? RequiredItem, IReadOnlyList<int> Champions, IReadOnlyList<int> PathGateObjects,
    IReadOnlyList<NativeDungeonMaze> Mazes, IReadOnlySet<string> DeclaredTags)
{
    internal IReadOnlyList<NativeDungeonItemRate> ClearItemRates { get; init; } = [];
    internal bool MoveMapEvenEnemy { get; init; }
    internal bool IndividualMapMovement { get; init; }
    internal bool EventMonsterRandomMap { get; init; }
    internal IReadOnlyList<NativeDungeonItemRate> MonsterDropItems { get; init; } = [];
    internal IReadOnlyList<NativeDungeonItemRate> ObjectDropItems { get; init; } = [];
    internal IReadOnlyList<NativeDungeonAssignedObjectItems> SpecialPassiveObjectItems { get; init; } = [];

    internal int SpecifiedClearItem(int randomNumber)
    {
        var cumulative = new SortedDictionary<int, int>(); int total = 0;
        foreach (var item in ClearItemRates)
        {
            if (item.ItemId == 0) continue;
            if (item.Rate < 0) throw new InvalidDataException("地下城指定翻牌权重不能为负数。");
            total = checked(total + item.Rate);
            cumulative.TryAdd(total, item.ItemId);
            if (total > 100) break; // CDungeon::set_dungeon keeps this final row
        }
        foreach (var pair in cumulative) if (pair.Key >= checked(randomNumber + 1)) return pair.Value;
        return -2;
    }

    internal IReadOnlyList<NativeDungeonMaze> SoloMazeCandidates(LoadedCharacter character, int difficulty)
    {
        // CBattle_Field::GetAppropriateMaze: active-quest layouts take
        // priority over completed-quest layouts, then ordinary random mazes.
        for (int type = 0; type <= 1; type++)
        {
            var candidates = Mazes.Where(maze => maze.QuestType == type && (type == 0
                ? difficulty >= maze.QuestMinimumDifficulty && character.State.ActiveQuests.Any(q => q.QuestId == maze.QuestId)
                : maze.QuestId >= 0 && maze.QuestId < character.State.ClearedQuests.Length
                    && character.State.ClearedQuests[maze.QuestId] == 1)).ToArray();
            if (candidates.Length != 0) return candidates;
        }
        return Mazes.Where(maze => maze.QuestType == -1).ToArray();
    }
}

/// <summary>Archive-owned dungeon definitions. Special modes remain explicit;
/// reading a definition does not imply that its runtime business is implemented.</summary>
internal sealed class NativeDungeonCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeDungeonCatalog> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly ConcurrentDictionary<int, NativeDungeonDefinition> _definitions = new();
    internal IReadOnlyDictionary<int, string> Index { get; }
    internal static NativeDungeonCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));
    private NativeDungeonCatalog(NativePvfArchive archive)
    { _archive = archive; Index = NativeCharacterInitialData.Index(archive, "dungeon/dungeon.lst"); }
    internal NativeDungeonDefinition Get(int id) => _definitions.GetOrAdd(id, Read);

    private NativeDungeonDefinition Read(int id)
    {
        if (!Index.TryGetValue(id, out string? relative)) throw new InvalidDataException($"PVF 缺少地下城 {id}。");
        string resource = "dungeon/" + relative; var tokens = _archive.Tokens(resource);
        // STDungeonScript::Clear owns these defaults; absent fields are not
        // replaced with values copied from a different dungeon or version.
        int minimum = 0, basis = 1, partyLimit = 4; float experience = 1;
        bool noFatigue = false, moveMapEvenEnemy = false, individualMapMovement = false;
        int? fixedDifficulty = null;
        bool eventMonsterRandomMap = false;
        (int, int, bool)? requiredItem = null; int[] champions = new int[5], gates = [];
        var mazes = new List<NativeDungeonMaze>(); var tags = new HashSet<string>(StringComparer.Ordinal);
        var monsterDropItems = new List<NativeDungeonItemRate>();
        var objectDropItems = new List<NativeDungeonItemRate>();
        var assignedObjectItems = new List<NativeDungeonAssignedObjectItems>();
        var clearItems = new List<NativeDungeonItemRate>();
        MazeBuilder? maze = null;
        int Int(ref int at)
        {
            if (at >= tokens.Count || tokens[at].Type != 2) throw new InvalidDataException($"地下城整数记录截断：{resource}");
            return tokens[at++].Integer;
        }
        int[] Ints(ref int at)
        {
            var result = new List<int>(); while (at < tokens.Count && tokens[at].Type == 2) result.Add(Int(ref at));
            return result.ToArray();
        }
        MazeBuilder Maze() => maze ?? throw new InvalidDataException($"地下城迷宫字段位于 [maze info] 之前：{resource}");
        void Commit()
        {
            if (maze != null) mazes.Add(maze.Build(mazes.Count));
        }
        for (int at = 0; at < tokens.Count;)
        {
            var token = tokens[at++]; if (token.Type != 5) continue;
            string tag = token.Text!; if (!tag.StartsWith("[/", StringComparison.Ordinal)) tags.Add(tag);
            switch (tag)
            {
                case "[minimum required level]": minimum = Int(ref at); break;
                case "[basis level]": basis = Int(ref at); break;
                case "[experience increasing point]":
                    if (at >= tokens.Count || tokens[at].Type is not (2 or 4)) throw new InvalidDataException($"地下城经验倍率截断：{resource}");
                    experience = tokens[at].Type == 2 ? tokens[at].Integer : tokens[at].Float; at++; break;
                case "[no fatigue]": noFatigue = true; break;
                case "[event monster random map]":
                    if (at >= tokens.Count || tokens[at].Type is not (2 or 4))
                        throw new InvalidDataException($"地下城活动怪物地图设置缺少数值：{resource}");
                    eventMonsterRandomMap = false;
                    for (int field = 0; field < 2 && at < tokens.Count && tokens[at].Type is 2 or 4; field++)
                    {
                        var value = tokens[at++];
                        eventMonsterRandomMap |= (value.Type == 2 ? value.Integer : unchecked((int)value.Float)) != 0;
                    }
                    break;
                case "[move map even enemy]":
                case "[individual map movement]":
                    if (at >= tokens.Count || tokens[at].Type is not (2 or 4))
                        throw new InvalidDataException($"地下城带敌换房设置缺少数值：{resource}");
                    var moveFlag = tokens[at++];
                    bool enabled = (moveFlag.Type == 2 ? moveFlag.Integer : unchecked((int)moveFlag.Float)) == 1;
                    if (tag == "[move map even enemy]") moveMapEvenEnemy = enabled;
                    else individualMapMovement = enabled;
                    break;
                case "[limit party count]": partyLimit = Int(ref at); break;
                case "[required item]":
                    var ticket = (Id: Int(ref at), Count: Int(ref at), Consume: Int(ref at) != 0);
                    requiredItem = ticket.Id == -1 ? null : ticket; break;
                case "[difficulty]":
                case "[designate dungeon difficulty]":
                    if (fixedDifficulty != null) throw new InvalidDataException($"地下城固定难度声明重复：{resource}");
                    fixedDifficulty = Int(ref at); break;
                case "[champion]":
                    for (int i = 0; i < champions.Length; i++) champions[i] = Int(ref at);
                    break;
                case "[pathgate object]": gates = Ints(ref at); break;
                case "[item]":
                    int[] itemRates = Ints(ref at);
                    if (itemRates.Length % 2 != 0) throw new InvalidDataException($"地下城指定翻牌物品表截断：{resource}");
                    clearItems.Clear();
                    for (int index = 0; index < itemRates.Length; index += 2) clearItems.Add(new(itemRates[index], itemRates[index + 1]));
                    break;
                case "[dungeon drop]":
                    int[] dungeonDrops = Ints(ref at);
                    if (dungeonDrops.Length % 2 != 0) throw new InvalidDataException($"地下城怪物指定掉落表截断：{resource}");
                    monsterDropItems.Clear();
                    for (int index = 0; index < dungeonDrops.Length; index += 2)
                        monsterDropItems.Add(new(dungeonDrops[index], dungeonDrops[index + 1]));
                    break;
                case "[dungeon object drop]":
                    int[] objectDrops = Ints(ref at);
                    if (objectDrops.Length % 2 != 0) throw new InvalidDataException($"地下城对象指定掉落表截断：{resource}");
                    objectDropItems.Clear();
                    for (int index = 0; index < objectDrops.Length; index += 2)
                    {
                        if (objectDrops[index] <= 0 || objectDrops[index + 1] < 0)
                            throw new InvalidDataException($"地下城对象指定物品/权重无效：{resource}");
                        objectDropItems.Add(new(objectDrops[index], objectDrops[index + 1]));
                    }
                    break;
                case "[special passive object item]":
                    assignedObjectItems.Clear();
                    while (at < tokens.Count && tokens[at].Type == 2)
                    {
                        _ = Int(ref at); // Native importer consumes and ignores the source row id.
                        int dungeonLevel = Int(ref at);
                        int pairCount = Int(ref at);
                        if (dungeonLevel is < -1 or > 200 || pairCount < 0
                            || pairCount > (tokens.Count - at) / 2)
                            throw new InvalidDataException($"地下城被动对象分配行无效：{resource}");
                        var pairs = new NativeDungeonItemRate[pairCount];
                        for (int pair = 0; pair < pairCount; pair++)
                        {
                            int itemId = Int(ref at), rate = Int(ref at);
                            if (itemId <= 0 || rate < 0)
                                throw new InvalidDataException($"地下城被动对象物品/权重无效：{resource}");
                            pairs[pair] = new(itemId, rate);
                        }
                        assignedObjectItems.Add(new(dungeonLevel, pairs));
                    }
                    break;
                case "[maze info]": Commit(); maze = new(); break;
                case "[size]":
                    var sized = Maze(); sized.Width = Int(ref at); sized.Height = Int(ref at);
                    if (sized.Width is < 1 or > 255 || sized.Height is < 1 or > 255)
                        throw new InvalidDataException($"地下城迷宫尺寸无效：{resource}");
                    sized.Grids = new int[checked(sized.Width * sized.Height)]; break;
                case "[greed]":
                    var grid = Maze();
                    if (at >= tokens.Count || tokens[at].Type != 7 || grid.Grids.Length == 0)
                        throw new InvalidDataException($"地下城迷宫格缺少尺寸或字符串：{resource}");
                    string encoded = tokens[at++].Text!; int cell = 0;
                    for (int pos = 0; pos < encoded.Length;)
                    {
                        if (encoded[pos] is ' ' or '\r' or '\n') { pos++; continue; }
                        if (pos + 1 >= encoded.Length || cell >= grid.Grids.Length)
                            throw new InvalidDataException($"地下城迷宫格超出尺寸：{resource}");
                        grid.Grids[cell++] = NativeMapCatalog.Symbol(encoded[pos], encoded[pos + 1]); pos += 2;
                    }
                    // Native resize() initializes the omitted cells to AA.
                    break;
                case "[start map]":
                case "[boss map]":
                    int[] coordinates = Ints(ref at); var positions = new List<(int, int)>();
                    for (int i = 0; i < coordinates.Length; i += 2)
                        positions.Add((coordinates[i], i + 1 < coordinates.Length ? coordinates[i + 1] : 0));
                    // Native ScanInt(Y,null) projects an absent final Y as 0.
                    if (tag == "[start map]") Maze().Starts = positions; else Maze().Bosses = positions;
                    break;
                case "[map specification]":
                case "[boss map specification]":
                case "[layered map specification]":
                    var target = Maze(); var position = (Int(ref at), Int(ref at)); int[] maps = Ints(ref at);
                    if (position.Item1 < 0 || position.Item1 >= target.Width || position.Item2 < 0 || position.Item2 >= target.Height
                        || maps.Any(map => map <= 0)) throw new InvalidDataException($"地下城地图规格无效：{resource}");
                    var table = tag == "[map specification]" ? target.Maps : tag == "[boss map specification]" ? target.BossMaps : target.LayeredMaps;
                    table[position] = maps; break;
                case "[quest connection]":
                    var quest = Maze(); quest.QuestType = Int(ref at); quest.QuestId = Int(ref at);
                    if (quest.QuestType is < -1 or > 1) throw new InvalidDataException($"地下城任务迷宫类型无效：{resource}");
                    quest.QuestDifficulty = quest.QuestType == 0 ? Int(ref at) : -1; break;
                case "[seal door map index]": Maze().SealMap = Int(ref at); break;
                case "[seal door pos]": Maze().SealX = Int(ref at); Maze().SealY = Int(ref at); break;
                case "[clear condition]":
                    var conditions = Maze().Conditions;
                    while (at < tokens.Count && tokens[at].Text != "[/clear condition]")
                    {
                        string? kind = tokens[at++].Text;
                        if (kind is not ("[destroy object]" or "[clear map]" or "[hunt monster]" or "[hunt apc]" or "[hunt boss]"))
                            throw new InvalidDataException($"地下城通关条件未知：{resource}");
                        int left = Int(ref at), right = Int(ref at);
                        conditions.Add(new(kind, left, kind == "[clear map]" ? 1 : right));
                    }
                    if (at >= tokens.Count) throw new InvalidDataException($"地下城通关条件未闭合：{resource}");
                    at++; break;
                case "[randomized object creation]":
                case "[map move monster]":
                case "[rank type]":
                    // Retain the feature in DeclaredTags without interpreting
                    // nested [map]/[type]/[size] as top-level maze fields.
                    string closing = "[/" + tag[1..];
                    while (at < tokens.Count && !(tokens[at].Type == 5 && tokens[at].Text == closing)) at++;
                    if (at >= tokens.Count) throw new InvalidDataException($"地下城嵌套记录未闭合：{resource} {tag}");
                    at++; break;
            }
        }
        Commit();
        if (minimum is < 0 or > 255 || basis is < 1 or > 255 || !float.IsFinite(experience) || experience < 0
            || fixedDifficulty is < 0 or > 4 || partyLimit is < 1 or > 255 || champions.Any(value => value < 0)
            || requiredItem is { } item && (item.Item1 <= 0 || item.Item2 <= 0))
            throw new InvalidDataException($"地下城等级、难度、队伍或材料设置无效：{resource}");
        return new(id, resource, minimum, basis, experience, noFatigue, fixedDifficulty, partyLimit, requiredItem,
            champions, gates, mazes.ToArray(), tags)
        {
            ClearItemRates = clearItems.ToArray(), MoveMapEvenEnemy = moveMapEvenEnemy,
            IndividualMapMovement = individualMapMovement,
            EventMonsterRandomMap = eventMonsterRandomMap,
            MonsterDropItems = monsterDropItems.ToArray(),
            ObjectDropItems = objectDropItems.ToArray(),
            SpecialPassiveObjectItems = assignedObjectItems.ToArray()
        };
    }

    private sealed class MazeBuilder
    {
        internal int Width = 1, Height = 1, QuestType = -1, QuestId = -1, QuestDifficulty = -1, SealMap = -1, SealX = -1, SealY = -1;
        internal int[] Grids = [];
        internal List<(int, int)> Starts = [], Bosses = [];
        internal readonly Dictionary<(int, int), int[]> Maps = [], BossMaps = [], LayeredMaps = [];
        internal readonly List<NativeDungeonClearCondition> Conditions = [];
        internal NativeDungeonMaze Build(int index)
        {
            // The native structural importer accepts the 1x1 village-attack
            // shell before checking its (-1,-1) boss sentinel. Ordinary
            // runtime selection still calls RequireCoordinateLayout().
            if ((Width != 1 || Height != 1)
                && Starts.Concat(Bosses).Any(cell => cell.Item1 < 0 || cell.Item1 >= Width || cell.Item2 < 0 || cell.Item2 >= Height))
                throw new InvalidDataException($"原生迷宫 {index} 的起点或终点坐标越界。");
            return new(index, Width, Height, Grids.Select((value, at) => (value, at))
                .ToDictionary(pair => (pair.at % Width, pair.at / Width), pair => pair.value),
                Starts.ToArray(), Bosses.ToArray(), Maps, BossMaps, LayeredMaps,
                QuestType, QuestId, QuestDifficulty, SealMap, SealX, SealY, Conditions.ToArray());
        }
    }
}
