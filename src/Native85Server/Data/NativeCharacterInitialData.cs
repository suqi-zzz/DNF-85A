using System.Buffers.Binary;
using System.Globalization;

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

    internal static IReadOnlyList<InitialSkill> Skills(NativePvfArchive archive, byte job, IReadOnlyList<ScriptToken> character,
        string? resource = null)
    {
        string source = resource ?? character.FirstOrDefault(token => token.SourcePath != null)?.SourcePath
            ?? $"character job {job}";
        var skills = NativeSkillCatalog.For(archive);
        int begin = -1, end = -1;
        for (int i = 0; i < character.Count; i++)
        {
            if (character[i].Type != 5) continue;
            if (character[i].Text == "[initial value]") begin = i + 1;
            if (begin >= 0 && character[i].Text?.StartsWith("[growtype ", StringComparison.Ordinal) == true) { end = i; break; }
        }
        if (begin < 0 || end < 0) throw new InvalidDataException($"{source} 的职业 {job} 缺少初始技能区域。");
        var result = new List<InitialSkill>();
        for (int i = begin; i < end; i++)
        {
            if (character[i].Type != 5 || character[i].Text != "[skill]") continue;
            i++;
            for (; i < end && character[i].Type == 2; i += 2)
            {
                if (i + 1 >= end || character[i + 1].Type != 2)
                    throw new InvalidDataException($"{source} 的 [skill] 初始技能记录缺失或截断（token {i}）。");
                int rawId = character[i].Integer, rawLevel = character[i + 1].Integer;
                if (rawId is <= 0 or > byte.MaxValue)
                    throw new InvalidDataException($"{source} 的 [skill] 技能ID {rawId} 超出1..255范围（token {i}）。");
                if (rawLevel is <= 0 or > byte.MaxValue)
                    throw new InvalidDataException($"{source} 的 [skill] 技能 {rawId} 等级 {rawLevel} 超出1..255范围（token {i + 1}）。");
                byte id = (byte)rawId, level = (byte)rawLevel;
                if (result.Any(x => x.Id == id))
                    throw new InvalidDataException($"{source} 的 [skill] 初始技能ID {rawId} 重复。");
                var definition = skills.Get(job, id);
                result.Add(new InitialSkill(id, level, definition.Active, definition.Group, definition.Resource));
            }
            if (i >= end || character[i].Text != "[/skill]") throw new InvalidDataException($"{source} 的 [skill] 初始技能未闭合。");
        }
        if (result.Count == 0) throw new InvalidDataException($"{source} 的职业 {job} 未读取到初始技能。");
        return result;
    }

    internal static InitialTown Town(NativePvfArchive archive, int town)
    {
        var towns = Index(archive, "town/town.lst");
        if (!towns.TryGetValue(town, out string? path)) throw new InvalidDataException($"初始城镇不存在：{town}");
        var tokens = archive.Tokens("town/" + path); int area = -1;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type == 5 && tokens[i].Text == "[area]" && i + 1 < tokens.Count && tokens[i + 1].Type == 2)
                area = tokens[++i].Integer;
            if (tokens[i].Type == 7 && tokens[i].Text == "[gate]" && i + 2 < tokens.Count
                && tokens[i + 1].Type == 2 && tokens[i + 2].Type == 2 && area >= 0)
                return new InitialTown(town, area, tokens[i + 1].Integer, tokens[i + 2].Integer, "town/" + path);
        }
        throw new InvalidDataException($"原生城镇缺少入口区域及坐标：{path}");
    }

    internal static int InitialSp(NativePvfArchive archive)
    {
        var tokens = archive.Tokens("etc/sptable.etc");
        if (tokens.Count < 4 || tokens[0].Text != "[sp table]" || tokens[1].Type != 2 || tokens[1].Integer != 1 || tokens[2].Type != 2)
            throw new InvalidDataException("85A SP 表缺少一级定义。");
        return tokens[2].Integer;
    }

    internal static int LevelExperience(NativePvfArchive archive, int level)
    {
        if (level < 1 || level > 200) throw new InvalidDataException("角色等级超出原生经验表范围。");
        var tokens = archive.Tokens("character/exptable.tbl");
        if (tokens.Count < level - 1 || tokens.Any(t => t.Type != 2))
            throw new InvalidDataException("原生角色经验表不完整。");
        return level == 1 ? 0 : tokens[level - 2].Integer;
    }

    internal static int SpAtLevelUp(NativePvfArchive archive, int level)
    {
        var tokens = archive.Tokens("etc/sptable.etc");
        if (tokens.Count < 3 || tokens[0].Text != "[sp table]")
            throw new InvalidDataException("原生 SP 表缺失。");
        for (int at = 1; at + 1 < tokens.Count && tokens[at].Type == 2 && tokens[at + 1].Type == 2; at += 2)
            if (tokens[at].Integer == level) return tokens[at + 1].Integer;
        throw new InvalidDataException($"原生 SP 表缺少等级 {level}。");
    }

    internal static byte[] LevelTwoStatBytes(NativePvfArchive archive, CharacterTemplate template) =>
        UnadvancedStatBytes(archive, template, 2);

    internal static byte[] UnadvancedStatBytes(NativePvfArchive archive, CharacterTemplate template, int level)
    {
        if (level is < 1 or > 85) throw new InvalidDataException("属性计算等级超出原生 1..85 范围。");
        var tokens = archive.Tokens(template.Resource);
        int begin = -1, end = tokens.Count;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Text == "[growtype 1]") { begin = i + 1; break; }
        }
        if (begin < 0) throw new InvalidDataException($"原生职业缺少等级成长段：{template.Resource}");
        for (int i = begin; i < tokens.Count; i++)
            if (tokens[i].Text?.StartsWith("[growtype ", StringComparison.Ordinal) == true
                || tokens[i].Text?.StartsWith("[awakening ", StringComparison.Ordinal) == true) { end = i; break; }
        var growth = new Dictionary<string, float>(StringComparer.Ordinal);
        for (int i = begin; i + 1 < end; i++)
        {
            string? key = tokens[i].Text;
            if (tokens[i].Type != 5 || tokens[i + 1].Type is not (2 or 4) || key is null) continue;
            float value = tokens[i + 1].Type == 4 ? tokens[i + 1].Float : tokens[i + 1].Integer;
            growth[key] = value;
        }
        // CCalcCharacStat::CalcStat adds the already rounded packed 0x52
        // growth row once per level. For first/second grow type zero the
        // same growtype1 row is used before and after both level boundaries.
        // Add native integer fields, rather than rounding a float sum later.
        byte[] result = template.StatBytes.ToArray(), delta = StatBytes(growth, false, template.Resource + " [growtype 1]");
        for (int step = 1; step < level; step++)
        {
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
