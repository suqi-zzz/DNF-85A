using System.Buffers.Binary;
using Native85Server.Protocol;
using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeMonsterItemPickupSelfTest
{
    internal static void Run()
    {
        ushort validCheck = Enumerable.Range(1, ushort.MaxValue)
            .Select(value => checked((ushort)value))
            .First(MonsterItemPickupPackets.IsEncodedCheckValid);
        using var writer = new PacketWriter();
        writer.U16(0x2345); writer.Byte(1); writer.Byte(3);
        writer.U16(0x1234); writer.U16(0x5678); writer.U16(validCheck);
        writer.U16(0x9ABC); writer.U16(0xDEF0); writer.U16(0x1357);
        byte[] plain = writer.ToArray();
        var parsed = MonsterItemPickupPackets.Read(plain);
        Check(parsed == new MonsterItemPickupRequest(0x2345, 1, 3, 0x1234, 0x5678,
                validCheck, 0x9ABC, 0xDEF0, 0x1357)
            && MonsterItemPickupPackets.IsEncodedCheckValid(parsed.EncodedCheck)
            && !MonsterItemPickupPackets.IsEncodedCheckValid(unchecked((ushort)(validCheck + 1))),
            "CMD43 consumes the native 16-byte drop UID/routing/rarity/validation/history/extra wire layout");
        bool truncatedRejected = false;
        try { _ = MonsterItemPickupPackets.Read(plain.AsSpan(0, 13).ToArray()); }
        catch (InvalidDataException) { truncatedRejected = true; }
        Check(truncatedRejected, "CMD43 rejects a truncated application request before any drop lookup");
        var groundItems = new NativeGroundItemRegistry(0);
        var groundItem = groundItems.Register(new WorldItem("main", 0, 8474, 1, 0, true, 9999999),
            62525, amplifierResolved: true);
        Check(groundItem.UniqueId == 0 && groundItems.TryGet(0, out var found) && ReferenceEquals(found, groundItem)
            && !groundItems.RemoveAfterCommit(0, groundItem with { })
            && groundItems.RemoveAfterCommit(0, groundItem) && !groundItems.TryGet(0, out _),
            "room-local ground-item registry preserves UID zero and consumes only the exact registered entry after commit");
        var nextDrop = groundItems.Register(new WorldItem("main", 0, 8474, 1, 0, true, 9999999),
            62525, amplifierResolved: true);
        Check(nextDrop.UniqueId == 1, "room-local drop UID advances without borrowing the player world UID allocator");
        byte[] getNotice = MonsterItemPickupPackets.SuccessNotification(groundItem, 0x1234, 65, 0);
        Check(getNotice.Length == 17 && getNotice[0] == 0 && getNotice[1] == 0
            && getNotice[2] == 0x34 && getNotice[3] == 0x12
            && BinaryPrimitives.ReadUInt16LittleEndian(getNotice.AsSpan(12)) == 0x1234
            && BinaryPrimitives.ReadUInt16LittleEndian(getNotice.AsSpan(14)) == 65
            && getNotice[16] == 0,
            "NOTI39 ordinary single-member item result retains eight dice slots, winner UID, inventory slot and item category");
        Check(MonsterItemPickupPackets.Error(4).SequenceEqual(new byte[] { 0, 4 }),
            "CMD43 inventory-capacity failure uses the native command-error prefix");
        byte[] goldPickup = MonsterItemPickupPackets.GoldSuccessNotification(
            groundItem with { Item = new WorldItem("ground", 0, 0, 1234, 0, true, int.MaxValue) },
            0x1234, 1000);
        Check(goldPickup.Length == 53 && goldPickup[4] == 1
            && BinaryPrimitives.ReadInt32LittleEndian(goldPickup.AsSpan(5)) == 1000
            && goldPickup[9] == 1 && goldPickup.AsSpan(18).ToArray().All(value => value == 0)
            && MonsterItemPickupPackets.MoneyFullNotification(1234, 1000)
                .SequenceEqual(new byte[] { 0, 0xD2, 0x04, 0, 0, 0xE8, 0x03, 0, 0 }),
            "single-member NOTI39 currency layout and money-cap notification report committed money");
        Console.WriteLine("PASS native CMD43 16-byte pickup request grammar and encoded-check predicate; no server drop is fabricated");

        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidDataException("Native monster-item-pickup selftest failed: " + name);
        }
    }
}
