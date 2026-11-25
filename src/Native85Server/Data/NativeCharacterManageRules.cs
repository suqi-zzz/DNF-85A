namespace Native85Server.Data;

internal readonly record struct CharacterManageInfo(byte Level, int Points, byte HighestCharacterLevel);

internal sealed class NativeCharacterManageRules
{
    internal const string Resource = "etc/linksystem/charactermanage.etc";
    private readonly List<(int Start, int End, int Points)> _bonuses = [];
    private readonly List<int> _thresholds = [];
    private readonly Dictionary<int, int> _experienceRates = [];
    private readonly int _maximum;

    internal NativeCharacterManageRules(NativePvfArchive archive)
    {
        var tokens = archive.Tokens(Resource);
        for (int at = 0; at < tokens.Count;)
        {
            var tag = tokens[at++];
            if (tag.Type != 5) continue;
            int ReadInteger()
            {
                if (at >= tokens.Count)
                    throw new InvalidDataException($"冒险团资源 {tag.Text} 缺少整数。");
                var value = tokens[at++];
                if (value.Type == 2) return value.Integer;
                if (value.Type != 4 || !float.IsFinite(value.Float)
                    || (double)value.Float < int.MinValue || (double)value.Float > int.MaxValue)
                    throw new InvalidDataException($"冒险团资源 {tag.Text} 含有无效整数。");
                return (int)value.Float;
            }
            bool HasInteger() => at < tokens.Count && tokens[at].Type is 2 or 4;
            switch (tag.Text)
            {
                case "[point bonus]":
                    while (HasInteger())
                        _bonuses.Add((ReadInteger(), ReadInteger(), ReadInteger()));
                    break;
                case "[manage level point]":
                    while (HasInteger()) _thresholds.Add(ReadInteger());
                    break;
                case "[manage level max]":
                    _maximum = ReadInteger();
                    if (_maximum is < 0 or > byte.MaxValue)
                        throw new InvalidDataException("冒险团等级上限超出协议范围。");
                    break;
                case "[exp bonus]":
                    while (HasInteger()) _experienceRates.TryAdd(ReadInteger(), ReadInteger());
                    break;
            }
        }
    }

    internal CharacterManageInfo Calculate(IEnumerable<byte> characterLevels)
    {
        long points = 0;
        byte highest = 0;
        foreach (byte level in characterLevels)
        {
            highest = Math.Max(highest, level);
            foreach (var bonus in _bonuses)
            {
                long steps = Math.Max(0L, (long)Math.Min(level, bonus.End) - bonus.Start + 1);
                points = checked(points + steps * bonus.Points);
            }
        }

        int cap = _maximum > 0 && _maximum <= _thresholds.Count ? _thresholds[_maximum - 1] : 0;
        int total = checked((int)Math.Min(points, cap));
        int rank = total == 0 ? 0 : _thresholds.FindLastIndex(threshold => threshold <= total) + 1;
        return new((byte)Math.Min(rank, _maximum), total, highest);
    }

    internal float ClearExperienceRate(CharacterManageInfo manage, byte characterLevel) =>
        characterLevel < manage.HighestCharacterLevel ? _experienceRates.GetValueOrDefault(manage.Level) / 100f : 0;
}
