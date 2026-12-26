using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeItemIdentity(int ServerId, int CreatedUtc, ushort Sequence);
internal sealed record NativeMonsterStackableCreation(WorldItem Item, bool AmplifierResolved,
    byte AmplifyType = 0, ushort AmplifyValue = 0);

/// <summary>Default CItemList::create_item -> prototype make_item for the
/// ordinary-inventory owners. No damaged-drop/amplification create-type is substituted.</summary>
internal sealed class NativeItemFactory
{
    // One standalone game instance owns native_realm metadata row1. Its
    // deployment identity is separate from all account/character identities.
    internal static NativeItemFactory Standalone { get; } = new(1, NativeLibcRandom.Shared, TimeProvider.System);
    private readonly object _gate = new();
    private readonly int _serverId;
    private readonly NativeLibcRandom _random;
    private readonly TimeProvider _time;
    private ushort _sequence;
    internal NativeLibcRandom Random => _random;
    internal NativeItemFactory(int serverId, uint seed, TimeProvider? time = null)
        : this(serverId, new NativeLibcRandom(seed), time ?? TimeProvider.System) { }
    internal NativeItemFactory(int serverId, NativeLibcRandom random, TimeProvider? time = null)
    { _serverId = serverId; _random = random; _time = time ?? TimeProvider.System; }

    internal WorldItem CreateDefault(NativeItemDefinition definition, int count, int slot, int? addInfo = null)
        => CreateDefaultCore(definition, count, slot, true, addInfo);

    internal WorldItem CreateRandomOptionEquipment(NativeItemDefinition definition,int slot,NativeEquipmentOptions? options)
    {
        if(!definition.RandomOption || definition.Stackable || definition.InventoryCategory!=1)
            throw new InvalidDataException("随机词条装备原型不匹配。");
        return CreateDefaultCore(definition,1,slot,true,null,true) with { RandomOptions=options };
    }

    // Native creation precedes inventory preflight. A pending oversized stack
    // remains an insertion attempt; it must never enter an owned WorldState.
    internal WorldItem CreateDefaultForInventoryAttempt(NativeItemDefinition definition, int count, int? addInfo = null)
        => CreateDefaultCore(definition, count, 0, false, addInfo);

    internal NativeMonsterStackableCreation CreateMonsterStackable(
        NativeItemDefinition definition, int count, int slot = 0)
    {
        if (!definition.Stackable || definition.RandomOption || definition.InventoryCategory is 5 or 6 or 7 or 8)
            throw new InvalidDataException("Native type1 monster factory scope is limited to ordinary stackable prototypes.");
        var item = CreateDefault(definition, count, slot);
        // 85A CItemAmplifier::checkInvestableItem returns false for every
        // stackable prototype; CStackableItem::make_item also resets amplify.
        return new(item, AmplifierResolved: true);
    }

    internal WorldItem CreateObjectSpecificEquipment(NativeItemDefinition definition, int damagedEquipmentRatio, NativePvfArchive archive)
    {
        if (definition.IsCreatureArtifact) return CreateDefault(definition,1,0);
        if (definition.Stackable || definition.InventoryCategory != 1 || definition.RandomOption
            || definition.AttachType is not ("[free]" or "[sealing]" or "[trade]" or "[trade delete]" or "[account]")
            || definition.EquipmentSlot != 11 && definition.EquipmentSlot is not (>= 13 and <= 22))
            throw new InvalidDataException("Native type1 assigned drop requires ordinary equipment.");

        // CEquipItem::make_item overwrites create_item's input add_info before amplification and endurance are rolled.
        var item = CreateDefault(definition, 1, 0);
        item = NativeAmplificationCatalog.For(archive).GenerateDropOption(definition, item,
            NativeEquipmentUpgradeRules.For(archive, amplified: true), _random.GetRandInt);
        int randomValue = _random.GetRandInt(100);
        return item with { Durability = DamagedEndurance(definition.Durability, damagedEquipmentRatio, randomValue) };
    }

    internal WorldItem CreateHellEquipment(NativeItemDefinition definition, int damagedEquipmentRatio, NativePvfArchive archive)
    {
        if (definition.IsCreatureArtifact) return CreateDefault(definition, 1, 0);
        if (definition.Stackable || definition.InventoryCategory != 1)
            throw new InvalidDataException("深渊装备表含非装备物品。");
        var item = CreateDefaultCore(definition, 1, 0, true, allowRandomOption: true);
        item = NativeAmplificationCatalog.For(archive).GenerateDropOption(definition, item,
            NativeEquipmentUpgradeRules.For(archive, amplified: true), _random.GetRandInt);
        return item with { Durability = DamagedEndurance(definition.Durability, damagedEquipmentRatio, _random.GetRandInt(100)) };
    }

