namespace Native85Server.Data;

internal sealed record TutorialMonster(int Id, byte Level, byte Kind, byte Team, int SpawnOrder,
    byte SpecificDropCount = 1, byte RandomDropCount = 1)
{
    internal byte? SpecialObjectIndex { get; init; }
    internal string SpawnRule {get;init;}="[fixed]";
    internal ushort HellGroupOrder {get;init;}
    internal ushort HellGroupIndex { get; init; }
    internal bool IsSpecialMapActor => SpecialObjectIndex.HasValue || HellGroupOrder != 0;
    internal byte HellDifficulty {get;init;}
    internal int Copies(int members)=>SpawnRule switch { "[ratio]"=>members, "[half]" when members>2=>2, _=>1 };
    internal bool IsNamed => Id is >= 50000 and <= 51000 or >= 56000 and <= 60000;
    internal bool ChampionCandidate => Kind == 0 && !IsNamed;
}
internal readonly record struct NativeMapChampionCount(int Count, bool Fixed);
internal readonly record struct NativeMapMonsterAction(int MonsterId, int Level, int Numerator, int Denominator, byte ObjectIndex);
internal sealed record TutorialMapGeometry(int[] PathGatePositions, int[] PathGateRecognizeRanges);
internal sealed record NativeSpecialPassiveItemDrop(int AssignmentIndex, sbyte AssignedItemCount,
    sbyte RandomDropCount, sbyte PacketValue01);
internal sealed record TutorialScene(byte Job, int DungeonId, ushort MazeIndex,
    int Width, int Height, int StartX, int StartY, int BossX, int BossY,
    IReadOnlyDictionary<(int X, int Y), int[]> Maps,
    IReadOnlyDictionary<(int X, int Y), int> GridTypes,
    IReadOnlyDictionary<int, (int Area, int Direction)[]> MapEntrances,
    IReadOnlyDictionary<int, TutorialMonster[]> Monsters,
    IReadOnlyDictionary<int, TutorialMapGeometry> Geometry,
    IReadOnlyList<int> PathGateObjectIds,
    int MinimumRequiredLevel,
    int BasisLevel,
    float ExperienceIncreasingPoint,
    bool NoFatigue,
    IReadOnlyList<int> ChampionValues,
    IReadOnlyDictionary<int, string> MonsterResources,
    IReadOnlyDictionary<int, string> PassiveObjectResources)
{
    internal IReadOnlyList<int> StartMaps { get; init; } = [];
    internal IReadOnlyDictionary<(int X,int Y),int[]> LayeredMaps {get;init;}=new Dictionary<(int,int),int[]>();
    internal (int X,int Y)[] NamedMonsterPositions {get;init;}=[];
    internal (int X,int Y)[] DummyPath {get;init;}=[];
    internal bool EventDungeon {get;init;}
    internal bool Practice {get;init;}
    internal NativeChampionBreak? ChampionBreak {get;init;}
    internal Dictionary<int,ChampionBuff> ChampionBuffs {get;init;}=[];
    internal int ChampionRate(int role,string effect)=>ChampionBuffs.TryGetValue(role,out var active) && active.Effect==effect
        ? active.Values[0] : 0;
    internal IReadOnlyDictionary<(int X,int Y),int[]> DummyMaps {get;init;}=new Dictionary<(int,int),int[]>();
    internal IReadOnlyDictionary<(int X, int Y), int[]> BossMaps { get; init; } = new Dictionary<(int, int), int[]>();
    internal IReadOnlySet<(int X, int Y)> RandomMapCells { get; init; } = new HashSet<(int, int)>();
    internal IReadOnlyDictionary<int, NativeSpecialPassiveItemDrop[]> SpecialPassiveItemDrops { get; init; }
        = new Dictionary<int, NativeSpecialPassiveItemDrop[]>();
    internal bool QuestMaze { get; init; }
    internal IReadOnlyList<NativeDungeonClearCondition> ClearConditions { get; init; } = [];
    internal IReadOnlyList<NativeBossRoomHunt> BossRoomHunts { get; init; } = [];
    internal IReadOnlyDictionary<(int, int), List<int>> BossHuntPlacements { get; init; } = new Dictionary<(int, int), List<int>>();
    internal IReadOnlyDictionary<int, TutorialMonster[]> ConditionalMonsters { get; init; } = new Dictionary<int, TutorialMonster[]>();
    internal TutorialMonster[] RoomMonsters(int x, int y, int mapId)
    {
        if (!Monsters.TryGetValue(mapId, out var ordinary))
            throw new InvalidDataException($"地图 {mapId} 缺少本局的怪物定义。");
        if (!BossHuntPlacements.TryGetValue((x, y), out var ids)) return ordinary;
        var result = new List<TutorialMonster>(ordinary);
        foreach (int id in ids)
            foreach (var monster in ConditionalMonsters[mapId])
                if (monster.Id == id)
                {
                    if (result.Count >= byte.MaxValue) throw new InvalidDataException($"地图 {mapId} 的条件怪物数量超过客户端上限。");
                    result.Add(monster);
                }
        return result.ToArray();
    }
    internal IReadOnlyDictionary<int, HashSet<int>> MapPassiveObjectIds { get; init; } = new Dictionary<int, HashSet<int>>();
    internal bool OrdinaryDungeon { get; init; }
    internal bool VillageFight {get;init;}
    internal NativeRidable[] Ridables { get; init; }=[];
    internal bool RegenerateRidables { get; init; }
    internal NativeTimeSpiral? TimeSpiral { get; init; }
    internal byte HellDifficulty {get;init;}
    internal byte HellEvent {get;init;}
    internal (int X,int Y)? SealCell {get;init;}
    internal bool MarbleDungeon { get; init; }
    internal int TowerFloor { get; init; }
    internal bool Aincrad {get;init;}
    internal NativeEscortCart? EscortCart { get; init; }
    internal TowerApcProfile? TowerApc { get; init; }
    internal IReadOnlyDictionary<(int X, int Y), NativeDungeonEventMonster> EventMonsters { get; init; } =
        new Dictionary<(int, int), NativeDungeonEventMonster>();
    internal IReadOnlyDictionary<int, int> EventMonsterPositions { get; init; } = new Dictionary<int, int>();
    internal TutorialMonster[] EventActors(int x, int y, int mapId, int existingMonsterCount)
    {
        int positions = EventMonsterPositions.GetValueOrDefault(mapId);
        if (positions == 0 || !EventMonsters.TryGetValue((x, y), out var row)) return [];
        int count = Math.Clamp(row.Count, 0, existingMonsterCount);
        var actors = new TutorialMonster[count];
        for (int i = 0; i < actors.Length; i++)
            actors[i] = new(row.MonsterId, checked((byte)BasisLevel), 0, 100, 10000 + i % positions, row.SpecificDrops, row.RandomDrops);
        return actors;
    }
    internal byte Difficulty { get; init; }
    internal IReadOnlyDictionary<int, NativeMapChampionCount> MapChampions { get; init; }
        = new Dictionary<int, NativeMapChampionCount>();
    internal bool MoveMapEvenEnemy { get; init; }
    internal required NativeDungeonKillRules KillRules { get; init; }
    internal required string ArchiveHash { get; init; }
}

