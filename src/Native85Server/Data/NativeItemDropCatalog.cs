using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeItemDropDefinition(int Id, string Resource, bool Stackable, string Type,
    int Grade, int CreationRate, int Rarity, bool RandomOption, bool SpecialMonsterDrop)
{
    internal bool CreationRateDeclared { get; init; }
    internal byte SpecialDropDifficultyMask { get; init; }
    internal byte SpecialDropDungeonTypeMask { get; init; }
    internal bool MatchesDropType(int dropType)
    {
        // CItemGenRateTable::MatchesDropType is deliberately not a disjoint
        // classification. Recipes also enter type1; creature equipment also
        // enters type2. Preserve those independent consumer checks.
        if (Stackable) return dropType == 1 || dropType == 3 && Type == "[recipe]";
        return dropType == 2 || dropType == 4 && Type is "[creature]" or "[artifact red]" or "[artifact blue]" or "[artifact green]";
    }
}

internal sealed record NativeWeightedDrop(NativeItemDropDefinition Item, uint CumulativeWeight);
internal sealed class NativeItemDropPool(IReadOnlyList<NativeWeightedDrop> rows)
{
    internal IReadOnlyList<NativeWeightedDrop> Rows { get; } = rows;
    internal uint TotalWeight => Rows.Count == 0 ? 0 : Rows[^1].CumulativeWeight;
    internal NativeItemDropDefinition? AtInclusiveDraw(uint draw)
    {
        if (Rows.Count == 0) return null;
        if (draw > TotalWeight) throw new ArgumentOutOfRangeException(nameof(draw));
        // The native CMTRand draw includes zero and total_weight, followed
        // by std::map::lower_bound. Do not change its endpoint ownership.
        int low = 0, high = Rows.Count - 1;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (Rows[middle].CumulativeWeight < draw) low = middle + 1;
            else high = middle;
        }
        return Rows[low].Item;
    }
}

internal enum NativeMonsterItemSelectionSource
{
    None,
    RandomOption,
    WeightedPool
}

internal sealed record NativeMonsterItemSelection(int RequestedRarity, int EffectiveRarity,
    NativeItemDropDefinition? Item, NativeMonsterItemSelectionSource Source,
    NativeRandomOptionSelection? RandomOption, uint? PoolDraw, uint PoolTotalWeight);

