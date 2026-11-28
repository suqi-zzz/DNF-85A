using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeTownTravelRectangle(int X, int Y, int Width, int Height)
{
    // Geometry diagnostics use the usual half-open map rectangle. This is
    // not an extra GameWorld::check_move_area admission or coordinate clamp.
    internal bool Contains(int x, int y) => Width > 0 && Height > 0 && x >= X && y >= Y
        && (long)x < (long)X + Width && (long)y < (long)Y + Height;
}

internal sealed record NativeTownTravelPath(NativeTownTravelRectangle Rectangle,
    int DestinationVillage, int DestinationArea, IReadOnlyList<int> QuestConditions);
internal sealed record NativeTownVirtualArea(NativeTownTravelRectangle Rectangle,
    IReadOnlyList<int> QuestConditions);
internal sealed record NativeTownTravelMap(string Resource, IReadOnlyList<NativeTownTravelPath> MovablePaths,
    IReadOnlyList<NativeTownVirtualArea> VirtualAreas, IReadOnlyList<NativeTownTravelPath> GuildAgitEntrances)
{
    internal IReadOnlyList<(int Id, int X, int Y)> NpcPositions { get; init; } = [];
}

internal sealed record NativeTownTravelArea(int Village, int Area, string RequestedMapResource,
    NativeTownTravelMap ServerMap)
{
    internal (int X, int Y) GateCenter()
    {
        var area = ServerMap.VirtualAreas.FirstOrDefault()
            ?? throw new InvalidDataException($"PVF 传送入口缺少 virtual movable area：{ServerMap.Resource}");
        return (checked(area.Rectangle.X + area.Rectangle.Width / 2),
            checked(area.Rectangle.Y + area.Rectangle.Height / 2));
    }
    // Retain conditional rows as data. Their quest conditions belong to the
    // original client/map owner; this query only says the route is declared.
    internal bool HasRouteTo(int village, int area) => village >= 0 && area >= 0
        && ServerMap.MovablePaths.Any(path => path.DestinationVillage == village && path.DestinationArea == area);
    internal bool ContainsVirtualPosition(int x, int y)
        => ServerMap.VirtualAreas.Any(area => area.Rectangle.Contains(x, y));
}

