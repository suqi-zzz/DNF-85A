using System.Runtime.CompilerServices;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal readonly record struct NativeRandomOptionChanceKey(byte Rarity, byte Level);
internal readonly record struct NativeRandomOptionItemKey(byte Rarity, byte Level, ushort ItemGroup);

internal sealed record NativeRandomOptionChance(int Percent, int Remain)
{
    internal uint DrawLimit => checked((uint)checked(Percent + Remain));
}

internal sealed record NativeRandomOptionLevelLimit(int Current, int Next)
{
    internal uint DrawLimit => checked((uint)checked(Current + Next));
}

internal sealed record NativeRandomOptionPartField(int ItemGroup, uint CumulativeWeight);

internal sealed class NativeRandomOptionPartTable(IReadOnlyList<NativeRandomOptionPartField> fields, uint totalWeight)
{
    internal IReadOnlyList<NativeRandomOptionPartField> Fields { get; } = fields;
    internal uint TotalWeight { get; } = totalWeight;

    internal int Select(uint draw)
    {
        if (draw > TotalWeight) throw new ArgumentOutOfRangeException(nameof(draw));
        foreach (var field in Fields)
            if (field.CumulativeWeight > draw) return field.ItemGroup;
        return 0;
    }
}

internal sealed class NativeRandomOptionBaseSelection(IReadOnlyList<uint> cumulativeWeights, uint totalWeight)
{
    internal IReadOnlyList<uint> CumulativeWeights { get; } = cumulativeWeights;
    internal uint TotalWeight { get; } = totalWeight;

    internal int Select(uint draw)
    {
        if (draw > TotalWeight) throw new ArgumentOutOfRangeException(nameof(draw));
        for (int index = 0; index < CumulativeWeights.Count; index++)
            if (CumulativeWeights[index] > draw) return index;
        return 0;
    }
}

internal sealed class NativeRandomOptionBaseItemPool(SortedDictionary<int, int> itemsByGrade)
{
    private readonly int[] _items = itemsByGrade.Values.ToArray();
    internal int Count => _items.Length;
    internal IReadOnlyList<int> ItemIds => _items;

    internal int? Select(int ordinal)
    {
        if (_items.Length == 0) return null;
        if (ordinal < 0) return _items[0];
        return _items[Math.Min(ordinal, _items.Length - 1)];
    }
}

internal enum NativeRandomOptionStream
{
    Application,
    LevelLimit,
    PartType,
    BaseOrdinal
}

internal sealed record NativeRandomOptionDraws(
    uint? Application = null,
    uint? LevelLimit = null,
    uint? PartType = null,
    uint? BaseOrdinal = null);

internal enum NativeRandomOptionOutcome
{
    Disabled,
    LowLevelRarityDowngrade,
    NoApplicationRule,
    ApplicationRejected,
    BaseItemPoolMissing,
    Selected
}

internal sealed record NativeRandomOptionSelection(
    int? ItemId,
    int OriginalRarity,
    int Rarity,
    int InputLevel,
    int NormalizedLevel,
    int? SelectedLevel,
    int? ItemGroup,
    int? BaseOrdinal,
    bool ApplicationPassed,
    NativeRandomOptionOutcome Outcome,
    IReadOnlyList<NativeRandomOptionStream> ConsumedStreams);

