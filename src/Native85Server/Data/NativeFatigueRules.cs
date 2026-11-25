namespace Native85Server.Data;

internal sealed record NativeFatigueRules(int WeekendBonus)
{
    internal static NativeFatigueRules Load(NativePvfArchive archive)
    {
        const string resource = "etc/serverparameter.etc";
        var tokens = archive.Tokens(resource);
        int bonus = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i] is not { Type: 5, Text: "[weekend bonus fatigue]" }) continue;
            if (++i >= tokens.Count) throw new InvalidDataException("Missing weekend bonus fatigue value.");
            bonus = tokens[i] switch
            {
                { Type: 2 } value => value.Integer,
                { Type: 4 } value when (double)value.Float is >= int.MinValue and <= int.MaxValue => (int)value.Float,
                _ => throw new InvalidDataException("Invalid weekend bonus fatigue value.")
            };
        }
        return new(unchecked((ushort)bonus));
    }

    internal ushort Maximum(int factor, bool weekendEvent) =>
        unchecked((ushort)(WorldState.DefaultMaximumFatigue * factor / 100 + (weekendEvent ? WeekendBonus : 0)));
}