/// <summary>
/// Archive-owned town map travel data. Native Area::set_area copies the path
/// destination pairs; GameWorld stores client-computed destination coordinates
/// rather than replacing them with hard-coded server spawn points.
/// </summary>
internal sealed class NativeTownTravelCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeTownTravelCatalog> Catalogs = new();
    internal IReadOnlyDictionary<(int Village, int Area), NativeTownTravelArea> Areas { get; }
    internal static NativeTownTravelCatalog For(NativePvfArchive archive)
        => Catalogs.GetValue(archive, value => new(value));

    private NativeTownTravelCatalog(NativePvfArchive archive)
    {
        var areas = new Dictionary<(int, int), NativeTownTravelArea>();
        var maps = new Dictionary<string, NativeTownTravelMap>(StringComparer.OrdinalIgnoreCase);
        foreach (var town in NativeTownCatalog.For(archive).Towns.Values)
        foreach (var area in town.Areas.Values)
        {
            string requested = NormalizeMapPath(area.MapResource);
            string resource = archive.ResolveServerScript(requested)
                ?? throw new InvalidDataException($"原生城镇地图缺失：{requested}");
            if (!maps.TryGetValue(resource, out var map))
                maps.Add(resource, map = ReadMap(archive, resource));
            areas.Add((town.Id, area.Id), new(town.Id, area.Id, requested, map));
        }
        Areas = new ReadOnlyDictionary<(int, int), NativeTownTravelArea>(areas);
    }

    internal bool TryGetArea(int village, int area, [NotNullWhen(true)] out NativeTownTravelArea? travel)
        => Areas.TryGetValue((village, area), out travel);

    private static string NormalizeMapPath(string path)
    {
        string normalized = path.Replace('\\', '/').ToLowerInvariant();
        if (!normalized.StartsWith("map/", StringComparison.Ordinal) || !normalized.EndsWith(".map", StringComparison.Ordinal)
            || normalized.Split('/').Any(part => part.Length == 0 || part is "." or ".."))
            throw new InvalidDataException($"Town map is not a native relative map resource: {path}");
        return normalized;
    }

    private static NativeTownTravelMap ReadMap(NativePvfArchive archive, string resource)
    {
        var tokens = archive.Tokens(resource);
        var paths = new List<NativeTownTravelPath>();
        var virtualAreas = new List<NativeTownVirtualArea>();
        var guildEntrances = new List<NativeTownTravelPath>();
        var npcs = new List<(int Id, int X, int Y)>();
        int Integer(ref int at)
        {
            if (at >= tokens.Count || tokens[at].Type is not (2 or 3 or 4))
                throw new InvalidDataException($"Town travel integer row is truncated: {resource}");
            var token = tokens[at++];
            if (token.Type is 2 or 3) return token.Integer;
            float value = token.Float;
            if (!float.IsFinite(value) || value < int.MinValue || value >= 2147483648d)
                throw new InvalidDataException($"Town travel coordinate is outside the native integer range: {resource}");
            return (int)value;
        }
        NativeTownTravelRectangle Rectangle(ref int at)
        {
            var rectangle = new NativeTownTravelRectangle(Integer(ref at), Integer(ref at), Integer(ref at), Integer(ref at));
            if (rectangle.Width < 0 || rectangle.Height < 0)
                throw new InvalidDataException($"Town travel rectangle has a negative extent: {resource}");
            return rectangle;
        }
        IReadOnlyList<int> Conditions(ref int at)
        {
            if (at >= tokens.Count || tokens[at].Type != 5 || tokens[at].Text != "[quest condition]") return [];
            at++;
            var conditions = new List<int>();
            while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4) conditions.Add(Integer(ref at));
            if (at >= tokens.Count || tokens[at].Type != 5 || tokens[at++].Text != "[/quest condition]")
                throw new InvalidDataException($"Town travel quest-condition list is not closed: {resource}");
            return conditions.AsReadOnly();
        }
        for (int at = 0; at < tokens.Count;)
        {
            var token = tokens[at++];
            if (token.Type == 5 && token.Text == "[NPC]")
            {
                npcs.Clear();
                while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4)
                {
                    int id = Integer(ref at);
                    if (at < tokens.Count && tokens[at].Type is 2 or 3 or 4) Integer(ref at);
                    if (at < tokens.Count && tokens[at].Text == "[visible on dungeon clear]") at++;
                    if (at >= tokens.Count || tokens[at++].Type != 7)
                        throw new InvalidDataException($"城镇 NPC 方向记录截断：{resource}");
                    npcs.Add((id, Integer(ref at), Integer(ref at)));
                    Integer(ref at);
                }
                continue;
            }
            if (token.Type != 5 || token.Text is not ("[town movable area]" or "[virtual movable area]" or "[guild agit entrance info]")) continue;
            string tag = token.Text;
            bool virtualArea = tag == "[virtual movable area]";
            var target = tag == "[guild agit entrance info]" ? guildEntrances : paths;
            if (virtualArea) virtualAreas.Clear(); else target.Clear(); // Native parser replaces a repeated section.
            while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4)
            {
                var rectangle = Rectangle(ref at);
                if (virtualArea) virtualAreas.Add(new(rectangle, Conditions(ref at)));
                else
                {
                    int village = Integer(ref at), area = Integer(ref at);
                    target.Add(new(rectangle, village, area,
                        tag == "[town movable area]" ? Conditions(ref at) : []));
                }
            }
            string end = "[/" + tag[1..];
            if (at >= tokens.Count || tokens[at].Type != 5 || tokens[at++].Text != end)
                throw new InvalidDataException($"Town travel section is not closed: {resource} {tag}");
        }
        return new(resource, paths.AsReadOnly(), virtualAreas.AsReadOnly(), guildEntrances.AsReadOnly())
            { NpcPositions = npcs.AsReadOnly() };
    }
}
