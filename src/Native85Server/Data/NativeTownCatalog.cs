using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeTownRequirement(int MinimumLevel, int[] CompletedQuests);
internal sealed record NativeTownArea(int Id, string MapResource, string Type, int[] Arguments, bool PrivateStoreEnabled = true);
internal sealed record NativeTownDefinition(int Id, string Resource, IReadOnlyDictionary<int, NativeTownArea> Areas,
    NativeTownRequirement Permission, IReadOnlyDictionary<int, NativeTownRequirement> JobPermissions)
{
    internal int GateArea => Areas.Values.Where(area => area.Type == "[gate]").MinBy(area => area.Id)?.Id ?? 1;
    internal byte CheckEntry(LoadedCharacter character)
    {
        // CUser::CheckMoveTown's persistent requirements are selected as a
        // whole per job; exceptions do not inherit the default quest list.
        var rule = JobPermissions.GetValueOrDefault(character.Character.Job) ?? Permission;
        if (character.Character.Level < rule.MinimumLevel) return 8;
        return rule.CompletedQuests.All(id => character.State.ClearedQuests[id] == 1) ? (byte)0 : (byte)7;
    }

    internal byte CheckMove(LoadedCharacter character, bool pvpChannel)
    {
        if (pvpChannel || Id <= 10 && (0x580 & (1 << Id)) != 0) return 0;
        return CheckEntry(character);
    }
}

/// <summary>The native .twn area and permission grammar, scoped to an immutable archive.</summary>
internal sealed class NativeTownCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeTownCatalog> Catalogs = new();
    internal IReadOnlyDictionary<int, NativeTownDefinition> Towns { get; }
    internal NativeTownDefinition? ChannelTown(ChannelDefinition channel)
    {
        // VM getCurCharacVill 0x861BFC0 resolves the channel town independently of the saved village.
        string? resource=channel.Environment switch
        {
            19=>"town/ZombiMode.twn",
            >=14 and <=16=>"town/Fair_PVP.twn",
            // Ordinary PvP uses the separate pvp_village_ initialized to Hendon Myre.
            8 or 13=>"town/HendonMyre.twn",
            _=>null
        };
        if(resource==null) return null;
        return Towns.Values.SingleOrDefault(t=>t.Resource.Equals(resource,StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"频道 {channel.ChannelId} 缺少专属城镇 {resource}");
    }
    internal static bool IsSeriaRoom(NativeTownDefinition town, int area)
        => town.Id >= 12 && town.Areas.Count != 0 && town.GateArea == area;
    internal static NativeTownCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));
    private NativeTownCatalog(NativePvfArchive archive)
    {
        var towns = new Dictionary<int, NativeTownDefinition>();
        foreach (var (id, relative) in NativeCharacterInitialData.Index(archive, "town/town.lst"))
        {
            string resource = "town/" + relative;
            var tokens = archive.Tokens(resource);
            var areas = new Dictionary<int, NativeTownArea>();
            var jobs = new Dictionary<int, NativeTownRequirement>();
            int level = 0; int[] quests = []; bool permissionRead = false;
            int Int(ref int at)
            {
                if (at >= tokens.Count) throw new InvalidDataException($"城镇整数记录截断：{resource}");
                return tokens[at++].ScanInt(resource);
            }
            string Text(ref int at, byte type)
            {
                if (at >= tokens.Count || tokens[at].Type != type || tokens[at].Text == null)
                    throw new InvalidDataException($"城镇字符串记录截断：{resource}");
                return tokens[at++].Text!;
            }
            NativeTownRequirement ReadPermission(ref int at, string closing, bool exceptions)
            {
                int needLevel = 0; int[] needQuests = [];
                while (at < tokens.Count)
                {
                    string tag = Text(ref at, 5);
                    if (tag == closing) return new(needLevel, needQuests);
                    if (tag == "[need level]")
                    {
                        needLevel = Int(ref at);
                        if (needLevel < 0) throw new InvalidDataException($"城镇等级条件无效：{resource}");
                    }
                    else if (tag == "[need quest]")
                    {
                        var values = new List<int>();
                        while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4) values.Add(Int(ref at));
                        if (values.Count == 0 || values.Any(value => value is <= 0 or >= 30000) || Text(ref at, 5) != "[/need quest]")
                            throw new InvalidDataException($"城镇任务条件无效：{resource}");
                        needQuests = values.ToArray();
                    }
                    else if (exceptions && tag == "[exceptional character]")
                    {
                        int job = NativeJobIds.FromTag("[" + Text(ref at, 7) + "]");
                        var requirement = ReadPermission(ref at, "[/exceptional character]", false);
                        if (job >= 12 || !jobs.TryAdd(job, requirement)) throw new InvalidDataException($"城镇职业条件重复或无效：{resource}");
                    }
                    else if (!(exceptions && tag == "[/exceptional character]"))
                        throw new InvalidDataException($"城镇权限标签未知：{resource} {tag}");
                }
                throw new InvalidDataException($"城镇权限记录未闭合：{resource}");
            }
            for (int at = 0; at < tokens.Count;)
            {
                if (tokens[at].Type != 5) { at++; continue; }
                string tag = Text(ref at, 5);
                if (tag == "[area]")
                {
                    int areaId = Int(ref at); string map = Text(ref at, 7);
                    string kind = Text(ref at, 7);
                    if (kind == "[minimap rect]")
                    {
                        int count = 0;
                        while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4) { _ = Int(ref at); count++; }
                        if (count % 4 != 0 || Text(ref at, 7) != "[/minimap rect]")
                            throw new InvalidDataException($"城镇小地图矩形无效：{resource}");
                        kind = Text(ref at, 7);
                    }
                    bool privateStore = true;
                    if (kind == "[use private store]") { privateStore = Int(ref at) != 0; kind = Text(ref at, 7); }
                    if (kind is not ("[normal]" or "[gate]" or "[fishing place]" or "[pub]" or "[dungeon gate]"
                        or "[safe zone against a]" or "[safe zone against b]"))
                        throw new InvalidDataException($"城镇区域类型未知：{resource} {kind}");
                    var args = new List<int>();
                    while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4) args.Add(Int(ref at));
                    if (areaId is < 0 or > 254 || Text(ref at, 5) != "[/area]")
                        throw new InvalidDataException($"城镇区域记录无效：{resource}");
                    areas[areaId] = new(areaId, "map/" + map, kind, args.ToArray(), privateStore);
                }
                else if (tag == "[permission]")
                {
                    if (permissionRead) throw new InvalidDataException($"城镇权限表重复：{resource}");
                    var permission = ReadPermission(ref at, "[/permission]", true);
                    level = permission.MinimumLevel; quests = permission.CompletedQuests; permissionRead = true;
                }
                else if (!permissionRead && tag == "[limit level]") level = Int(ref at);
                else if (!permissionRead && tag == "[need quest]")
                { int quest = Int(ref at); quests = quest == 0 ? [] : [quest]; }
            }
            if (level < 0 || quests.Any(quest => quest is <= 0 or >= 30000))
                throw new InvalidDataException($"城镇默认权限无效：{resource}");
            towns.Add(id, new(id, resource, areas, new(level, quests), jobs));
        }
        Towns = towns;
    }
}
