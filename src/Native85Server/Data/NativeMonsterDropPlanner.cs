namespace Native85Server.Data;

internal sealed record NativeMonsterDropAttemptDraws(uint Probability, uint? Rarity,
    NativeRandomOptionDraws? RandomOption, uint? ItemPool);

internal enum NativeMonsterDropAttemptOutcome
{
    ProbabilityMiss,
    NoCandidate,
    Selected
}

internal sealed record NativeMonsterDropAttemptPlan(int DropType, int ProbabilityThreshold,
    uint ProbabilityDraw, bool ProbabilityPassed, int? Rarity,
    NativeMonsterItemSelection? ItemSelection, NativeMonsterDropAttemptOutcome Outcome);

/// <summary>Pure PVF-backed ordinary monster drop selection; no item or map state is mutated.</summary>
internal static class NativeMonsterDropPlanner
{
    internal static NativeMonsterDropAttemptPlan SelectNormal(
        NativeMonsterDropTable rules, NativeItemDropCatalog items, NativeLuckRules luck,
        NativeMonsterDropContext context, int dropType, NativeLuckContext luckContext,
        float marketDropRate, float firstKillScale, float randomDropScale,
        NativeMonsterDropAttemptDraws draws)
    {
        ArgumentNullException.ThrowIfNull(draws);
        if (dropType is < 1 or > 4 || draws.Probability > 10000)
            throw new InvalidDataException("Native monster-drop attempt draw or item type is invalid.");

        int probability = NativeMonsterDropThresholds.Item(rules, context, dropType,
            marketDropRate, firstKillScale, randomDropScale);
        if (!NativeMonsterDropThresholds.PassesInclusiveDraw(probability, draws.Probability))
            return new(dropType, probability, draws.Probability, false, null, null,
                NativeMonsterDropAttemptOutcome.ProbabilityMiss);

        if (draws.Rarity is not (>= 1 and <= 1_000_000))
            throw new InvalidOperationException("Native monster rarity-selection stream value is required after a passing probability roll.");
        int rarityBase = checked((dropType - 1) * 6);
        int rarity = luck.SelectRarity(rules.RarityDecisions.Skip(rarityBase).Take(6).ToArray(),
            checked((int)draws.Rarity.Value), dropType, luckContext);
        var item = items.SelectMonsterItem(rules, dropType, rarity, context.CharacterLevel,
            draws.RandomOption, draws.ItemPool);
        return new(dropType, probability, draws.Probability, true, rarity, item,
            item.Item == null ? NativeMonsterDropAttemptOutcome.NoCandidate : NativeMonsterDropAttemptOutcome.Selected);
    }
}
