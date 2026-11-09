namespace Native85Server.Data;

internal sealed record TutorialMonster(int Id, byte Level, byte Kind, byte Team, byte SpawnOrder,
    byte SpecificDropCount = 1, byte RandomDropCount = 1);
internal sealed record TutorialMapGeometry(int[] PathGatePositions, int[] PathGateRecognizeRanges);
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
    internal IReadOnlyDictionary<(int X, int Y), int[]> BossMaps { get; init; } = new Dictionary<(int, int), int[]>();
    internal IReadOnlySet<(int X, int Y)> RandomMapCells { get; init; } = new HashSet<(int, int)>();
    internal bool QuestMaze { get; init; }
    internal required NativeDungeonKillRules KillRules { get; init; }
    internal required string ArchiveHash { get; init; }
}

/// <summary>Strict, PVF-owned subset for the native first-run Slayer tutorial.</summary>
internal static class NativeTutorial
{
    private const int DungeonId = 10003;
    // Current 85A client sub_1377A60 compares CMap's map ID against 0xEE5F
    // before emitting empty CMD481: the second room, not map 61024.
    internal const int LevelUpMapId = 61023;

    internal static bool MeetsEntryRequirements(LoadedCharacter loaded, TutorialScene scene) =>
        loaded.Character.Job == scene.Job && loaded.Character.Level >= scene.MinimumRequiredLevel
            && (scene.NoFatigue || loaded.State.Fatigue < loaded.State.MaximumFatigue);

    internal static TutorialScene Load(NativePvfArchive archive, byte job, NativeMapCatalog? mapCatalog = null)
    {
        if (job != 11) throw new InvalidDataException("Native first-run tutorial is not defined for this job.");
        var definition = NativeDungeonCatalog.For(archive).Get(DungeonId);
        var candidates = definition.Mazes.Where(maze => maze.QuestType == -1).ToArray();
        if (candidates.Length == 0) throw new InvalidDataException("原生教程没有普通迷宫。");
        var maze = candidates[Random.Shared.Next(candidates.Length)];
        maze.RequireCoordinateLayout();
        return NativeDungeonSceneLoader.Load(archive, job, definition, maze,
            maze.Starts[Random.Shared.Next(maze.Starts.Count)], maze.Bosses[Random.Shared.Next(maze.Bosses.Count)], mapCatalog);
    }
}
