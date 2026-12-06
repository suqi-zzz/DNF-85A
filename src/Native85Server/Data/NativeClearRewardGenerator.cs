using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeClearItemContext(int Level, byte Difficulty, string ProbabilityKind,
    int StandardDropRate, float ItemProbabilityScale, float DeathPenalty, NativeLuckContext Luck);

// This is the actual input to CItemList::create_item, not an inventory grant:
// equipment creation parameter1 must not be published as reinforcement1.
internal sealed record NativeItemGenerationRequest(int ItemId, int CreationParameter, int DropType, int Rarity, bool Specified);

/// <summary>CClearReward item selection. Inventory creation and delivery keep
/// their own owners and cannot be substituted with a successful empty packet.</summary>
internal sealed class NativeClearRewardGenerator(NativeClearRewardRules rules, NativeLuckRules luck,
    NativeItemDropCatalog items, INativeRewardRandom random)
{
    private readonly object _gate = new();
    private float _dropRatio = 1.0f; // CItemGeneratorMgr::initialize -> setDropRatio(1)
    internal void SetDropRatio(float ratio)
    {
        if (!float.IsFinite(ratio) || ratio < 0) throw new InvalidDataException("原生掉落倍率无效。");
        lock (_gate) _dropRatio = ratio;
    }

    internal NativeItemGenerationRequest? GenerateGoldCard(NativeDungeonDefinition dungeon,
        NativeClearItemContext normal, bool freeCard, bool blankItemEvent, NativeLibcRandom blankRandom)
    {
        var item = GenerateItem(dungeon, normal with { ProbabilityKind = normal.ProbabilityKind=="pcroom default" ? "pcroom event" : "event",
            ItemProbabilityScale = freeCard ? normal.ItemProbabilityScale : rules.GoldCardCreateRate });
        return item??(blankItemEvent ? BlankCard(rules.GoldCardBlankItems,rules.GoldCardBlankDrawWeight,blankRandom):null);
    }
    internal NativeItemGenerationRequest? PcRoomBonus(NativeDungeonDefinition dungeon, NativeClearItemContext normal,bool blankEvent,NativeLibcRandom random)
    {
        return GenerateItem(dungeon,normal with {ProbabilityKind="pcroom bonus"}) ??
            (blankEvent ? BlankCard(rules.PcRoomCardBlankItems,rules.PcRoomBlankDrawWeight,random):null);
    }
    private NativeItemGenerationRequest? BlankCard(IReadOnlyList<NativeCardBlankItem> entries,int weight,NativeLibcRandom blankRandom)
    {
        if(entries.Count==0) return null;
        int draw = blankRandom.GetRandInt(weight);
        // The native loop continues through -1 rows even after the draw is exhausted.
        foreach (var row in entries)
        {
            draw -= row.Weight;
            if (draw < 0 && row.ItemId != -1)
            {
                if (!items.Definitions.TryGetValue(row.ItemId, out var prototype))
                    throw new InvalidDataException($"金牌保底物品不存在：{row.ItemId}");
                return new(row.ItemId, prototype.Stackable ? row.AddInfo : 1, 0, prototype.Rarity, true);
            }
        }
        return null;
    }
    internal NativeItemGenerationRequest? GenerateItem(NativeDungeonDefinition dungeon, NativeClearItemContext context)
    {
        if (context.Level is < 0 or > 200 || context.Difficulty > 4 || context.StandardDropRate < 0
            || !float.IsFinite(context.ItemProbabilityScale) || context.ItemProbabilityScale < 0
            || !float.IsFinite(context.DeathPenalty) || context.DeathPenalty is < 0 or > 1
            || !rules.DropProbabilities.TryGetValue(context.ProbabilityKind, out var probabilities))
            throw new InvalidDataException("原生结算物品生成上下文无效。");
        lock (_gate)
        {
            if (random.Next(1, 10000) >= rules.DropKindProbabilities[0])
            {
                int specified = dungeon.SpecifiedClearItem((int)random.Next(4, 100));
                if (specified == -2) return null;
                if (!items.Definitions.TryGetValue(specified, out var prototype))
                    throw new InvalidDataException($"原生地下城指定了不存在的翻牌物品 {specified}。");
                return new(specified, 1, 0, prototype.Rarity, true);
            }
            var probability = probabilities.ForLevel(context.Level);
            if (probability == null) return null;
            int active = Truncate(MathF.Round(probability.Probability * _dropRatio, MidpointRounding.AwayFromZero));
            int scaled = Truncate((double)active * context.ItemProbabilityScale);
            int weighted = checked((context.StandardDropRate / 100) * checked(scaled + rules.DifficultyDropBonuses[context.Difficulty]));
            int threshold = Truncate(weighted * (1.0 - context.DeathPenalty));
            if (random.Next(0, 10000) >= threshold) return null;

            int dropType = 1, cumulative = 0; uint typeDraw = random.Next(2, 10000);
            for (int candidate = 1; candidate <= 4; candidate++)
            {
                cumulative = checked(cumulative + rules.ItemTypeProbabilities[candidate - 1]);
                if (typeDraw < cumulative) { dropType = candidate; break; }
            }
            int rarity = luck.SelectRarity(rules.RarityThresholds, (int)random.Next(3, 1000000), dropType, context.Luck);
            var pool = items.ClearPool(dropType, rarity, context.Level);
            if (pool.Rows.Count == 0) return null;
            var item = pool.AtInclusiveDraw(random.NextItem(pool.TotalWeight))!;
            return new(item.Id, 1, dropType, rarity, false);
        }
    }
    private static int Truncate(double value)
    {
        if (!double.IsFinite(value) || value < int.MinValue || value > int.MaxValue)
            throw new InvalidDataException("原生结算权重超出整数范围。");
        return (int)value;
    }
}
