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

    internal WorldItem CreateDefault(NativeItemDefinition definition, int count, int slot)
        => CreateDefaultCore(definition, count, slot, true);

    // Native creation precedes inventory preflight. A pending oversized stack
    // remains an insertion attempt; it must never enter an owned WorldState.
    internal WorldItem CreateDefaultForInventoryAttempt(NativeItemDefinition definition, int count)
        => CreateDefaultCore(definition, count, 0, false);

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

    private WorldItem CreateDefaultCore(NativeItemDefinition definition, int count, int slot, bool enforceStackLimit)
    {
        if (count <= 0 || enforceStackLimit && count > definition.StackLimit || !definition.Stackable && count != 1)
            throw new InvalidDataException("原生物品创建数量与类型不符。");
        if (definition.InventoryCategory is 5 or 6 or 7 or 8 || definition.RandomOption)
            throw new InvalidDataException("该物品须由独立宠物、时装或随机词条创建 owner 处理。");
        lock (_gate)
        {
            int now = unchecked((int)_time.GetUtcNow().ToUnixTimeSeconds());
            int addInfo = definition.Stackable ? 0 : _random.NextInt31();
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
            { AdditionalInfo = addInfo, Attributes = attributes, SealState = seal, Identity = identity };
        }
    }
    internal static ushort EncodeExpiration(int unixTime) => unchecked((ushort)(unchecked(unixTime - 1151683200) / 86400));
}