    internal WorldItem CreateFarmingEquipment(NativeItemDefinition definition,int level,NativePvfArchive archive,
        NativeItemFarmingRules farming,NativeMonsterGeneratorRandom upgradeRandom)
    {
        if (definition.IsCreatureArtifact) return CreateDefault(definition,1,0);
        var item=definition.RandomOption ? CreateRandomOptionEquipment(definition,0,null) : CreateDefault(definition,1,0);
        item=NativeAmplificationCatalog.For(archive).GenerateDropOption(definition,item,NativeEquipmentUpgradeRules.For(archive,true),_random.GetRandInt);
        int durability=DamagedEndurance(definition.Durability,farming.DamagedEquipmentRatio,_random.GetRandInt(100));
        int levelDifference=level-definition.Grade;
        int quality=farming.GenerateEquipmentGrade(levelDifference,limit=>upgradeRandom.Draw(0,limit));
        int upgrade=definition.CanNormalUpgrade && item.AmplifyType==0 ?
            farming.GenerateUpgrade(definition.Rarity,levelDifference,limit=>upgradeRandom.Draw(0,limit)) : 0;
        return item with {AdditionalInfo=quality,Durability=durability,Attributes=(byte)(Math.Max(0,upgrade)&31)};
    }

    internal WorldItem CreateMonsterEquipment(NativeItemDefinition definition, int rarity,
        int gradeAddInfo, int upgrade, int damagedEquipmentRatio)
    {
        if (definition.Stackable || definition.InventoryCategory != 1 || definition.RandomOption
            || definition.AttachType != "[free]"
            || definition.EquipmentSlot != 11 && definition.EquipmentSlot is not (>= 13 and <= 22)
            || definition.Durability <= 0 || rarity is < 0 or > 1 || gradeAddInfo <= 0 || upgrade is < 0 or > 31
            || upgrade != 0 && !definition.CanNormalUpgrade)
            throw new InvalidDataException("Native monster equipment factory only supports ordinary, non-amplifiable PVF equipment.");

        // create_item(type=1) seeds add_info before make_item, clears the
        // amplifier, then applies serverparameter's durability reduction.
        // CEquipItem::make_item consumes a libc draw even though the monster
        // generator later replaces that seed with GenerateRandomUpgrade's grade.
        var item = CreateDefault(definition, 1, 0);
        int randomValue = _random.GetRandInt(100);
        int durability = DamagedEndurance(definition.Durability, damagedEquipmentRatio, randomValue);
        return item with
        {
            AdditionalInfo = gradeAddInfo,
            Attributes = unchecked((byte)((item.Attributes & 0xE0) | upgrade)),
            Durability = durability
        };
    }

    internal static int DamagedEndurance(int maximum, int damagedEquipmentRatio, int randomValue)
    {
        if (maximum < 0 || randomValue is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(randomValue));
        int enduranceRange = checked((int)((long)maximum * unchecked(100 - damagedEquipmentRatio) / 100));
        // Native truncates the complete sum, not the negative loss alone.
        int result = checked((int)(((long)maximum * 100 - (long)enduranceRange * randomValue) / 100));
        if (result < 0) return 1;
        return Math.Min(result, maximum);
    }

    private WorldItem CreateDefaultCore(NativeItemDefinition definition, int count, int slot, bool enforceStackLimit,
        int? addInfo = null, bool allowRandomOption=false)
    {
        if (count <= 0 || enforceStackLimit && count > definition.StackLimit || !definition.Stackable && count != 1)
            throw new InvalidDataException("原生物品创建数量与类型不符。");
        if (definition.InventoryCategory is 5 or 8
            || definition.InventoryCategory == 7 && !definition.IsSupportedCreatureSupply || definition.RandomOption && !allowRandomOption)
            throw new InvalidDataException("该物品须由独立宠物、时装或随机词条创建 owner 处理。");
        lock (_gate)
        {
            int now = unchecked((int)_time.GetUtcNow().ToUnixTimeSeconds());
            int itemAddInfo = definition.Stackable ? 0 : addInfo ?? _random.NextInt31();
            ushort avatarSelect = definition.Stackable ? (ushort)0 : unchecked((ushort)definition.Durability);
            byte attributes = 0, seal = !definition.Stackable && definition.AttachType == "[sealing]" ? (byte)1 : (byte)0;
            if (definition.Stackable || definition.UnsealPeriodDays == 0)
            {
                int expiration = definition.PeriodDays != 0 ? unchecked(now + 86400 * definition.PeriodDays) : definition.ExpirationDate;
                if (expiration != 0) avatarSelect = EncodeExpiration(expiration);
            }
            if (definition.Stackable && definition.AttachType == "[trade limit]")
                attributes = unchecked((byte)((definition.TradeLimitCount & 7) << 5));
            NativeItemIdentity? identity = null;
            if (!definition.Stackable && definition.EquipmentSlot is >= 0 and < 27
                && ((1u << definition.EquipmentSlot) & 0x03BFFC00u) != 0)
            {
                if (++_sequence > 0xEA5F) _sequence = 0;
                identity = new(_serverId, now, _sequence);
            }
            return new("main", slot, definition.Id, count, avatarSelect, definition.Stackable, definition.StackLimit)
            { AdditionalInfo = itemAddInfo, Attributes = attributes, SealState = seal, Identity = identity };
        }
    }
    internal static ushort EncodeExpiration(int unixTime) => unchecked((ushort)(unchecked(unixTime - 1151683200) / 86400));
}
