namespace Native85Server.Data;

internal sealed record NativeDropLimitMonster(ushort UniqueId, bool CountedByMapInfo,
    bool DropLimitExcluded = false);

/// <summary>MapInfo::SelectDonsterItemDropLimit after its owner has shuffled monster_order_.</summary>
internal static class NativeMonsterDropLimit
{
    internal static NativeDropLimitMonster[] Apply(uint limit,
        IReadOnlyList<NativeDropLimitMonster> monsters,
        IReadOnlyList<ushort> shuffledOrder)
    {
        if (monsters.Select(monster => monster.UniqueId).Distinct().Count() != monsters.Count
            || monsters.Any(monster => monster.UniqueId == 0)
            || shuffledOrder.Count != monsters.Count
            || !shuffledOrder.ToHashSet().SetEquals(monsters.Select(monster => monster.UniqueId)))
            throw new InvalidDataException("Native map drop limit requires a shuffled permutation of unique live monster UIDs.");

        int counted = monsters.Count(monster => monster.CountedByMapInfo);
        int uncounted = monsters.Count - counted;
        if (limit == 0 || (uint)uncounted <= limit) return monsters.ToArray();

        var excluded = monsters.ToDictionary(monster => monster.UniqueId,
            monster => monster.CountedByMapInfo ? monster.DropLimitExcluded : true);
        var byUid = monsters.ToDictionary(monster => monster.UniqueId);
        for (uint index = 0; index < limit && index < (uint)shuffledOrder.Count; index++)
        {
            ushort uid = shuffledOrder[(int)index];
            var monster = byUid[uid];
            if (monster.CountedByMapInfo) limit++;
            excluded[uid] = false;
        }
        return monsters.Select(monster => monster with { DropLimitExcluded = excluded[monster.UniqueId] }).ToArray();
    }
}
