namespace Native85Server.Data;

/// <summary>CParty::die_mob chooses a nonzero map exception before the
/// ServerParameterScript ordinary-monster reward limit. Both are PVF data.</summary>
internal sealed class NativeDungeonKillRules
{
    internal int MaximumOrdinaryDropsPerMap { get; }
    private readonly IReadOnlyDictionary<int, int> _mapExceptions;
    private readonly NativeMapCatalog _maps;
    private NativeDungeonKillRules(int maximum, NativeMapCatalog maps)
    { MaximumOrdinaryDropsPerMap = maximum; _mapExceptions = maps.MonsterCountExceptions; _maps = maps; }

    internal static NativeDungeonKillRules Load(NativePvfArchive archive, NativeMapCatalog maps)
    {
        return new(NativeMonsterDropRules.ReadServerDropCap(archive), maps);
    }
    internal int MaximumForMap(int mapId) => _mapExceptions.TryGetValue(mapId, out int maximum) && maximum != 0
        ? maximum : MaximumOrdinaryDropsPerMap;
    internal uint DropLimitForMap(int mapId) => _maps.MonsterDropCap(mapId, MaximumOrdinaryDropsPerMap);
}
