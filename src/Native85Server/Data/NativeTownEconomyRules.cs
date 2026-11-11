using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed class NativeTownEconomyRules
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeTownEconomyRules> Catalogs = new();
    private readonly int[] _sellRates;
    private readonly float _repairCost;
    private readonly float[] _upgradeRepairRates;

    private NativeTownEconomyRules(NativePvfArchive archive)
    {
        var priceTable = archive.Tokens("equipment/pricetable.tbl");
        int repairTag = Enumerable.Range(0, priceTable.Count).FirstOrDefault(index =>
            priceTable[index].Type == 5 && priceTable[index].Text == "[repair cost]", -1);
        if (repairTag < 0) throw new InvalidDataException("原生装备价格表缺少 [repair cost]。");
        _sellRates = priceTable.Take(repairTag).Where(token => token.Type == 2)
            .Select(token => token.Integer).ToArray();
        if (_sellRates.Length != 3 || _sellRates.Any(rate => rate < 0))
            throw new InvalidDataException("原生装备出售价格倍率记录无效。");
        var repairValue = priceTable.Skip(repairTag + 1).FirstOrDefault(token => token.Type == 4);
        if (repairValue == null || repairValue.Float < 0 || !float.IsFinite(repairValue.Float))
            throw new InvalidDataException("原生装备修理倍率无效。");
        _repairCost = repairValue.Float;

        var upgrade = archive.Tokens("etc/upgrade.etc");
        int upgradeRepairTag = Enumerable.Range(0, upgrade.Count).FirstOrDefault(index =>
            upgrade[index].Type == 5 && upgrade[index].Text == "[repair cost rate by upgrade level]", -1);
        if (upgradeRepairTag < 0) throw new InvalidDataException("原生强化表缺少修理价格倍率。");
        _upgradeRepairRates = upgrade.Skip(upgradeRepairTag + 1).TakeWhile(token => token.Type != 5)
            .Where(token => token.Type == 4).Select(token => token.Float).ToArray();
        if (_upgradeRepairRates.Length == 0 || _upgradeRepairRates.Length > 100
            || _upgradeRepairRates.Any(rate => rate < 0 || !float.IsFinite(rate)))
            throw new InvalidDataException("原生强化修理倍率表无效。");
    }

    internal static NativeTownEconomyRules For(NativePvfArchive archive) =>
        Catalogs.GetValue(archive, value => new(value));

    internal int SellPrice(WorldItem item, NativeItemDefinition definition, int count)
    {
        if (count <= 0 || count > item.Count || definition.SellPrice < 0)
            throw new InvalidDataException("出售数量或 PVF 回售价无效。");
        int rate = _sellRates[definition.RandomOption ? 2 : 0];
        if (item.Stackable) return checked(definition.SellPrice * rate / 1000 * count);
        if (definition.EquipmentSlot == 12 || definition.EquipmentSlot < 11 || definition.Durability < 0)
            throw new InvalidDataException("当前仅支持普通装备的原生出售规则。");
        int current = Math.Min(item.Durability, definition.Durability);
        int perDurabilityPrice = checked(definition.SellPrice * rate / 1000);
        if (definition.Durability == 0) return perDurabilityPrice;
        return checked(current * perDurabilityPrice / definition.Durability);
    }

    internal int RepairPrice(WorldItem item, NativeItemDefinition definition)
    {
        if (item.Stackable || definition.EquipmentSlot < 11 || definition.EquipmentSlot == 12
            || definition.Durability <= 0 || definition.RepairPrice < 0)
            throw new InvalidDataException("當前物品不符合普通裝備修理規則。");
        int current = Math.Min(item.Durability, definition.Durability);
        if (current == definition.Durability) return 0;
        int upgrade = item.Attributes & 0x1f;
        if (upgrade >= _upgradeRepairRates.Length)
            throw new InvalidDataException("強化等級超出原生修理倍率表範圍。");
        int levelPrice = checked(definition.RepairPrice * (definition.Grade + 5) / 10);
        double cost = (double)levelPrice * _repairCost / definition.Durability
            * (definition.Durability - current) * _upgradeRepairRates[upgrade];
        if (!double.IsFinite(cost) || cost < 0 || cost > int.MaxValue)
            throw new InvalidDataException("原生修理費超出本地金幣範圍。");
        return (int)cost;
    }
}
