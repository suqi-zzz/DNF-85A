namespace Native85Server.Data;

internal sealed record ChannelDefinition(int ServerGroup, int ChannelId, string NameKey,
    int Environment, string DungeonGroup, int ExperienceBonus, IReadOnlyList<float> Modifiers)
{
    internal int Port => checked(ServerGroup * 10000 + ChannelId);
    internal bool IsPvp => Environment is >= 0 and <= 16 && ((1u << Environment) & 0x1E7F0u) != 0 || Environment == 20;
    internal bool IntegratedPvp => Environment is >= 0 and <= 16 && ((1u << Environment) & 0x1E700u) != 0;
    internal bool IsPvpSkillTreeChannel => Environment is >= 14 and <= 16;
    internal bool RevisesCharacterLevel => Environment is >= 14 and <= 16;
    internal int LocalFreeArenaGradeLimit { get; init; }
    internal IReadOnlySet<int> BonusDungeons { get; init; } = new HashSet<int>();
    internal float ClearExperienceRate(int dungeon) => BonusDungeons.Contains(dungeon)
        ? unchecked((byte)ExperienceBonus) / 100f : 0f;
}

internal static class ChannelCatalog
{
    internal const int ActiveServerGroup = 3;
    internal static IReadOnlyList<ChannelDefinition> Enabled(NativePvfArchive archive) =>
        Load(archive).Where(channel => channel.ServerGroup == ActiveServerGroup).ToArray();
    // Native environment.cpp ParseServerGroup: preserve the client's group keys.
    internal static string GroupName(int group) => group switch
    {
        1 => "cain", 2 => "diregie", 3 => "siroco",
        _ => throw new InvalidDataException($"尚未核验的原生服务器组 {group}。")
    };

    internal static IReadOnlyList<ChannelDefinition> Load(NativePvfArchive archive)
    {
        var tokens = archive.Tokens("etc/channel_info.etc");
        var channels = new List<ChannelDefinition>();
        var identities = new HashSet<(int, int)>();
        var dungeonGroups = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        int group = 0;
        for (int at = 0; at < tokens.Count;)
        {
            if (tokens[at].Type == 5)
            {
                string? tag = tokens[at++].Text;
                if (tag == "[server]")
                {
                    if (at >= tokens.Count)
                        throw new InvalidDataException("85A 频道服务器组缺少编号。");
                    group = tokens[at++].ScanInt("etc/channel_info.etc [server]");
                    if (group <= 0 || group > 255) throw new InvalidDataException("85A 服务器组编号越界。");
                }
                else if (tag == "[dungeon]")
                {
                    group = 0;
                    if (at >= tokens.Count || tokens[at] is not { Type: 7, Text: string key })
                        throw new InvalidDataException("频道地下城组缺少分类名称。");
                    at++;
                    if (at + 1 < tokens.Count && tokens[at].Type == 9 && tokens[at + 1].Type == 10) at += 2;
                    else if (at < tokens.Count && tokens[at].Type == 7) at++;
                    else throw new InvalidDataException($"频道地下城组 {key} 缺少显示名称。");
                    if (!dungeonGroups.TryGetValue(key, out var ids)) dungeonGroups[key] = ids = [];
                    ids.Clear();
                    bool afterId = false;
                    while (at < tokens.Count && tokens[at].Type != 5)
                    {
                        var value = tokens[at++];
                        if (value.Type == 2) { ids.Add(value.Integer); afterId = true; }
                        else if (afterId && value is { Type: 7, Text: "" }) afterId = false;
                        else throw new InvalidDataException($"频道地下城组 {key} 的成员列表无效。");
                    }
                }
                else group = 0;
                continue;
            }
            if (group == 0) { at++; continue; }
            var channel = ReadRow(tokens, ref at, group, out _);
            int id = channel.ChannelId;
            if (id < 0 || id > 255 || !identities.Add((group, id)))
                throw new InvalidDataException("85A 频道编号越界或重复。");
            string groupName = channel.DungeonGroup;
            if (groupName != "[none]")
            {
                if (!dungeonGroups.TryGetValue(groupName, out var ids))
                    throw new InvalidDataException($"频道 {group}/{id} 引用了未定义的地下城组 {groupName}。");
                channel = channel with { BonusDungeons = ids };
            }
            channels.Add(channel);
        }
        if (channels.Count == 0) throw new InvalidDataException("原生 85A PVF 中没有频道定义。");
        return channels;
    }

    internal static ChannelDefinition ReadRow(IReadOnlyList<ScriptToken> tokens, ref int at, int group, out int? nameTable)
    {
        // Both VM archives put zombie1's ID after its ten ratios on the last Siroco row.
        // The VM channel daemon's external table identifies this exact row as 3/186.
        bool trailingId = group == ActiveServerGroup && tokens.Count-at >= 16 && tokens[at].Type == 7
            && tokens[at+1] is {Type:2,Integer:19} && tokens[at+2] is {Type:7,Text:"[zombie]"}
            && tokens[at+14] is {Type:2,Integer:186} && tokens[at+15] is {Type:5,Text:"[/server]"};
        int id = trailingId ? tokens[at+14].Integer : tokens[at].ScanInt($"[server] {group} 频道编号 token={at}");
        if (!trailingId) at++;
        string row = $"etc/channel_info.etc [server] {group} 频道 {id}";
        nameTable = null;
        if (at < tokens.Count && tokens[at].Type == 9) nameTable = tokens[at++].Integer;
        if (at >= tokens.Count || tokens[at].Type != (nameTable.HasValue ? 10 : 7))
            throw new InvalidDataException($"{row} 名称缺少{(nameTable.HasValue ? "文本引用键" : "字符串或文本引用")}，token={at}。");
        string name = tokens[at++].Text!;
        if (tokens.Count - at < 13) throw new InvalidDataException($"{row} 缺少类型、地下城组、经验加成或十项比例。");
        int environment = tokens[at++].ScanInt($"频道 {group}/{id} 类型");
        if (tokens[at] is not { Type: 7, Text: string dungeonGroup })
            throw new InvalidDataException($"{row} 缺少地下城组字符串，token={at}。");
        at++;
        int bonus = tokens[at++].ScanInt($"频道 {group}/{id} 经验加成");
        var modifiers = new float[10];
        for (int i = 0; i < modifiers.Length; i++)
            modifiers[i] = tokens[at++].ScanFloat($"频道 {group}/{id} 比例 {i + 1}");
        if (trailingId) at++;
        if (at < tokens.Count && tokens[at] is { Type: 7, Text: "" }) at++;
        return new(group, id, name, environment, dungeonGroup, bonus, modifiers);
    }
}
