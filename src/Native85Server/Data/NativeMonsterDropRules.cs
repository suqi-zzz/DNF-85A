using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeMonsterDropProbability(int FirstLevel, int LastLevel, int[] Weights);
internal sealed record NativeMonsterDropTable(
    IReadOnlyList<NativeMonsterDropProbability> Probabilities,
    int[] RarityDecisions,
    float[] PartyMemberBonusRates,
    float[] DifficultyBonusRates,
    float[] MonsterTypeBonusRates,
    IReadOnlyDictionary<int, (byte Lower, byte Upper)> ItemReferenceRanges,
    int[] FirstBossNamedWeights,
    ushort[] BossConditionRates,
    ushort[] BossGoldQuantities,
    ushort[] BossGoldVolumes);
internal sealed record NativeHellDropTable(
    IReadOnlyList<NativeMonsterDropProbability> DifficultyProbabilities,
    int[] RarityDecisions,
    IReadOnlyDictionary<int, (byte Lower, byte Upper)> ItemReferenceRanges);
internal sealed record NativeWorldDropItem(int ItemId, int Weight);
internal sealed record NativeWorldDropEntry(int DeclaredRate, int TotalWeight,
    IReadOnlyList<NativeWorldDropItem> Items);
internal sealed record NativeWorldDropTableData(IReadOnlyDictionary<int, NativeWorldDropEntry> Entries)
{
    internal NativeWorldDropEntry At(int index) => Entries.GetValueOrDefault(index,
        new NativeWorldDropEntry(0, 0, []));
}