/// <summary>Strict, PVF-owned subset for the native first-run tutorial.</summary>
internal static class NativeTutorial
{
    // The current 85A client sub_1377730 picks the tutorial dungeon from the
    // character's job before sending CMD15:
    //     mov ecx,2710h ; cmp eax,9  -> 2711h ; cmp eax,0Ah -> 2712h
    //     cmp eax,0Bh   -> 2713h
    // i.e. jobs 9/10/11 each own a dedicated script and every other class
    // shares the generic one. The IDs are the client's own constants, not a
    // server-side choice, so they are listed with that origin recorded here.
    private static readonly IReadOnlyDictionary<byte, int> DedicatedDungeons = new Dictionary<byte, int>
    {
        [9] = 10001,  // Tutorial/Tutorial_timegate.dgn
        [10] = 10002, // Tutorial/Tutorial_timegate2.dgn
        [11] = 10003  // Tutorial/Tutorial_atslayer.dgn
    };
    internal const int DefaultDungeonId = 10000; // Tutorial/Tutorial.dgn

    internal static int DungeonIdFor(byte job) =>
        DedicatedDungeons.TryGetValue(job, out int dungeon) ? dungeon : DefaultDungeonId;

    internal static bool IsInitialModeFourSelection(byte job, byte level, uint tutorialFlags,
        bool selectionOpen, int dungeonId, byte difficulty, byte mode, byte requestFlag) =>
        selectionOpen && level == 1 && tutorialFlags == 0 && difficulty == 0 && mode == 4 && requestFlag == 0
            && (job == 9 && dungeonId == 10001 || job == 10 && dungeonId == 10002);

    // sub_1377A60 compares the current map against one of four second-room
    // IDs selected by the tutorial dungeon. Generic job tutorials use 61001.
    internal static int LevelUpMapIdFor(byte job) => DungeonIdFor(job) switch
    {
        10000 => 61001,
        10001 => 61009,
        10002 => 61016,
        10003 => 61023,
        _ => throw new InvalidDataException($"教程地下城没有等级提升房间映射：{job}")
    };

    internal static bool MeetsEntryRequirements(LoadedCharacter loaded, TutorialScene scene) =>
        loaded.Character.Job == scene.Job && loaded.Character.Level >= scene.MinimumRequiredLevel
            && (scene.NoFatigue || loaded.State.Fatigue < loaded.State.MaximumFatigue);

    internal static TutorialScene Load(NativePvfArchive archive, byte job, NativeMapCatalog? mapCatalog = null)
    {
        var definition = NativeDungeonCatalog.For(archive).Get(DungeonIdFor(job));
        var candidates = definition.Mazes.Where(maze => maze.QuestType == -1).ToArray();
        if (candidates.Length == 0) throw new InvalidDataException("原生教程没有普通迷宫。");
        var maze = candidates[Random.Shared.Next(candidates.Length)];
        maze.RequireCoordinateLayout();
        return NativeDungeonSceneLoader.Load(archive, job, definition, maze,
            maze.Starts[Random.Shared.Next(maze.Starts.Count)], maze.Bosses[Random.Shared.Next(maze.Bosses.Count)], mapCatalog);
    }
}
