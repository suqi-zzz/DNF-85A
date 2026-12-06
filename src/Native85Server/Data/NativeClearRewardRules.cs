namespace Native85Server.Data;

internal sealed record NativeClearDropProbability(int FirstLevel, int LastLevel, int Probability);
internal sealed record NativeCardBlankItem(int Weight, int ItemId, int AddInfo);

// resize() zero-fills the new tail. A count alone need not allocate any
// rows: the native first-match lookup treats the whole tail as level 0.
internal sealed class NativeClearProbabilityTable(NativeClearDropProbability[] rows, int length)
{
    private static readonly NativeClearDropProbability Zero = new(0, 0, 0);
    internal int Length { get; } = length;
    internal NativeClearDropProbability this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Length);
            return index < rows.Length ? rows[index] : Zero;
        }
    }
    internal NativeClearProbabilityTable Resize(int count) =>
        new(count < rows.Length ? rows[..count] : rows, count);
    internal NativeClearDropProbability? ForLevel(int level) =>
        Array.Find(rows, row => row.FirstLevel <= level && level <= row.LastLevel)
        ?? (level == 0 && rows.Length < Length ? Zero : null);
}

/// <summary>CClearReward/CGeneratorCommonData PVF inputs. Loading these tables
/// does not generate items or grant card rewards.</summary>
internal sealed class NativeClearRewardRules
{
    internal IReadOnlyDictionary<string, NativeClearProbabilityTable> DropProbabilities { get; }
    internal IReadOnlyList<int> DropKindProbabilities { get; }
    internal IReadOnlyList<int> ItemTypeProbabilities { get; }
    internal IReadOnlyList<int> RarityThresholds { get; }
    internal IReadOnlyList<int> DifficultyDropBonuses { get; }
    internal IReadOnlyList<float> PartyGoldBonuses { get; }
    internal IReadOnlyList<float> DifficultyGoldBonuses { get; }
    internal IReadOnlyDictionary<int, (int Lower, int Upper)> ItemLevelRanges { get; }
    internal IReadOnlyDictionary<int, (int Base, int Deviation)> GoldRanges { get; }
    internal IReadOnlyList<NativeCardBlankItem> GoldCardBlankItems { get; }
    internal IReadOnlyList<NativeCardBlankItem> PcRoomCardBlankItems { get; }
    internal int GoldCardBlankDrawWeight { get; }
    internal int PcRoomBlankDrawWeight {get;private set;}
    internal float GoldCardCreateRate { get; }
    private readonly IReadOnlyDictionary<int, int> _commissions, _mapRates;

    private NativeClearRewardRules(IReadOnlyDictionary<string, NativeClearProbabilityTable> probabilities,
        int[] kinds, int[] types, int[] rarities, int[] dropBonuses, float[] partyBonuses, float[] goldBonuses,
        IReadOnlyDictionary<int, (int, int)> itemRanges, IReadOnlyDictionary<int, (int, int)> goldRanges,
        NativeCardBlankItem[] goldItems, NativeCardBlankItem[] pcItems, int blankWeight, float cardRate,
        IReadOnlyDictionary<int, int> commissions, IReadOnlyDictionary<int, int> mapRates)
    {
        DropProbabilities = probabilities; DropKindProbabilities = kinds; ItemTypeProbabilities = types;
        RarityThresholds = rarities; DifficultyDropBonuses = dropBonuses; PartyGoldBonuses = partyBonuses;
        DifficultyGoldBonuses = goldBonuses; ItemLevelRanges = itemRanges; GoldRanges = goldRanges;
        GoldCardBlankItems = goldItems; PcRoomCardBlankItems = pcItems; GoldCardCreateRate = cardRate;
        GoldCardBlankDrawWeight = blankWeight;
        _commissions = commissions; _mapRates = mapRates;
    }

    internal int GoldCardCommission(int level) => level is >= 0 and <= 200 ? _commissions.GetValueOrDefault(level) : 0;
    internal int RewardRateForMapCount(int playableCells) => playableCells is >= 0 and <= 9 ? _mapRates.GetValueOrDefault(playableCells) : 0;
    internal float ItemProbabilityScale(int mapMoves, int playableCells)
    {
        if (mapMoves < 0 || playableCells <= 0) throw new InvalidDataException("结算房间数或移动计数无效。");
        // clear_reward increments the transition counter once for the final
        // room. changeBattleDataOnMoveMap skips the counter for a visited cell.
        float scale = checked(mapMoves + 1) / (float)playableCells;
        int rate = RewardRateForMapCount(playableCells);
        return rate == 0 ? scale : rate * scale / 10000.0f;
    }

