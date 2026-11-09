namespace Native85Server.Data;

/// <summary>CParty::die_mob chooses a nonzero map exception before the
/// ServerParameterScript ordinary-monster reward limit. Both are PVF data.</summary>
internal sealed class NativeDungeonKillRules
{
    internal int MaximumOrdinaryDropsPerMap { get; }
    private readonly IReadOnlyDictionary<int, int> _mapExceptions;
    private NativeDungeonKillRules(int maximum, IReadOnlyDictionary<int, int> exceptions)
    { MaximumOrdinaryDropsPerMap = maximum; _mapExceptions = exceptions; }

    internal static NativeDungeonKillRules Load(NativePvfArchive archive, NativeMapCatalog maps)
    {
        var tokens = archive.Tokens("etc/serverparameter.etc");
        int[] matches = Enumerable.Range(0, tokens.Count).Where(at => tokens[at].Type == 5
            && tokens[at].Text == "[max monster drop per map]").ToArray();
        // Native ServerParameterScript::clear sets zero when the tag is absent.
        int maximum = 0;
        if (matches.Length > 1 || matches.Length == 1 && (matches[0] + 1 >= tokens.Count || tokens[matches[0] + 1].Type != 2))
            throw new InvalidDataException("原生每图普通怪物奖励上限重复或缺少整数。");
        if (matches.Length == 1) maximum = tokens[matches[0] + 1].Integer;
        return new(maximum, maps.MonsterCountExceptions);
    }
    internal int MaximumForMap(int mapId) => _mapExceptions.TryGetValue(mapId, out int maximum) && maximum != 0
        ? maximum : MaximumOrdinaryDropsPerMap;
}
