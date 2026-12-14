using Native85Server.Data;

namespace Native85Server.Protocol;

internal readonly record struct InventoryMoveRequest(byte SourceSpace, short SourceSlot, uint SourceItem,
    int SourceCount, byte DestinationSpace, short DestinationSlot, uint DestinationItem,
    int TargetAddInfo, byte ChannelSwitch, byte ExpansionSwitch);
internal readonly record struct InventoryConsumeItem(short DeleteType, short Slot, uint ItemId, int Count);
internal sealed record InventoryConsumeRequest(byte Space, InventoryConsumeItem[] Items, int Checksum);

internal static class InventoryPackets
{
    internal static (byte Space, ushort Slot) ReadLock(byte[] body)
    {
        var r = new PacketReader(body);
        var result = (r.Byte(), r.U16());
        r.EndWithCipherTail();
        return result;
    }

    internal static byte[] LockResult(CommandType action, byte space, ushort slot, byte error)
    {
        using var w = new PacketWriter();
        w.Byte(error == 0 ? (byte)1 : (byte)0);
        if (error != 0) w.Byte(error);
        else { w.Byte(space); w.U16(slot); }
        if (action == CommandType.ENUM_CMDPACKET_REQUEST_ITEM_UNLOCK)
            w.I32(error == 0 ? LocalStore.UnlockWaitSeconds : 0);
        return w.ToArray();
    }

    internal static byte ReadSortSpace(byte[] body)
    {
        var reader = new PacketReader(body);
        byte space = reader.Byte();
        reader.EndWithCipherTail();
        return space;
    }

    internal static byte[] LockList(WorldState state, long now, byte? space = null)
    {
        var locked = state.Items.Where(i => i.UnlockAtUtc.HasValue && (space == null || i.ItemSpace == space))
            .OrderBy(i => i.ItemSpace).ThenBy(i => i.Slot).ToArray();
        using var w = new PacketWriter();
        w.U16(checked((ushort)locked.Length));
        foreach (var item in locked)
        {
            w.Byte(item.ItemSpace); w.U16(checked((ushort)item.Slot));
            bool pending = item.UnlockAtUtc > 0;
            w.Byte(pending ? (byte)2 : (byte)1);
            if (pending) w.I32((int)Math.Clamp(item.UnlockAtUtc!.Value - now, 0, LocalStore.UnlockWaitSeconds));
        }
        return w.ToArray();
    }
    internal static byte[] UpdatedSlot(WorldState state, NativeItemRemoval change)
    {
        if (change.Space is not (0 or 3)) throw new InvalidDataException("未核验的原生物品更新空间。");
        var item = state.Items.SingleOrDefault(item => item.Location == (change.Space == 3 ? "equipment" : "main") && item.Slot == change.Slot);
        int id = item?.ItemId ?? -1, add = item?.WireAddInfo ?? 0, durability = item?.Durability ?? 0;
        if (change.Space == 0 && change.Slot is >= 0 and <= 2)
        {
            add = change.Slot switch { 0 => state.Money, 1 => state.Coins, _ => state.WinPoints };
            id = change.Slot; // native MakeItemPacket keeps currency IDs even for a zero balance
        }
        return UpdatedItem(change.Space, change.Slot, item, id, add, durability);
    }
    internal static byte[] UpdatedQuestMaterial(WorldItem item) => UpdatedItem(0, item.Slot, item, item.ItemId, item.Count, 0);
    internal static byte[] EnchantedEquipment(WorldState state, BeadRequest request)
    {
        using var writer = new PacketWriter();
        writer.Byte(0); writer.U16(2);
        foreach (ushort slot in new[] {request.TargetSlot, request.BeadSlot})
        {
            byte[] update = UpdatedSlot(state, new(0, slot, 0));
            writer.Bytes(update[3..]);
        }
        return writer.ToArray();
    }
    internal static int ReadCargoMoney(byte[] body)
    {
        var reader = new PacketReader(body);
        int amount = reader.I32();
        reader.EndWithCipherTail();
        return amount;
    }

    internal static byte[] CargoCost(WorldState state, NativeItemRemoval? material)
    {
        var money = UpdatedSlot(state, new(0, 0, 0));
        if (material == null) return money;
        var changed = UpdatedSlot(state, material);
        using var writer = new PacketWriter();
        writer.Byte(0); writer.U16(2);
        writer.Bytes(changed[3..]); writer.Bytes(money[3..]);
        return writer.ToArray();
    }
    internal static byte[] UpdatedCreature(WorldState state, int slot, NativePvfArchive archive)
    {
        var item = state.Items.SingleOrDefault(row => row.Location == "creature" && row.Slot == slot);
        if (item?.Creature == null) throw new InvalidDataException("宠物增量缺少存档记录。");
        using var w = new PacketWriter(); w.Byte(7); w.U16(1); w.U16((ushort)slot);
        w.I32(item.ItemId); w.I32(item.AdditionalInfo); w.Byte(item.Attributes); w.U16((ushort)item.Durability);
        w.Byte(item.SealState); w.I32(0); w.Byte(0); w.U16(0); w.Byte(0); w.I32(0); w.Byte(0); w.U16(0); w.Byte(0);
        return w.ToArray();
    }
    internal static byte[] RemovedSlot(byte space,int slot) => UpdatedItem(space,slot,null,-1,0,0);
    private static byte[] UpdatedItem(byte space, int slot, WorldItem? item, int id, int add, int durability)
    {
        using var w = new PacketWriter(); w.Byte(space); w.U16(1); w.U16(checked((ushort)slot));
        w.I32(id); w.I32(add); w.Byte(item?.Attributes ?? 0); w.U16(checked((ushort)durability));
        w.Byte(item?.SealState ?? 0); w.I32(item?.Enchantment ?? 0); w.Byte(item?.DisplayAmplifyType ?? 0); w.U16(item?.DisplayAmplifyValue ?? 0);
        WorldPackets.WriteChronicle(w,item);
        WorldPackets.ItemTail(w, item);
        return w.ToArray();
    }

