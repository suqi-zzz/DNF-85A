namespace Native85Server.Data;

internal sealed record NativeCatchDropPlan(int ItemId, int Count);
internal sealed record NativeAvatarDropPlan(int ItemId, byte AvatarPart);

/// <summary>Pure catch/avatar result planning; random draws and item creation remain separate owners.</summary>
internal static class NativeMonsterAuxiliaryDropPlan
{
    internal static NativeCatchDropPlan[] ResolveCatch(
        IReadOnlyList<NativeMonsterCatchItem> rules, IReadOnlyList<uint> inclusiveDraws)
    {
        var result = new List<NativeCatchDropPlan>(); int drawIndex = 0;
        foreach (var rule in rules)
        {
            if (rule.Count == 0 || rule.Probability == 0) continue;
            uint draw = ReadDraw(inclusiveDraws, ref drawIndex, 100);
            if (rule.Probability > draw) result.Add(new(rule.ItemId, rule.Count));
        }
        return result.ToArray();
    }

    internal static NativeAvatarDropPlan[] ResolveAvatar(
        NativeMonsterAvatarDrop? rule, int difficulty, int partyMemberCount,
        IReadOnlyList<uint> inclusiveDraws)
    {
        if (rule == null) return [];
        if (difficulty is < 0 or > 4 || partyMemberCount is < 1 or > 4
            || rule.GradeRates.Length != 5 || rule.PartRates.Length != 4 || rule.DropCount < 0)
            throw new InvalidDataException("原生怪物avatar掉落上下文或PVF表无效。");
        double probability = (double)rule.BaseRate * rule.GradeRates[difficulty]
            * rule.PartRates[partyMemberCount - 1];
        if (!double.IsFinite(probability) || probability < int.MinValue || probability > int.MaxValue)
            throw new InvalidDataException("原生怪物avatar掉落概率溢出。");
        int threshold = (int)probability; // native x87 conversion truncates toward zero
        int drawIndex = 0;
        uint probabilityDraw = ReadDraw(inclusiveDraws, ref drawIndex, 100000);
        if ((int)probabilityDraw > threshold) return [];

        int totalWeight = rule.Items.Count == 0 ? 0 : rule.Items[^1].CumulativeWeight;
        var result = new List<NativeAvatarDropPlan>();
        uint selectionDrawMaximum = totalWeight == 0 ? int.MaxValue : checked((uint)totalWeight);
        for (uint attempt = 0; attempt < (uint)rule.DropCount; attempt++)
        {
            uint draw = ReadDraw(inclusiveDraws, ref drawIndex, selectionDrawMaximum);
            var selected = rule.Items.FirstOrDefault(item => item.CumulativeWeight > draw);
            if (selected != null)
                result.Add(new(selected.ItemId, unchecked((byte)selected.AvatarPart)));
        }
        return result.ToArray();
    }

    private static uint ReadDraw(IReadOnlyList<uint> draws, ref int index, uint maximum)
    {
        if ((uint)index >= (uint)draws.Count || draws[index] > maximum)
            throw new InvalidDataException("原生辅助掉落随机抽值缺失或越界。");
        return draws[index++];
    }
}
