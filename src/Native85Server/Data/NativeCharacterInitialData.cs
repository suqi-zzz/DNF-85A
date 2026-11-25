using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record InitialSkill(byte Id, byte Level, bool Active, int Group, string Resource);
internal sealed record InitialTown(int Id, int GateArea, int X, int Y, string Resource);

/// <summary>Character importer and public-stat ABI from the supplied 85A source.</summary>
internal static class NativeCharacterInitialData
{
    private static readonly string[] Properties = ["slow", "freeze", "poison", "stun", "curse", "blind",
        "lightning", "stone", "sleep", "burn", "weapon break", "bleeding", "haste", "bless", "element", "confuse", "hold"];

    internal static byte[] StatBytes(IReadOnlyDictionary<string, float> values, bool initial = true, string? resource = null)
    {
        // character_script_runtime.cpp RoundTenths -> STRDCharacterStatus;
        // character_growth_tables.cpp CopyAdditionalInfo -> packed 0x52 ABI.
        string source = resource ?? "角色属性文档";
        byte[] bytes = new byte[82];
        int Scaled(string key, bool required = false)
        {
            if (!values.TryGetValue(key, out float value))
            {
                if (required) throw new InvalidDataException($"{source} 缺少初始属性 {key}。");
                return 0; // native STRDCharacterStatus::clear, absent optional tag
            }
            if (!float.IsFinite(value))
                throw new InvalidDataException($"{source} 的 {key} 不是有限数值：{value.ToString("R", CultureInfo.InvariantCulture)}。");
            // Keep the original float multiplication and rounding. Validate
            // the rounded value before narrowing; int.MaxValue itself rounds
            // to 2147483648 as a float, so compare through double.
            float rounded = MathF.Round(value * 10, MidpointRounding.AwayFromZero);
            if (!float.IsFinite(rounded) || (double)rounded < int.MinValue || (double)rounded > int.MaxValue)
                throw new InvalidDataException($"{source} 的 {key} 原值 {value.ToString("R", CultureInfo.InvariantCulture)} 按十分位缩放后超出32位整数范围。");
            return (int)rounded;
        }
        void U32(int at, string key)
        {
            int value = Scaled(key, initial);
            if (initial && value < 0)
                throw new InvalidDataException($"{source} 的 {key} 原值 {values[key].ToString("R", CultureInfo.InvariantCulture)} 缩放后为负数，不能写入初始无符号属性。");
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at), unchecked((uint)value));
        }
        void U16(int at, string key, bool required = false)
        {
            int value = Scaled(key, required && initial);
            if (value is < short.MinValue or > ushort.MaxValue)
                throw new InvalidDataException($"{source} 的 {key} 原值 {values[key].ToString("R", CultureInfo.InvariantCulture)} 缩放后超出16位属性范围。");
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at), unchecked((ushort)value));
        }
        U32(0, "[HP MAX]"); U32(4, "[MP MAX]");
        U16(8, "[physical attack]", true); U16(10, "[physical defense]", true);
        U16(12, "[magical attack]", true); U16(14, "[magical defense]", true);
        string[] elements = ["fire", "water", "dark", "light"];
        for (int i = 0; i < elements.Length; i++) U16(16 + i * 2, $"[{elements[i]} resistance]");
        for (int i = 0; i < Properties.Length; i++) U16(24 + i * 2, $"[{Properties[i]} resistance]");
        U32(58, "[inventory limit]"); U16(62, "[HP regen speed]"); U16(64, "[MP regen speed]");
        U32(66, "[move speed]"); U16(70, "[attack speed]", true); U16(72, "[cast speed]", true);
        U16(74, "[hit recovery]", true); U16(76, "[jump power]", true); U32(78, "[weight]");
        return bytes;
    }

    internal static IReadOnlyDictionary<int, string> Index(NativePvfArchive archive, string path)
    {
        var tokens = archive.Tokens(path); var entries = new Dictionary<int, string>();
        for (int i = 0; i < tokens.Count; i += 2)
        {
            if (i + 1 >= tokens.Count || tokens[i].Type != 2 || tokens[i + 1].Type != 7
                || !entries.TryAdd(tokens[i].Integer, tokens[i + 1].Text!))
                throw new InvalidDataException($"85A 资源索引无效：{path}");
        }
        return entries;
    }

    internal static InitialTown Town(NativePvfArchive archive, int town)
    {
        if (!NativeTownCatalog.For(archive).Towns.TryGetValue(town, out var definition))
            throw new InvalidDataException($"初始城镇不存在：{town}");
        if (!definition.Areas.TryGetValue(definition.GateArea, out var gate)
            || gate.Type != "[gate]" || gate.Arguments.Length < 2)
            throw new InvalidDataException($"原生城镇缺少入口区域及坐标：{definition.Resource}");
        return new InitialTown(town, gate.Id, gate.Arguments[0], gate.Arguments[1], definition.Resource);
    }

    private static readonly ConditionalWeakTable<NativePvfArchive, int[]> ExperienceTables = new();
    private static readonly ConditionalWeakTable<NativePvfArchive, int[]> SpTables = new();

    internal static int LevelExperience(NativePvfArchive archive, int level)
    {
        if (level < 1 || level > 200) throw new InvalidDataException("角色等级超出原生经验表范围。");
        var values = ExperienceTables.GetValue(archive, ReadExperienceTable);
        return level == 1 ? 0 : values[level - 2];
    }

    private static int[] ReadExperienceTable(NativePvfArchive archive)
    {
        const string path = "character/exptable.tbl";
        var tokens = archive.Tokens(path);
        if (tokens.Count < NativeExperience.MaximumLevel - 1)
            throw new InvalidDataException($"{path} 缺少可玩等级的升级经验。");
        // InitCharacterScript performs 200 ScanInt reads. EOF gives zero in the unused tail.
        var values = new int[200];
        for (int at = 0; at < Math.Min(values.Length, tokens.Count); at++)
            if (at < NativeExperience.MaximumLevel - 1 || tokens[at].Type is 2 or 4)
                values[at] = tokens[at].ScanInt(path);
        return values;
    }

    internal static int SpAtLevelUp(NativePvfArchive archive, int level)
    {
        var values = SpTables.GetValue(archive, ReadSpTable);
        return level >= 1 && level < values.Length ? values[level] : 0;
    }

    private static int[] ReadSpTable(NativePvfArchive archive)
    {
        const string path = "etc/sptable.etc";
        var tokens = archive.Tokens(path);
        var values = new int[NativeExperience.MaximumLevel + 1];
        int next = 0;
        for (int at = 0; at < tokens.Count && next < values.Length; at++)
        {
            if (tokens[at] is not { Type: 5, Text: "[sp table]" }) continue;
            // importSpPerLevelReferenceTable appends a zero for each section, then one
            // reward per pair. The first column is consumed but does not set the index.
            next++;
            while (next < values.Length && ++at < tokens.Count && tokens[at].Type is 2 or 4)
            {
                _ = tokens[at].ScanInt(path);
                if (++at >= tokens.Count || tokens[at].Type is not (2 or 4)) break;
                values[next++] = tokens[at].ScanInt(path);
            }
        }
        if (next < values.Length)
            throw new InvalidDataException($"{path} 缺少可玩等级的 SP 奖励，首个缺失等级为 {Math.Max(1, next)}。");
        return values;
    }

    private static readonly byte[] EmptyGrowth = new byte[82];

    internal static IReadOnlyDictionary<(int Parent, int Stage), byte[]> GrowthRows(
        IReadOnlyList<ScriptToken> tokens, string path)
    {
        var rows = new Dictionary<(int, int), Dictionary<string, float>>();
        int parent = -1, stage = 0;
        Dictionary<string, float>? current = null;
        for (int i = 0; i < tokens.Count; ++i)
        {
            if (tokens[i] is not { Type: 5, Text: { } tag }) continue;
            if (tag == "[initial value]") { parent = 0; stage = 0; current = null; continue; }
            if (tag is "[growtype 1]" or "[growtype 2]" or "[growtype 3]"
                or "[growtype 4]" or "[growtype 5]" or "[growtype 6]")
            {
                parent = tag[^2] - '0';
                stage = 0;
            }
            else if (tag is "[awakening 1]" or "[awakening 2]")
            {
                if (parent < 0) throw new InvalidDataException($"{path} 的 {tag} 缺少父段。");
                stage = tag[^2] - '0';
            }
            else
            {
                if (current != null && i + 1 < tokens.Count && tokens[i + 1] is { Type: 2 or 4 } value)
                    current[tag] = value.Type == 4 ? value.Float : value.Integer;
                continue;
            }
            if (!rows.TryGetValue((parent, stage), out current))
                rows.Add((parent, stage), current = new(StringComparer.Ordinal));
        }
        if (!rows.ContainsKey((1, 0))) throw new InvalidDataException($"{path} 缺少 [growtype 1]。");
        return rows.ToDictionary(pair => pair.Key, pair => StatBytes(pair.Value, false, path));
    }

    internal static byte[] LevelTwoStatBytes(CharacterTemplate template) =>
        UnadvancedStatBytes(template, 2);

    internal static byte[] UnadvancedStatBytes(CharacterTemplate template, int level)
    {
        return CharacterStatBytes(template, level, 0, 0);
    }

    internal static byte[] CharacterStatBytes(CharacterTemplate template,
        int level, int firstGrowType, int secondGrowType)
    {
        if (level is < 1 or > 85 || firstGrowType is < 0 or > 5 || secondGrowType is < 0 or > 2)
            throw new InvalidDataException("属性计算等级或职业成长阶段超出原生范围。");
        byte[] result = template.StatBytes.ToArray();
        var baseGrowth = template.GrowthRows[(1, 0)];
        // VM get_growtype_stat indexes the ordinary table by first + 1,
        // and the awakening table at +0x294 by first, with a 0xc0 stride.
        byte[] firstGrowth = template.GrowthRows.GetValueOrDefault((firstGrowType + 1, 0), EmptyGrowth);
        byte[] awakeGrowth = secondGrowType == 0 ? firstGrowth
            : template.GrowthRows.GetValueOrDefault((firstGrowType, secondGrowType), EmptyGrowth);
        for (int step = 1; step < level; step++)
        {
            byte[] delta = step <= 14 ? baseGrowth : step <= 49 ? firstGrowth : awakeGrowth;
            foreach (int at in new[] { 0, 4, 58, 66, 78 })
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(at), unchecked(
                    BinaryPrimitives.ReadUInt32LittleEndian(result.AsSpan(at)) + BinaryPrimitives.ReadUInt32LittleEndian(delta.AsSpan(at))));
            for (int at = 8; at < 58; at += 2) AddShort(at);
            foreach (int at in new[] { 62, 64, 70, 72, 74, 76 }) AddShort(at);
            void AddShort(int at) => BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(at), unchecked((ushort)(
                BinaryPrimitives.ReadUInt16LittleEndian(result.AsSpan(at)) + BinaryPrimitives.ReadUInt16LittleEndian(delta.AsSpan(at)))));
        }
        return result;
    }
}