/// <summary>PVF-owned item-grade lists and clear-card weighted pools. Lazy
/// construction avoids scanning every prototype on a login-only request.</summary>
internal sealed class NativeItemDropCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeItemDropCatalog> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly Lazy<IReadOnlyDictionary<int, NativeItemDropDefinition>> _definitions;
    private readonly Lazy<IReadOnlyDictionary<int, NativeItemDropDefinition[]>> _grades;
    private readonly NativeClearRewardRules _rules;
    private readonly ConcurrentDictionary<(int Type, int Rarity, int Level), NativeItemDropPool> _clearPools = new();
    private readonly ConcurrentDictionary<(int Type, int Rarity, int Level, byte Lower, byte Upper), NativeItemDropPool> _monsterPools = new();
    private readonly ConcurrentDictionary<(int Type, int Rarity, int Level, byte Lower, byte Upper, int Difficulty, int DungeonType), NativeItemDropPool> _specialMonsterPools = new();
    internal IReadOnlyDictionary<int, NativeItemDropDefinition> Definitions => _definitions.Value;
    internal static NativeItemDropCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));

    private NativeItemDropCatalog(NativePvfArchive archive)
    {
        _archive = archive; _rules = NativeClearRewardRules.Load(archive);
        _definitions = new(ReadDefinitions);
        _grades = new(() => Definitions.Values.GroupBy(item => item.Grade)
            .ToDictionary(group => group.Key, group => group.OrderBy(item => item.Id).ToArray()));
    }

    internal NativeItemDropPool ClearPool(int dropType, int rarity, int level)
    {
        if (dropType is < 1 or > 4 || rarity is < 0 or > 5 || level is < 0 or > 200)
            throw new ArgumentOutOfRangeException(nameof(level), "原生掉落池类型、稀有度或等级越界。");
        return _clearPools.GetOrAdd((dropType, rarity, level), BuildClearPool);
    }

    internal NativeItemDropPool MonsterPool(NativeMonsterDropTable rules, int dropType, int rarity, int level)
        => MonsterPool(rules.ItemReferenceRanges, dropType, rarity, level);

    internal NativeItemDropPool MonsterPool(NativeHellDropTable rules, int dropType, int rarity, int level)
        => MonsterPool(rules.ItemReferenceRanges, dropType, rarity, level);

    /// <summary>Pure CItemGenRateTable::chooseItem order for ordinary monster/hell pools.</summary>
    internal NativeMonsterItemSelection SelectMonsterItem(NativeMonsterDropTable rules,
        int dropType, int rarity, int level, NativeRandomOptionDraws? randomOptionDraws,
        uint? ordinaryPoolDraw)
        => SelectMonsterItem(rules.ItemReferenceRanges, dropType, rarity, level,
            randomOptionDraws, ordinaryPoolDraw);

    internal NativeMonsterItemSelection SelectMonsterItem(NativeHellDropTable rules,
        int dropType, int rarity, int level, NativeRandomOptionDraws? randomOptionDraws,
        uint? ordinaryPoolDraw)
        => SelectMonsterItem(rules.ItemReferenceRanges, dropType, rarity, level,
            randomOptionDraws, ordinaryPoolDraw);

    private NativeMonsterItemSelection SelectMonsterItem(
        IReadOnlyDictionary<int, (byte Lower, byte Upper)> ranges,
        int dropType, int rarity, int level, NativeRandomOptionDraws? randomOptionDraws,
        uint? ordinaryPoolDraw)
    {
        if (dropType is < 1 or > 4 || rarity is < 0 or > 5 || level is < 0 or > 200
            || !ranges.ContainsKey(level))
            throw new ArgumentOutOfRangeException(nameof(level), "原生怪物掉落选择上下文无效。");

        int effectiveRarity = rarity;
        NativeRandomOptionSelection? randomOption = null;
        if (dropType == 2)
        {
            randomOption = NativeRandomOptionCatalog.For(_archive).ChooseItem(
                rarity, level, randomOptionDraws ?? new NativeRandomOptionDraws());
            effectiveRarity = randomOption.Rarity;
            if (randomOption.ItemId is { } randomItemId)
            {
                if (!Definitions.TryGetValue(randomItemId, out var randomItem))
                    throw new InvalidDataException($"85A random-option selector returned unknown equipment {randomItemId}.");
                return new(rarity, effectiveRarity, randomItem,
                    NativeMonsterItemSelectionSource.RandomOption, randomOption, null, 0);
            }
        }

        var pool = MonsterPool(ranges, dropType, effectiveRarity, level);
        if (pool.Rows.Count == 0)
        {
            if (ordinaryPoolDraw is not null)
                throw new InvalidDataException("Empty native monster item pool must not consume its item-selection stream.");
            return new(rarity, effectiveRarity, null, NativeMonsterItemSelectionSource.None,
                randomOption, null, 0);
        }
        if (ordinaryPoolDraw is null)
            throw new InvalidOperationException("Native ordinary item-pool stream value is required for a populated pool.");
        var selected = pool.AtInclusiveDraw(ordinaryPoolDraw.Value);
        return new(rarity, effectiveRarity, selected, NativeMonsterItemSelectionSource.WeightedPool,
            randomOption, ordinaryPoolDraw, pool.TotalWeight);
    }

    internal NativeItemDropPool MonsterPool(IReadOnlyDictionary<int, (byte Lower, byte Upper)> ranges,
        int dropType, int rarity, int level)
    {
        if (dropType is < 1 or > 4 || rarity is < 0 or > 5 || level is < 0 or > 200
            || !ranges.TryGetValue(level, out var range))
            throw new ArgumentOutOfRangeException(nameof(level), "原生怪物掉落池类型、稀有度或等级越界。");
        if (level == 0) return new([]);
        return _monsterPools.GetOrAdd((dropType, rarity, level, range.Lower, range.Upper), BuildMonsterPool);
    }

    private NativeItemDropPool BuildMonsterPool((int Type, int Rarity, int Level, byte Lower, byte Upper) key)
    {
        var rows = new List<NativeWeightedDrop>(); uint cumulative = 0;
        int first = key.Level - key.Lower;
        int lastExclusive = Math.Min(201, key.Level + key.Upper);
        if (first < 0) throw new InvalidDataException("PVF 怪物掉落等级范围低于原生等级表下界。");
        for (int grade = first; grade < lastExclusive; grade++)
        {
            if (!_grades.Value.TryGetValue(grade, out var items)) continue;
            foreach (var item in items)
            {
                if (item.CreationRate == 0 || item.Rarity != key.Rarity || !item.MatchesDropType(key.Type)
                    || item.SpecialMonsterDrop) continue;
                if (item.CreationRate < 0) throw new InvalidDataException($"掉落物品 {item.Id} 的生成权重为负数。");
                cumulative = checked(cumulative + (uint)item.CreationRate);
                rows.Add(new(item, cumulative));
            }
        }
        return new(rows.ToArray());
    }

    internal NativeItemDropPool SpecialMonsterPool(NativeMonsterDropTable rules, int dropType, int rarity,
        int level, int difficulty, int dungeonType)
    {
        if (dropType is < 1 or > 4 || rarity is < 0 or > 5 || level is < 0 or > 200
            || difficulty is < 0 or > 4 || dungeonType is < 0 or > 2
            || !rules.ItemReferenceRanges.TryGetValue(level, out var range))
            throw new ArgumentOutOfRangeException(nameof(level), "原生特殊怪物掉落池索引越界。");
        if (level == 0) return new([]);
        return _specialMonsterPools.GetOrAdd((dropType, rarity, level, range.Lower, range.Upper,
            difficulty, dungeonType), BuildSpecialMonsterPool);
    }

    private NativeItemDropPool BuildSpecialMonsterPool(
        (int Type, int Rarity, int Level, byte Lower, byte Upper, int Difficulty, int DungeonType) key)
    {
        var rows = new List<NativeWeightedDrop>(); uint cumulative = 0;
        int first = key.Level - key.Lower;
        int lastExclusive = Math.Min(201, key.Level + key.Upper);
        if (first < 0) throw new InvalidDataException("PVF 特殊怪物掉落等级范围低于原生等级表下界。");
        byte difficultyFlag = checked((byte)(1 << key.Difficulty));
        byte dungeonTypeFlag = checked((byte)(1 << key.DungeonType));
        for (int grade = first; grade < lastExclusive; grade++)
        {
            if (!_grades.Value.TryGetValue(grade, out var items)) continue;
            foreach (var item in items)
            {
                if (item.CreationRate == 0 || item.Rarity != key.Rarity || !item.MatchesDropType(key.Type)
                    || !item.SpecialMonsterDrop || (item.SpecialDropDifficultyMask & difficultyFlag) == 0
                    || (item.SpecialDropDungeonTypeMask & dungeonTypeFlag) == 0) continue;
                if (item.CreationRate < 0) throw new InvalidDataException($"特殊掉落物品 {item.Id} 的生成权重为负数。");
                cumulative = checked(cumulative + (uint)item.CreationRate);
                rows.Add(new(item, cumulative));
            }
        }
        return new(rows.ToArray());
    }

    private NativeItemDropPool BuildClearPool((int Type, int Rarity, int Level) key)
    {
        var rows = new List<NativeWeightedDrop>(); uint cumulative = 0;
        // The native generator's level-zero table is left empty.
        if (key.Level == 0) return new(rows);
        var range = _rules.ItemLevelRanges[key.Level];
        int first = key.Level - range.Lower, lastExclusive = Math.Min(201, key.Level + range.Upper);
        if (first < 0) throw new InvalidDataException("PVF 掉落等级范围低于原生等级表下界。");
        for (int grade = first; grade < lastExclusive; grade++)
        {
            if (!_grades.Value.TryGetValue(grade, out var items)) continue;
            foreach (var item in items)
            {
                if (item.CreationRate == 0 || item.Rarity != key.Rarity || !item.MatchesDropType(key.Type)
                    || item.SpecialMonsterDrop || item.RandomOption) continue;
                if (item.CreationRate < 0) throw new InvalidDataException($"掉落物品 {item.Id} 的生成权重为负数。");
                cumulative = checked(cumulative + (uint)item.CreationRate);
                rows.Add(new(item, cumulative));
            }
        }
        // CClearReward disables its random-option handle before selection.
        // choose_item returns immediately, so it does not mutate rarity here.
        return new(rows.ToArray());
    }

    private IReadOnlyDictionary<int, NativeItemDropDefinition> ReadDefinitions()
    {
        var items = new Dictionary<int, NativeItemDropDefinition>();
        foreach (string directory in new[] { "equipment", "stackable" })
        {
            bool stackable = directory == "stackable";
            foreach (var (id, relative) in NativeCharacterInitialData.Index(_archive, directory + "/" + directory + ".lst"))
            {
                string resource = directory + "/" + relative;
                var item = ReadDefinition(id, resource, stackable, _archive.Tokens(resource));
                // CItemList imports equipment first and ignores a duplicate
                // insert from a later category. Keep that authoritative order.
                items.TryAdd(id, item);
            }
        }
        return items;
    }

    internal static string TypeAt(IReadOnlyList<ScriptToken> tokens, int tag, string resource)
    {
        if (tag + 1 >= tokens.Count || tokens[tag + 1].Type != 7 || tokens[tag + 1].Text is not { } type)
            throw new InvalidDataException($"物品类型截断：{resource}");
        return type;
    }

    internal static IEnumerable<int> RootTags(IReadOnlyList<ScriptToken> tokens)
    {
        var closedTags = tokens.Where(token => token.Type == 5 && token.Text?.StartsWith("[/", StringComparison.Ordinal) == true)
            .Select(token => "[" + token.Text![2..]).ToHashSet(StringComparer.Ordinal);
        var blocks = new Stack<string>();
        for (int at = 0; at < tokens.Count; at++)
        {
            var tag = tokens[at]; if (tag.Type != 5 || tag.Text == null) continue;
            if (tag.Text.StartsWith("[/", StringComparison.Ordinal))
            {
                string opening = "[" + tag.Text[2..];
                if (blocks.Count != 0 && blocks.Peek() == opening) blocks.Pop();
                continue;
            }
            if (blocks.Count == 0) yield return at;
            if (closedTags.Contains(tag.Text) && tag.Text is not ("[grade]" or "[creation rate]" or "[rarity]"
                or "[random option]" or "[special monster drop]" or "[equipment type]" or "[stackable type]"))
                blocks.Push(tag.Text);
        }
    }

    private static NativeItemDropDefinition ReadDefinition(int id, string resource, bool stackable, IReadOnlyList<ScriptToken> tokens)
    {
        // STItemScript::Clear: grade1, creation_rate0, rarity0. These are
        // parser defaults, not a substitute item or an invented drop entry.
        int grade = 1, rate = 0, rarity = 0; bool random = false, special = false, rateDeclared = false;
        byte specialDifficultyMask = 0, specialDungeonTypeMask = 0; string type = "";
        int Int(int at) => at < tokens.Count ? tokens[at].ScanInt(resource)
            : throw new InvalidDataException($"掉落物品整数记录截断：{resource}");
        foreach (int at in RootTags(tokens))
        {
            switch (tokens[at].Text)
            {
                case "[grade]": grade = Int(at + 1); break;
                case "[creation rate]": rate = Int(at + 1); rateDeclared = true; break;
                case "[rarity]": rarity = Int(at + 1); break;
                case "[random option]": random = !stackable; break;
                case "[special monster drop]": special = Int(at + 1) != 0; break;
                case "[difficulty for extra drop]":
                    specialDifficultyMask = ReadFlags(at, "[/difficulty for extra drop]",
                        new Dictionary<string, byte>(StringComparer.Ordinal)
                        {
                            ["[easy]"] = 1 << 0, ["[medium]"] = 1 << 1, ["[hard]"] = 1 << 2,
                            ["[ultimate]"] = 1 << 3, ["[hero]"] = 1 << 4, ["[all]"] = 0x1f
                        });
                    break;
                case "[dungeon type for extra drop]":
                    specialDungeonTypeMask = ReadFlags(at, "[/dungeon type for extra drop]",
                        new Dictionary<string, byte>(StringComparer.Ordinal)
                        {
                            ["[normal]"] = 1 << 0, ["[ancient]"] = 1 << 1, ["[dimension]"] = 1 << 2,
                            ["[all]"] = 0x07
                        });
                    break;
                case "[equipment type]" when !stackable:
                case "[stackable type]" when stackable:
                    type = TypeAt(tokens, at, resource); break;
            }
        }
        if (rate != 0 && string.IsNullOrEmpty(type)) throw new InvalidDataException($"有生成权重的物品缺少类型：{resource}");

        byte ReadFlags(int tagAt, string closing, IReadOnlyDictionary<string, byte> flags)
        {
            int end = tagAt + 1; byte mask = 0;
            for (; end < tokens.Count && !(tokens[end].Type == 5 && tokens[end].Text == closing); end++)
            {
                var value = tokens[end];
                if (value.Type != 7 || value.Text == null || !flags.TryGetValue(value.Text, out byte bit))
                    throw new InvalidDataException($"特殊怪物掉落筛选值无效：{resource} {tokens[tagAt].Text}");
                mask |= bit;
            }
            if (end >= tokens.Count) throw new InvalidDataException($"特殊怪物掉落筛选未闭合：{resource} {tokens[tagAt].Text}");
            return mask;
        }

        return new(id, resource, stackable, type, grade, rate, rarity, random, special)
        {
            CreationRateDeclared = rateDeclared,
            SpecialDropDifficultyMask = specialDifficultyMask,
            SpecialDropDungeonTypeMask = specialDungeonTypeMask
        };
    }
}
