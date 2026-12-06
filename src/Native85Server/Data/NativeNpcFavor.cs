namespace Native85Server.Data;

internal sealed record NpcGiftWeight(int Item, int Count, int Weight);
internal sealed record NpcGiftPreference(int Minimum, int Points);
internal sealed record NpcRelationship(int Favor, int Gifts, long ResetDay)
{
    public long? TrustUntilUtc { get; init; }
    internal NpcRelationship At(long now, NativeNpcFavor rules) => TrustUntilUtc <= now
        ? this with { Favor = Math.Min(Favor, rules.ThirdTierLimit), TrustUntilUtc = null } : this;
}

internal sealed class NativeNpcGiftTable
{
    internal int InitialFavor { get; private set; }
    internal int DailyLimit { get; private set; }
    internal List<(int Mood, int Seconds)> Moods { get; } = [];
    internal HashSet<(int Item, int Count)> Keys { get; } = [];
    internal Dictionary<(int Level, int Mood, int Change), List<NpcGiftWeight>> Rewards { get; } = [];
    private readonly int[] _percent = [100, 100, 100];
    private readonly Dictionary<(int Mood, int Item, bool Likes), NpcGiftPreference> _items = [];
    private readonly Dictionary<(int Mood, string Group, bool Likes), NpcGiftPreference> _groups = [];

    private static int Mood(string value) => value switch
    {
        "good" => 2, "normal" => 1, "bad" => 0, _ => throw new InvalidDataException($"未知 NPC 心情 {value}")
    };

    internal static NativeNpcGiftTable? Read(IReadOnlyList<ScriptToken> tokens, string path)
    {
        int at = NativePvfSections.FindUnique(tokens, path, "[favorable relationship]", false);
        if (at < 0) return null;
        var table = new NativeNpcGiftTable();
        bool rewardSection = false;
        int level = 0, mood = 0;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        string Word() => at < tokens.Count && tokens[at++] is { Type: 7, Text: string value } ? value : throw new InvalidDataException(path);
        bool HasData() => at < tokens.Count && tokens[at].Type != 5;
        at++;
        while (at < tokens.Count)
        {
            var header = tokens[at++];
            if (header.Type != 5) continue;
            switch (header.Text)
            {
                case "[/favorable relationship]": return table;
                case "[default favor]": table.InitialFavor = Number(); break;
                case "[max gift per day]": table.DailyLimit = checked((ushort)Number()); break;
                case "[change]":
                    while (HasData()) table.Moods.Add((Mood(Word()), checked((int)(uint)Number())));
                    break;
                case "[key item]":
                    while (HasData()) table.Keys.Add((Number(), Number()));
                    break;
                case "[favor rate per mood]":
                    for (int i = 2; i >= 0; i--) table._percent[i] = Number();
                    break;
                case "[prefer item]": case "[unprefer item]":
                case "[prefer item group]": case "[unprefer item group]":
                    bool group = header.Text.Contains("group", StringComparison.Ordinal);
                    bool likes = header.Text.StartsWith("[prefer", StringComparison.Ordinal);
                    while (HasData())
                    {
                        int bucket = Number();
                        string groupName = group ? Word() : "";
                        int item = group ? 0 : Number();
                        int minimum = likes ? Number() : 0;
                        int points = Number();
                        var rule = new NpcGiftPreference(minimum, likes ? points : -points);
                        if (group) table._groups[(bucket, groupName, likes)] = rule;
                        else table._items[(bucket, item, likes)] = rule;
                    }
                    break;
                case "[reward item]": rewardSection = true; break;
                case "[/reward item]": rewardSection = false; break;
                case "[favor level]" when rewardSection: level = Number(); break;
                case "[mood]" when rewardSection: mood = Mood(Word()); break;
                case "[favor]" when rewardSection:
                    int change = Word() switch { "up" => 1, "down" => 2, "keep" => 0, _ => throw new InvalidDataException(path) };
                    if (!table.Rewards.TryGetValue((level, mood, change), out var rewards))
                        table.Rewards.Add((level, mood, change), rewards = []);
                    while (HasData())
                    {
                        var reward = new NpcGiftWeight(Number(), Number(), Number());
                        if (reward.Weight < 0 || reward.Item < 0 || reward.Count < 0 || (reward.Item == 0) != (reward.Count == 0))
                            throw new InvalidDataException($"NPC 回礼无效：{path}");
                        rewards.Add(reward);
                    }
                    break;
            }
        }
        throw new InvalidDataException($"NPC 好感关系未闭合：{path}");
    }

