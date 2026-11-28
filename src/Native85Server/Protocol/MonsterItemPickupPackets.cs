namespace Native85Server.Protocol;

internal sealed record MonsterItemPickupRequest(ushort DropUniqueId, byte RoutingFlag,
    byte ClientRarity, ushort ValidationX, ushort ValidationY, ushort EncodedCheck,
    ushort HistoryX, ushort HistoryY, ushort Extra);

/// <summary>Native CMD43 reader and its anti-hack checksum predicate.</summary>
internal static class MonsterItemPickupPackets
{
    internal static MonsterItemPickupRequest Read(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new MonsterItemPickupRequest(reader.U16(), reader.Byte(), reader.Byte(),
            reader.U16(), reader.U16(), reader.U16(), reader.U16(), reader.U16(), reader.U16());
        reader.EndWithCipherTail();
        return request;
    }

    internal static bool IsEncodedCheckValid(ushort value)
    {
        ushort quotient = unchecked((ushort)((9363u * value) >> 16));
        ushort half = unchecked((ushort)(value - quotient)); half >>= 1;
        ushort folded = unchecked((ushort)(half + quotient)); folded >>= 2;
        return value == unchecked((ushort)(7 * folded));
    }

    internal static byte[] Error(byte error) => [0, error];

    internal static byte[] SuccessNotification(NativeGroundDrop drop, ushort pickerUid,
        short destinationSlot, byte category, ushort? winner = null, IReadOnlyList<byte>? dice = null)
    {
        using var writer = new PacketWriter();
        writer.U16(drop.UniqueId);
        writer.U16(pickerUid);
        for (int seat = 0; seat < 8; seat++) writer.Byte(dice != null && seat < dice.Count ? dice[seat] : (byte)0);
        writer.U16(winner ?? pickerUid);
        writer.U16(unchecked((ushort)destinationSlot));
        writer.Byte(category);
        return writer.ToArray();
    }

    internal static byte[] GoldSuccessNotification(NativeGroundDrop drop, ushort pickerUid, int gained)
        => GoldSuccessNotification(drop, pickerUid, new int?[] { gained });

    internal static byte[] GoldSuccessNotification(NativeGroundDrop drop, ushort pickerUid, IReadOnlyList<int?> gains)
    {
        if (drop.Item.ItemId != 0 || !drop.Item.Stackable || gains.Any(gained => gained < 0))
            throw new InvalidDataException("NOTI39 gold result does not match its server-owned map item.");
        using var writer = new PacketWriter();
        writer.U16(drop.UniqueId); writer.U16(pickerUid);
        for (int seat = 0; seat < 8; seat++)
        {
            int? gained = seat < gains.Count ? gains[seat] : null;
            writer.Byte((byte)(gained.HasValue ? 1 : 0)); writer.I32(gained ?? 0);
            if (gained.HasValue) { writer.Byte(1); writer.I32(0); writer.I32(0); }
        }
        return writer.ToArray();
    }

    internal static byte[] MoneyFullNotification(int requested, int gained)
    {
        if (requested <= gained || gained < 0) throw new ArgumentOutOfRangeException(nameof(gained));
        using var writer = new PacketWriter(); writer.Byte(0); writer.I32(requested); writer.I32(gained);
        return writer.ToArray();
    }
}
