using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeUpgradeWeight(int ItemId, int Weight);
internal sealed record NativeUpgradeRarityTable(int Rarity, int TotalWeight,
    IReadOnlyList<NativeUpgradeWeight> Items);
internal sealed record NativeDungeonUpgradeMultiplier(int DungeonLevel, float Multiplier);

/// <summary>PVF inputs for GenerateRandomUpgrade; caller supplies its separate CMTRand draw.</summary>
internal sealed class NativeItemFarmingRules
{
    private static readonly int[] EquipmentGradeItems = [23207, 4006, 27171, 24048, 29296];
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeItemFarmingRules> Catalogs = new();
    internal IReadOnlyDictionary<int, NativeUpgradeRarityTable> RarityTables { get; }
    internal IReadOnlyList<NativeDungeonUpgradeMultiplier> DungeonMultipliers { get; }
    internal int DamagedEquipmentRatio { get; }
    internal static NativeItemFarmingRules For(NativePvfArchive archive)
        => Catalogs.GetValue(archive, value => new NativeItemFarmingRules(value));

    private NativeItemFarmingRules(NativePvfArchive archive)
    {
        var tokens = archive.Tokens("etc/serverparameter.etc");
        RarityTables = ReadRarityTables(tokens);
        DungeonMultipliers = ReadDungeonMultipliers(tokens);
        DamagedEquipmentRatio = ReadDamagedEquipmentRatio(tokens);
    }

    internal float DungeonMultiplier(int dungeonLevel)
    {
        var rows = DungeonMultipliers;
        if (rows.Count == 0) return 1.0f;
        if (rows[0].DungeonLevel < dungeonLevel) return rows[0].Multiplier;
        if (rows[^1].DungeonLevel > dungeonLevel) return rows[^1].Multiplier;
        float result = 1.0f;
        foreach (var row in rows)
            if (row.DungeonLevel == dungeonLevel) result = row.Multiplier;
        return result;
    }

    internal int GenerateEquipmentGrade(int dungeonLevel, uint draw)
    {
        if (DungeonMultipliers.Count == 0) return EquipmentGradeItems[0]; // native returns before consuming this RNG owner
        int[] weights = [checked((int)(1000 * (double)DungeonMultiplier(dungeonLevel))), 1000, 1000, 1000, 1000];
        int total = 0; foreach (int weight in weights) total = checked(total + weight);
        int selected = SelectInclusive(EquipmentGradeItems, weights, draw, total);
        return selected != 0 ? selected : EquipmentGradeItems[0];
    }

    internal int GenerateEquipmentGrade(int dungeonLevel, Func<uint, uint> drawInclusive)
    {
        ArgumentNullException.ThrowIfNull(drawInclusive);
        if (DungeonMultipliers.Count == 0) return EquipmentGradeItems[0];
        int firstWeight = checked((int)(1000 * (double)DungeonMultiplier(dungeonLevel)));
        uint total = checked((uint)(firstWeight + 4000));
        return GenerateEquipmentGrade(dungeonLevel, drawInclusive(total));
    }

    internal static bool IsEquipmentGradeId(int itemId) => EquipmentGradeItems.Contains(itemId);

    internal int GenerateUpgrade(int rarity, int dungeonLevel, uint draw)
    {
        if (!RarityTables.TryGetValue(rarity, out var table) || table.TotalWeight == 0) return 0;
        if (table.Items.Count == 0) return 0;
        int[] weights = table.Items.Select(item => item.Weight).ToArray();
        int original = weights[0]; weights[0] = checked((int)(original * (double)DungeonMultiplier(dungeonLevel)));
        uint total = unchecked((uint)table.TotalWeight - (uint)original + (uint)weights[0]);
        if (draw > total) throw new ArgumentOutOfRangeException(nameof(draw));
        return SelectInclusive(table.Items.Select(item => item.ItemId).ToArray(), weights, draw, total);
    }

    internal int GenerateUpgrade(int rarity, int dungeonLevel, Func<uint, uint> drawInclusive)
    {
        ArgumentNullException.ThrowIfNull(drawInclusive);
        if (!RarityTables.TryGetValue(rarity, out var table) || table.TotalWeight == 0 || table.Items.Count == 0)
            return 0;
        int firstWeight = checked((int)(table.Items[0].Weight * (double)DungeonMultiplier(dungeonLevel)));
        uint total = unchecked((uint)table.TotalWeight - (uint)table.Items[0].Weight + (uint)firstWeight);
        return GenerateUpgrade(rarity, dungeonLevel, drawInclusive(total));
    }

    private static int SelectInclusive(int[] values, int[] weights, uint draw, int total)
        => SelectInclusive(values, weights, draw, checked((uint)total));

