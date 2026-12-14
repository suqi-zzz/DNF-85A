namespace Native85Server.Data;

/// <summary>Native skill importer defaults, padded point tables and learn gates.</summary>
internal sealed class NativeSkillLearning
{
    internal int RequiredLevel { get; private init; } = 1;
    internal int RequiredRank { get; private init; }
    internal int LevelInterval { get; private init; } = 1;
    internal int MaximumLevel { get; private init; }
    internal bool Special { get; private init; }
    internal int[] FirstMaximum { get; private init; } = new int[6];
    internal int[] SecondMaximum { get; private init; } = new int[12];
    internal int[] FirstFitness { get; private init; } = new int[6];
    internal int[] SecondFitness { get; private init; } = new int[12];
    internal int[] GrowTypes { get; private init; } = [];
    internal int[] SecondGrowTypes { get; private init; } = [];
    internal int[] PointCosts { get; private init; } = [];
    internal int[] GuildGoldCosts { get; private init; } = [];
    internal int[] GuildPointCosts { get; private init; } = [];
    internal int GuildLevel { get; private init; }
    internal int GuildLevelInterval { get; private init; }
    internal (byte Skill, int Level)[] Prerequisites { get; private init; } = [];
    internal bool Stealable { get; private init; }
    internal int StealLevelPenalty { get; private init; }
    internal int StealPointPercent { get; private init; }
    internal (int Interval, int Add, bool Contract)? FixedLevel { get; private init; }