    internal (int Points, byte Result) Gift(int mood, int item, string group, int count)
    {
        int points = 0;
        byte result = 0;
        void Prefer(NpcGiftPreference? rule)
        {
            if (rule == null) return;
            if (count < rule.Minimum) result = 1;
            else points = Math.Max(points, rule.Points);
        }
        Prefer(_items.GetValueOrDefault((mood, item, true)));
        Prefer(_groups.GetValueOrDefault((mood, group, true)));
        if (points > 0) return ((int)(points * (_percent[mood] / 100f)), result);
        var individual = _items.GetValueOrDefault((mood, item, false));
        var grouped = _groups.GetValueOrDefault((mood, group, false));
        return (individual == null ? grouped?.Points ?? 0 : Math.Max(individual.Points, grouped?.Points ?? individual.Points), result);
    }
}

internal sealed class NativeNpcFavor
{
    private readonly Dictionary<(int Channel, int Npc), (long Since, int Position)> _moods = [];
    internal IReadOnlyDictionary<int, NativeNpcGiftTable> Npcs { get; }
    private readonly int[] _threshold = new int[5];
    internal int Maximum => _threshold[4];
    internal int ThirdTierLimit => _threshold[3];
    internal int MaxFavoriteNpcs { get; }
    internal int BeginLevel { get; }
    internal int BeginQuest { get; }
    internal int Level(int value)
    {
        for (int i = 1; i <= 3; i++) if (value < Maximum && value <= _threshold[i]) return i;
        return 4;
    }

    // Per-channel mood is shared by every character using this resource generation.
    // A key gift advances the schedule only after its inventory transaction commits.
    internal int Mood(int channel, int npc, long now, bool advance = false)
    {
        var changes = Npcs[npc].Moods;
        if (changes.Count == 0) return 1;
        var key = (channel, npc);
        lock (_moods)
        {
            if (!_moods.TryGetValue(key, out var cursor)) cursor = (now, 0);
            long elapsed = Math.Max(0, now - cursor.Since);
            long period = changes.Sum(m => (long)m.Seconds);
            if (period > 0 && elapsed >= period)
            {
                cursor.Since += elapsed / period * period;
                elapsed %= period;
            }
            for (int i = 0; i < changes.Count && elapsed >= changes[cursor.Position].Seconds; i++)
            {
                int seconds = changes[cursor.Position].Seconds;
                cursor.Since += seconds;
                elapsed -= seconds;
                cursor.Position = (cursor.Position + 1) % changes.Count;
                if (seconds == 0) break;
            }
            if (advance) cursor = (now, (cursor.Position + 1) % changes.Count);
            _moods[key] = cursor;
            return changes[cursor.Position].Mood;
        }
    }

    internal NativeNpcFavor(NativePvfArchive archive)
    {
        const string path = "npc/common.dat";
        var common = archive.Tokens(path);
        var index = NativeCharacterInitialData.Index(archive, "npc/npc.lst");
        var npcs = new Dictionary<int, NativeNpcGiftTable>();
        int at = NativePvfSections.FindUnique(common, path, "[npc favor exp]") + 1;
        while (at < common.Count && common[at].Type != 5)
        {
            int level = common[at++].ScanInt(path);
            if (level is < 0 or > 4 || at == common.Count) throw new InvalidDataException(path);
            _threshold[level] = checked((ushort)common[at++].ScanInt(path));
        }
        if (Maximum <= 0 || !_threshold.SequenceEqual(_threshold.Order())) throw new InvalidDataException(path);
        int Setting(string tag)
        {
            int offset = NativePvfSections.FindUnique(common, path, tag, false);
            return offset < 0 ? 0 : common[offset + 1].ScanInt(path);
        }
        MaxFavoriteNpcs = Setting("[max favor level npc]");
        BeginLevel = Setting("[favor system begin level]");
        BeginQuest = Setting("[favor system begin quest]");
        at = NativePvfSections.FindUnique(common, path, "[favorable npc list]") + 1;
        while (at < common.Count && common[at].Type != 5)
        {
            int id = common[at++].ScanInt(path);
            if (!index.TryGetValue(id, out var relative)) throw new InvalidDataException($"好感 NPC 缺失：{id}");
            string resource = "npc/" + relative;
            if (NativeNpcGiftTable.Read(archive.Tokens(resource), resource) is { } table) npcs[id] = table;
        }
        Npcs = npcs;
    }
}
