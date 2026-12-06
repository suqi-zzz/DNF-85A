using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed class NativeAmplificationCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeAmplificationCatalog> Catalogs = new();
    internal static NativeAmplificationCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, a => new(a));
    private readonly Dictionary<(byte Mode, int Item), (byte Ability, int Count)> _materials = [];
    private readonly Dictionary<int, (bool Reveal, int Count)> _purifiers = [];
    private readonly Dictionary<byte, ushort> _baseValues = [];
    private readonly float[] _weights = new float[6];
    private readonly int[] _dropRates = new int[6];
    private readonly List<(byte Type, int Cumulative)> _dropOptions = [];
    private readonly int _minimumGrade;

    private NativeAmplificationCatalog(NativePvfArchive archive)
    {
        const string resource = "etc/amplifyitem.etc";
        var tokens = archive.Tokens(resource);
        ScriptToken[] Section(string tag, int width, bool required = true)
        {
            int at = NativePvfSections.FindUnique(tokens, resource, tag, required);
            if (at < 0) return [];
            int end = at + 1;
            while (end < tokens.Count && tokens[end].Type != 5) end++;
            var values = tokens.Skip(at + 1).Take(end - at - 1).ToArray();
            if (values.Length == 0 || values.Length % width != 0)
                throw new InvalidDataException($"{resource} {tag} 包含不完整的记录。");
            return values;
        }
        var types = new Dictionary<string, byte>(StringComparer.Ordinal);
        var row = Section("[option mapping table]", 2);
        for (int i = 0; i < row.Length; i += 2)
        {
            int type = row[i + 1].ScanInt(resource);
            if (row[i] is not { Type: 7, Text: { } name } || type is < 0 or > 5 || types.ContainsValue((byte)type)
                || !types.TryAdd(name, (byte)type)) throw new InvalidDataException($"{resource} 增幅属性映射无效。");
        }
        byte Ability(ScriptToken token) => token.Type == 7 && types.TryGetValue(token.Text!, out var ability)
            ? ability : throw new InvalidDataException($"{resource} 的属性名称未定义。");
        if (types.Count != 6) throw new InvalidDataException($"{resource} 的属性映射不完整。");
        row = Section("[amplification rate by rarity]", 6);
        if (row.Length != 6) throw new InvalidDataException($"{resource} 的稀有度概率无效。");
        for (int i = 0; i < row.Length; i++)
        {
            _dropRates[i] = row[i].ScanInt(resource);
            if (_dropRates[i] is < 0 or > 10000) throw new InvalidDataException($"{resource} 的增幅掉落概率越界。");
        }
        row = Section("[option data]", 3);
        int cumulative = 0;
        for (int i = 0; i < row.Length; i += 3)
        {
            byte type = Ability(row[i]);
            int rate = row[i + 1].ScanInt(resource), value = row[i + 2].ScanInt(resource);
            if (type is < 1 or > 4 || rate <= 0 || rate > 10000 - cumulative || value is < 1 or > ushort.MaxValue
                || !_baseValues.TryAdd(type, (ushort)value)) throw new InvalidDataException($"{resource} 的属性数值或概率无效。");
            cumulative += rate;
            _dropOptions.Add((type, cumulative));
        }
        if (_baseValues.Count != 4 || cumulative != 10000) throw new InvalidDataException($"{resource} 的属性概率不完整。");
        row = Section("[rarity weight]", 2);
        for (int i = 0; i < row.Length; i += 2)
        {
            int rarity = NativeEquipmentUpgradeRules.ParseRarity(row[i].Text ?? "");
            float weight = row[i + 1].Type switch { 2 or 3 => row[i + 1].Integer, 4 => row[i + 1].Float, _ => float.NaN };
            if (!float.IsFinite(weight) || weight <= 0 || _weights[rarity] != 0)
                throw new InvalidDataException($"{resource} 的稀有度倍率无效。");
            _weights[rarity] = weight;
        }
        if (_weights.Any(w => w == 0 || _baseValues.Values.Any(value => w * value >= 65536f)))
            throw new InvalidDataException($"{resource} 的稀有度倍率与属性值不相容。");
        row = Section("[equip level const]", 1);
        if (row.Length != 1) throw new InvalidDataException($"{resource} 的装备品级门槛无效。");
        _minimumGrade = row[0].ScanInt(resource);

        string[] tags = ["[invest option]", "[reinvest option]", "[random invest upgrade option]"];
        for (byte mode = 0; mode < tags.Length; mode++)
        {
            row = Section(tags[mode], 3);
            for (int i = 0; i < row.Length; i += 3)
            {
                byte ability = Ability(row[i]);
                int id = row[i + 1].ScanInt(resource), count = row[i + 2].ScanInt(resource);
                if (ability == 0 || mode == 2 && ability != 5 || id <= 0 || count <= 0 ||
                    !_materials.TryAdd((mode, id), (ability, count)))
                    throw new InvalidDataException($"{resource} 的赋予材料无效。");
            }
        }
        foreach (var (tag, reveal, required) in new[] { ("[purify material]", true, true),
                     ("[purify only material]", false, false), ("[purify material for magi]", true, true),
                     ("[purify only cera material]", false, true) })
        {
            row = Section(tag, 2, required);
            if (row.Length == 0) continue;
            int id = row[0].ScanInt(resource), count = row[1].ScanInt(resource);
            if (row.Length != 2 || id <= 0 || count <= 0 || !_purifiers.TryAdd(id, (reveal, count)))
                throw new InvalidDataException($"{resource} 的净化材料无效。");
        }
    }

    internal bool CanInvest(NativeItemDefinition item, WorldItem owned, int characterLevel, NativeEquipmentUpgradeRules rules)
    {
        if (item.Stackable || item.EquipmentSlot is < 11 or 12 or > 22 || item.Rarity is < 2 or > 5 ||
            owned.Durability < item.Durability) return false;
        int level = characterLevel != 0 && item.UpgradeLevels.Count > 0 ? characterLevel : item.MinimumLevel;
        return level > 54 && Math.Max(0, item.Grade - rules.RarityCorrectionGrades[item.Rarity]) >= _minimumGrade;
    }

    internal bool TryMaterial(byte mode, int item, out (byte Ability, int Count) material) =>
        _materials.TryGetValue((mode, item), out material);
    internal bool TryPurifier(int item, out (bool Reveal, int Count) material) => _purifiers.TryGetValue(item, out material);
    internal ushort Value(byte type, int rarity) => checked((ushort)(_weights[rarity] * _baseValues[type]));

    internal WorldItem GenerateDropOption(NativeItemDefinition definition, WorldItem item, NativeEquipmentUpgradeRules rules,
        Func<int, int> draw)
    {
        if (!CanInvest(definition, item, 0, rules) || draw(10000) >= _dropRates[definition.Rarity]) return item;
        return RollAbility(definition, item, !definition.DropAmplificationIdentified, draw);
    }

    internal WorldItem RollAbility(NativeItemDefinition definition, WorldItem item, bool sealedAbility, Func<int,int> draw)
    {
        int roll = draw(10000);
        foreach (var (type, cumulative) in _dropOptions)
        {
            if (roll >= cumulative) continue;
            ushort value = Value(type, definition.Rarity);
            if (value == 0) break;
            return item with { AmplifyType = sealedAbility ? (byte)(0x80 | type) : type,
                AmplifyValue = value };
        }
        return item;
    }
}
