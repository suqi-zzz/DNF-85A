namespace Native85Server.Data;

internal sealed class NativeFatigueRules
{
    private readonly List<(ushort Threshold, uint BonusPercent, ushort Refill)> _burning = [];
    internal required NativeInGameEvents Events { get; init; }
    internal ushort WeekendBonus { get; private set; }

    internal static NativeFatigueRules Load(NativePvfArchive archive)
    {
        const string resource = "etc/serverparameter.etc";
        var tokens = archive.Tokens(resource);
        var rules = new NativeFatigueRules { Events = new(archive) };
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type != 5) continue;
            if (tokens[i].Text == "[weekend bonus fatigue]")
            {
                if (++i >= tokens.Count) throw new InvalidDataException("Missing weekend bonus fatigue value.");
                rules.WeekendBonus = unchecked((ushort)tokens[i].ScanInt(resource));
            }
            else if (tokens[i].Text == "[burning fatigue event param]")
            {
                while (i + 1 < tokens.Count && tokens[i + 1].Type != 5)
                {
                    if (i + 10 >= tokens.Count) throw new InvalidDataException("燃烧疲劳活动配置缺少字段。");
                    ushort threshold = unchecked((ushort)tokens[++i].ScanInt(resource));
                    uint bonus = unchecked((uint)tokens[++i].ScanInt(resource));
                    ushort refill = unchecked((ushort)tokens[++i].ScanInt(resource));
                    _ = tokens[++i].ScanFloat(resource);
                    for (int n = 0; n < 6; n++) _ = tokens[++i].ScanInt(resource);
                    rules._burning.Add((threshold, bonus, refill));
                }
            }
        }
        return rules;
    }

    internal uint BurningBonus(ushort used)
    {
        for (int i = 1; i < _burning.Count; i++)
            if (used < _burning[i].Threshold) return _burning[i - 1].BonusPercent;
        return 0;
    }

    internal ushort BurningRefill(ushort used, ushort charged)
    {
        for (int i = 1; i < _burning.Count; i++)
            if (_burning[i].Threshold <= used && _burning[i].Threshold > used - charged) return _burning[i].Refill;
        return 0;
    }

    internal ushort Maximum(int factor, bool weekendEvent) =>
        unchecked((ushort)(WorldState.DefaultMaximumFatigue * factor / 100 + (weekendEvent ? WeekendBonus : 0)));
}