/// <summary>
/// Generation-scoped reader for the native 85A random-option selection tables.
/// This implements choose_item's selection stages only; option-property rolls
/// and item materialization remain separate owners.
/// </summary>
internal sealed class NativeRandomOptionCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeRandomOptionCatalog> Catalogs = new();
    private static readonly string[] RandomOptionFiles =
    [
        "Etc/RandomOption/OptionGrouping.etc",
        "Etc/RandomOption/OptionGroupSelection.etc",
        "Etc/RandomOption/OptionNumbering.etc",
        "Etc/RandomOption/OptionQuantity.etc",
        "Etc/RandomOption/PartSelection.etc",
        "Etc/RandomOption/RandomizedOptionOverall1.etc",
        "Etc/RandomOption/RandomizedOptionOverall2.etc"
    ];

    private readonly NativePvfArchive _archive;
    private readonly Lazy<NativeRandomOptionData> _data;

    internal static NativeRandomOptionCatalog For(NativePvfArchive archive)
        => Catalogs.GetValue(archive, value => new NativeRandomOptionCatalog(value));

    internal IReadOnlyDictionary<string, int> ItemGroupNames => _data.Value.ItemGroupNames;
    internal IReadOnlyDictionary<NativeRandomOptionChanceKey, NativeRandomOptionChance> Applications
        => _data.Value.Applications;
    internal IReadOnlyDictionary<NativeRandomOptionChanceKey, NativeRandomOptionLevelLimit> LevelLimits
        => _data.Value.LevelLimits;
    internal IReadOnlyDictionary<int, NativeRandomOptionPartTable> PartSelections => _data.Value.PartSelections;
    internal IReadOnlyDictionary<NativeRandomOptionChanceKey, NativeRandomOptionBaseSelection> BaseSelections
        => _data.Value.BaseSelections;
    internal IReadOnlyDictionary<NativeRandomOptionItemKey, NativeRandomOptionBaseItemPool> BaseItems
        => _data.Value.BaseItems;
    internal IReadOnlyList<string> LoadedFiles => _data.Value.LoadedFiles;
    internal static IReadOnlyList<string> RuleFiles => RandomOptionFiles;

    private NativeRandomOptionCatalog(NativePvfArchive archive)
    {
        _archive = archive;
        _data = new Lazy<NativeRandomOptionData>(Load, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    internal NativeRandomOptionSelection ChooseItem(int rarity, int usableLevel,
        NativeRandomOptionDraws draws, bool disableDrop = false)
    {
        ArgumentNullException.ThrowIfNull(draws);
        if (rarity is < 0 or > 5) throw new ArgumentOutOfRangeException(nameof(rarity));
        if (usableLevel is < 0 or > 200) throw new ArgumentOutOfRangeException(nameof(usableLevel));

        var consumed = new List<NativeRandomOptionStream>(4);
        NativeRandomOptionSelection Result(int? itemId, int resultRarity, int normalizedLevel,
            int? selectedLevel, int? itemGroup, int? baseOrdinal, bool applicationPassed,
            NativeRandomOptionOutcome outcome)
            => new(itemId, rarity, resultRarity, usableLevel, normalizedLevel, selectedLevel,
                itemGroup, baseOrdinal, applicationPassed, outcome, consumed.ToArray());

        // The native handler tests disable_drop_ before level normalization.
        if (disableDrop)
            return Result(null, rarity, usableLevel, null, null, null, false, NativeRandomOptionOutcome.Disabled);

        int normalizedLevel = NormalizeUsableLevel(usableLevel);
        if (normalizedLevel <= 9 && rarity == 2)
            return Result(null, 0, normalizedLevel, null, null, null, false,
                NativeRandomOptionOutcome.LowLevelRarityDowngrade);

        var data = _data.Value;
        var key = new NativeRandomOptionChanceKey(checked((byte)rarity), unchecked((byte)normalizedLevel));
        if (!data.Applications.TryGetValue(key, out var application))
            return Result(null, rarity, normalizedLevel, null, null, null, false,
                NativeRandomOptionOutcome.NoApplicationRule);

        uint applicationDraw = RequireDraw(draws.Application, application.DrawLimit,
            NativeRandomOptionStream.Application);
        consumed.Add(NativeRandomOptionStream.Application);
        if (application.Remain >= applicationDraw)
            return Result(null, rarity, normalizedLevel, null, null, null, false,
                NativeRandomOptionOutcome.ApplicationRejected);

        int selectedLevel = normalizedLevel;
        if (data.LevelLimits.TryGetValue(key, out var levelLimit))
        {
            uint levelDraw = RequireDraw(draws.LevelLimit, levelLimit.DrawLimit,
                NativeRandomOptionStream.LevelLimit);
            consumed.Add(NativeRandomOptionStream.LevelLimit);
            selectedLevel = SelectLevelLimit(normalizedLevel, levelLimit, levelDraw);
        }

        int itemGroup = 0;
        if (data.PartSelections.TryGetValue(selectedLevel, out var partSelection))
        {
            uint partDraw = RequireDraw(draws.PartType, partSelection.TotalWeight,
                NativeRandomOptionStream.PartType);
            consumed.Add(NativeRandomOptionStream.PartType);
            itemGroup = partSelection.Select(partDraw);
        }

        int baseOrdinal = 0;
        var baseSelectionKey = new NativeRandomOptionChanceKey(checked((byte)rarity), unchecked((byte)selectedLevel));
        if (data.BaseSelections.TryGetValue(baseSelectionKey, out var baseSelection))
        {
            uint baseDraw = RequireDraw(draws.BaseOrdinal, baseSelection.TotalWeight,
                NativeRandomOptionStream.BaseOrdinal);
            consumed.Add(NativeRandomOptionStream.BaseOrdinal);
            baseOrdinal = baseSelection.Select(baseDraw);
        }

        var baseItemKey = new NativeRandomOptionItemKey(checked((byte)rarity),
            unchecked((byte)selectedLevel), unchecked((ushort)itemGroup));
        if (!data.BaseItems.TryGetValue(baseItemKey, out var pool) || pool.Count == 0)
            return Result(null, 0, normalizedLevel, selectedLevel, itemGroup, baseOrdinal, true,
                NativeRandomOptionOutcome.BaseItemPoolMissing);

        var selectedItem = ResolveBaseItemPool(pool.ItemIds, baseOrdinal, rarity);
        return Result(selectedItem.ItemId, selectedItem.Rarity, normalizedLevel, selectedLevel, itemGroup,
            baseOrdinal, true, NativeRandomOptionOutcome.Selected);
    }

    internal NativeRandomOptionSelection ChooseItem(int rarity, int usableLevel,
        NativeMonsterGeneratorRandom random, bool disableDrop = false)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (disableDrop) return ChooseItem(rarity, usableLevel, new NativeRandomOptionDraws(), true);
        if (rarity is < 0 or > 5 || usableLevel is < 0 or > 200)
            throw new ArgumentOutOfRangeException(nameof(usableLevel));
        int level = NormalizeUsableLevel(usableLevel);
        if (level <= 9 && rarity == 2)
            return ChooseItem(rarity, usableLevel, new NativeRandomOptionDraws());

        var data = _data.Value;
        var key = new NativeRandomOptionChanceKey(checked((byte)rarity), unchecked((byte)level));
        if (!data.Applications.TryGetValue(key, out var application))
            return ChooseItem(rarity, usableLevel, new NativeRandomOptionDraws());

        uint applicationDraw = random.Draw(0, application.DrawLimit);
        var draws = new NativeRandomOptionDraws(Application: applicationDraw);
        if (application.Remain >= applicationDraw)
            return ChooseItem(rarity, usableLevel, draws);

        int selectedLevel = level;
        if (data.LevelLimits.TryGetValue(key, out var levelLimit))
        {
            uint levelDraw = random.Draw(1, levelLimit.DrawLimit);
            selectedLevel = SelectLevelLimit(level, levelLimit, levelDraw);
            draws = draws with { LevelLimit = levelDraw };
        }

        if (data.PartSelections.TryGetValue(selectedLevel, out var part)
            && draws.PartType == null)
            draws = draws with { PartType = random.Draw(2, part.TotalWeight) };
        var baseKey = new NativeRandomOptionChanceKey(checked((byte)rarity), unchecked((byte)selectedLevel));
        if (data.BaseSelections.TryGetValue(baseKey, out var selection)
            && draws.BaseOrdinal == null)
            draws = draws with { BaseOrdinal = random.Draw(3, selection.TotalWeight) };
        return ChooseItem(rarity, usableLevel, draws);
    }

    internal static int NormalizeUsableLevel(int usableLevel)
    {
        if (usableLevel <= 9) return usableLevel;
        return usableLevel > 79 ? 80 : usableLevel - usableLevel % 10;
    }

    internal static int SelectLevelLimit(int usableLevel, NativeRandomOptionLevelLimit value, uint draw)
    {
        if (draw > value.DrawLimit) throw new ArgumentOutOfRangeException(nameof(draw));
        if (value.Current >= (long)draw) return usableLevel;
        return usableLevel == 1 ? 5 : checked(usableLevel + 5);
    }

    // Shared by ChooseItem and the offline edge-case test. Native selection
    // uses an empty result as -1 and clamps an oversized ordinal to the last
    // grade-ordered item.
    internal static (int? ItemId, int Rarity) ResolveBaseItemPool(
        IReadOnlyList<int> itemIdsByGrade, int ordinal, int rarity)
    {
        ArgumentNullException.ThrowIfNull(itemIdsByGrade);
        if (itemIdsByGrade.Count == 0) return (null, 0);
        if (ordinal < 0) return (itemIdsByGrade[0], rarity);
        return (itemIdsByGrade[Math.Min(ordinal, itemIdsByGrade.Count - 1)], rarity);
    }

    private NativeRandomOptionData Load()
    {
        var itemGroupNames = ReadItemGroupNames();
        var applications = new Dictionary<NativeRandomOptionChanceKey, NativeRandomOptionChance>();
        var levelLimits = new Dictionary<NativeRandomOptionChanceKey, NativeRandomOptionLevelLimit>();
        var partBuilders = new Dictionary<int, List<NativeRandomOptionPartField>>();
        var partTotals = new Dictionary<int, uint>();
        var baseSelections = new Dictionary<NativeRandomOptionChanceKey, NativeRandomOptionBaseSelection>();
        var loadedFiles = new List<string>(RandomOptionFiles.Length);

        foreach (string path in RandomOptionFiles)
        {
            var tokens = _archive.Tokens(path);
            ReadSelectionTables(path, tokens, itemGroupNames, applications, levelLimits,
                partBuilders, partTotals, baseSelections);
            loadedFiles.Add(path);
        }

        var partSelections = partBuilders.ToDictionary(pair => pair.Key,
            pair => new NativeRandomOptionPartTable(pair.Value.ToArray(), partTotals[pair.Key]));
        var baseItems = ReadBaseItems(itemGroupNames);
        return new NativeRandomOptionData(itemGroupNames, applications, levelLimits,
            partSelections, baseSelections, baseItems, loadedFiles.ToArray());
    }

    private IReadOnlyDictionary<string, int> ReadItemGroupNames()
    {
        const string path = "Etc/ItemGroupName.tbl";
        var tokens = _archive.Tokens(path);
        if ((tokens.Count & 1) != 0)
            throw new InvalidDataException("85A ItemGroupName.tbl contains an incomplete row.");

        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int at = 0; at < tokens.Count; at += 2)
        {
            if (tokens[at].Type != 2 || tokens[at + 1].Type != 7 || string.IsNullOrEmpty(tokens[at + 1].Text))
                throw new InvalidDataException($"85A ItemGroupName.tbl row is invalid at token {at}.");
            // std::map::insert retains the first duplicate name.
            names.TryAdd(tokens[at + 1].Text!, tokens[at].Integer);
        }
        if (names.Count == 0) throw new InvalidDataException("85A ItemGroupName.tbl is empty.");
        return names;
    }

    private static void ReadSelectionTables(string path, IReadOnlyList<ScriptToken> tokens,
        IReadOnlyDictionary<string, int> itemGroupNames,
        Dictionary<NativeRandomOptionChanceKey, NativeRandomOptionChance> applications,
        Dictionary<NativeRandomOptionChanceKey, NativeRandomOptionLevelLimit> levelLimits,
        Dictionary<int, List<NativeRandomOptionPartField>> partBuilders,
        Dictionary<int, uint> partTotals,
        Dictionary<NativeRandomOptionChanceKey, NativeRandomOptionBaseSelection> baseSelections)
    {
        for (int tagAt = 0; tagAt < tokens.Count;)
        {
            if (tokens[tagAt].Type != 5)
            {
                tagAt++;
                continue;
            }

            string tag = tokens[tagAt].Text ?? string.Empty;
            int end = tagAt + 1;
            while (end < tokens.Count && tokens[end].Type != 5) end++;
            switch (tag)
            {
                case "[random application]":
                    ReadPairs(path, tokens, tagAt + 1, end, 4, row =>
                    {
                        var key = new NativeRandomOptionChanceKey(unchecked((byte)row[0]), unchecked((byte)row[1]));
                        var value = new NativeRandomOptionChance(row[2], row[3]);
                        if (value.Percent < 0 || value.Remain < 0) throw InvalidRow(path, tag, tagAt);
                        _ = value.DrawLimit;
                        if (!applications.TryAdd(key, value)) throw Duplicate(path, tag, key);
                    });
                    break;
                case "[level limit]":
                    ReadPairs(path, tokens, tagAt + 1, end, 4, row =>
                    {
                        var key = new NativeRandomOptionChanceKey(unchecked((byte)row[0]), unchecked((byte)row[1]));
                        var value = new NativeRandomOptionLevelLimit(row[2], row[3]);
                        if (value.Current < 0 || value.Next < 0) throw InvalidRow(path, tag, tagAt);
                        _ = value.DrawLimit;
                        if (!levelLimits.TryAdd(key, value)) throw Duplicate(path, tag, key);
                    });
                    break;
                case "[part type]":
                    ReadPartTypes(path, tokens, tagAt + 1, end, itemGroupNames,
                        partBuilders, partTotals, tagAt);
                    break;
                case "[base item]":
                    ReadBaseSelections(path, tokens, tagAt + 1, end, baseSelections, tagAt);
                    break;
            }
            tagAt = end;
        }
    }

    private static void ReadPairs(string path, IReadOnlyList<ScriptToken> tokens, int begin, int end,
        int width, Action<int[]> add)
    {
        for (int at = begin; at < end;)
        {
            if (end - at < width) throw InvalidRow(path, tokens[at - 1].Text ?? "selection", at);
            var row = new int[width];
            for (int field = 0; field < width; field++)
            {
                if (tokens[at + field].Type != 2) throw InvalidRow(path, tokens[at - 1].Text ?? "selection", at + field);
                row[field] = tokens[at + field].Integer;
            }
            add(row);
            at += width;
        }
    }

    private static void ReadPartTypes(string path, IReadOnlyList<ScriptToken> tokens, int begin, int end,
        IReadOnlyDictionary<string, int> itemGroupNames,
        Dictionary<int, List<NativeRandomOptionPartField>> partBuilders,
        Dictionary<int, uint> partTotals, int tagAt)
    {
        int at = begin;
        while (at < end)
        {
            if (end - at < 3 || tokens[at].Type != 2 || tokens[at + 1].Type != 7 || tokens[at + 2].Type != 2)
                throw InvalidRow(path, "[part type]", at);
            int partLevel = tokens[at].Integer;
            string groupName = tokens[at + 1].Text ?? throw InvalidRow(path, "[part type]", at + 1);
            int weight = tokens[at + 2].Integer;
            if (weight < 0 || !itemGroupNames.TryGetValue(groupName, out int itemGroup))
                throw InvalidRow(path, "[part type]", at);
            uint previous = partTotals.GetValueOrDefault(partLevel);
            uint total = checked(previous + (uint)weight);
            // PartSelectonValue stores the cumulative total as a signed int.
            if (total > int.MaxValue) throw InvalidRow(path, "[part type]", at);
            if (!partBuilders.TryGetValue(partLevel, out var fields))
                partBuilders.Add(partLevel, fields = []);
            fields.Add(new NativeRandomOptionPartField(itemGroup, total));
            partTotals[partLevel] = total;
            at += 3;
        }
        _ = tagAt;
    }

    private static void ReadBaseSelections(string path, IReadOnlyList<ScriptToken> tokens, int begin, int end,
        Dictionary<NativeRandomOptionChanceKey, NativeRandomOptionBaseSelection> baseSelections, int tagAt)
    {
        int at = begin;
        while (at < end)
        {
            if (end - at < 3 || tokens[at].Type != 2 || tokens[at + 1].Type != 2 || tokens[at + 2].Type != 2)
                throw InvalidRow(path, "[base item]", at);
            int rarity = tokens[at++].Integer;
            int level = tokens[at++].Integer;
            int count = tokens[at++].Integer;
            if (count < 0 || count > end - at) throw InvalidRow(path, "[base item]", at - 1);
            uint total = 0;
            var weights = new uint[count];
            for (int index = 0; index < count; index++)
            {
                if (tokens[at].Type != 2 || tokens[at].Integer < 0) throw InvalidRow(path, "[base item]", at);
                total = checked(total + (uint)tokens[at++].Integer);
                weights[index] = total;
            }
            var key = new NativeRandomOptionChanceKey(unchecked((byte)rarity), unchecked((byte)level));
            if (!baseSelections.TryAdd(key, new NativeRandomOptionBaseSelection(weights, total)))
                throw Duplicate(path, "[base item]", key);
        }
        _ = tagAt;
    }

    private IReadOnlyDictionary<NativeRandomOptionItemKey, NativeRandomOptionBaseItemPool> ReadBaseItems(
        IReadOnlyDictionary<string, int> itemGroupNames)
    {
        var indices = NativeCharacterInitialData.Index(_archive, "equipment/equipment.lst");
        var builders = new Dictionary<NativeRandomOptionItemKey, SortedDictionary<int, int>>();
        // CItemList::insert_item encounters the equipment.lst sequence and
        // std::map::insert keeps the first item for a duplicate grade.
        foreach (var (id, relativePath) in indices)
        {
            string resource = "equipment/" + relativePath;
            var tokens = _archive.Tokens(resource);
            int grade = 1, rarity = 0, minimumLevel = 0, itemGroup = 0;
            bool randomOption = false;
            for (int at = 0; at < tokens.Count; at++)
            {
                var token = tokens[at];
                if (token.Type != 5 || token.Text == null) continue;
                switch (token.Text)
                {
                    case "[grade]": grade = ReadItemInteger(tokens, at, resource); break;
                    case "[rarity]": rarity = ReadItemInteger(tokens, at, resource); break;
                    case "[minimum level]": minimumLevel = ReadItemInteger(tokens, at, resource); break;
                    case "[item group name]":
                    {
                        if (at + 1 >= tokens.Count || tokens[at + 1].Type != 7
                            || tokens[at + 1].Text is not { } name
                            || !itemGroupNames.TryGetValue(name, out itemGroup))
                            throw new InvalidDataException($"85A item group is absent from ItemGroupName.tbl: {resource}");
                        break;
                    }
                    case "[random option]":
                        _ = ReadItemInteger(tokens, at, resource);
                        randomOption = true;
                        break;
                }
            }
            if (!randomOption) continue;

            var key = new NativeRandomOptionItemKey(unchecked((byte)rarity),
                unchecked((byte)minimumLevel), unchecked((ushort)itemGroup));
            if (!builders.TryGetValue(key, out var grades)) builders.Add(key, grades = []);
            grades.TryAdd(grade, id);
        }

        return builders.ToDictionary(pair => pair.Key,
            pair => new NativeRandomOptionBaseItemPool(pair.Value));
    }

    private static int ReadItemInteger(IReadOnlyList<ScriptToken> tokens, int tagAt, string resource)
    {
        if (tagAt + 1 >= tokens.Count || tokens[tagAt + 1].Type != 2)
            throw new InvalidDataException($"85A item selection field is invalid: {resource} @{tagAt}");
        return tokens[tagAt + 1].Integer;
    }

    private static uint RequireDraw(uint? draw, uint inclusiveLimit, NativeRandomOptionStream stream)
    {
        if (draw is null) throw new InvalidOperationException($"Native random-option stream value is required: {stream}.");
        if (draw.Value > inclusiveLimit)
            throw new ArgumentOutOfRangeException(nameof(draw), $"Native random-option draw exceeds inclusive limit for {stream}.");
        return draw.Value;
    }

    private static InvalidDataException InvalidRow(string path, string tag, int token)
        => new($"Invalid native random-option row {path} {tag} at token {token}.");

    private static InvalidDataException Duplicate(string path, string tag, object key)
        => new($"Duplicate native random-option row {path} {tag} key={key}.");

    private sealed record NativeRandomOptionData(
        IReadOnlyDictionary<string, int> ItemGroupNames,
        IReadOnlyDictionary<NativeRandomOptionChanceKey, NativeRandomOptionChance> Applications,
        IReadOnlyDictionary<NativeRandomOptionChanceKey, NativeRandomOptionLevelLimit> LevelLimits,
        IReadOnlyDictionary<int, NativeRandomOptionPartTable> PartSelections,
        IReadOnlyDictionary<NativeRandomOptionChanceKey, NativeRandomOptionBaseSelection> BaseSelections,
        IReadOnlyDictionary<NativeRandomOptionItemKey, NativeRandomOptionBaseItemPool> BaseItems,
        IReadOnlyList<string> LoadedFiles);
}
