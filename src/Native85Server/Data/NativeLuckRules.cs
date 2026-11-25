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
    internal int PointPerFatigue { get; private init; }
    internal int PointPerPlayTime { get; private init; }
    internal int PlayTimeForPoint { get; private init; }
    private NativeLuckRules(NativeLuckRate[] points, NativeLuckDeduction[] rare, NativeLuckDeduction[] unique, int[] gaps)
    { PointRates = points; RareDeductions = rare; UniqueDeductions = unique; DeductionGaps = gaps; }

    internal static NativeLuckRules Load(NativePvfArchive archive)
    {
        const string resource = "etc/serverparameter.etc";
        var tokens = archive.Tokens(resource);
        var points = new List<NativeLuckRate>();
        var rare = new List<NativeLuckDeduction>();
        var unique = new List<NativeLuckDeduction>();
        var gaps = new List<int>();
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at] is not { Type: 5, Text: { } tag }) continue;
            if (tag is not ("[luck point]" or "[luck point deduction rare]" or "[luck point deduction unique]"
                or "[luck point deduction gap]")) continue;
            int Read()
            {
                if (at + 1 < tokens.Count)
                {
                    var value = tokens[at + 1];
                    if (value.Type == 2) { at++; return value.Integer; }
                    if (value.Type == 4 && float.IsFinite(value.Float) &&
                        (double)value.Float >= int.MinValue && (double)value.Float <= int.MaxValue)
                    { at++; return (int)value.Float; }
                }
                throw new InvalidDataException($"{resource} 的 {tag} 在 token {at + 1} 缺少有效整数。");
            }
            if (tag == "[luck point deduction gap]")
            {
                for (int pair = 0; pair < 4; pair++)
                {
                    _ = Read();
                    int gap = Read();
                    if (pair < 3) gaps.Add(gap);
                }
                continue;
            }
            while (at + 1 < tokens.Count && tokens[at + 1].Type != 5)
            {
                int label = Read(), cutoff = Read();
                if (tag == "[luck point]") points.Add(new(label, cutoff, Read()));
                else (tag == "[luck point deduction rare]" ? rare : unique)
                    .Add(new(label, cutoff, [Read(), Read(), Read(), Read()]));
            }
        }
        int fatigueRate = 0, playTimePoint = 0, playTimeCount = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i] is { Type: 5, Text: "[point per fatigue]" })
                fatigueRate = ScanInt(tokens, i + 1, "[point per fatigue]");
            if (tokens[i] is { Type: 5, Text: "[point per play time]" })
            {
                playTimePoint = ScanInt(tokens, i + 1, "[point per play time] 增量");
                playTimeCount = ScanInt(tokens, i + 2, "[point per play time] 周期");
            }
        }
        return new(points.ToArray(), rare.ToArray(), unique.ToArray(), gaps.ToArray())
            { PointPerFatigue = fatigueRate, PointPerPlayTime = playTimePoint, PlayTimeForPoint = playTimeCount };
    }

    private static int ScanInt(IReadOnlyList<ScriptToken> tokens, int index, string field)
    {
        if (index >= tokens.Count) throw new InvalidDataException($"PVF {field} 缺值。");
        var token = tokens[index];
        return token.Type switch
        {
            2 => token.Integer,
            4 when float.IsFinite(token.Float) && (double)token.Float >= int.MinValue && (double)token.Float <= int.MaxValue => (int)token.Float,
            _ => throw new InvalidDataException($"PVF {field} 不是有效整数。")
        };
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
            for (int index = 0; index < Math.Min(3, DeductionGaps.Count); index++)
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
