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
        const string priceResource = "equipment/pricetable.tbl";
        const string repairTagName = "[repair cost]";
        var priceTable = archive.Tokens(priceResource);
        int repairTag = Enumerable.Range(0, priceTable.Count).FirstOrDefault(index =>
            priceTable[index].Type == 5 && priceTable[index].Text == repairTagName, -1);
        if (repairTag < 0 || repairTag + 1 >= priceTable.Count)
            throw new InvalidDataException($"原生装备价格表 {priceResource} 缺少 {repairTagName} 倍率。");
        _sellRates = priceTable.Take(repairTag).Where(token => token.Type == 2)
            .Select(token => token.Integer).ToArray();
        if (_sellRates.Length != 3 || _sellRates.Any(rate => rate < 0))
            throw new InvalidDataException("原生装备出售价格倍率记录无效。");
        _repairCost = ReadRepairRate(priceTable[repairTag + 1], priceResource, repairTagName);

        const string upgradeResource = "etc/upgrade.etc";
        const string upgradeTagName = "[repair cost rate by upgrade level]";
        var upgrade = archive.Tokens(upgradeResource);
        int upgradeRepairTag = Enumerable.Range(0, upgrade.Count).FirstOrDefault(index =>
            upgrade[index].Type == 5 && upgrade[index].Text == upgradeTagName, -1);
        if (upgradeRepairTag < 0)
            throw new InvalidDataException($"原生强化表 {upgradeResource} 缺少 {upgradeTagName} 倍率。");
        _upgradeRepairRates = upgrade.Skip(upgradeRepairTag + 1).TakeWhile(token => token.Type != 5)
            .Select(token => ReadRepairRate(token, upgradeResource, upgradeTagName)).ToArray();
        if (_upgradeRepairRates.Length is 0 or > 100)
            throw new InvalidDataException($"原生强化修理倍率表 {upgradeResource} 的 {upgradeTagName} 长度无效。");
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
        long levelPrice = (long)definition.RepairPrice * ((long)definition.Grade + 5) / 10;
        double cost = (double)levelPrice * _repairCost / definition.Durability
            * (definition.Durability - current) * _upgradeRepairRates[upgrade];
        if (!double.IsFinite(cost) || cost < 0 || cost > int.MaxValue)
            throw new InvalidDataException("原生修理費超出本地金幣範圍。");
        return (int)cost;
    }
}
