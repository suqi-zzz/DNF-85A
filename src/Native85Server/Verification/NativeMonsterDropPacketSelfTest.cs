using System.Buffers.Binary;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeMonsterDropPacketSelfTest
{
    internal static void Run(NativePvfArchive archive)
    {
        var itemDefinitions = NativeItemCatalog.For(archive);
        var potion = itemDefinitions.Get(8474);
        var created = new NativeItemFactory(1, 5489).CreateMonsterStackable(potion, 1, 3);
        var drop = new NativeGroundDrop(0x2345, 62525, created.Item,
            created.AmplifierResolved, created.AmplifyType, created.AmplifyValue);
        byte[] row = MonsterDropPackets.BasicStackableRow(drop, potion);
        Check(row.Length == 29
            && BinaryPrimitives.ReadUInt16LittleEndian(row) == drop.UniqueId
            && BinaryPrimitives.ReadInt32LittleEndian(row.AsSpan(2)) == 8474
            && row[6] == 0 && BinaryPrimitives.ReadInt32LittleEndian(row.AsSpan(7)) == 1
            && row[13] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(14)) == 0
            && BinaryPrimitives.ReadInt32LittleEndian(row.AsSpan(16)) == 0
            && row[20] == 0 && row[21] == 0 && row[22] == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(23)) == 0
            && row[25] == 0 && row[26] == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(row.AsSpan(27)) == 62525,
            "NOTI38 basic stackable row matches append prefix, put_packet empty-option tail and monster source");
        byte[] zeroUidRow = MonsterDropPackets.BasicStackableRow(drop with { UniqueId = 0 }, potion);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(zeroUidRow) == 0,
            "NOTI38 preserves map-local UID zero, which native room initialization can allocate");
        byte[] goldRow = MonsterDropPackets.BasicGoldRow(drop with
        {
            UniqueId = 0,
            Item = new WorldItem("ground", 0, 0, 1234, 0, true, int.MaxValue)
        });
        Check(goldRow.Length == row.Length && BinaryPrimitives.ReadUInt16LittleEndian(goldRow) == 0
            && BinaryPrimitives.ReadInt32LittleEndian(goldRow.AsSpan(2)) == 0
            && BinaryPrimitives.ReadInt32LittleEndian(goldRow.AsSpan(7)) == 1234
            && BinaryPrimitives.ReadUInt16LittleEndian(goldRow.AsSpan(27)) == 62525,
            "NOTI38 serializes key-zero currency as an Inven_Item row with amount in add_info");
        byte[] notice = MonsterDropPackets.TutorialDieMonster(0x3456, 0, [drop], itemDefinitions);
        Check(notice.Length == 35 && BinaryPrimitives.ReadUInt16LittleEndian(notice) == 0x3456
            && notice[2] == 1 && notice[3] == 0x45 && notice[4] == 0x23
            && notice[32] == 0 && notice[33] == byte.MaxValue && notice[34] == 0,
            "NOTI38 one-drop ordinary branch preserves discriminator, no-role sentinel and no-hit field");

        bool unsupportedRejected = false;
        var equipmentDefinition = itemDefinitions.Get(100260012);
        try
        {
            _ = MonsterDropPackets.BasicStackableRow(drop with
            { Item = new WorldItem("main", 9, equipmentDefinition.Id, 1, equipmentDefinition.Durability) }, equipmentDefinition);
        }
        catch (InvalidDataException) { unsupportedRejected = true; }
        Check(unsupportedRejected,
            "NOTI38 equipment cannot be sent through the stackable-only Inven_Item row owner");
        var equipmentFactory = new NativeItemFactory(1, 5489);
        var equipment = equipmentFactory.CreateMonsterEquipment(
            equipmentDefinition, rarity: 0, gradeAddInfo: 23207, upgrade: 0, damagedEquipmentRatio: 0);
        var upgradedEquipment = equipmentFactory.CreateMonsterEquipment(
            equipmentDefinition, rarity: 0, gradeAddInfo: 23207, upgrade: 4, damagedEquipmentRatio: 0);
        var equipmentDrop = new NativeGroundDrop(0x2346, 62525, equipment,
            AmplifierResolved: true);
        byte[] equipmentRow = MonsterDropPackets.EquipmentRow(equipmentDrop with { Item = upgradedEquipment }, equipmentDefinition);
        Check(equipmentRow.Length == 29
            && BinaryPrimitives.ReadUInt16LittleEndian(equipmentRow) == equipmentDrop.UniqueId
            && BinaryPrimitives.ReadInt32LittleEndian(equipmentRow.AsSpan(2)) == equipmentDefinition.Id
            && equipmentRow[6] == 4
            && BinaryPrimitives.ReadInt32LittleEndian(equipmentRow.AsSpan(7)) == 23207
            && BinaryPrimitives.ReadUInt16LittleEndian(equipmentRow.AsSpan(11)) == upgradedEquipment.Durability
            && equipmentRow[13] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(equipmentRow.AsSpan(14)) == 0
            && equipmentRow[20] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(equipmentRow.AsSpan(27)) == 62525,
            "NOTI38 equipment row carries native grade AddInfo, upgrade bits, damaged durability and the complete empty type1 tail");
        unsupportedRejected = false;
        try
        {
            _ = new NativeItemFactory(1, 5489).CreateMonsterEquipment(
                equipmentDefinition, rarity: 2, gradeAddInfo: 23207, upgrade: 0, damagedEquipmentRatio: 0);
        }
        catch (InvalidDataException) { unsupportedRejected = true; }
        Check(unsupportedRejected,
            "type1 equipment factory refuses rare/unique rows until amplifier and LuckPoint spend owners are materialized");
        unsupportedRejected = false;
        try { _ = MonsterDropPackets.BasicStackableRow(drop with { AmplifierResolved = false }, potion); }
        catch (InvalidDataException) { unsupportedRejected = true; }
        Check(unsupportedRejected,
            "NOTI38 codec requires the type1 CItemAmplifier owner to resolve before encoding the Inven_Item tail");

        unsupportedRejected = false;
        try { _ = new NativeItemFactory(1, 5489).CreateMonsterStackable(equipmentDefinition, 1); }
        catch (InvalidDataException) { unsupportedRejected = true; }
        Check(unsupportedRejected,
            "monster type1 factory refuses equipment rather than applying non-native durability/amplifier defaults");
        Console.WriteLine("PASS NOTI38 basic-stackable drop row serializer and unsupported equipment rejection");

        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidDataException("Native monster-drop packet selftest failed: " + name);
        }
    }
}