    private static int SelectInclusive(int[] values, int[] weights, uint draw, uint total)
    {
        if (values.Length != weights.Length || draw > total)
            throw new InvalidDataException("原生装备升级 weighted draw 输入无效。");
        long cumulative = 0;
        for (int index = 0; index < values.Length; index++)
        {
            cumulative += weights[index];
            if (cumulative >= draw) return values[index];
        }
        return 0;
    }

    private static IReadOnlyDictionary<int, NativeUpgradeRarityTable> ReadRarityTables(IReadOnlyList<ScriptToken> tokens)
    {
        int start = tokens.Select((token, at) => (token, at)).Where(pair => pair.token.Type == 5
                && pair.token.Text == "[drop upgrade rarity]")
            .Select(pair => pair.at).SingleOrDefault(-1);
        if (start < 0) return new Dictionary<int, NativeUpgradeRarityTable>();
        var rows = new Dictionary<int, NativeUpgradeRarityTable>();
        int at = start + 1;
        while (at < tokens.Count && !(tokens[at].Type == 5 && tokens[at].Text == "[/drop upgrade rarity]"))
        {
            if (tokens[at].Type is not (6 or 7) || tokens[at].Text == null)
                throw new InvalidDataException("PVF drop-upgrade rarity key is not a tag string.");
            string rarityTag = tokens[at++].Text!;
            int rarity = rarityTag switch
            {
                "[common]" => 0, "[uncommon]" => 1, "[rare]" => 2,
                "[unique]" => 3, "[epic]" => 4, "[chronicle]" => 5, _ => 6
            };
            var items = new List<NativeUpgradeWeight>(); int total = 0;
            while (at < tokens.Count && tokens[at].Type != 5 && tokens[at].Type is not (6 or 7))
            {
                if (at + 1 >= tokens.Count)
                    throw new InvalidDataException("PVF drop-upgrade pair is truncated.");
                int item = ScanInt(tokens[at++]), weight = ScanInt(tokens[at++]);
                if (item < 0 || weight < 0) throw new InvalidDataException("PVF drop-upgrade item/weight is invalid.");
                total = checked(total + weight); items.Add(new(item, weight));
            }
            rows.TryAdd(rarity, new(rarity, total, items.ToArray())); // native std::map::insert keeps the first key
        }
        if (at >= tokens.Count) throw new InvalidDataException("PVF [drop upgrade rarity] is not closed.");
        return rows;
    }

    private static NativeDungeonUpgradeMultiplier[] ReadDungeonMultipliers(IReadOnlyList<ScriptToken> tokens)
    {
        int start = tokens.Select((token, at) => (token, at)).Where(pair => pair.token.Type == 5
                && pair.token.Text == "[drop bonus of dungeon level increase]")
            .Select(pair => pair.at).SingleOrDefault(-1);
        if (start < 0) return [];
        var rows = new List<NativeDungeonUpgradeMultiplier>();
        for (int at = start + 1; at < tokens.Count && tokens[at].Type != 5;)
        {
            if (at + 1 >= tokens.Count) throw new InvalidDataException("PVF dungeon-level upgrade pair is truncated.");
            int level = ScanInt(tokens[at++]);
            float multiplier = ScanFloat(tokens[at++]);
            if (multiplier < 0)
                throw new InvalidDataException("PVF dungeon-level upgrade pair is out of range.");
            rows.Add(new(level, multiplier));
        }
        return rows.ToArray();
    }

    private static int ReadDamagedEquipmentRatio(IReadOnlyList<ScriptToken> tokens)
    {
        int start = tokens.Select((token, at) => (token, at)).Where(pair => pair.token.Type == 5
                && pair.token.Text == "[damaged equipment ratio]")
            .Select(pair => pair.at).LastOrDefault(-1);
        if (start < 0) return 0;
        int end = start + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
        var row = tokens.Skip(start + 1).Take(end - start - 1).ToArray();
        if (row.Length != 1)
            throw new InvalidDataException("PVF damaged equipment ratio row must contain one integer.");
        return ScanInt(row[0]);
    }

    private static int ScanInt(ScriptToken token)
    {
        if (token.Type == 2) return token.Integer;
        if (token.Type is not (3 or 4) || !float.IsFinite(token.Float)
            || token.Float < int.MinValue || token.Float > int.MaxValue)
            throw new InvalidDataException("PVF ScanInt upgrade value is invalid.");
        return (int)token.Float;
    }

    private static float ScanFloat(ScriptToken token)
    {
        float value = token.Type == 2 ? token.Integer : token.Type is 3 or 4 ? token.Float : float.NaN;
        if (!float.IsFinite(value)) throw new InvalidDataException("PVF ScanFloat upgrade value is invalid.");
        return value;
    }
}
