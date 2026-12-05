namespace Native85Server.Data;

internal sealed record NativeMonsterDropContext(int CharacterLevel, int MonsterRole,
    int DungeonStandardLevel, int Difficulty, int PartyMemberCount, int BourgeoisRate,
    int StandardDropRate, int TableRatio=1, int PremiumIndependentRate=0);

/// <summary>PVF-driven probability math before native CMTRand, LuckPoint and item creation owners.</summary>
internal static class NativeMonsterDropThresholds
{
    internal static int HellItem(NativeHellDropTable table, int dungeonStandardLevel,
        int difficulty, int standardDropRate)
    {
        if (dungeonStandardLevel is < 0 or > 200 || difficulty is < 0 or > 4 || standardDropRate < 0)
            throw new InvalidDataException("原生HellParty掉落概率上下文无效。");
        var row = table.DifficultyProbabilities.FirstOrDefault(value =>
            value.FirstLevel <= dungeonStandardLevel && value.LastLevel >= dungeonStandardLevel);
        if (row == null) return 0;
        return checked((int)((long)standardDropRate * row.Weights[difficulty] / 100));
    }

    internal static bool PassesHellItemDraw(int threshold, uint draw)
    {
        if (threshold < 0 || draw > 1000) throw new ArgumentOutOfRangeException(nameof(threshold));
        return draw <= threshold;
    }

    internal static int Gold(NativeMonsterDropTable table, NativeMonsterDropContext context)
    {
        Validate(table, context);
        var row = Probability(table, context.DungeonStandardLevel);
        if (row == null) return 0;
        int party = context.PartyMemberCount - 1;
        double value = Truncate((double)checked(row.Weights[0]*context.TableRatio)
            * table.DifficultyBonusRates[context.Difficulty]
            * table.MonsterTypeBonusRates[context.MonsterRole]
            * table.PartyMemberBonusRates[party]);
        int bourgeois = Math.Clamp(context.BourgeoisRate, 0, 100);
        if (bourgeois > 50)
        {
            float reduction = (float)((bourgeois - 50) * 0.0020000001d + 0.0099999998d);
            value = Truncate(value * (1.0d - reduction));
        }
        return checked((int)((long)context.StandardDropRate * (int)value / 100));
    }

    internal static int Item(NativeMonsterDropTable table, NativeMonsterDropContext context,
        int dropType, float marketDropRate = 1.0f, float firstKillScale = 1.0f,
        float randomDropScale = 1.0f)
    {
        Validate(table, context);
        if (dropType is < 1 or > 4 || !float.IsFinite(marketDropRate) || marketDropRate < 0
            || !float.IsFinite(firstKillScale) || firstKillScale < 0
            || !float.IsFinite(randomDropScale) || randomDropScale < 0)
            throw new InvalidDataException("原生怪物掉落概率上下文无效。");
        var row = Probability(table, context.DungeonStandardLevel);
        if (row == null) return 0;
        int party = context.PartyMemberCount - 1;
        float probability = checked(row.Weights[dropType]*context.TableRatio);
        if (dropType == 2)
        {
            probability = (float)(firstKillScale * probability);
            probability = (float)(randomDropScale * probability);
        }
        double appliedMarketRate = dropType == 2 ? marketDropRate : 1.0d;
        int adjusted = Truncate((double)probability * appliedMarketRate
            * table.DifficultyBonusRates[dropType * 5 + context.Difficulty]
            * table.MonsterTypeBonusRates[dropType * 4 + context.MonsterRole]
            * table.PartyMemberBonusRates[dropType * 4 + party]);
        return checked((int)((long)context.StandardDropRate * adjusted / 100));
    }

    internal static bool PassesInclusiveDraw(int threshold, uint randomDraw)
    {
        if (threshold < 0 || randomDraw > 10000) throw new ArgumentOutOfRangeException(nameof(threshold));
        return randomDraw <= threshold;
    }

    internal static bool PassesGoldDraw(int threshold, uint randomDraw)
    {
        if (threshold < 0 || randomDraw > 10000) throw new ArgumentOutOfRangeException(nameof(threshold));
        return randomDraw < threshold;
    }

    private static NativeMonsterDropProbability? Probability(NativeMonsterDropTable table, int level)
        => table.Probabilities.FirstOrDefault(row => row.FirstLevel <= level && row.LastLevel >= level);

    private static void Validate(NativeMonsterDropTable table, NativeMonsterDropContext context)
    {
        if (context.CharacterLevel is < 0 or > 200 || context.MonsterRole is < 0 or > 3
            || context.DungeonStandardLevel is < 0 or > 200 || context.Difficulty is < 0 or > 4
            || context.PartyMemberCount is < 1 or > 4 || context.StandardDropRate < 0
            || table.DifficultyBonusRates.Length != 25 || table.MonsterTypeBonusRates.Length != 20
            || table.PartyMemberBonusRates.Length != 20)
            throw new InvalidDataException("原生怪物掉落概率上下文或PVF倍率表无效。");
    }

    private static int Truncate(double value)
    {
        if (!double.IsFinite(value) || value < int.MinValue || value > int.MaxValue)
            throw new InvalidDataException("原生怪物掉落概率超出有符号整数范围。");
        return (int)value;
    }
}
