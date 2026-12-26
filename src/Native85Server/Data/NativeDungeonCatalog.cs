using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeDungeonClearCondition(string Kind, int Target, int Count);
internal sealed record NativeDungeonItemRate(int ItemId, int Rate);
internal sealed record NativeDungeonEventMonster(int MonsterId, int Count, int Weight, byte RandomDrops, byte SpecificDrops);
internal sealed record NativeDungeonAssignedObjectItems(int DungeonLevel,
    IReadOnlyList<NativeDungeonItemRate> Items);
internal sealed record NativeDungeonWorldMapInfo(int[] Coordinates, string Image);
internal sealed record NativeDungeonMaze(int Index, int Width, int Height,
    IReadOnlyDictionary<(int X, int Y), int> Grids,
    IReadOnlyList<(int X, int Y)> Starts, IReadOnlyList<(int X, int Y)> Bosses,
    IReadOnlyDictionary<(int X, int Y), int[]> Maps,
    IReadOnlyDictionary<(int X, int Y), int[]> BossMaps,
    IReadOnlyDictionary<(int X, int Y), int[]> LayeredMaps,
    int QuestType, int QuestId, int QuestMinimumDifficulty, int SealMap, int SealX, int SealY,
    IReadOnlyList<NativeDungeonClearCondition> ClearConditions)
{
    internal bool EscapeHell { get; init; }
    internal NativeRidableTable? Ridables { get; init; }
    internal void RequireCoordinateLayout()
    {
        if (Width is < 1 or > 255 || Height is < 1 or > 255 || Grids.Count != checked(Width * Height)
            || Starts.Count == 0 || Bosses.Count == 0
            || Starts.Concat(Bosses).Any(cell => !Grids.TryGetValue(cell, out int grid) || grid == 0 && (Width!=1 || Height!=1)))
            throw new InvalidDataException($"原生迷宫 {Index} 没有完整的普通房间坐标结构。");
    }
}

internal readonly record struct NativeBossRoomHunt(int Monster, int Placements, int Required);

