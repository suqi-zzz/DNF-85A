namespace Native85Server.Data;

internal readonly record struct CharacterDisplayRules(bool SuppressUpgrades, int? RevisedExperience)
{
    internal TownDisguise? Disguise { get; init; }
    internal byte PowerSide { get; init; }
    internal bool JoinedPowerWar { get; init; }
    internal bool PcRoom {get;init;}
    // 85A config.h, kCharacterLevelRevision. Experience at this level comes from the current archive.
    internal const byte RevisedLevel = 70;
}

internal sealed class NativePvpChannelRules
{
    private readonly int _levelRevisionExperience;
    private readonly Dictionary<(int Group, int Channel), (byte Revision, int ChannelType, int MaximumGrade)> _rows = [];
    internal int MinimumMercenaryLevel { get; }
    internal NativeFairPvpEquipment FairEquipment { get; }

    internal NativePvpChannelRules(NativePvfArchive archive)
    {
        FairEquipment=new(archive);
        _levelRevisionExperience = NativeCharacterInitialData.LevelExperience(archive, CharacterDisplayRules.RevisedLevel);
        var tokens = archive.Tokens("etc/pvpchannellist.etc");
        var groups = new HashSet<int>();
        for (int at = 0; at < tokens.Count;)
        {
            if (tokens[at++].Text != "[PVP CHANNEL INFO]") continue;
            while (at < tokens.Count && tokens[at].Type is 2 or 4)
            {
                int group = tokens[at++].ScanInt("[PVP CHANNEL INFO]");
                if (at >= tokens.Count) throw new InvalidDataException("PvP 频道组缺少条数。");
                int count = tokens[at++].ScanInt("[PVP CHANNEL INFO]");
                if (count < 0 || count > tokens.Count - at) throw new InvalidDataException("PvP 频道条数无效。");
                bool first = groups.Add(group);
                for (int i = 0; i < count; i++)
                {
                    if (at >= tokens.Count || tokens[at++].Type != 7 || at + 9 > tokens.Count)
                        throw new InvalidDataException("PvP 频道设置截断。");
                    int[] fields = tokens.Skip(at).Take(9).Select(t => t.ScanInt("[PVP CHANNEL INFO]")).ToArray();
                    int channel = fields[0], revision = fields[4];
                    if (channel is < 0 or > 255 || revision is < 0 or > 255) throw new InvalidDataException("PvP 频道或强化修正越界。");
                    if (first) _rows.TryAdd((group,channel),((byte)revision, fields[3], fields[2]));
                    at += 9;
                    if (at < tokens.Count && tokens[at].Type == 7) at++;
                    else if (at+1 < tokens.Count && tokens[at].Type == 9 && tokens[at+1].Type == 10) at += 2;
                    else throw new InvalidDataException("PvP 频道缺少说明。");
                }
            }
        }
        int minimum = 200; // stMercenarySystemInfo default_count initializer
        var levels = archive.Tokens("etc/mercenary.etc");
        for (int i=0; i<levels.Count; i++)
        {
            if (levels[i].Type != 5 || levels[i].Text != "[level base GoldItem Prob]") continue;
            if (i + 3 >= levels.Count) throw new InvalidDataException("佣兵等级设置截断。");
            int level = levels[++i].ScanInt("[level base GoldItem Prob]");
            _ = levels[++i].ScanInt("[level base GoldItem Prob]");
            _ = levels[++i].ScanInt("[level base GoldItem Prob]");
            if (level is < 0 or > ushort.MaxValue) throw new InvalidDataException("佣兵等级设置无效。");
            minimum = Math.Min(minimum, level);
        }
        MinimumMercenaryLevel = minimum;
    }

    internal byte UpgradeRevision(ChannelDefinition channel) => channel.IsPvp
        ? _rows.GetValueOrDefault((channel.ServerGroup,channel.ChannelId)).Revision : (byte)0;

    internal int ChannelType(ChannelDefinition channel) => _rows.GetValueOrDefault((channel.ServerGroup,channel.ChannelId)).ChannelType;

    // A dedicated PVF row takes precedence, including an explicit grade zero.
    internal int MaximumGrade(ChannelDefinition channel) => _rows.TryGetValue((channel.ServerGroup,channel.ChannelId),out var row)
        ? row.MaximumGrade : channel.LocalFreeArenaGradeLimit;

    internal bool SuppressEquipmentUpgrades(ChannelDefinition channel) =>
        channel.IntegratedPvp
        && UpgradeRevision(channel) == 0;

    internal CharacterDisplayRules CharacterDisplay(ChannelDefinition channel) => new(
        SuppressEquipmentUpgrades(channel), channel.RevisesCharacterLevel ? _levelRevisionExperience : null);
}
