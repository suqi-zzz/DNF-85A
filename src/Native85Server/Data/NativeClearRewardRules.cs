namespace Native85Server.Data;

internal sealed record NativeClearDropProbability(int FirstLevel, int LastLevel, int Probability);
internal sealed record NativeCardBlankItem(int Weight, int ItemId, int AddInfo);

/// <summary>CClearReward/CGeneratorCommonData PVF inputs. Loading these tables
/// does not generate items or grant card rewards.</summary>
internal sealed class NativeClearRewardRules
{
    internal IReadOnlyDictionary<string, NativeClearDropProbability[]> DropProbabilities { get; }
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
    internal float GoldCardCreateRate { get; }
    private readonly IReadOnlyDictionary<int, int> _commissions, _mapRates;

    private NativeClearRewardRules(IReadOnlyDictionary<string, NativeClearDropProbability[]> probabilities,
        int[] kinds, int[] types, int[] rarities, int[] dropBonuses, float[] partyBonuses, float[] goldBonuses,
        IReadOnlyDictionary<int, (int, int)> itemRanges, IReadOnlyDictionary<int, (int, int)> goldRanges,
        NativeCardBlankItem[] goldItems, NativeCardBlankItem[] pcItems, float cardRate,
        IReadOnlyDictionary<int, int> commissions, IReadOnlyDictionary<int, int> mapRates)
    {
        DropProbabilities = probabilities; DropKindProbabilities = kinds; ItemTypeProbabilities = types;
        RarityThresholds = rarities; DifficultyDropBonuses = dropBonuses; PartyGoldBonuses = partyBonuses;
        DifficultyGoldBonuses = goldBonuses; ItemLevelRanges = itemRanges; GoldRanges = goldRanges;
        GoldCardBlankItems = goldItems; PcRoomCardBlankItems = pcItems; GoldCardCreateRate = cardRate;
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
        var tokens = archive.Tokens(resource); var rows = Sections(tokens, resource);
        string[] knownTags = ["[drop prob count]", "[drop prob]", "[drop kind prob]", "[drop item type prob]",
            "[basis of rarity dicision]", "[dungeon difficulty drop bonusrate]", "[party member drop bonusrate]",
            "[dungeon difficulty gold drop bonusrate]", "[item drop ref table]", "[gold card cost table]",
            "[gold card create rate]", "[gold card blank item]", "[pcroom card blank item]", "[reward item rate per map max count]"];
        if (rows.Keys.Any(tag => !knownTags.Contains(tag))) throw new InvalidDataException("原生结算奖励表包含未实现的标签。");
        int[] Ints(string tag, int length = -1)
        {
            if (!rows.TryGetValue(tag, out var values) || length >= 0 && values.Length != length
                || values.Any(value => value.Type != 2)) throw new InvalidDataException($"结算奖励整数表无效：{tag}");
            return values.Select(value => value.Integer).ToArray();
        }
        float[] Floats(string tag, int length)
        {
            if (!rows.TryGetValue(tag, out var values) || values.Length != length || values.Any(value => value.Type is not (2 or 4)))
                throw new InvalidDataException($"结算奖励倍率表无效：{tag}");
            var result = values.Select(value => value.Type == 2 ? value.Integer : value.Float).ToArray();
            if (result.Any(value => !float.IsFinite(value) || value < 0)) throw new InvalidDataException($"结算奖励倍率无效：{tag}");
            return result;
        }
        int count = Ints("[drop prob count]", 1)[0];
        if (count is < 1 or > 200 || !rows.TryGetValue("[drop prob]", out var probabilityValues))
            throw new InvalidDataException("结算掉落概率行数无效。");
        string[] kinds = ["default", "event", "event2", "pcroom default", "pcroom event", "pcroom bonus"];
        var probabilities = new Dictionary<string, NativeClearDropProbability[]>(StringComparer.Ordinal);
        for (int at = 0; at < probabilityValues.Length;)
        {
            var kind = probabilityValues[at++];
            if (kind.Type != 7 || !kinds.Contains(kind.Text) || probabilityValues.Length - at < count * 3)
                throw new InvalidDataException("结算掉落概率类型或记录截断。");
            var values = new NativeClearDropProbability[count];
            for (int row = 0; row < count; row++)
            {
                if (probabilityValues.Skip(at).Take(3).Any(value => value.Type != 2))
                    throw new InvalidDataException("结算掉落概率记录不是整数。");
                int first = probabilityValues[at++].Integer, last = probabilityValues[at++].Integer, probability = probabilityValues[at++].Integer;
                if (first is < 1 or > 200 || last < first || last > 200 || probability < 0)
                    throw new InvalidDataException("结算掉落概率等级范围无效。");
                values[row] = new(first, last, probability);
            }
            if (!probabilities.TryAdd(kind.Text!, values)) throw new InvalidDataException("结算掉落概率类型重复。");
        }
        if (probabilities.Count != kinds.Length) throw new InvalidDataException("结算奖励缺少原生掉落概率类型。");
        static Dictionary<int, int> Pairs(int[] values, int maximum)
        {
            if (values.Length % 2 != 0) throw new InvalidDataException("结算键值表截断。");
            var result = new Dictionary<int, int>();
            for (int at = 0; at < values.Length; at += 2)
            {
                if (values[at] < 0 || values[at] > maximum || values[at + 1] < 0)
                    throw new InvalidDataException("结算键值表索引或数值无效。");
                result[values[at]] = values[at + 1];
            }
            return result;
        }
        static Dictionary<int, (int, int)> Ranges(int[] values, bool bytes)
        {
            if (values.Length != 600) throw new InvalidDataException("原生结算等级范围必须包含200条记录。");
            var result = new Dictionary<int, (int, int)> { [0] = (0, 0) };
            for (int at = 0; at < values.Length; at += 3)
            {
                if (values[at] is < 1 or > 200 || values[at + 1] < 0 || values[at + 2] < 0
                    || bytes && (values[at + 1] > 255 || values[at + 2] > 255)
                    || !result.TryAdd(values[at], (values[at + 1], values[at + 2])))
                    throw new InvalidDataException("原生结算等级范围键重复或无效。");
            }
            return result;
        }
        NativeCardBlankItem[] BlankItems(string tag)
        {
            if (!rows.ContainsKey(tag)) return [];
            int[] values = Ints(tag); if (values.Length % 3 != 0) throw new InvalidDataException($"翻牌保底表截断：{tag}");
            var result = new List<NativeCardBlankItem>();
            for (int at = 0; at < values.Length; at += 3)
            {
                if (values[at] < 0 || values[at + 1] is 0 or < -1 || values[at + 2] < 0)
                    throw new InvalidDataException($"翻牌保底表无效：{tag}");
                result.Add(new(values[at], values[at + 1], values[at + 2]));
            }
            if (result.Sum(row => (long)row.Weight) > int.MaxValue)
                throw new InvalidDataException($"翻牌保底表权重总和超出整数范围：{tag}");
            return result.ToArray();
        }
        int[] dropKinds = Ints("[drop kind prob]", 2), types = Ints("[drop item type prob]", 4), rarities = Ints("[basis of rarity dicision]", 6);
        int[] bonuses = Ints("[dungeon difficulty drop bonusrate]", 5);
        if (dropKinds.Concat(types).Concat(rarities).Concat(bonuses).Any(value => value < 0))
            throw new InvalidDataException("结算奖励权重不能为负数。");
        var common = Sections(archive.Tokens("etc/itemdropinfo_common.etc"), "etc/itemdropinfo_common.etc");
        if (common.Count != 1 || !common.TryGetValue("[gold drop ref table]", out var gold) || gold.Any(value => value.Type != 2))
            throw new InvalidDataException("原生金币等级表无效。");
        return new(probabilities, dropKinds, types, rarities, bonuses, Floats("[party member drop bonusrate]", 4),
            Floats("[dungeon difficulty gold drop bonusrate]", 5), Ranges(Ints("[item drop ref table]"), true),
            Ranges(gold.Select(value => value.Integer).ToArray(), false), BlankItems("[gold card blank item]"),
            BlankItems("[pcroom card blank item]"), Floats("[gold card create rate]", 1)[0],
            Pairs(Ints("[gold card cost table]"), 200), Pairs(Ints("[reward item rate per map max count]"), 9));
    }

    private static Dictionary<string, ScriptToken[]> Sections(IReadOnlyList<ScriptToken> tokens, string resource)
    {
        var rows = new Dictionary<string, ScriptToken[]>(StringComparer.Ordinal);
        for (int at = 0; at < tokens.Count;)
        {
            var tag = tokens[at++];
            if (tag.Type != 5 || tag.Text == null) throw new InvalidDataException($"结算奖励脚本标签无效：{resource}");
            if (tag.Text.StartsWith("[/", StringComparison.Ordinal)) continue;
            int begin = at; while (at < tokens.Count && tokens[at].Type != 5) at++;
            if (!rows.TryAdd(tag.Text, tokens.Skip(begin).Take(at - begin).ToArray()))
                throw new InvalidDataException($"结算奖励脚本标签重复：{resource} {tag.Text}");
        }
        return rows;
    }
}
