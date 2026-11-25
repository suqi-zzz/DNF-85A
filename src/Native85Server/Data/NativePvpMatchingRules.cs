namespace Native85Server.Data;

internal sealed record NativePvpBattleRules(NativePvpArenaMaps Maps, NativePvpGrades Grades, int Environment, int ChannelType)
{
    internal static NativePvpBattleRules For(NativePvfResources resources, ChannelDefinition channel) =>
        new(resources.PvpMaps, resources.PvpGrades, channel.Environment, resources.PvpChannels.ChannelType(channel));

    internal bool PaysWinPoints => Environment is >= 0 and <= 15 && (0x8110 & (1 << Environment)) != 0;

    internal int RevisedRating(int delta, int grade, bool lossEvent)
    {
        if (delta < 0)
        {
            if (grade <= 9) return 0;
            if (grade <= 19 && lossEvent) delta /= 2;
            delta = checked((int)((long)(int)(delta * 0.89999998m) * Grades.LossPercent(grade) / 100));
        }
        return ChannelType == 0 ? checked((int)(70L * delta / 100)) : delta;
    }
}

internal sealed record NativePvpMode(int Capacity, int LeftSeats);

internal sealed class NativePvpMatchingRules
{
    private readonly Dictionary<ushort, NativePvpMode> _modes = [];
    internal NativePvpMode? Find(ushort mode) => _modes.GetValueOrDefault(mode);

    internal NativePvpMatchingRules(NativePvfArchive archive)
    {
        const string path = "etc/matchingmode.etc";
        var tokens = archive.Tokens(path);
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at].Text != "[matching info]") continue;
            string? bound = null, game = null;
            int capacity = 0, left = 0, right = 0, solo = 0;
            for (++at; at < tokens.Count && tokens[at].Text != "[/matching info]"; at++)
            {
                string? tag = tokens[at].Text;
                if (tag == "[matching bound]") bound = ReadText(ref at);
                else if (tag == "[gametype]") game = ReadText(ref at);
                else if (tag == "[max user count]") capacity = ReadNumber(ref at);
                else if (tag == "[slots]")
                {
                    while (at + 1 < tokens.Count && tokens[at + 1].Text != "[/slots]")
                    {
                        string side = ReadText(ref at);
                        int count = ReadNumber(ref at);
                        if (count < 0) throw new InvalidDataException($"决斗匹配席位为负数：{path}");
                        switch (side)
                        {
                            case "left": left = count; break;
                            case "right": right = count; break;
                            case "none": solo = count; break;
                            default: throw new InvalidDataException($"无效匹配席位 {side}：{path}");
                        }
                    }
                    if (++at >= tokens.Count) throw new InvalidDataException($"匹配席位未闭合：{path}");
                }
            }
            if (at >= tokens.Count) throw new InvalidDataException($"匹配配置未闭合：{path}");
            if (bound != "integrated") continue;
            int mode = game switch { "personVsPerson" => 0, "relay" => 1, "individual" => 2, "team" => 3, _ => -1 };
            if (mode < 0) continue;
            if (capacity is < 1 or > byte.MaxValue || (long)left + right + solo != capacity ||
                !_modes.TryAdd((ushort)mode, new(capacity, left)))
                throw new InvalidDataException($"决斗匹配人数或模式重复：{path} {game}");
        }

        string ReadText(ref int at)
        {
            if (++at >= tokens.Count || tokens[at].Type != 7 || tokens[at].Text is not string value)
                throw new InvalidDataException($"匹配配置缺少字符串：{path}");
            return value;
        }
        int ReadNumber(ref int at)
        {
            if (++at >= tokens.Count) throw new InvalidDataException($"匹配配置缺少人数：{path}");
            return tokens[at].ScanInt(path);
        }
    }
}