    internal static InventoryConsumeRequest ReadConsume(byte[] body)
    {
        var r = new PacketReader(body);
        byte space = r.Byte(), count = r.Byte();
        if (count is 0 or > 100) throw new InvalidDataException("物品消耗记录数无效。");
        var items = new InventoryConsumeItem[count];
        for (int i = 0; i < count; i++)
            items[i] = new(unchecked((short)r.U16()), unchecked((short)r.U16()), r.U32(), r.I32());
        int checksum = r.I32(); r.EndWithCipherTail();
        return new(space, items, checksum);
    }
    internal static byte[] ConsumeResult(InventoryConsumeRequest request, byte error)
    {
        using var w = new PacketWriter();
        if (error != 0) { w.Byte(0); w.Byte(error); w.Byte(request.Space); }
        else
        {
            w.Byte(1); w.Byte(request.Space); w.Byte(checked((byte)request.Items.Length));
            foreach (var item in request.Items) { w.U16(unchecked((ushort)item.Slot)); w.I32(item.Count); w.U16(unchecked((ushort)item.DeleteType)); }
        }
        return w.ToArray();
    }
    internal static InventoryMoveRequest ReadMove(byte[] body)
    {
        var r = new PacketReader(body);
        var move = new InventoryMoveRequest(r.Byte(), unchecked((short)r.U16()), r.U32(), r.I32(),
            r.Byte(), unchecked((short)r.U16()), r.U32(), r.I32(), r.Byte(), r.Byte());
        r.EndWithCipherTail();
        return move;
    }
    internal static byte[] MoveResult(InventoryMoveRequest move, byte error, short destination)
    {
        using var w = new PacketWriter();
        if (error != 0)
        {
            w.Byte(0); w.Byte(error); w.Byte(move.SourceSpace); w.Byte(move.DestinationSpace);
        }
        else
        {
            w.Byte(1); w.Byte(move.SourceSpace); w.U16(unchecked((ushort)move.SourceSlot)); w.I32(move.SourceCount);
            w.Byte(move.DestinationSpace); w.U16(unchecked((ushort)destination));
        }
        return w.ToArray();
    }
    internal static byte[] TutorialReward(IReadOnlyList<ItemGrant> items, WorldState state)
    {
        using var w = new PacketWriter();
        w.Byte(1); w.Byte(checked((byte)items.Count));
        foreach (var item in items)
        {
            var stored = state.Items.Single(entry => entry.Location == "main" && entry.Slot == item.Slot && entry.ItemId == item.ItemId);
            w.U16(checked((ushort)item.Slot)); w.I32(item.ItemId); w.I32(stored.Stackable ? item.Count : stored.AdditionalInfo);
        }
        return w.ToArray();
    }

    internal static byte AppearanceAttributes(int slot, byte attributes, bool suppressUpgrades) =>
        suppressUpgrades && (slot == 11 || slot is >= 13 and <= 22) ? (byte)(attributes & 0xe0) : attributes;

    internal static void CompactEquipment(PacketWriter w, IEnumerable<EquipmentAppearance> source, bool minimum, bool suppressUpgrades)
    {
        var equipment = source.Where(item => item.Slot is >= 0 and <= 12).OrderBy(item => item.Slot).ToArray();
        w.Byte(checked((byte)equipment.Length));
        foreach (var item in equipment)
        {
            // Native MakeEquipList(false, USERINFO 0/2): 22-byte record.
            w.Byte(checked((byte)item.Slot)); w.I32(!minimum && item.ClearAvatar!=0 ? item.ClearAvatar : item.ItemId);
            w.I32(4); w.U32(item.Expansion);
            int upgrade = AppearanceAttributes(item.Slot, item.Attributes, suppressUpgrades) & 0x1f;
            w.Byte((byte)((upgrade << 1) | (item.Amplified ? 1 : 0))); w.I32(item.ClearAvatar); w.I32(0);
        }
        if (minimum)
        {
            w.I32(equipment.FirstOrDefault(i=>i.Slot==8 && i.FullOverlay).ItemId);
            w.Byte(suppressUpgrades ? (byte)0 : equipment.FirstOrDefault(i=>i.Slot==11).Forging);
        }
    }
}
