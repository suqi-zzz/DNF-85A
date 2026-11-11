using Native85Server.Data;

namespace Native85Server.Protocol;

internal sealed record NativeGroundDrop(ushort UniqueId, ushort MonsterType, WorldItem Item,
    bool AmplifierResolved = false, byte AmplifyType = 0, ushort AmplifyValue = 0,
    sbyte PacketValue01 = 0);

/// <summary>Wire owner for NOTI38 rows whose native Inven_Item has no random-option or equipment tail.</summary>
internal static class MonsterDropPackets
{
    internal static byte[] BasicGoldRow(NativeGroundDrop drop)
    {
        var item = drop.Item;
        if (!item.Stackable || item.ItemId != 0 || item.Count <= 0 || item.Attributes != 0
            || item.SealState != 0 || item.Identity != null || !drop.AmplifierResolved
            || drop.AmplifyType != 0 || drop.AmplifyValue != 0)
            throw new InvalidDataException("NOTI38 currency row cannot represent the supplied native item state.");
        using var writer = new PacketWriter();
        writer.U16(drop.UniqueId); writer.I32(0); writer.Byte(0); writer.I32(item.Count);
        writer.U16(0); writer.Byte(0); writer.U16(0); writer.I32(0); writer.Byte(0);
        writer.Byte(0); writer.Byte(0); writer.U16(0); writer.Byte(0); writer.Byte(0);
        writer.U16(drop.MonsterType);
        return writer.ToArray();
    }

    internal static byte[] BasicStackableRow(NativeGroundDrop drop, NativeItemDefinition definition)
    {
        var item = drop.Item;
        if (!definition.Stackable || !item.Stackable || item.ItemId != definition.Id
            || definition.RandomOption || definition.AttachType == "[trade limit]"
            || !drop.AmplifierResolved || drop.AmplifyType != 0 || drop.AmplifyValue != 0
            || item.Attributes != 0 || item.SealState != 0 || item.Identity != null
            || item.Count is <= 0 or > 999 || item.Count > definition.StackLimit)
            throw new InvalidDataException("NOTI38 basic stackable row cannot represent the supplied native item state.");

        using var writer = new PacketWriter();
        writer.U16(drop.UniqueId);
        writer.I32(item.ItemId);
        writer.Byte(item.Attributes);
        writer.I32(item.Count);
        writer.U16(checked((ushort)item.Durability));
        writer.Byte(drop.AmplifyType);
        writer.U16(drop.AmplifyValue);
        writer.I32(0); // ChronicleRandomOptionInfo value
        writer.Byte(0); // empty RandomOption fields
        writer.Byte(0); // UpgradeSeparate
        writer.Byte(0); // no trade restriction
        writer.U16(0); // no equipment growth progress
        writer.Byte(0); // no maintained growth fatigue
        writer.Byte(0); // not an avatar with extension records
        writer.U16(drop.MonsterType);
        return writer.ToArray();
    }

    internal static byte[] EquipmentRow(NativeGroundDrop drop, NativeItemDefinition definition)
    {
        var item = drop.Item;
        if (definition.Stackable || item.Stackable || item.ItemId != definition.Id
            || definition.InventoryCategory != 1 || definition.RandomOption
            || definition.AttachType != "[free]"
            || !NativeItemFarmingRules.IsEquipmentGradeId(item.AdditionalInfo)
            || item.Identity == null || item.Attributes > 31 || item.Durability > definition.Durability
            || item.Count != 1 || item.StackLimit != 1 || item.SealState != 0 || item.Durability < 0
            || (item.Attributes & 0x1F) != 0 && !definition.CanNormalUpgrade
            || !drop.AmplifierResolved || drop.AmplifyType != 0 || drop.AmplifyValue != 0)
            throw new InvalidDataException("NOTI38 equipment row cannot represent the supplied ordinary type1 item state.");

        using var writer = new PacketWriter();
        writer.U16(drop.UniqueId);
        writer.I32(item.ItemId);
        writer.Byte(item.Attributes);
        writer.I32(item.AdditionalInfo);
        writer.U16(checked((ushort)item.Durability));
        writer.Byte(0); // low-rarity type1 equipment is not amplifier-investable
        writer.U16(0);
        writer.I32(0); // empty ChronicleRandomOptionInfo
        writer.Byte(0); // empty RandomOption
        writer.Byte(0); // no UpgradeSeparate state
        writer.Byte(0); // free/sealing ordinary equipment has no trade restriction
        writer.U16(0); // no equipment growth progress
        writer.Byte(0); // no maintained growth fatigue
        writer.Byte(0); // not an avatar with extension records
        writer.U16(drop.MonsterType);
        return writer.ToArray();
    }

    internal static byte[] TutorialDieMonster(ushort monsterUid, byte monsterKind,
        IReadOnlyList<NativeGroundDrop> drops, NativeItemCatalog items, int keyCount = -1)
    {
        if (drops.Count > byte.MaxValue || keyCount is < -1 or > 255)
            throw new InvalidDataException("NOTI38 drop count or key count is out of range.");
        int role = monsterKind is >= 5 and <= 8 ? monsterKind - 5 : monsterKind;
        if (role != 0 && keyCount < 0)
            throw new InvalidDataException("NOTI38 boss/role deaths require the native key-count context.");
        using var writer = new PacketWriter();
        writer.U16(monsterUid);
        writer.Byte(checked((byte)drops.Count));
        foreach (var drop in drops)
        {
            if (drop.Item.ItemId == 0) writer.Bytes(BasicGoldRow(drop));
            else
            {
                var definition = items.Get(drop.Item.ItemId);
                writer.Bytes(definition.Stackable
                    ? BasicStackableRow(drop, definition)
                    : EquipmentRow(drop, definition));
            }
        }
        writer.Byte(0); // ordinary dungeon death branch
        writer.Byte(role != 0 ? checked((byte)keyCount) : byte.MaxValue);
        writer.Byte(0); // PVF map monsters do not use no-hit animation
        return writer.ToArray();
    }
}