/// <summary>85A monster, extra and world drop inputs owned by one immutable PVF generation.</summary>
internal sealed class NativeMonsterDropRules
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeMonsterDropRules> Catalogs = new();
    internal NativeMonsterDropTable Normal { get; }
    internal NativeMonsterDropTable Object { get; }
    internal NativeHellDropTable Hell { get; }
    internal NativeMonsterDropTable Extra { get; }
    internal int MaximumMonsterDropPerMap { get; }
    internal IReadOnlyList<byte> DropRoutineByParty { get; }
    internal IReadOnlyDictionary<int, (int Base, int Deviation)> CommonGoldRanges { get; }
    internal NativeWorldDropTableData World { get; }
    internal NativeWorldDropTableData WorldWarArea { get; }
    internal NativeWorldDropTableData PcRoomWorld { get; }
    internal NativeWorldDropTableData PcRoomWorld2 { get; }
    internal NativeWorldDropTableData PcRoomWarArea { get; }

    internal byte DropRoutineForParty(int partyMemberCount)
    {
        if (partyMemberCount is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(partyMemberCount));
        return DropRoutineByParty[partyMemberCount - 1];
    }

    internal static NativeMonsterDropRules For(NativePvfArchive archive, NativeClearRewardRules clearRewards)
        => Catalogs.GetValue(archive, value => Load(value, clearRewards));

    internal static NativeMonsterDropRules Load(NativePvfArchive archive, NativeClearRewardRules clearRewards)
        => new(
            ReadMonsterTable(archive, "etc/itemdropinfo_monseter.etc", true),
            ReadObjectDropTable(archive),
            ReadHellTable(archive),
            ReadMonsterTable(archive, "etc/itemdropinfo_monseter_extra.etc", false),
            ReadServerDropCap(archive),
            ReadDropRoutineByParty(archive),
            clearRewards.GoldRanges,
            ReadWorldTable(archive, "etc/worlddrop.etc"),
            ReadWorldTable(archive, "etc/worlddropwararea.etc"),
            ReadWorldTable(archive, "etc/worlddroppcroom.etc"),
            ReadWorldTable(archive, "etc/worlddroppcroom2.etc"),
            ReadWorldTable(archive, "etc/worlddropwarareapcroom.etc"));

    internal static NativeMonsterDropTable ReadObjectDropTable(NativePvfArchive archive)
    {
        const string resource = "etc/itemdropinfo_object.etc";
        var sections = Sections(archive.Tokens(resource), resource);
        string[] required = ["[drop prob count]", "[drop prob]", "[basis of rarity dicision]",
            "[dungeon difficulty drop bonusrate]", "[monster type drop bonusrate]", "[item drop ref table]"];
        if (sections.Keys.Any(tag => tag is not ("[drop prob count]" or "[drop prob]"
                or "[basis of rarity dicision]" or "[party member drop bonusrate]"
                or "[dungeon difficulty drop bonusrate]" or "[monster type drop bonusrate]"
                or "[item drop ref table]"))
            || required.Any(tag => !sections.ContainsKey(tag)))
            throw new InvalidDataException($"对象掉落脚本标签缺失或未知：{resource}");

        // CObjectDrop::loadScript sets its party table to 1.0 before the
        // shared parser runs; the section is optional and overrides that base.
        float[] party = sections.ContainsKey("[party member drop bonusrate]")
            ? Floats(sections, "[party member drop bonusrate]", 20, resource)
            : Enumerable.Repeat(1.0f, 20).ToArray();
        return new(ReadProbabilities(sections, "[drop prob count]", "[drop prob]", resource),
            Integers(sections, "[basis of rarity dicision]", 24, resource), party,
            Floats(sections, "[dungeon difficulty drop bonusrate]", 25, resource),
            Floats(sections, "[monster type drop bonusrate]", 20, resource),
            ItemReferenceRanges(Integers(sections, "[item drop ref table]", 600, resource), resource),
            [], [], [], []);
    }

    private NativeMonsterDropRules(NativeMonsterDropTable normal, NativeMonsterDropTable objectDrop,
        NativeHellDropTable hell,
        NativeMonsterDropTable extra, int maximumMonsterDropPerMap, byte[] dropRoutineByParty,
        IReadOnlyDictionary<int, (int Base, int Deviation)> commonGoldRanges,
        NativeWorldDropTableData world, NativeWorldDropTableData worldWarArea,
        NativeWorldDropTableData pcRoomWorld, NativeWorldDropTableData pcRoomWorld2,
        NativeWorldDropTableData pcRoomWarArea)
    {
        Normal = normal; Object = objectDrop; Hell = hell; Extra = extra; MaximumMonsterDropPerMap = maximumMonsterDropPerMap;
        DropRoutineByParty = dropRoutineByParty;
        CommonGoldRanges = commonGoldRanges;
        World = world; WorldWarArea = worldWarArea; PcRoomWorld = pcRoomWorld;
        PcRoomWorld2 = pcRoomWorld2; PcRoomWarArea = pcRoomWarArea;
    }

    private static NativeMonsterDropTable ReadMonsterTable(NativePvfArchive archive, string resource, bool hasBossGold)
    {
        var sections = Sections(archive.Tokens(resource), resource);
        string[] known = hasBossGold
            ? ["[drop prob count]", "[drop prob]", "[basis of rarity dicision]", "[party member drop bonusrate]",
                "[dungeon difficulty drop bonusrate]", "[monster type drop bonusrate]", "[item drop ref table]",
                "[first boss/named mob hunting]", "[condition rate]", "[gold quantity]", "[gold volume]"]
            : ["[drop prob count]", "[drop prob]", "[basis of rarity dicision]", "[party member drop bonusrate]",
                "[dungeon difficulty drop bonusrate]", "[monster type drop bonusrate]", "[item drop ref table]"];
        RequireKnownSections(sections, known, resource);
        int[] rarity = Integers(sections, "[basis of rarity dicision]", 24, resource);
        return new(ReadProbabilities(sections, "[drop prob count]", "[drop prob]", resource),
            rarity,
            Floats(sections, "[party member drop bonusrate]", 20, resource),
            Floats(sections, "[dungeon difficulty drop bonusrate]", 25, resource),
            Floats(sections, "[monster type drop bonusrate]", 20, resource),
            ItemReferenceRanges(Integers(sections, "[item drop ref table]", 600, resource), resource),
            hasBossGold ? Integers(sections, "[first boss/named mob hunting]", 2, resource) : [],
            hasBossGold ? UShorts(sections, "[condition rate]", 8, resource) : [],
            hasBossGold ? UShorts(sections, "[gold quantity]", 4, resource) : [],
            hasBossGold ? UShorts(sections, "[gold volume]", 2, resource) : []);
    }

    private static NativeHellDropTable ReadHellTable(NativePvfArchive archive)
    {
        const string resource = "etc/itemdropinfo_monster_hell.etc";
        var sections = Sections(archive.Tokens(resource), resource);
        RequireKnownSections(sections,
            ["[drop prob count]", "[dungeon difficulty drop prob]", "[basis of rarity dicision]", "[item drop ref table]"],
            resource);
        int[] rarity = Integers(sections, "[basis of rarity dicision]", 25, resource);
        int rarityTypes = rarity[0];
        if (rarityTypes is < 1 or > 4 || rarity.Length != 1 + rarityTypes * 6)
            throw new InvalidDataException("原生地獄掉落稀有度表长度无效。");
        return new(ReadProbabilities(sections, "[drop prob count]", "[dungeon difficulty drop prob]", resource),
            rarity[1..], ItemReferenceRanges(Integers(sections, "[item drop ref table]", 600, resource), resource));
    }

    private static int ReadServerDropCap(NativePvfArchive archive)
    {
        var tokens = archive.Tokens("etc/serverparameter.etc");
        var matches = tokens.Select((token, at) => (token, at))
            .Where(pair => pair.token.Type == 5 && pair.token.Text == "[max monster drop per map]")
            .Select(pair => pair.at).ToArray();
        if (matches.Length == 0) return 0; // ServerParameterScript::clear native default.
        if (matches.Length != 1 || matches[0] + 1 >= tokens.Count)
            throw new InvalidDataException("PVF [max monster drop per map] is duplicated or malformed.");
        var token = tokens[matches[0] + 1];
        int cap = token.Type == 2 ? token.Integer
            : token.Type is 3 or 4 && float.IsFinite(token.Float) && token.Float is >= int.MinValue and <= int.MaxValue
                ? (int)token.Float : throw new InvalidDataException("PVF [max monster drop per map] is not native ScanInt input.");
        if (cap < 0) throw new InvalidDataException("PVF [max monster drop per map] cannot be negative.");
        return cap;
    }

    private static byte[] ReadDropRoutineByParty(NativePvfArchive archive)
    {
        const string resource = "etc/serverparameter.etc";
        var tokens = archive.Tokens(resource);
        int tag = NativePvfSections.FindUnique(tokens, resource, "[drop routin by party]", required: false);
        if (tag < 0) return [0, 0, 0, 0]; // ServerParameterScript::clear.
        byte[] result = new byte[4]; int count = 0;
        for (int at = tag + 1; at < tokens.Count && tokens[at].Type != 5; at++)
        {
            if (count >= result.Length || tokens[at].Type != 2 || tokens[at].Integer is < 0 or > byte.MaxValue)
                throw new InvalidDataException("原生 [drop routin by party] 必须是四个无符号字节。");
            result[count++] = checked((byte)tokens[at].Integer);
        }
        if (count != result.Length) throw new InvalidDataException("原生 [drop routin by party] 缺少队伍人数行。");
        return result;
    }

    private static NativeMonsterDropProbability[] ReadProbabilities(IReadOnlyDictionary<string, ScriptToken[]> sections,
        string countTag, string rowsTag, string resource)
    {
        int count = Integers(sections, countTag, 1, resource)[0];
        if (count is < 1 or > 200 || !sections.TryGetValue(rowsTag, out var tokens)
            || tokens.Length != checked(count * 7) || tokens.Any(token => token.Type != 2))
            throw new InvalidDataException($"怪物掉落概率行数无效：{resource} {rowsTag}");
        var result = new NativeMonsterDropProbability[count];
        for (int row = 0, at = 0; row < result.Length; row++)
        {
            int first = tokens[at++].Integer, last = tokens[at++].Integer;
            int[] weights = tokens.Skip(at).Take(5).Select(token => token.Integer).ToArray(); at += 5;
            if (first is < 1 or > 200 || last < first || last > 200 || weights.Any(weight => weight < 0))
                throw new InvalidDataException($"怪物掉落概率范围无效：{resource} row={row}");
            result[row] = new(first, last, weights);
        }
        return result;
    }

    private static IReadOnlyDictionary<int, (byte Lower, byte Upper)> ItemReferenceRanges(int[] values, string resource)
    {
        var result = new Dictionary<int, (byte Lower, byte Upper)> { [0] = (0, 0) };
        for (int at = 0; at < values.Length; at += 3)
        {
            int level = values[at], lower = values[at + 1], upper = values[at + 2];
            if (level is < 1 or > 200 || lower is < 0 or > 255 || upper is < 0 or > 255
                || !result.TryAdd(level, (checked((byte)lower), checked((byte)upper))))
                throw new InvalidDataException($"怪物掉落等级范围键重复或越界：{resource}");
        }
        if (result.Count != 201) throw new InvalidDataException($"怪物掉落等级范围缺少级别：{resource}");
        return result;
    }

    private static NativeWorldDropTableData ReadWorldTable(NativePvfArchive archive, string resource)
    {
        var tokens = archive.Tokens(resource);
        var result = new Dictionary<int, NativeWorldDropEntry>();
        bool sectionFound = false;
        for (int at = 0; at < tokens.Count;)
        {
            var token = tokens[at++];
            if (token.Type != 5 || token.Text == null)
                throw new InvalidDataException($"WorldDrop PVF 标签无效：{resource}");
            if (token.Text == "[/world drop]") continue;
            if (token.Text != "[world drop]")
                throw new InvalidDataException($"WorldDrop PVF 存在未知标签：{resource} {token.Text}");
            sectionFound = true;
            while (at < tokens.Count && tokens[at].Type == 2)
            {
                int index = tokens[at++].Integer;
                if (at >= tokens.Count || tokens[at++].Type != 2)
                    throw new InvalidDataException($"WorldDrop 记录头截断：{resource}");
                int declaredRate = tokens[at - 1].Integer, totalWeight = 0;
                var items = new List<NativeWorldDropItem>();
                bool terminated = false;
                while (at < tokens.Count && tokens[at].Type == 2)
                {
                    int itemId = tokens[at++].Integer;
                    if (itemId == -1) { terminated = true; break; }
                    if (itemId < 0 || items.Count >= 256 || at >= tokens.Count || tokens[at].Type != 2)
                        throw new InvalidDataException($"WorldDrop 物品行无效：{resource} index={index}");
                    int weight = tokens[at++].Integer;
                    if (weight < 0) throw new InvalidDataException($"WorldDrop 权重为负数：{resource} index={index}");
                    if (weight > int.MaxValue - totalWeight)
                        throw new InvalidDataException($"WorldDrop 权重总和超出范围：{resource} index={index}");
                    totalWeight += weight;
                    items.Add(new(itemId, weight));
                }
                if (!terminated || index is < 0 or > 200 || !result.TryAdd(index,
                    new NativeWorldDropEntry(declaredRate, totalWeight, items.ToArray())))
                    throw new InvalidDataException($"WorldDrop 索引重复、越界或终止符缺失：{resource} index={index}");
            }
        }
        if (!sectionFound) throw new InvalidDataException($"PVF 缺少 WorldDrop 区段：{resource}");
        return new(result);
    }

    private static Dictionary<string, ScriptToken[]> Sections(IReadOnlyList<ScriptToken> tokens, string resource)
    {
        var result = new Dictionary<string, ScriptToken[]>(StringComparer.Ordinal);
        for (int at = 0; at < tokens.Count;)
        {
            var tag = tokens[at++];
            if (tag.Type != 5 || tag.Text == null) throw new InvalidDataException($"怪物掉落脚本标签无效：{resource}");
            if (tag.Text.StartsWith("[/", StringComparison.Ordinal)) continue;
            int begin = at; while (at < tokens.Count && tokens[at].Type != 5) at++;
            if (!result.TryAdd(tag.Text, tokens.Skip(begin).Take(at - begin).ToArray()))
                throw new InvalidDataException($"怪物掉落脚本标签重复：{resource} {tag.Text}");
        }
        return result;
    }

    private static void RequireKnownSections(IReadOnlyDictionary<string, ScriptToken[]> sections,
        string[] known, string resource)
    {
        if (sections.Keys.Any(tag => !known.Contains(tag, StringComparer.Ordinal))
            || known.Any(tag => !sections.ContainsKey(tag)))
            throw new InvalidDataException($"怪物掉落脚本标签缺失或未知：{resource}");
    }

    private static int[] Integers(IReadOnlyDictionary<string, ScriptToken[]> sections,
        string tag, int length, string resource)
    {
        if (!sections.TryGetValue(tag, out var values) || values.Length != length || values.Any(value => value.Type != 2))
            throw new InvalidDataException($"怪物掉落整数表无效：{resource} {tag}");
        return values.Select(value => value.Integer).ToArray();
    }

    private static float[] Floats(IReadOnlyDictionary<string, ScriptToken[]> sections,
        string tag, int length, string resource)
    {
        if (!sections.TryGetValue(tag, out var values) || values.Length != length
            || values.Any(value => value.Type is not (2 or 4)))
            throw new InvalidDataException($"怪物掉落浮点表无效：{resource} {tag}");
        var result = values.Select(value => value.Type == 2 ? value.Integer : value.Float).ToArray();
        if (result.Any(value => !float.IsFinite(value) || value < 0))
            throw new InvalidDataException($"怪物掉落倍率无效：{resource} {tag}");
        return result;
    }

    private static ushort[] UShorts(IReadOnlyDictionary<string, ScriptToken[]> sections,
        string tag, int length, string resource)
    {
        int[] values = Integers(sections, tag, length, resource);
        if (values.Any(value => value is < 0 or > ushort.MaxValue))
            throw new InvalidDataException($"怪物掉落短整数表越界：{resource} {tag}");
        return values.Select(value => checked((ushort)value)).ToArray();
    }
}