    internal static NativeSkillLearning Parse(Func<string, ScriptToken[]> row, IReadOnlyList<ScriptToken> tokens, bool special, string resource)
    {
        int[] Ints(string tag) => row(tag).Select(token => token.ScanInt(tag)).ToArray();
        int Scalar(string tag, int fallback)
        {
            int[] values = Ints(tag);
            return values.Length switch { 0 => fallback, 1 => values[0], _ => throw new InvalidDataException($"技能标量记录无效：{resource} {tag}") };
        }
        int[] Fixed(string tag, int length)
        {
            int[] values = Ints(tag);
            return values.Length == 0 ? new int[length] : values.Length == length ? values
                : throw new InvalidDataException($"技能适性表长度错误：{resource} {tag}");
        }
        var firstMaximum = Fixed("[growtype maximum level]", 6);
        int maximum = Math.Max(Scalar("[maximum level]", 0), firstMaximum.Max());
        int required = Scalar("[required level]", 1), interval = Scalar("[required level range]", 1);
        var costs = Ints(special ? "[special purchase cost]" : "[purchase cost]").ToList();
        if (maximum < 0 || maximum > ushort.MaxValue || required < 0 || interval < 0 || costs.Any(cost => cost < 0))
            throw new InvalidDataException($"技能等级或点数表无效：{resource}");
        while (costs.Count != 0 && costs.Count < maximum) costs.Add(costs[^1]);
        int[] pre = Ints("[pre required skill]");
        if (pre.Length % 2 != 0) throw new InvalidDataException($"技能前置条件截断：{resource}");
        var prerequisites = new List<(byte, int)>();
        for (int at = 0; at < pre.Length; at += 2)
        {
            if (pre[at] is <= 0 or > byte.MaxValue || pre[at + 1] < 0) throw new InvalidDataException($"技能前置条件无效：{resource}");
            prerequisites.Add(((byte)pre[at], pre[at + 1]));
        }
        int[] stealing = Ints("[steel learning skill]");
        if (stealing.Length != 0 && stealing.Length != 4) throw new InvalidDataException($"技能偷学规则截断：{resource}");
        (int, int, bool)? fixedLevel = null;
        int policyAt = NativePvfSections.FindUnique(tokens, resource, "[fixed level skill]", required: false);
        if (policyAt >= 0)
        {
            var fields = new Dictionary<string, int>(); bool closed = false;
            for (int at = policyAt + 1; at < tokens.Count; at++)
            {
                if (tokens[at].Type == 5 && tokens[at].Text == "[/fixed level skill]") { closed = true; break; }
                if (tokens[at].Type != 5 || tokens[at].Text is not ("[interval level]" or "[add level per interval]" or "[is apply contract skillmaster]")
                    || at + 1 >= tokens.Count
                    || !fields.TryAdd(tokens[at].Text!, tokens[++at].ScanInt("[fixed level skill]")))
                    throw new InvalidDataException($"技能固定等级规则无效：{resource}");
            }
            if (!closed || fields.Count != 3 || fields["[interval level]"] <= 0 || fields["[add level per interval]"] <= 0
                || fields["[is apply contract skillmaster]"] is not (0 or 1)) throw new InvalidDataException($"技能固定等级规则截断：{resource}");
            fixedLevel = (fields["[interval level]"], fields["[add level per interval]"], fields["[is apply contract skillmaster]"] == 1);
        }
        return new()
        {
            RequiredLevel = required, LevelInterval = interval, MaximumLevel = maximum, Special = special,
            RequiredRank = Scalar("[required rank]", 0),
            GuildGoldCosts = Ints("[purchase gold]"), GuildPointCosts = Ints("[purchase gsp]"),
            GuildLevel = Scalar("[required guild level]", 1), GuildLevelInterval = Scalar("[required guild level range]", 1),
            FirstMaximum = firstMaximum, SecondMaximum = Fixed("[second growtype maximum level]", 12),
            FirstFitness = Fixed("[growtype fitness]", 6), SecondFitness = Fixed("[second growtype fitness]", 12),
            GrowTypes = Ints("[skill fitness growtype]"), SecondGrowTypes = Ints("[skill fitness second growtype]"),
            PointCosts = costs.ToArray(), Prerequisites = prerequisites.ToArray(),
            Stealable = stealing.Length != 0 && stealing[0] == 1,
            StealPointPercent = stealing.Length == 0 ? 0 : stealing[2],
            StealLevelPenalty = stealing.Length == 0 ? 0 : stealing[3], FixedLevel = fixedLevel
        };
    }
    internal bool IsStealable(int first, int second) => Stealable && !GrowTypes.Contains(first)
        && !(second > 0 && SecondGrowTypes.Take(2).Contains(second));
    internal int GrowthMaximum(int first, int second)
    {
        int maximum = second > 0 ? SecondMaximum[first * 2 + second - 1] : 0;
        return maximum > 0 ? maximum : FirstMaximum[first];
    }
    internal int OwnedMaximum(int characterLevel, int first, int second)
    {
        int maximum = GrowthMaximum(first, second);
        if (maximum == 0) return -1;
        long effective = (long)characterLevel - (IsStealable(first, second) ? StealLevelPenalty : 0);
        long direct = Math.Min(maximum, effective - RequiredLevel + 1);
        long interval = LevelInterval == 0 ? direct : (effective - RequiredLevel) / LevelInterval + 1;
        return (int)Math.Max(0, Math.Min(direct, interval));
    }
    internal bool CanLearn(int characterLevel, int first, int second, int target)
    {
        if (first is < 0 or > 5 || second is < 0 or > 2 || target is <= 0 or > sbyte.MaxValue) return false;
        int maximum = GrowthMaximum(first, second);
        return target <= maximum && target <= characterLevel - RequiredLevel + 1
            && (long)RequiredLevel + (target - 1L) * LevelInterval <= characterLevel;
    }
    internal int FixedGiveLevel(LocalCharacter character, int minimum)
    {
        int first = character.FirstGrowType, second = character.SecondGrowType;
        if (FixedLevel is not { } policy || minimum <= 0 || first is < 0 or > 5 || second is < 0 or > 2) return minimum;
        int characterLevel = character.Level + (policy.Contract ? character.ContractSkillLevels : 0);
        int maximum = GrowthMaximum(first, second);
        if (maximum <= minimum || characterLevel < RequiredLevel) return minimum;
        long calculated = minimum + (characterLevel - RequiredLevel) / policy.Interval * (long)policy.Add;
        return checked((int)Math.Min(maximum, calculated));
    }
    internal int Cost(int oldLevel, int target, int first, int second)
    {
        if (oldLevel < 0 || target <= oldLevel || target > PointCosts.Length || first is < 0 or > 5 || second is < 0 or > 2) return -1;
        Int128 cost = 0;
        for (int level = oldLevel; level < target; level++) cost += PointCosts[level];
        int fitness = second > 0 ? SecondFitness[first * 2 + second - 1] : 0;
        if (fitness == 0) fitness = FirstFitness[first];
        if (fitness > 0) cost = cost * (100L - fitness) / 100;
        if (IsStealable(first, second)) cost = Int128.Max(1, cost * StealPointPercent / 100);
        cost = Int128.Max(0, cost);
        return cost <= int.MaxValue ? (int)cost : throw new InvalidDataException("技能点数费用超出原生整数范围。");
    }
}
