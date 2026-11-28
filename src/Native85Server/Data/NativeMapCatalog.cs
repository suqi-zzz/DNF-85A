using System.Runtime.CompilerServices;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeMapDefinition(int Id, string Resource, int[] Dungeons,
    (int Area, int Direction)[] Entrances, int Type, bool CanStart)
{
    internal int MaximumMonsterCountException { get; init; }
    internal int MaximumMonsterDropException { get; init; }
    internal NativeBloodWaves? BloodWaves { get; init; }
}

internal sealed class NativeMapCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeMapCatalog> Catalogs = new();
    private readonly IReadOnlyDictionary<int, NativeMapDefinition> _maps;
    private readonly Dictionary<int, TutorialMonster[]> _objectMonsters = [];
    internal TutorialMonster[] ObjectMonsters(int map, IReadOnlyList<NativeMapMonsterAction> actions)
    {
        // CMap::set_map rolls once when loading this map into the server's resource generation.
        lock (_objectMonsters)
        {
            if (_objectMonsters.TryGetValue(map, out var existing)) return existing;
            var selected = new List<TutorialMonster>();
            foreach (var action in actions)
            {
                if (action.Denominator == 0 || NativeLibcRandom.Shared.GetRandInt(100) > 100L * action.Numerator / action.Denominator
                    || action.Level is <= 0 or > 200) continue;
                selected.Add(new(action.MonsterId, (byte)action.Level, 1, 100, 0, 0, 0)
                    { SpecialObjectIndex = action.ObjectIndex });
            }
            return _objectMonsters[map] = selected.ToArray();
        }
    }
    private NativeMapCatalog(IReadOnlyDictionary<int, NativeMapDefinition> maps) => _maps = maps;
    internal NativeBloodWaves BloodWaves(int map) => _maps.TryGetValue(map,out var definition) && definition.BloodWaves is { } waves
        ? waves : throw new InvalidDataException($"地图 {map} 缺少祭坛刷怪数据。");
    internal bool BelongsToDungeon(int mapId, int dungeonId) =>
        _maps.TryGetValue(mapId, out var map) && map.Dungeons.Contains(dungeonId);
    internal bool AcceptsEntrance(int mapId,int dungeon,int grid,int direction,bool random)
        => _maps.TryGetValue(mapId,out var map) && map.Dungeons.Contains(dungeon) &&
            (random && map.Entrances.Length==0 ? grid==15 :
                map.Entrances.Any(e=>(!random || e.Area==grid) && (e.Direction & direction)!=0));
    internal IReadOnlyList<int> DungeonIds(int mapId) =>
        _maps.TryGetValue(mapId, out var map) ? map.Dungeons : [];
    internal IReadOnlyList<int> StartMaps(int dungeon, int area) => _maps.Values.Where(map => map.CanStart
        && map.Dungeons.Contains(dungeon) && (map.Entrances.Length == 0 ? area == 15 : map.Entrances.Any(pair => pair.Area == area)))
        .Select(map => map.Id).Order().ToArray();
    internal IReadOnlyList<int> DungeonMapsOfType(int dungeon, int type, int area) => _maps.Values
        .Where(map => map.Dungeons.Contains(dungeon) && map.Type == type
            && (map.Entrances.Length == 0 ? area == 15 : map.Entrances.Any(entrance => entrance.Area == area)))
        .Select(map => map.Id).Order().ToArray();
    internal IReadOnlyDictionary<int, (int Area, int Direction)[]> Entrances =>
        _maps.ToDictionary(pair => pair.Key, pair => pair.Value.Entrances);
    internal IReadOnlyDictionary<int, int> MonsterCountExceptions =>
        _maps.Where(pair => pair.Value.MaximumMonsterCountException != 0)
            .ToDictionary(pair => pair.Key, pair => pair.Value.MaximumMonsterCountException);
    internal IReadOnlyDictionary<int, int> MonsterDropExceptions =>
        _maps.Where(pair => pair.Value.MaximumMonsterDropException != 0)
            .ToDictionary(pair => pair.Key, pair => pair.Value.MaximumMonsterDropException);
    internal uint MonsterDropCap(int mapId, int serverDefault)
        => unchecked((uint)(_maps.TryGetValue(mapId, out var map) && map.MaximumMonsterDropException != 0
            ? map.MaximumMonsterDropException : serverDefault));

    internal static NativeMapCatalog Load(NativePvfArchive archive)
    {
        var index = NativeCharacterInitialData.Index(archive, "map/map.lst");
        var maps = new Dictionary<int, NativeMapDefinition>();
        foreach (var (id, relative) in index)
        {
            if (id == 50000) continue; // native load_map_files clears this reserved script instead of importing it
            var tokens = archive.Tokens("map/" + relative);
            var dungeons = new List<int>(); var entrances = new List<(int, int)>(); bool start = false; int type = 0;
            int maximumMonsterCountException = 0, maximumMonsterDropException = 0;
            NativeBloodWaves? bloodWaves = null;
            for (int at = 0; at < tokens.Count; at++)
            {
                if (tokens[at].Type != 5) continue;
                if (tokens[at].Text == "[time line]")
                {
                    while (++at < tokens.Count && !(tokens[at].Type == 5 && tokens[at].Text == "[/time line]")) { }
                    if (at >= tokens.Count) throw new InvalidDataException($"地图时间线未闭合：{relative}");
                    continue;
                }
                if (tokens[at].Text is "[blood monster]" or "[ultimate monster]")
                    bloodWaves = NativeBloodWaves.Read(tokens,at,relative);
                else if (tokens[at].Text == "[max monster count exception]")
                {
                    if (++at >= tokens.Count) throw new InvalidDataException($"地图怪物计数缺少整数：{relative}");
                    maximumMonsterCountException = tokens[at].ScanInt(relative);
                }
                else if (tokens[at].Text == "[max monster drop exception]")
                {
                    if (++at >= tokens.Count) throw new InvalidDataException($"地图怪物掉落上限缺少整数：{relative}");
                    maximumMonsterDropException = tokens[at].ScanInt(relative);
                }
                else if (tokens[at].Text == "[type]")
                {
                    if (at + 1 >= tokens.Count || tokens[at + 1].Type != 7) throw new InvalidDataException($"地图类型缺失：{relative}");
                    type = tokens[++at].Text switch { "[normal]" => 0, "[boss]" => 1, "[dummy]" => 2, "[cover]" => 3,
                        _ => throw new InvalidDataException($"地图类型未知：{relative}") };
                }
                else if (tokens[at].Text == "[dungeon]")
                {
                    dungeons.Clear();
                    while (at + 1 < tokens.Count && tokens[at + 1].Type is 2 or 3 or 4)
                        dungeons.Add(tokens[++at].ScanInt(relative));
                }
                else if (tokens[at].Text == "[dungeon start area]")
                {
                    if (at + 4 >= tokens.Count)
                        throw new InvalidDataException($"地图起始区域截断：{relative}");
                    _ = tokens[++at].ScanInt(relative);
                    _ = tokens[++at].ScanInt(relative);
                    start = tokens[++at].ScanInt(relative) > 0;
                    _ = tokens[++at].ScanInt(relative);
                }
                else if (tokens[at].Text == "[greed]")
                {
                    entrances.Clear();
                    if (++at >= tokens.Count || tokens[at].Type != 7) throw new InvalidDataException($"地图入口标签缺少字符串：{relative}");
                    string compact = new(archive.String(tokens[at].Raw).Where(value => !char.IsWhiteSpace(value)).ToArray());
                    if (compact.Length % 4 != 0) throw new InvalidDataException($"地图入口方向记录截断：{relative}");
                    for (int offset = 0; offset < compact.Length; offset += 4)
                        entrances.Add((Symbol(compact[offset], compact[offset + 1]), Symbol(compact[offset + 2], compact[offset + 3])));
                }
            }
            maps.Add(id, new(id, "map/" + relative, dungeons.ToArray(), entrances.ToArray(), type, start)
            { BloodWaves = bloodWaves, MaximumMonsterCountException = maximumMonsterCountException,
                MaximumMonsterDropException = maximumMonsterDropException });
        }
        return new(maps);
    }

    internal static NativeMapCatalog For(NativePvfArchive archive)
        => Catalogs.GetValue(archive, Load);
    internal static int Symbol(char first, char second) => first == second && first is >= 'A' and <= 'P'
        ? first - 'A' : throw new InvalidDataException("原生迷宫入口符号不属于 AA..PP。");
}
