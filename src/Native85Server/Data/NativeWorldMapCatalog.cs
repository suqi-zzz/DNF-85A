using System.Runtime.CompilerServices;

namespace Native85Server.Data;

// Preserve the legacy importer's area_index and the [in progress] marker.
// Their visibility consumer is separate from the server membership check.
internal sealed record NativeWorldMapDungeon(int DungeonId, int ConditionId, bool InProgress);
internal sealed record NativeWorldMapDefinition(int Id, string Resource,
    IReadOnlyList<NativeWorldMapDungeon> Dungeons, bool HellEnabled,
    IReadOnlyList<int> HellQuests, IReadOnlyList<(int Item, int Count)> FreePassItems,
    IReadOnlyList<int> ItemConditions, int FestivalCondition, int Exercise)
{
    internal IReadOnlySet<int> ExistingDungeonIds { get; init; } = new HashSet<int>();
    // CWorldMap::set_world_map/hasDungeon uses membership, independently of
    // the client's visibility condition. Duplicate quest rows must survive.
    internal bool HasDungeon(int dungeonId) => ExistingDungeonIds.Contains(dungeonId);
}

internal sealed class NativeWorldMapCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeWorldMapCatalog> Catalogs = new();
    internal IReadOnlyDictionary<int, NativeWorldMapDefinition> Maps { get; }
    internal static NativeWorldMapCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));

    private NativeWorldMapCatalog(NativePvfArchive archive)
    {
        var maps = new Dictionary<int, NativeWorldMapDefinition>();
        var dungeonIndex = NativeDungeonCatalog.For(archive).Index;
        foreach (var (id, relative) in NativeCharacterInitialData.Index(archive, "worldmap/worldmap.lst"))
        {
            string resource = "worldmap/" + relative;
            var tokens = archive.Tokens(resource);
            var dungeons = new List<NativeWorldMapDungeon>(); var quests = new List<int>();
            var freePass = new List<(int, int)>(); var itemConditions = new List<int>();
            bool hell = false; int festival = 0, exercise = 0;
            bool HasNumber(int at) => at < tokens.Count && tokens[at].Type is 2 or 3 or 4;
            int Int(ref int at)
            {
                if (at >= tokens.Count)
                    throw new InvalidDataException($"世界地图整数记录截断：{resource}");
                return tokens[at++].ScanInt(resource);
            }
            for (int at = 0; at < tokens.Count;)
            {
                var tag = tokens[at++]; if (tag.Type != 5) continue;
                if (tag.Text == "[dungeon]")
                {
                    dungeons.Clear();
                    while (HasNumber(at))
                    {
                        int dungeon = Int(ref at); bool progress = false;
                        if (at < tokens.Count && tokens[at].Type == 5 && tokens[at].Text == "[in progress]")
                        { progress = true; at++; }
                        int quest = Int(ref at);
                        if (dungeon <= 0 || quest < -1) throw new InvalidDataException($"世界地图地下城条件无效：{resource}");
                        dungeons.Add(new(dungeon, quest, progress));
                    }
                    if (at >= tokens.Count || tokens[at].Text != "[/dungeon]")
                        throw new InvalidDataException($"世界地图地下城表未闭合：{resource}");
                    at++;
                }
                else if (tag.Text == "[hell dungeon]") hell = Int(ref at) != 0;
                else if (tag.Text == "[festival condition]") festival = Int(ref at);
                else if (tag.Text == "[exercise]") exercise = Int(ref at);
                else if (tag.Text == "[hell quest]")
                    while (HasNumber(at)) quests.Add(Int(ref at));
                else if (tag.Text == "[hell freepass item]")
                    while (HasNumber(at))
                    {
                        int item = Int(ref at), count = Int(ref at);
                        if (item <= 0 || count <= 0) throw new InvalidDataException($"世界地图深渊通行证无效：{resource}");
                        freePass.Add((item, count));
                    }
                else if (tag.Text == "[item condition]")
                {
                    // The native reader keeps the item and consumes its optional second column.
                    while (HasNumber(at))
                    {
                        itemConditions.Add(Int(ref at));
                        if (HasNumber(at)) _ = Int(ref at);
                    }
                }
            }
            if(id==14 && dungeonIndex.TryGetValue(100,out var dale) && dale.Equals("southerndale/grimseeker.dgn",StringComparison.OrdinalIgnoreCase)
                && !dungeons.Any(d=>d.DungeonId==100)) dungeons.Add(new(100,-1,false));
            maps.Add(id, new(id, resource, dungeons.ToArray(), hell, quests.ToArray(), freePass.ToArray(),
                itemConditions.ToArray(), festival, exercise)
            { ExistingDungeonIds = dungeons.Where(row => dungeonIndex.ContainsKey(row.DungeonId)).Select(row => row.DungeonId).ToHashSet() });
        }
        Maps = maps;
    }

    internal NativeWorldMapDefinition? AtArea(NativeTownCatalog towns, int village, int area)
    {
        if (!towns.Towns.TryGetValue(village, out var town) || !town.Areas.TryGetValue(area, out var definition)
            || definition.Type != "[dungeon gate]") return null;
        if (definition.Arguments.Length == 0 || !Maps.TryGetValue(definition.Arguments[0], out var map))
            throw new InvalidDataException("城镇地下城入口引用了缺失的原生世界地图。");
        return map;
    }
}
