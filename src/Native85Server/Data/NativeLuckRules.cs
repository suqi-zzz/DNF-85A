namespace Native85Server.Data;

internal sealed record NativeLuckRate(int Label, int MaximumPoint, int Rate);
internal sealed record NativeLuckDeduction(int Label, int MaximumLevel, int[] Rates);
internal sealed record NativeLuckContext(IReadOnlyList<int?> MemberPoints, int UniquePartyRatio, int RarePartyRatio)
{
    internal int AveragePoint()
    {
        if (MemberPoints.Count == 0) return 0;
        uint total = 0;
        foreach (int? point in MemberPoints)
        {
            if (point == null) throw new InvalidDataException("角色缺少真实幸运点，不能补造掉落资格上下文。");
            total = unchecked(total + (uint)point.Value);
        }
        return unchecked((int)(total / (uint)MemberPoints.Count));
    }
}

/// <summary>Native server-parameter luck tables and CLuckPoint's threshold calculation.</summary>
internal sealed class NativeLuckRules
{
    internal IReadOnlyList<NativeLuckRate> PointRates { get; }
    internal IReadOnlyList<NativeLuckDeduction> RareDeductions { get; }
    internal IReadOnlyList<NativeLuckDeduction> UniqueDeductions { get; }
    internal IReadOnlyList<int> DeductionGaps { get; }
    private NativeLuckRules(NativeLuckRate[] points, NativeLuckDeduction[] rare, NativeLuckDeduction[] unique, int[] gaps)
    { PointRates = points; RareDeductions = rare; UniqueDeductions = unique; DeductionGaps = gaps; }

    internal static NativeLuckRules Load(NativePvfArchive archive)
    {
        var tokens = archive.Tokens("etc/serverparameter.etc");
        int[] Values(string tag)
        {
            int start = tokens.Select((token, at) => (token, at)).Where(pair => pair.token.Type == 5 && pair.token.Text == tag)
                .Select(pair => pair.at).SingleOrDefault(-1);
            if (start < 0) throw new InvalidDataException($"原生幸运点参数缺少 {tag}。");
            int end = start + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
            return tokens.Skip(start + 1).Take(end - start - 1).Select(token => token.Type == 2 ? token.Integer
                : throw new InvalidDataException($"原生幸运点参数不是整数：{tag}")).ToArray();
        }
        int[] pointValues = Values("[luck point]");
        if (pointValues.Length % 3 != 0) throw new InvalidDataException("原生幸运点概率表截断。");
        var points = new List<NativeLuckRate>();
        for (int at = 0; at < pointValues.Length; at += 3) points.Add(new(pointValues[at], pointValues[at + 1], pointValues[at + 2]));
        NativeLuckDeduction[] Deductions(string tag)
        {
            int[] values = Values(tag);
            if (values.Length % 6 != 0) throw new InvalidDataException($"原生幸运点扣减表截断：{tag}");
            var rows = new List<NativeLuckDeduction>();
            for (int at = 0; at < values.Length; at += 6)
                rows.Add(new(values[at], values[at + 1], values.Skip(at + 2).Take(4).ToArray()));
            return rows.ToArray();
        }
        int[] rawGaps = Values("[luck point deduction gap]");
        if (rawGaps.Length != 8) throw new InvalidDataException("原生幸运点等级差表须包含四对记录。");
        // The recovered importer stores the first three second-column
        // values, then consumes the final pair without adding another gap.
        return new(points.ToArray(), Deductions("[luck point deduction rare]"),
            Deductions("[luck point deduction unique]"), [rawGaps[1], rawGaps[3], rawGaps[5]]);
    }

    internal int PointRate(int point)
    {
        foreach (var row in PointRates) if (row.MaximumPoint >= point) return row.Rate;
        return 0; // caller initializes the native out parameter to zero
    }
    internal int RareDeduction(int characterLevel, int absoluteGradeDifference)
    {
        foreach (var row in RareDeductions)
        {
            if (row.MaximumLevel < characterLevel) continue;
            for (int index = 0; index < 3; index++)
                if (DeductionGaps[index] <= absoluteGradeDifference) return row.Rates[index];
            return row.Rates[3];
        }
        return 0;
    }

    internal int SelectRarity(IReadOnlyList<int> thresholds, int randomNumber, int dropType, NativeLuckContext context)
    {
        if (thresholds.Count != 6) throw new InvalidDataException("原生稀有度阈值须为六项。");
        int[] modifiers = new int[6];
        if (dropType == 2 && context.MemberPoints.Count != 0)
        {
            int rate = PointRate(context.AveragePoint());
            int rareRange = unchecked(thresholds[2] - thresholds[1]);
            // GetTenThousandPercentage and the following multiplication
            // operate on the native signed low dword, not a widened total.
            int product = unchecked(rareRange * rate);
            int rareModifier = unchecked(-(product / 10000));
            if (context.UniquePartyRatio != 0)
            {
                modifiers[3] = unchecked(-(int)((double)(thresholds[3] - thresholds[2]) * (context.UniquePartyRatio * 0.01)));
                if (thresholds[3] > 999999) modifiers[3] = 0;
            }
            if (context.RarePartyRatio != 0)
                rareModifier = unchecked(rareModifier - (int)((double)rareRange * (context.RarePartyRatio * 0.01)));
            if (thresholds[1] != 0) modifiers[0] = unchecked(rareModifier * thresholds[0]) / thresholds[1];
            modifiers[1] = rareModifier;
        }
        for (int rarity = 0; rarity < 6; rarity++)
            if (unchecked(thresholds[rarity] + modifiers[rarity]) >= randomNumber) return rarity;
        return 0;
    }
}
