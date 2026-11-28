using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeEquipmentUpgradeStep(int FailureProbability, int FailurePenalty,
    int FailureDecrease, int MaterialItemId, int MaterialCount);
internal sealed record NativeUpgradeProtectionRule(int MinimumLevel, int MaximumLevel, byte PenaltyProtection, byte Scope);
internal sealed class NativeEquipmentUpgradeRules
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeEquipmentUpgradeRules> Catalogs = new();
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeEquipmentUpgradeRules> AmplificationCatalogs = new();
    internal IReadOnlyList<NativeEquipmentUpgradeStep> Steps { get; }
    internal IReadOnlyDictionary<int, NativeUpgradeProtectionRule> ProtectionTickets { get; }
    internal IReadOnlyDictionary<int, float> CostWeights { get; }
    internal float[] EquipmentTypeWeights { get; }
    internal float[] CostRarityWeights { get; }
    internal int[] LevelCosts { get; }
    internal int[] MaxLevelByRarity { get; }
    internal int[] DestroyLevelByRarity { get; }
    internal int[] AdditionalResultCounts { get; }
    internal int[][] AdditionalResultItems { get; }
    internal float[] AdditionalGradeA { get; }
    internal float[] AdditionalGradeB { get; }
    internal int[] AdditionalGradeThreshold { get; }
    internal float[] FailedBonusWeights { get; }
    internal int[] RarityCorrectionGrades { get; }
    internal int FailedBonusItemId { get; }
    internal int FailedBonusCountConst { get; }
    internal int DisjointEquipLevelConst { get; }
    internal int CubeCreationConst { get; }
    internal float[] CubeCreationRates { get; }
    internal int[] MainCubeByElement { get; }
    private NativeEquipmentUpgradeRules(IReadOnlyList<NativeEquipmentUpgradeStep> steps,
        IReadOnlyDictionary<int, NativeUpgradeProtectionRule> protectionTickets,
        IReadOnlyDictionary<int, float> costWeights, float[] equipmentTypeWeights, float[] costRarityWeights,
        int[] levelCosts, int[] maxLevel, int[] destroyLevel, int[] additionalCounts, int[][] additionalItems,
        float[] gradeA, float[] gradeB, int[] gradeThreshold, float[] failedBonusWeights, int[] correctionGrades,
        int failedBonusItem, int failedBonusCount, int disjointLevelConst, int cubeCreationConst,
        float[] cubeCreationRates, int[] mainCubeByElement)
    {
        Steps = steps; ProtectionTickets = protectionTickets; CostWeights = costWeights; EquipmentTypeWeights = equipmentTypeWeights;
        CostRarityWeights = costRarityWeights; LevelCosts = levelCosts; MaxLevelByRarity = maxLevel;
        DestroyLevelByRarity = destroyLevel; AdditionalResultCounts = additionalCounts;
        AdditionalResultItems = additionalItems; AdditionalGradeA = gradeA; AdditionalGradeB = gradeB;
        AdditionalGradeThreshold = gradeThreshold; FailedBonusWeights = failedBonusWeights;
        RarityCorrectionGrades = correctionGrades; FailedBonusItemId = failedBonusItem;
        FailedBonusCountConst = failedBonusCount; DisjointEquipLevelConst = disjointLevelConst;
        CubeCreationConst = cubeCreationConst; CubeCreationRates = cubeCreationRates;
        MainCubeByElement = mainCubeByElement;

    }

    internal static NativeEquipmentUpgradeRules For(NativePvfArchive archive, bool amplified = false)
        => amplified
            ? AmplificationCatalogs.GetValue(archive, a => Read(a, true))
            : Catalogs.GetValue(archive, a => Read(a, false));

    internal int Cost(NativeItemDefinition item, int characterLevel, int upgrade)
    {
        int grade = item.UpgradeGradeAt(characterLevel);
        if (grade is < 0 or >= 100 || item.Rarity is < 0 or >= 6
            || item.EquipmentSlot is < 11 or > 22 || upgrade < 0)
            throw new InvalidDataException("普通强化装备等级、稀有度或槽位超出原生表范围。");
        double weighted = LevelCosts[grade] * (double)EquipmentTypeWeights[item.EquipmentSlot];
        int levelCost = CheckedNativeInt(Math.Floor(weighted + 0.5), "装备等级金币倍率");
        weighted = levelCost * (double)CostRarityWeights[item.Rarity];
        int rarityCost = CheckedNativeInt(Math.Floor(weighted + 0.5), "装备稀有度金币倍率");
        float weight = CostWeights.GetValueOrDefault(Math.Min(upgrade, 18), 1f);
        return CheckedNativeInt(Math.Truncate(weight * (float)rarityCost), "强化金币");
    }

    internal int EffectiveMaximum(int rarity)
    {
        if ((uint)rarity >= MaxLevelByRarity.Length) throw new InvalidDataException("装备稀有度超出强化表范围。");
        int configured = MaxLevelByRarity[rarity];
        return configured < 0 ? 31 : Math.Min(configured, 31);
    }

    internal int RequiredDestroyResultSlots(int rarity)
    {
        if ((uint)rarity >= AdditionalResultCounts.Length) throw new InvalidDataException("装备稀有度超出分解表范围。");
        // CItemUpgrade::_CheckCondition asks DisJoint for predicted row count,
        // then reserves one additional slot for its primary cube result.
        return 2 + (AdditionalResultCounts[rarity] != 0 ? 1 : 0);
    }

    internal int FailurePenalty(int upgrade, int rarity, NativeEquipmentUpgradeStep row)
    {
        if ((uint)rarity >= DestroyLevelByRarity.Length) throw new InvalidDataException("装备稀有度超出强化表范围。");
        int destroyAt = DestroyLevelByRarity[rarity];
        return destroyAt >= 0 && upgrade >= destroyAt ? 3 : row.FailurePenalty;
    }

    internal int PenaltyWithProtection(int upgrade, int rarity, NativeEquipmentUpgradeStep row,
        NativeUpgradeProtectionRule? protection)
    {
        if (protection == null) return FailurePenalty(upgrade, rarity, row);
        if (protection.PenaltyProtection == 0) return 1;
        return 2;
    }

    internal static int ProtectionDecrease(NativeUpgradeProtectionRule? protection, int normalDecrease)
    {
        if (protection == null) return normalDecrease;
        // The native policy byte is converted to signed char before penalty handling.
        sbyte forced = unchecked((sbyte)protection.PenaltyProtection);
        return forced < 0 ? int.MaxValue : forced > 0 ? forced : normalDecrease;
    }

    internal static bool ProtectionApplies(NativeUpgradeProtectionRule rule, byte mode)
        => mode <= 1 && (rule.Scope & 1) == 0 && ((rule.Scope & 6) == 0 || (rule.Scope & (2 << mode)) != 0);

    internal List<WorldItem> DisjointRewards(NativePvfArchive archive, NativeItemDefinition equipment,
        int equipmentGrade, int upgrade, Func<int, int> draw)
    {
        var output = DisassembleEquipment(archive, equipment, equipmentGrade, draw);
        AddFailureBonus(output, archive, equipment, equipmentGrade, upgrade);
        return output;
    }

    internal List<WorldItem> DisassembleEquipment(NativePvfArchive archive, NativeItemDefinition equipment,
        int equipmentGrade, Func<int, int> draw)
    {
        if (equipment.Rarity is < 0 or >= 6) throw new InvalidDataException("装备稀有度超出分解表范围。");
        var rules = NativeTownEconomyRules.For(archive);
        var output = new List<WorldItem>();
        int baseCube = MainCubeByElement[4];
        if (baseCube <= 0) throw new InvalidDataException("Etc/Disjoint.etc 缺少无属性分解产物。");
        int sell = CheckedNativeInt(Math.Truncate(equipment.SellPrice * 1.1), "强化失败装备回收价值");
        int ratedSell = rules.ApplySellRate(sell, equipment.RandomOption);
        int basePrice = checked(1000 * ratedSell / CubeCreationConst);
        int cubeCount = Math.Max(1, CheckedNativeInt(Math.Truncate(basePrice * (double)CubeCreationRates[equipment.Rarity] / 1000d),
            "强化失败小晶块数量"));
        output.Add(new WorldItem("main", 0, baseCube, cubeCount, 0, true,
            NativeItemCatalog.For(archive).Get(baseCube).StackLimit));

        int extras = AdditionalResultCounts[equipment.Rarity];
        if (extras > 0)
        {
            int[] choices = AdditionalResultItems[equipment.Rarity];
            if (choices.Length == 0) throw new InvalidDataException("Etc/Disjoint.etc additional result has no item choices.");
            int choice = draw(checked(choices.Length * 1000)) / 1000;
            if ((uint)choice >= choices.Length) throw new InvalidDataException("分解材料抽取结果超出 PVF 列表。");
            int extraId = choices[choice];
            int threshold = checked(100 * AdditionalGradeThreshold[equipment.Rarity]);
            int gradeBase = equipmentGrade;
            int grade = draw(10000) >= threshold
                ? (int)(gradeBase / AdditionalGradeB[equipment.Rarity])
                : (int)(gradeBase / AdditionalGradeA[equipment.Rarity]);
            output.Add(new WorldItem("main", 0, extraId, Math.Max(1, grade), 0, true,
                NativeItemCatalog.For(archive).Get(extraId).StackLimit));
        }

        return output;
    }

    internal void AddFailureBonus(List<WorldItem> output, NativePvfArchive archive, NativeItemDefinition equipment,
        int equipmentGrade, int upgrade)
    {
        int correction = Math.Max(0, equipmentGrade - RarityCorrectionGrades[equipment.Rarity]);
        if (correction >= DisjointEquipLevelConst && upgrade > FailedBonusCountConst)
        {
            double delta = upgrade - (double)FailedBonusCountConst;
            int amount = CheckedNativeInt(Math.Truncate(delta * delta * (double)FailedBonusWeights[equipment.Rarity]),
                "强化失败奖励数量");
            if (amount > 0)
                output.Add(new WorldItem("main", 0, FailedBonusItemId, amount, 0, true,
                    NativeItemCatalog.For(archive).Get(FailedBonusItemId).StackLimit));
        }
    }

    private static NativeEquipmentUpgradeRules Read(NativePvfArchive archive, bool amplified)
    {
        string resource = amplified ? "etc/amplifyupgrade.etc" : "etc/upgrade.etc";
        string tableName = amplified ? "amplify" : "normal";
        var tables = new Dictionary<string, List<NativeEquipmentUpgradeStep>>(StringComparer.Ordinal);
        float[] typeWeights = Enumerable.Repeat(1f, 23).ToArray();
        float[] costRarity = Enumerable.Repeat(1f, 6).ToArray();
        var costs = Enumerable.Repeat(1, 100).ToArray();
        var max = Enumerable.Repeat(-1, 6).ToArray();
        var destroy = Enumerable.Repeat(-1, 6).ToArray();
        var costWeights = new Dictionary<int, float>();
        int notice = 0, disjointBonusItem = 0, disjointBonusCount = 0, disjointLevel = 0;
        int cubeConst = 0;
        var cubeRates = new float[6];
        var cubes = Enumerable.Repeat(-1, 5).ToArray();
        var additionalCounts = new int[6];
        var additionalItems = Enumerable.Range(0, 6).Select(_ => Array.Empty<int>()).ToArray();
        var gradeA = new float[6]; var gradeB = new float[6]; var gradeThreshold = new int[6];
        var failedWeights = new float[6]; var corrections = new int[6];
        void ReadUpgradeFile(string resource)
        {
            var tokens = archive.Tokens(resource);
            var seenTables = new HashSet<string>(StringComparer.Ordinal);
            for (int at = 0; at < tokens.Count; at++)
            {
                if (tokens[at].Type != 5) continue;
                string tag = tokens[at].Text!;
                int end = at + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
                var row = tokens.Skip(at + 1).Take(end - at - 1).ToArray();
                int ReadInt(int index, string field) => index < row.Length
                    ? row[index].ScanInt($"{resource} {field}")
                    : throw new InvalidDataException($"{resource} {field} is truncated.");
                float ReadFloat(int index, string field)
                {
                    if ((uint)index >= row.Length) throw new InvalidDataException($"{resource} {field} is truncated.");
                    float value = row[index].Type switch { 2 or 3 => row[index].Integer, 4 => row[index].Float, _ => float.NaN };
                    if (!float.IsFinite(value)) throw new InvalidDataException($"{resource} {field} is invalid.");
                    return value;
                }
                void NeedLength(int count, string field)
                { if (row.Length < count) throw new InvalidDataException($"{resource} {field} is truncated."); }
                int Rarity(string name) => name switch
                { "common" => 0, "uncommon" => 1, "rare" => 2, "unique" => 3, "epic" => 4, "chronicle" => 5,
                    _ => throw new InvalidDataException($"{resource} has unknown rarity {name}.") };

                switch (tag)
                {
                    case "[table type]":
                    {
                        if (row.Length < 1 || row[0].Type != 7) throw new InvalidDataException($"{resource} [table type] is malformed.");
                        string name = row[0].Text!;
                        if (!seenTables.Add(name)) throw new InvalidDataException($"{resource} repeats table {name}.");
                        var values = row.Skip(1).ToArray();
                        if (values.Length % 17 != 0) throw new InvalidDataException($"{resource} table {name} has a partial row.");
                        var rows = tables[name] = [];
                        for (int offset = 0; offset < values.Length; offset += 17)
                        {
                            int Int(int field) => values[offset + field].ScanInt($"{resource} {name} row");
                            for (int field = 0; field < 17; field++)
                                if (field < 6 || field > 10) _ = ReadTableFloat(values[offset + field], name);
                            rows.Add(new(Int(6), Int(7), Int(8), Int(9), Int(10)));
                        }
                        break;
                    }
                    case "[level]":
                        NeedLength(4, tag);
                        for (int i = 0; i < 4; i++) _ = ReadFloat(i, tag);
                        break;
                    case "[cost weights by rarity]":
                        NeedLength(6, tag);
                        for (int i = 0; i < 6; i++) costRarity[i] = ReadFloat(i, tag);
                        break;
                    case "[type]":
                        NeedLength(12, tag);
                        for (int i = 0; i < 12; i++) typeWeights[11 + i] = ReadFloat(i, tag);
                        break;
                    case "[cost]":
                        NeedLength(100, tag);
                        for (int i = 0; i < 100; i++) costs[i] = ReadInt(i, tag);
                        break;
                    case "[notice]": NeedLength(1, tag); notice = ReadInt(0, tag); break;
                    case "[destroy level by rarity]":
                    case "[max upgrade level by rarity]":
                    {
                        if ((row.Length & 1) != 0) throw new InvalidDataException($"{resource} {tag} is truncated.");
                        var destination = tag == "[destroy level by rarity]" ? destroy : max;
                        for (int i = 0; i < row.Length; i += 2)
                        {
                            if (row[i].Type != 7) throw new InvalidDataException($"{resource} {tag} has an invalid rarity name.");
                            destination[Rarity(row[i].Text!)] = row[i + 1].ScanInt(tag);
                        }
                        break;
                    }
                    case "[cost weight by upgrade level]":
                        if ((row.Length & 1) != 0) throw new InvalidDataException($"{resource} {tag} is truncated.");
                        for (int i = 0; i < row.Length; i += 2)
                            if (!costWeights.TryAdd(row[i].ScanInt(tag), ReadFloat(i + 1, tag)))
                                throw new InvalidDataException($"{resource} repeats cost weight key.");
                        break;
                    case "[disjoint bonus item]": disjointBonusItem = ReadInt(0, tag); break;
                    case "[equip level const]": disjointLevel = ReadInt(0, tag); break;
                    case "[upgrade const for bonus item count]": disjointBonusCount = ReadInt(0, tag); break;
                    case "[upgrade failed bonus weight by rarity]":
                        ReadRarityFloatPairs(row, failedWeights, Rarity, ReadFloat); break;
                    case "[correction grade by rarity]":
                        ReadRarityPairs(row, corrections, Rarity, ReadInt); break;
                }
                at = end - 1;
            }

        }
        ReadUpgradeFile(resource);
        if (!tables.ContainsKey(tableName)) throw new InvalidDataException($"{resource} lacks the {tableName} table.");
        if (!amplified) ReadUpgradeFile("etc/chronicle.etc");

        if (!tables.TryGetValue(tableName, out var normal) || normal.Count == 0
            || typeWeights.Skip(11).Take(12).Any(value => value < 0)
            || costRarity.Any(value => value < 0) || costs.Any(value => value < 0))
            throw new InvalidDataException($"{resource} is missing valid ordinary upgrade inputs.");
        ReadDisjoint(archive.Tokens("etc/disjoint.etc"), cubes, ref cubeConst, cubeRates,
            additionalCounts, additionalItems, gradeA, gradeB, gradeThreshold);
        if (cubeConst <= 0 || cubes[4] <= 0 || cubeRates.Any(value => value < 0)
            || additionalCounts.Where((count, index) => count != additionalItems[index].Length).Any())
            throw new InvalidDataException($"{resource} lacks valid Etc/Disjoint.etc ordinary failure rewards.");
        return new(normal, ReadProtectionTickets(archive.Tokens("etc/serverparameter.etc")),
            costWeights, typeWeights, costRarity, costs, max, destroy, additionalCounts,
            additionalItems, gradeA, gradeB, gradeThreshold,
            failedWeights, corrections, disjointBonusItem, disjointBonusCount, disjointLevel, cubeConst,
            cubeRates, cubes);
    }

    private static IReadOnlyDictionary<int, NativeUpgradeProtectionRule> ReadProtectionTickets(
        IReadOnlyList<ScriptToken> tokens)
    {
        var tickets = new Dictionary<int, NativeUpgradeProtectionRule>();
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at] is not { Type: 5, Text: "[protect of upgrade down]" or "[protect of upgrade down jpn]"
                or "[protect of reinforcement down]" or "[protect of amplification down]" }) continue;
            string tag = tokens[at].Text!;
            int end = at + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
            int width = tag == "[protect of upgrade down jpn]" ? 5 : 4;
            if ((end - at - 1) % width != 0) throw new InvalidDataException($"etc/serverparameter.etc {tag} record is truncated.");
            byte scope = tag switch
            {
                "[protect of reinforcement down]" => 2,
                "[protect of amplification down]" => 4,
                _ => 0
            };
            for (int row = at + 1; row < end; row += width)
            {
                int id = tokens[row].ScanInt(tag);
                int minimum = tokens[row + 1].ScanInt(tag);
                int maximum = tokens[row + 2].ScanInt(tag);
                int penalty = tokens[row + 3].ScanInt(tag);
                bool jpn = width == 5 && tokens[row + 4].ScanInt(tag) > 0;
                if (id <= 0 || minimum is < 0 or > 255 || maximum is < 0 or > 255
                    || penalty is < 0 or > 255 || maximum < minimum)
                    continue;
                tickets.TryAdd(id, new(minimum, maximum, checked((byte)penalty), (byte)(scope | (jpn ? 1 : 0))));
            }
            at = end - 1;
        }
        // The 0828 native compatibility owner registers these three cash-shop
        // aliases only when the active PVF does not define an explicit policy.
        tickets.TryAdd(7804, new(10, 14, 0, 2));
        tickets.TryAdd(8050, new(10, 14, 0, 2));
        tickets.TryAdd(10014791, new(10, 14, 0, 4));
        return tickets;
    }

    private static float ReadTableFloat(ScriptToken token, string table)
    {
        float value = token.Type is 2 or 3 ? token.Integer : token.Type == 4 ? token.Float : float.NaN;
        if (!float.IsFinite(value)) throw new InvalidDataException($"Etc/Upgrade.etc table {table} has an invalid float.");
        return value;
    }

    private static void ReadDisjoint(IReadOnlyList<ScriptToken> tokens, int[] cubes,
        ref int cubeConst, float[] cubeRates, int[] additionalCounts, int[][] additionalItems,
        float[] gradeA, float[] gradeB, int[] gradeThreshold)
    {
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at].Type != 5) continue;
            string tag = tokens[at].Text!;
            int end = at + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
            var row = tokens.Skip(at + 1).Take(end - at - 1).ToArray();
            int Int(int index) => (uint)index < row.Length ? row[index].ScanInt($"etc/disjoint.etc {tag}")
                : throw new InvalidDataException($"etc/disjoint.etc {tag} is truncated.");
            float Float(int index)
            {
                if ((uint)index >= row.Length) throw new InvalidDataException($"etc/disjoint.etc {tag} is truncated.");
                float value = row[index].Type switch { 2 or 3 => row[index].Integer, 4 => row[index].Float, _ => float.NaN };
                if (!float.IsFinite(value)) throw new InvalidDataException($"etc/disjoint.etc {tag} has an invalid float.");
                return value;
            }
            switch (tag)
            {
                case "[cube index]":
                    if (row.Length < 2 || row[0].Type != 7) throw new InvalidDataException("etc/disjoint.etc cube index is malformed.");
                    int element = row[0].Text switch { "[fire element]" => 0, "[water element]" => 1,
                        "[dark element]" => 2, "[light element]" => 3, "[no element]" => 4,
                        _ => throw new InvalidDataException("etc/disjoint.etc has an unknown element.") };
                    cubes[element] = Int(1);
                    break;
                case "[cube creation const]":
                    if (row.Length != 7) throw new InvalidDataException("etc/disjoint.etc cube creation row is malformed.");
                    cubeConst = Int(0);
                    for (int i = 0; i < 6; i++) cubeRates[i] = Float(i + 1);
                    break;
                case "[additional result]":
                {
                    int cursor = 0;
                    for (int rarity = 0; rarity < 6; rarity++)
                    {
                        int count = Int(cursor++);
                        if (count < 0 || count > row.Length - cursor) throw new InvalidDataException("etc/disjoint.etc additional result count is invalid.");
                        additionalCounts[rarity] = count;
                        additionalItems[rarity] = new int[count];
                        for (int i = 0; i < count; i++) additionalItems[rarity][i] = Int(cursor++);
                    }
                    if (cursor != row.Length) throw new InvalidDataException("etc/disjoint.etc additional result has trailing fields.");
                    break;
                }
                case "[additional result const]":
                {
                    int cursor = 0;
                    for (int rarity = 0; rarity < 6; rarity++)
                    {
                        float first = Float(cursor++);
                        gradeA[rarity] = first;
                        if (first == 0) { gradeB[rarity] = 0; continue; }
                        gradeB[rarity] = Float(cursor++);
                        gradeThreshold[rarity] = Int(cursor++);
                        _ = Int(cursor++);
                    }
                    if (cursor != row.Length) throw new InvalidDataException("etc/disjoint.etc additional constants are malformed.");
                    break;
                }
            }
            at = end - 1;
        }
    }

    internal static int ParseRarity(string name) => name switch
    { "common" => 0, "uncommon" => 1, "rare" => 2, "unique" => 3, "epic" => 4, "chronicle" => 5,
        _ => throw new InvalidDataException($"Unknown native rarity {name}.") };

    private static void ReadRarityPairs(ScriptToken[] row, int[] destination,
        Func<string, int> rarity, Func<int, string, int> readInt)
    {
        if ((row.Length & 1) != 0) throw new InvalidDataException("Etc/Upgrade.etc rarity settings are truncated.");
        for (int i = 0; i < row.Length; i += 2)
        {
            if (row[i].Type != 7) throw new InvalidDataException("Etc/Upgrade.etc rarity name is invalid.");
            destination[rarity(row[i].Text!)] = row[i + 1].ScanInt("Etc/Upgrade.etc rarity value");
        }
    }

    private static void ReadRarityFloatPairs(ScriptToken[] row, float[] destination,
        Func<string, int> rarity, Func<int, string, float> readFloat)
    {
        if ((row.Length & 1) != 0) throw new InvalidDataException("Etc/Disjoint.etc rarity weights are truncated.");
        for (int i = 0; i < row.Length; i += 2)
        {
            if (row[i].Type != 7) throw new InvalidDataException("Etc/Disjoint.etc rarity name is invalid.");
            destination[rarity(row[i].Text!)] = readFloat(i + 1, "rarity weight");
        }
    }

    private static int CheckedNativeInt(double value, string field)
    {
        if (!double.IsFinite(value) || value < 0 || value > int.MaxValue)
            throw new InvalidDataException($"原生{field}超出本地整数范围。");
        return (int)value;
    }
}