internal sealed record NativeDungeonDefinition(int Id, string Resource, int MinimumRequiredLevel, int BasisLevel,
    float ExperienceWeight, bool NoFatigue, int? FixedDifficulty, int MaximumPartyMembers,
    (int Id, int Count, bool Consume)? RequiredItem, IReadOnlyList<int> Champions, IReadOnlyList<int> PathGateObjects,
    IReadOnlyList<NativeDungeonMaze> Mazes, IReadOnlySet<string> DeclaredTags)
{
    internal IReadOnlyList<NativeDungeonItemRate> ClearItemRates { get; init; } = [];
    internal bool MoveMapEvenEnemy { get; init; }
    internal bool GoldenCommerce { get; init; }
    internal bool QuestNpcDungeon { get; init; }
    internal NativeEscortCart? EscortCart { get; init; }
    internal byte BloodDungeonType { get; init; }
    internal bool HellEnabled {get;init;}
    internal int BloodMaxRound { get; init; }
    internal byte CirculationClass { get; init; }
    internal bool GoldCardDisabled { get; init; }
    internal int MinimumDimensionMembers {get;init;}
    internal int WorldMapIconFrame {get;init;}
    internal bool IndividualMapMovement { get; init; }
    internal bool EventMonsterRandomMap { get; init; }
    internal int EventMonsterAttempts { get; init; }
    internal uint EventMonsterChance { get; init; }
    internal IReadOnlyList<NativeDungeonEventMonster> EventMonsters { get; init; } = [];
    internal int CoinLimit { get; init; } = -1;
    internal int PartyMemberCoinLimit { get; init; }
    internal IReadOnlyDictionary<int, (int Limit, bool Charged)> CoinByDifficulty { get; init; } =
        new Dictionary<int, (int, bool)>();
    internal IReadOnlyList<NativeDungeonItemRate> MonsterDropItems { get; init; } = [];
    internal IReadOnlyList<NativeDungeonItemRate> ObjectDropItems { get; init; } = [];
    internal IReadOnlyList<NativeDungeonAssignedObjectItems> SpecialPassiveObjectItems { get; init; } = [];
    internal IReadOnlyList<NativeBossRoomHunt> BossRoomHunts { get; init; } = [];
    internal IReadOnlyList<ushort> DeathTowerMaps { get; init; } = [];
    internal IReadOnlyDictionary<int,(ushort Map,int Weight)[]> BossTowerStages {get;init;} =
        new Dictionary<int,(ushort,int)[]>();
    internal bool IsBossTower => BossTowerStages.Count!=0;
    internal NativeTournamentRules? Tournament { get; init; }
    internal bool TowerItemDrop { get; init; } = true;
    internal bool LimitsTowerConsumables { get; init; } = true;
    internal int TowerMaxRewardCards { get; init; }
    internal NativeDungeonWorldMapInfo? WorldMapInfo { get; init; }
    internal bool ProhibitPractice { get; init; }
    internal bool RiskDungeon => DeclaredTags.Contains("[risk dungeon]");
    internal int DummyCount {get;init;}
    internal bool EventDungeon => DeclaredTags.Contains("[event dungeon]");
    internal bool SouthernDale => Id==100 && CirculationClass==1;
    internal bool ExemptFromGiveupPenalty => EventDungeon || DeclaredTags.Contains("[ancient dungeon]") ||
        DeclaredTags.Contains("[dimension dungeon]");
    internal (int ItemId,int Count)[] EventClearItems {get;init;}=[];
    internal (int X,int Y)[] NamedMonsterPositions {get;init;}=[];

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

    internal IReadOnlyList<NativeDungeonMaze> SoloMazeCandidates(LoadedCharacter character, int difficulty, bool hellParty = false)
        => MazeCandidates([character], difficulty, null, hellParty);

    internal IReadOnlyList<NativeDungeonMaze> MazeCandidates(IReadOnlyList<LoadedCharacter> members,
        int difficulty, NativeQuestCatalog? quests, bool hellParty = false)
    {
        // CBattle_Field::GetAppropriateMaze: active-quest layouts take
        // priority over completed-quest layouts, then ordinary random mazes.
        for (int type = 0; type <= 1; type++)
        {
            var candidates = Mazes.Where(maze => maze.QuestType == type && !(hellParty && maze.EscapeHell)
                && (members.Count == 1 || quests!.Find(maze.QuestId)?.CannotGiveUp != true)
                && members.Any(character => type == 0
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
    {
        _archive = archive;
        var index=NativeCharacterInitialData.Index(archive,"dungeon/dungeon.lst").ToDictionary();
        const string dale="southerndale/grimseeker.dgn";
        if(archive.ResolveServerScript("dungeon/"+dale)!=null)
        {
            if(index.TryGetValue(100,out var other) && !other.Equals(dale,StringComparison.OrdinalIgnoreCase)
                || index.Any(p=>p.Key!=100 && p.Value.Equals(dale,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("南部溪谷与 dungeon.lst 的编号 100 冲突。");
            var script=archive.Tokens("dungeon/"+dale);
            int type=NativePvfSections.FindUnique(script,dale,"[dungeon type]")+1;
            int flag=NativePvfSections.FindUnique(script,dale,"[powerwar dungeon]")+1;
            if(type>=script.Count || script[type].Text!="power dungeon" || flag>=script.Count || script[flag].ScanInt(dale)!=1)
                throw new InvalidDataException(dale+" 缺少原生势力地下城标记。");
            index[100]=dale;
        }
        Index=index;
    }
    internal NativeDungeonDefinition Get(int id) => _definitions.GetOrAdd(id, Read);

    internal static Dictionary<int,(int Limit,bool Charged)> ReadCoinInfo(IReadOnlyList<ScriptToken> tokens,ref int at,string resource)
    {
        var rules=new Dictionary<int,(int Limit,bool Charged)>();
        while(at<tokens.Count && tokens[at].Type==7)
        {
            int mode=tokens[at++].Text switch
            {
                "[easy]"=>0, "[medium]"=>1, "[hard]"=>2, "[ultimate]"=>3,
                _=>throw new InvalidDataException($"{resource} 复活难度无效")
            };
            if(at+2>tokens.Count) throw new InvalidDataException($"{resource} 复活条件截断");
            var rule=(tokens[at++].ScanInt(resource),tokens[at++].ScanInt(resource)!=0);
            if(!rules.TryAdd(mode,rule)) throw new InvalidDataException($"{resource} 复活难度重复 {mode}");
        }
        if(at>=tokens.Count || tokens[at++].Text!="[/coin info]")
            throw new InvalidDataException($"{resource} 复活条件缺少结束标记");
        return rules;
    }

    private NativeDungeonDefinition Read(int id)
    {
        if (!Index.TryGetValue(id, out string? relative)) throw new InvalidDataException($"PVF 缺少地下城 {id}。");
        string resource = "dungeon/" + relative; var tokens = _archive.Tokens(resource);
        // STDungeonScript::Clear owns these defaults; absent fields are not
        // replaced with values copied from a different dungeon or version.
        int minimum = 0, basis = 1, partyLimit = 4; float experience = 1;
        bool noFatigue = false, moveMapEvenEnemy = false, individualMapMovement = false;
        bool tournament = false;
        bool goldenCommerce = false;
        bool questNpcDungeon = false;
        (int X,int Y)[] namedPositions=[];
        int dummyCount=0;
        var eventItems=new List<(int,int)>();
        byte bloodDungeonType = 0;
        int bloodMaxRound = 0;
        byte circulationClass = 0;
        bool goldCardDisabled=false;
        int minimumDimensionMembers=1, worldMapFrame=0;
        bool hellEnabled=false;
        int? fixedDifficulty = null;
        bool bossTower=false, explicitMaze=false;
        int randomTowerStages=0;
        var randomStages=new Dictionary<int,(ushort Map,int Weight)[]>();
        bool eventMonsterRandomMap = false;
        int eventMonsterAttempts = 0;
        uint eventMonsterChance = 0;
        var eventMonsters = new List<NativeDungeonEventMonster>();
        int coinLimit = -1, partyMemberCoinLimit = 0;
        var coinByDifficulty = new Dictionary<int, (int Limit, bool Charged)>();
        (int, int, bool)? requiredItem = null; int[] champions = new int[5], gates = [];
        var mazes = new List<NativeDungeonMaze>(); var tags = new HashSet<string>(StringComparer.Ordinal);
        var monsterDropItems = new List<NativeDungeonItemRate>();
        var objectDropItems = new List<NativeDungeonItemRate>();
        var assignedObjectItems = new List<NativeDungeonAssignedObjectItems>();
        var clearItems = new List<NativeDungeonItemRate>();
        var bossHunts = new List<NativeBossRoomHunt>();
        ushort[]? towerMaps = null;
        bool deathTower = false;
        bool towerItemDrop = true;
        bool limitsTowerConsumables = true;
        int towerMaxRewardCards = 0;
        NativeDungeonWorldMapInfo? worldMapInfo = null;
        bool prohibitPractice = false;
        bool hasBossConditions = false;
        MazeBuilder? maze = null;
        int Int(ref int at)
        {
            if (at >= tokens.Count) throw new InvalidDataException($"地下城整数记录截断：{resource}");
            return tokens[at++].ScanInt(resource);
        }
        int[] Ints(ref int at)
        {
            var result = new List<int>(); while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4) result.Add(Int(ref at));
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
                case "[boss room entrance condition]":
                    string? bossConditionMode = at < tokens.Count && tokens[at].Type == 7 ? tokens[at++].Text : null;
                    int fields = bossConditionMode switch { "[hunt monster]" => 3, "[seeking]" => 2, _ => 0 };
                    int rows = Int(ref at);
                    if (hasBossConditions || fields == 0 || rows < 0 || rows > (tokens.Count - at) / fields)
                        throw new InvalidDataException($"地下城 {resource} 的首领房条件记录无效。");
                    hasBossConditions = rows != 0;
                    for (int row = 0; row < rows; row++)
                    {
                        int monsterId = Int(ref at), count = Int(ref at);
                        if (bossConditionMode == "[hunt monster]") bossHunts.Add(new(monsterId, count, Int(ref at)));
                        // The native grid builder and gate check only process hunt mode.
                    }
                    break;
                case "[dungeon type]":
                    if (at >= tokens.Count || tokens[at].Type != 7) throw new InvalidDataException(resource);
                    string dungeonType=tokens[at++].Text!;
                    deathTower=dungeonType=="tower of death";
                    bossTower=dungeonType=="tower of boss";
                    if(deathTower || bossTower)
                    {
                        maze??=new();
                        maze.Width=maze.Height=2;
                        Array.Resize(ref maze.Grids,4);
                    }
                    break;
                case "[tower random map indexes]":
                    randomTowerStages=Int(ref at);
                    if(randomTowerStages<=0) throw new InvalidDataException($"{resource} 随机塔层数无效：{randomTowerStages}。");
                    break;
                case "[tower stage]":
                    int randomStage=Int(ref at);
                    if(randomStage<1 || randomStage>randomTowerStages) throw new InvalidDataException($"{resource} 随机塔楼层 {randomStage} 超出 1–{randomTowerStages}。");
                    var candidates=new List<(ushort,int)>();
                    while(at<tokens.Count && !(tokens[at].Type==5 && tokens[at].Text=="[/tower stage]"))
                    {
                        int map=Int(ref at),rate=Int(ref at);
                        if(map is <=0 or >ushort.MaxValue || rate<=0) throw new InvalidDataException($"{resource} 随机塔地图或权重无效。");
                        candidates.Add(((ushort)map,rate));
                    }
                    if(at>=tokens.Count || candidates.Count==0)
                        throw new InvalidDataException($"{resource} 第 {randomStage} 层缺少地图或结束标记。");
                    randomStages.TryAdd(randomStage,candidates.ToArray()); // Native map::insert keeps the first block for each stage.
                    at++;
                    break;
                case "[tower item drop]": towerItemDrop = Int(ref at) == 1; break;
                case "[blood dungeon]": bloodDungeonType = unchecked((byte)Int(ref at)); break;
                case "[hell dungeon]": hellEnabled=Int(ref at)==1;break;
                case "[blood max round]": bloodMaxRound = Int(ref at); break;
                case "[necessary party]":
                    minimumDimensionMembers=Int(ref at);
                    if(minimumDimensionMembers is <1 or >4) throw new InvalidDataException(resource);
                    break;
                case "[worldmap pattern info]":
                    Int(ref at);Int(ref at);
                    _=NativeScriptStrings.ReadText(_archive,tokens,ref at,resource);
                    at++;
                    worldMapFrame=Int(ref at);
                    break;
                case "[powerwar dungeon]": circulationClass = checked((byte)Int(ref at)); break;
                case "[gold card use]": goldCardDisabled=Int(ref at)==0; break;
                case "[revision table]" when id==100 || tokens.Any(t=>t.Text=="[SAO dungeon]"):
                    if(at>=tokens.Count || tokens[at++] is not {Type:7,Text:{ } tablePath})
                        throw new InvalidDataException(resource+" [revision table]");
                    var revision=_archive.Tokens(tablePath);
                    if(id==100) _=NativePvfSections.FindUnique(revision,tablePath,"[Revision Table]");
                    else
                    {
                        var kinds=revision.Select((token,i)=>(token,i)).Where(p=>p.token.Text=="[Revision Table]")
                            .Select(p=>p.i+3<revision.Count && revision[p.i+1].Text=="[type]" && revision[p.i+3].Text=="[/type]"
                                ? revision[p.i+2].Text : throw new InvalidDataException(tablePath+" 修正表缺少类型"));
                        if(!kinds.ToHashSet().SetEquals(["character","apc","monster"]))
                            throw new InvalidDataException(tablePath+" 修正表类型不完整");
                    }
                    break;
                case "[tower limit of stackable item]": limitsTowerConsumables = Int(ref at) == 1; break;
                case "[tower max clear item num]":
                    towerMaxRewardCards = Int(ref at);
                    if (towerMaxRewardCards < 0) throw new InvalidDataException(resource);
                    break;
                case "[worldmap info]":
                    var mapCoordinates = new[] { Int(ref at), Int(ref at), Int(ref at), Int(ref at) };
                    if (at >= tokens.Count || tokens[at].Type is not (6 or 7 or 8 or 9))
                        throw new InvalidDataException($"世界地图图片字段无效：{resource}");
                    var imageToken = tokens[at++];
                    string image = imageToken.Text!;
                    if (imageToken.Type == 9)
                    {
                        if (at >= tokens.Count || tokens[at].Type != 10)
                            throw new InvalidDataException($"世界地图图片字符串索引无效：{resource}");
                        image = tokens[at++].Text!;
                    }
                    worldMapInfo = new(mapCoordinates, image);
                    break;
                case "[prohibit practice]":
                    prohibitPractice = Int(ref at) != 0;
                    break;
                case "[ancient dungeon]":
                case "[risk dungeon]":
                case "[event dungeon]":
                    if(Int(ref at)==0) tags.Remove(tag);
                    break;
                case "[clear reward item]":
                    while(at<tokens.Count && tokens[at].Type!=5)
                    {
                        int itemId=Int(ref at),amount=Int(ref at);
                        if(itemId<=0 || amount<=0) throw new InvalidDataException($"活动副本奖励无效：{resource}");
                        eventItems.Add((itemId,amount));
                    }
                    if(at>=tokens.Count || tokens[at++].Text!="[/clear reward item]")
                        throw new InvalidDataException($"活动副本奖励段未闭合：{resource}");
                    break;
                case "[SAO dungeon]":
                    if(Int(ref at) is not (1 or 2)) throw new InvalidDataException($"SAO 地下城类型无效：{resource}");
                    break;
                case "[named monster map pos]":
                    int[] namedPairs=Ints(ref at);
                    if(namedPairs.Length==0 || namedPairs.Length%2!=0 || at>=tokens.Count || tokens[at++].Text!="[/named monster map pos]")
                        throw new InvalidDataException($"具名怪物坐标无效：{resource}");
                    namedPositions=namedPairs.Chunk(2).Select(pair=>(pair[0],pair[1])).ToArray();
                    break;
                case "[dummy appear count]":
                    dummyCount=Int(ref at);
                    if(dummyCount is <0 or >16) throw new InvalidDataException($"假首领数量无效：{resource}");
                    break;
                case "[realdungeon checkup]":
                    if(at>=tokens.Count || tokens[at++] is not {Type:7,Text:"[monster]"})
                        throw new InvalidDataException($"地下城检查类型错误：{resource}");
                    int prototypes=Int(ref at);
                    if(prototypes is <1 or >4096) throw new InvalidDataException($"地下城检查怪物数无效：{resource}");
                    for(int n=0;n<prototypes;n++)
                        if(Int(ref at)<=0) throw new InvalidDataException($"地下城检查怪物编号无效：{resource}");
                    if(at>=tokens.Count || tokens[at++].Text!="[/realdungeon checkup]")
                        throw new InvalidDataException($"地下城检查段未闭合：{resource}");
                    break;
                case "[monsterapc diff table]":
                    if(at>=tokens.Count || tokens[at++] is not {Type:7,Text:{} monsterTable} || _archive.Tokens(monsterTable).Count==0)
                        throw new InvalidDataException($"怪物难度表路径无效：{resource}");
                    break;
                case "[death tower map indexes]":
                    int stages = Int(ref at);
                    if (towerMaps != null || stages is < 1 or > byte.MaxValue)
                        throw new InvalidDataException($"死亡之塔楼层数量无效：{resource}");
                    towerMaps = new ushort[stages];
                    for (int stage = 0; stage < stages; stage++)
                    {
                        if (Int(ref at) != stage + 1) throw new InvalidDataException($"死亡之塔楼层缺失或乱序：{resource}");
                        int stageMap = Int(ref at);
                        if (stageMap is < 1 or > ushort.MaxValue) throw new InvalidDataException(resource);
                        towerMaps[stage] = (ushort)stageMap;
                    }
                    if (at >= tokens.Count || tokens[at++].Text != "[/death tower map indexes]")
                        throw new InvalidDataException($"死亡之塔楼层表未闭合：{resource}");
                    break;
                case "[minimum required level]": minimum = Int(ref at); break;
                case "[recommended level]":
                    // ImportDungeonScript reads the two display levels separately from admission.
                    _ = Int(ref at);
                    _ = Int(ref at);
                    break;
                case "[escape hell]": Maze().EscapeHell = Int(ref at) != 0; break;
                case "[coin limit]": coinLimit = Int(ref at); break;
                case "[party member coin limit]": partyMemberCoinLimit = Int(ref at); break;
                case "[coin info]":
                    coinByDifficulty=ReadCoinInfo(tokens,ref at,resource);
                    break;
                case "[basis level]": basis = Int(ref at); break;
                case "[experience increasing point]":
                    if (at >= tokens.Count) throw new InvalidDataException($"地下城经验倍率截断：{resource}");
                    experience = tokens[at++].ScanFloat(resource); break;
                case "[no fatigue]": noFatigue = true; break;
                case "[event monster]":
                    eventMonsterAttempts = Int(ref at);
                    eventMonsterChance = unchecked((uint)Int(ref at));
                    if (eventMonsterAttempts < 0) throw new InvalidDataException($"地下城活动怪物尝试次数无效：{resource}");
                    while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4)
                    {
                        int monster = Int(ref at), count = Int(ref at), weight = Int(ref at);
                        if (monster <= 0 || weight < 0) throw new InvalidDataException($"地下城活动怪物行无效：{resource}");
                        eventMonsters.Add(new(monster, count, weight, unchecked((byte)Int(ref at)), unchecked((byte)Int(ref at))));
                    }
                    if (eventMonsterAttempts != 0 && eventMonsters.Count == 0)
                        throw new InvalidDataException($"地下城活动怪物表为空：{resource}");
                    break;
                case "[event monster random map]":
                    if (at >= tokens.Count || tokens[at].Type is not (2 or 3 or 4))
                        throw new InvalidDataException($"地下城活动怪物地图设置缺少数值：{resource}");
                    eventMonsterRandomMap = false;
                    for (int field = 0; field < 2 && at < tokens.Count && tokens[at].Type is 2 or 3 or 4; field++)
                    {
                        eventMonsterRandomMap |= Int(ref at) != 0;
                    }
                    break;
                case "[move map even enemy]":
                case "[individual map movement]":
                    bool enabled = Int(ref at) == 1;
                    if (tag == "[move map even enemy]") moveMapEvenEnemy = enabled;
                    else individualMapMovement = enabled;
                    break;
                case "[limit party count]": partyLimit = Int(ref at); break;
                case "[tournament dungeon]": tournament = Int(ref at) != 0; break;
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
                    while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4)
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
                case "[maze info]":
                    if(explicitMaze) { Commit(); maze=new(); }
                    else { maze??=new(); explicitMaze=true; }
                    break;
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
                        if (at + 1 >= tokens.Count) throw new InvalidDataException($"地下城通关条件缺少目标或次数：{resource}");
                        int left = tokens[at++].ScanInt(resource), right = tokens[at++].ScanInt(resource);
                        conditions.Add(new(kind, left, kind == "[clear map]" ? 1 : right));
                    }
                    if (at >= tokens.Count) throw new InvalidDataException($"地下城通关条件未闭合：{resource}");
                    at++; break;
                case "[golden commerce dungeon]": goldenCommerce = Int(ref at) != 0; break;
                case "[quest npc dungeon]": questNpcDungeon = Int(ref at) != 0; break;
                case "[randomized object creation]":
                    Maze().Ridables=NativeRidableTable.Read(tokens,ref at,resource);
                    break;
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
        if (deathTower && towerMaps == null) throw new InvalidDataException($"死亡之塔缺少楼层表：{resource}");
        if(bossTower && !explicitMaze && (randomTowerStages==0 || randomStages.Count!=randomTowerStages))
            throw new InvalidDataException($"{resource} 首领塔随机楼层表不完整。");
        if (minimum is < 0 or > 255 || basis is < 1 or > 255 || !float.IsFinite(experience) || experience < 0
            || fixedDifficulty is < 0 or > 4 || partyLimit is < 1 or > 255 || champions.Any(value => value < 0)
            || requiredItem is { } item && (item.Item1 <= 0 || item.Item2 <= 0))
            throw new InvalidDataException($"地下城等级、难度、队伍或材料设置无效：{resource}");
        return new(id, resource, minimum, basis, experience, noFatigue, fixedDifficulty, partyLimit, requiredItem,
            champions, gates, mazes.ToArray(), tags)
        {
            ClearItemRates = clearItems.ToArray(), MoveMapEvenEnemy = moveMapEvenEnemy, GoldenCommerce = goldenCommerce,
            QuestNpcDungeon = questNpcDungeon,
            NamedMonsterPositions=namedPositions,
            DummyCount=dummyCount,
            EventClearItems=eventItems.ToArray(),
            EscortCart = goldenCommerce ? NativeEscortCart.Read(tokens,resource) : null,
            IndividualMapMovement = individualMapMovement,
            Tournament = tournament ? new(tokens,resource) : null,
            DeathTowerMaps = deathTower ? Array.AsReadOnly(towerMaps!) : [],
            BossTowerStages = bossTower ? randomStages : new Dictionary<int,(ushort,int)[]>(),
            TowerItemDrop = towerItemDrop,
            BloodDungeonType = bloodDungeonType,
            HellEnabled=hellEnabled,
            BloodMaxRound = bloodMaxRound,
            CirculationClass = circulationClass,
            GoldCardDisabled=goldCardDisabled,
            MinimumDimensionMembers=minimumDimensionMembers,WorldMapIconFrame=worldMapFrame,
            LimitsTowerConsumables = limitsTowerConsumables,
            TowerMaxRewardCards = towerMaxRewardCards,
            WorldMapInfo = worldMapInfo,
            ProhibitPractice = prohibitPractice,
            CoinLimit = coinLimit, PartyMemberCoinLimit = partyMemberCoinLimit, CoinByDifficulty = coinByDifficulty,
            EventMonsterRandomMap = eventMonsterRandomMap,
            EventMonsterAttempts = eventMonsterAttempts, EventMonsterChance = eventMonsterChance, EventMonsters = eventMonsters.ToArray(),
            MonsterDropItems = monsterDropItems.ToArray(),
            ObjectDropItems = objectDropItems.ToArray(),
            SpecialPassiveObjectItems = assignedObjectItems.ToArray(), BossRoomHunts = bossHunts.ToArray()
        };
    }

    private sealed class MazeBuilder
    {
        internal int Width = 1, Height = 1, QuestType = -1, QuestId = -1, QuestDifficulty = -1, SealMap = -1, SealX = -1, SealY = -1;
        internal int[] Grids = [];
        internal bool EscapeHell;
        internal NativeRidableTable? Ridables;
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
                QuestType, QuestId, QuestDifficulty, SealMap, SealX, SealY, Conditions.ToArray())
                { EscapeHell = EscapeHell, Ridables = Ridables };
        }
    }
}