    internal static NativeClearRewardRules Load(NativePvfArchive archive)
    {
        const string resource = "etc/itemdropinfo_clearreward.etc";
        string[] kinds = ["default", "event", "event2", "pcroom default", "pcroom event", "pcroom bonus"];
        var probabilities = kinds.ToDictionary(kind => kind, _ => new NativeClearProbabilityTable([], 0), StringComparer.Ordinal);
        int[] dropKinds = new int[2], types = new int[4], rarities = new int[6], difficultyBonuses = new int[5];
        float[] partyGold = new float[4], difficultyGold = new float[5];
        var commissions = new Dictionary<int, int>();
        var mapRates = new Dictionary<int, int>();
        var itemRanges = EmptyRanges();
        var goldRanges = EmptyRanges();
        var goldItems = new List<NativeCardBlankItem>();
        var pcItems = new List<NativeCardBlankItem>();
        float cardRate = 0;
        int blankWeight = 0, pcBlankWeight=0, probabilityCount = 0;
        var present = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (tag, values) in Sections(archive, resource))
        {
            present.Add(tag);
            switch (tag)
            {
                case "[drop prob count]":
                    RequireLength(values, 1, tag);
                    int count = values[0].ScanInt(tag);
                    if (count < 0) throw new InvalidDataException($"翻牌概率行数无效：{count}");
                    foreach (string kind in kinds)
                        probabilities[kind] = probabilities[kind].Resize(count);
                    probabilityCount = count;
                    break;
                case "[drop prob]":
                    for (int at = 0; at < values.Length;)
                    {
                        var key = values[at++];
                        if (key.Type != 7 || key.Text == null || !probabilities.ContainsKey(key.Text)
                            || probabilityCount > (values.Length - at) / 3)
                            throw new InvalidDataException("结算掉落概率类型或记录截断。");
                        var entries = new NativeClearDropProbability[probabilityCount];
                        for (int row = 0; row < entries.Length; row++)
                        {
                            int first = values[at++].ScanInt(tag), last = values[at++].ScanInt(tag), chance = values[at++].ScanInt(tag);
                            if (last < first || chance < 0) throw new InvalidDataException("结算掉落概率区间或权重无效。");
                            entries[row] = new(first, last, chance);
                        }
                        probabilities[key.Text] = new(entries, entries.Length);
                    }
                    break;
                case "[drop kind prob]": dropKinds = Weights(values, 2, tag); break;
                case "[drop item type prob]": types = Weights(values, 4, tag); break;
                case "[basis of rarity dicision]": rarities = Weights(values, 6, tag); break;
                case "[dungeon difficulty drop bonusrate]": difficultyBonuses = Weights(values, 5, tag); break;
                case "[party member drop bonusrate]": partyGold = Multipliers(values, 4, tag); break;
                case "[dungeon difficulty gold drop bonusrate]": difficultyGold = Multipliers(values, 5, tag); break;
                case "[gold card create rate]": cardRate = Multipliers(values, 1, tag)[0]; break;
                case "[item drop ref table]": ReadRanges(values, itemRanges, true, tag); break;
                case "[reward item rate per map max count]": ReadPairs(values, mapRates, 9, tag); break;
                case "[gold card cost table]": ReadPairs(values, commissions, 200, tag); break;
                case "[gold card blank item]": blankWeight = AppendBlankItems(values, goldItems, tag); break;
                case "[pcroom card blank item]": pcBlankWeight=AppendBlankItems(values, pcItems, tag); break;
                default: throw new InvalidDataException($"原生结算奖励表包含未知标签：{tag}");
            }
        }
        string[] required = ["[drop prob count]", "[drop prob]", "[drop kind prob]", "[drop item type prob]",
            "[basis of rarity dicision]", "[dungeon difficulty drop bonusrate]", "[party member drop bonusrate]",
            "[dungeon difficulty gold drop bonusrate]", "[item drop ref table]", "[gold card cost table]",
            "[gold card create rate]", "[reward item rate per map max count]"];
        foreach (string tag in required)
            if (!present.Contains(tag)) throw new InvalidDataException($"结算奖励表缺少 {tag}。");
        bool hasGoldRanges = false;
        foreach (var (tag, values) in Sections(archive, "etc/itemdropinfo_common.etc"))
        {
            if (tag != "[gold drop ref table]") throw new InvalidDataException($"原生金币等级表包含未知标签：{tag}");
            ReadRanges(values, goldRanges, false, tag);
            hasGoldRanges = true;
        }
        if (!hasGoldRanges) throw new InvalidDataException("公共金币表缺少 [gold drop ref table]。");
        return new(probabilities, dropKinds, types, rarities, difficultyBonuses, partyGold, difficultyGold,
            itemRanges, goldRanges, goldItems.ToArray(), pcItems.ToArray(), blankWeight, cardRate, commissions, mapRates){PcRoomBlankDrawWeight=pcBlankWeight};
    }

    private static IEnumerable<(string Tag, ScriptToken[] Values)> Sections(NativePvfArchive archive, string resource)
    {
        var tokens = archive.Tokens(resource);
        for (int at = 0; at < tokens.Count;)
        {
            var tag = tokens[at++];
            if (tag.Type != 5 || tag.Text == null) throw new InvalidDataException($"结算奖励脚本标签无效：{resource}");
            if (tag.Text.StartsWith("[/", StringComparison.Ordinal)) continue;
            int begin = at;
            while (at < tokens.Count && tokens[at].Type != 5) at++;
            yield return (tag.Text, tokens.Skip(begin).Take(at - begin).ToArray());
        }
    }

    private static void RequireLength(ScriptToken[] values, int count, string tag)
    {
        if (values.Length != count) throw new InvalidDataException($"结算奖励表长度无效：{tag}");
    }

    private static int[] Weights(ScriptToken[] values, int count, string tag)
    {
        RequireLength(values, count, tag);
        var weights = values.Select(value => value.ScanInt(tag)).ToArray();
        if (weights.Any(value => value < 0)) throw new InvalidDataException($"结算奖励权重无效：{tag}");
        return weights;
    }

    private static float[] Multipliers(ScriptToken[] values, int count, string tag)
    {
        RequireLength(values, count, tag);
        var result = values.Select(value => value.Type == 4 ? value.Float : (float)value.ScanInt(tag)).ToArray();
        if (result.Any(value => !float.IsFinite(value) || value < 0)) throw new InvalidDataException($"结算奖励倍率无效：{tag}");
        return result;
    }

    private static void ReadPairs(ScriptToken[] values, Dictionary<int, int> result, int maximum, string tag)
    {
        if (values.Length % 2 != 0) throw new InvalidDataException($"结算键值表截断：{tag}");
        for (int at = 0; at < values.Length; at += 2)
        {
            int key = values[at].ScanInt(tag), value = values[at + 1].ScanInt(tag);
            if (key < 0 || key > maximum || value < 0) throw new InvalidDataException($"结算键值无效：{tag}");
            result[key] = value;
        }
    }

    private static Dictionary<int, (int, int)> EmptyRanges() =>
        Enumerable.Range(0, 201).ToDictionary(level => level, _ => (0, 0));

    private static void ReadRanges(ScriptToken[] values, Dictionary<int, (int, int)> ranges, bool bytes, string tag)
    {
        RequireLength(values, 600, tag);
        ranges[0] = (0, 0);
        for (int at = 0; at < values.Length; at += 3)
        {
            int level = values[at].ScanInt(tag), low = values[at + 1].ScanInt(tag), high = values[at + 2].ScanInt(tag);
            if (level is < 0 or > 200 || !bytes && (low < 0 || high < 0)) throw new InvalidDataException($"结算等级范围无效：{tag}");
            ranges[level] = bytes ? (unchecked((byte)low), unchecked((byte)high)) : (low, high);
        }
    }

    private static int AppendBlankItems(ScriptToken[] values, List<NativeCardBlankItem> items, string tag)
    {
        if (values.Length % 3 != 0) throw new InvalidDataException($"翻牌保底表截断：{tag}");
        long totalWeight = 0;
        for (int at = 0; at < values.Length; at += 3)
        {
            int weight = values[at].ScanInt(tag), item = values[at + 1].ScanInt(tag), addInfo = values[at + 2].ScanInt(tag);
            if (weight < 0 || item is 0 or < -1 || addInfo < 0) throw new InvalidDataException($"翻牌保底表无效：{tag}");
            items.Add(new(weight, item, addInfo));
            totalWeight += weight;
        }
        if (totalWeight > int.MaxValue) throw new InvalidDataException($"翻牌保底表权重总和超出整数范围：{tag}");
        return (int)totalWeight;
    }
}
