using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed class NativeTownEconomyRules
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeTownEconomyRules> Catalogs = new();
    private readonly int[] _sellRates;
    private readonly int[] _staminaPrices;
    private readonly float _repairCost;
    private readonly float[] _upgradeRepairRates;
    private readonly float[] _amplifyRepairRates;
    internal float RepairCost => _repairCost;
    internal IReadOnlyList<float> UpgradeRepairRates => _upgradeRepairRates;

    private NativeTownEconomyRules(NativePvfArchive archive)
    {
        const string parameters = "etc/serverparameter.etc";
        var server = archive.Tokens(parameters);
        int stamina = NativePvfSections.FindUnique(server, parameters, "[stamina recovery cost]") + 1;
        _staminaPrices = server.Skip(stamina).TakeWhile(t => t.Type != 5).Select(t => t.ScanInt(parameters)).ToArray();
        if (_staminaPrices.Length == 0 || _staminaPrices.Any(v => v < 0)) throw new InvalidDataException("虚弱恢复价格表无效。");
        const string priceResource = "equipment/pricetable.tbl";
        const string repairTagName = "[repair cost]";
        var priceTable = archive.Tokens(priceResource);
        const int repairTag = 4; // InitEquipmentScript reads a tag, then exactly three ScanInt values.
        if (priceTable.Count <= repairTag + 1 || priceTable[0].Type != 5
            || priceTable[repairTag] is not { Type: 5, Text: repairTagName })
            throw new InvalidDataException($"原生装备价格表 {priceResource} 的出售倍率或 {repairTagName} 顺序不符。");
        _sellRates = new int[3];
        for (int i = 0; i < _sellRates.Length; i++)
        {
            var token = priceTable[i + 1];
            _sellRates[i] = token.Type switch
            {
                2 when token.Integer >= 0 => token.Integer,
                4 when float.IsFinite(token.Float) && token.Float >= 0 && (double)token.Float <= int.MaxValue => (int)token.Float,
                _ => throw new InvalidDataException($"{priceResource} 的第 {i + 1} 个出售倍率无效。")
            };
        }
        _repairCost = ReadRepairRate(priceTable[repairTag + 1], priceResource, repairTagName);

        _upgradeRepairRates = ReadUpgradeRepairRates(archive, "etc/upgrade.etc");
        _amplifyRepairRates = ReadUpgradeRepairRates(archive, "etc/amplifyupgrade.etc");
    }

    internal int StaminaPrice(int level, int currentStamina) =>
        checked((int)((long)_staminaPrices[Math.Min(level, _staminaPrices.Length) - 1] * (100 - currentStamina) / 90));

    private static float[] ReadUpgradeRepairRates(NativePvfArchive archive, string upgradeResource)
    {
        const string upgradeTagName = "[repair cost rate by upgrade level]";
        var upgrade = archive.Tokens(upgradeResource);
        int upgradeRepairTag = Enumerable.Range(0, upgrade.Count).FirstOrDefault(index =>
            upgrade[index].Type == 5 && upgrade[index].Text == upgradeTagName, -1);
        if (upgradeRepairTag < 0)
            throw new InvalidDataException($"原生强化表 {upgradeResource} 缺少 {upgradeTagName} 倍率。");
        var rates = upgrade.Skip(upgradeRepairTag + 1).TakeWhile(token => token.Type != 5)
            .Select(token => ReadRepairRate(token, upgradeResource, upgradeTagName)).ToArray();
        if (rates.Length is 0 or > 100)
            throw new InvalidDataException($"原生强化修理倍率表 {upgradeResource} 的 {upgradeTagName} 长度无效。");
        return rates;
    }

    private static float ReadRepairRate(ScriptToken token, string resource, string tag)
    {
        // The archive normalizes hex integers to type 2. Both importer fields use ScanFloat.
        float rate = token.Type switch { 2 => token.Integer, 4 => token.Float, _ => float.NaN };
        if (!float.IsFinite(rate) || rate < 0)
            throw new InvalidDataException($"原生修理倍率 {resource} 的 {tag} 数值无效。");
        return rate;
    }

    internal static NativeTownEconomyRules For(NativePvfArchive archive) =>
        Catalogs.GetValue(archive, value => new(value));

    internal int SellPrice(WorldItem item, NativeItemDefinition definition, int count)
    {
        if (count <= 0 || count > item.Count || definition.SellPrice < 0 || item.Durability < 0)
            throw new InvalidDataException("出售数量或 PVF 回售价无效。");
        int rate = _sellRates[definition.RandomOption ? 2 : 0];
        // Keep the configured rounding order, then check the final amount.
        Int128 unitPrice = (Int128)definition.SellPrice * rate / 1000;
        if (item.Stackable) return checked((int)(unitPrice * count));
        if (definition.EquipmentSlot == 12 || definition.EquipmentSlot < 11 || definition.Durability < 0)
            throw new InvalidDataException("当前仅支持普通装备的原生出售规则。");
        int current = Math.Min(item.Durability, definition.Durability);
        if (definition.Durability == 0) return checked((int)unitPrice);
        return checked((int)(current * unitPrice / definition.Durability));
    }

    internal int ApplySellRate(int basePrice, bool randomOption)
    {
        if (basePrice < 0) throw new InvalidDataException("原生基础出售价格无效。");
        int rate = _sellRates[randomOption ? 2 : 0];
        return checked((int)((long)basePrice * rate / 1000));
    }

    internal int RepairPrice(WorldItem item, NativeItemDefinition definition, int characterLevel)
    {
        var (grade, baseCost) = definition.Growth?.RepairAt(characterLevel) ?? (definition.Grade, definition.RepairPrice);
        if (item.Stackable || definition.EquipmentSlot < 11 || definition.EquipmentSlot == 12
            || definition.Durability <= 0 || baseCost < 0)
            throw new InvalidDataException("當前物品不符合普通裝備修理規則。");
        int current = Math.Min(item.Durability, definition.Durability);
        if (current == definition.Durability) return 0;
        int upgrade = item.Attributes & 0x1f;
        var rates = item.AmplifyType == 0 ? _upgradeRepairRates : _amplifyRepairRates;
        if (upgrade >= rates.Length)
            throw new InvalidDataException("強化等級超出原生修理倍率表範圍。");
        long levelPrice = (long)baseCost * ((long)grade + 5) / 10;
        float cost = (float)levelPrice * _repairCost / definition.Durability
            * (definition.Durability - current) * rates[upgrade];
        if (!float.IsFinite(cost) || cost < 0 || (double)cost > int.MaxValue)
            throw new InvalidDataException("原生修理費超出本地金幣範圍。");
        return (int)cost;
    }
}
