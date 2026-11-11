using System.Buffers.Binary;
using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeItemFactorySelfTest
{
    internal static void Run(NativePvfArchive archive, LoadedCharacter fixture)
    {
        var legacy = new NativeLibcRandom(1);
        int[] known = [1804289383, 846930886, 1681692777, 1714636915, 1957747793];
        Check(known.All(expected => legacy.NextInt31() == expected), "portable native libc rand stream matches independent seed1 vectors");
        var time = new FixedTime(); var factory = new NativeItemFactory(17, 1, time);
        var catalog = NativeItemCatalog.For(archive); var boots = catalog.Get(100260012);
        var first = factory.CreateDefault(boots, 1, 9); var second = factory.CreateDefault(boots, 1, 10);
        Check(first.AdditionalInfo == known[0] && second.AdditionalInfo == known[1] && first.WireAddInfo != first.Count
            && first.Durability == 20 && first.Attributes == 0 && first.SealState == 0
            && first.Identity == new NativeItemIdentity(17, (int)time.GetUtcNow().ToUnixTimeSeconds(), 1)
            && second.Identity?.Sequence == 2,
            "real default equipment prototypes create independent seeds, PVF endurance and native ten-byte identity fields");
        var typeOneFactory = new NativeItemFactory(18, 1, time);
        var monsterEquipment = typeOneFactory.CreateMonsterEquipment(boots, rarity: 0,
            gradeAddInfo: 23207, upgrade: 4, damagedEquipmentRatio: 100);
        Check(boots.CanNormalUpgrade && monsterEquipment.AdditionalInfo == 23207
            && monsterEquipment.Attributes == 4 && monsterEquipment.Durability == boots.Durability
            && monsterEquipment.Identity == new NativeItemIdentity(18, (int)time.GetUtcNow().ToUnixTimeSeconds(), 1),
            "85A type1 low-rarity equipment keeps GenerateRandomUpgrade grade/AddInfo, upgrade bits, full-endurance boundary and its identity");
        var impossibleUpgradeBoots = boots with { ImpossibleUpgrade = true };
        bool impossibleUpgradeRejected = false;
        try
        {
            _ = typeOneFactory.CreateMonsterEquipment(impossibleUpgradeBoots, rarity: 0,
                gradeAddInfo: 23207, upgrade: 4, damagedEquipmentRatio: 100);
        }
        catch (InvalidDataException) { impossibleUpgradeRejected = true; }
        Check(!impossibleUpgradeBoots.CanNormalUpgrade && impossibleUpgradeRejected,
            "PVF impossible-contents upgrade flag owns the CEquipItem checkItemUpgradePossible rejection");
        var damagedEquipment = new NativeItemFactory(19, 1, time).CreateMonsterEquipment(boots, rarity: 0,
            gradeAddInfo: 23207, upgrade: 0, damagedEquipmentRatio: 0);
        Check(damagedEquipment.Durability is >= 0 and <= 20,
            "type1 equipment durability applies the PVF damage ratio within the prototype endurance bounds");
        Check(NativeItemFactory.DamagedEndurance(20, 0, 0) == 20
            && NativeItemFactory.DamagedEndurance(20, 0, 99) == 0
            && NativeItemFactory.DamagedEndurance(20, 0, 100) == 0
            && NativeItemFactory.DamagedEndurance(20, 50, 99) == 10
            && NativeItemFactory.DamagedEndurance(20, 100, 99) == 20
            && NativeItemFactory.DamagedEndurance(20, 150, 50) == 20
            && NativeItemFactory.DamagedEndurance(20, -50, 99) == 1,
            "type1 damage formula truncates the complete remaining endurance and preserves the inclusive random endpoint");
        var expectedDraws = new NativeLibcRandom(1);
        _ = expectedDraws.GetRandInt(0); // make_item's temporary seed
        _ = expectedDraws.GetRandInt(100); // damaged endurance
        Check(typeOneFactory.Random.NextInt31() == expectedDraws.NextInt31(),
            "type1 creation consumes the discarded make_item seed before the damage draw without shifting libc state");
        // Counterfactual prototype variants and all participant/item states
        // below are isolated calculation fixtures, never real player records.
        var sealedBoots = factory.CreateDefault(boots with { AttachType = "[sealing]" }, 1, 9);
        var potion = catalog.Get(8474);
        var timedPotion = factory.CreateDefault(potion with { PeriodDays = 3, AttachType = "[trade limit]", TradeLimitCount = 5 }, 2, 3);
        ushort expectedDate = unchecked((ushort)(((int)time.GetUtcNow().ToUnixTimeSeconds() + 3 * 86400 - 1151683200) / 86400));
        Check(sealedBoots.SealState == 1 && sealedBoots.AdditionalInfo == known[2]
            && timedPotion.WireAddInfo == 2 && timedPotion.AdditionalInfo == 0 && timedPotion.Attributes == 160
            && timedPotion.Durability == expectedDate && timedPotion.Identity == null,
            "native sealing, trade-limit bits and packed expiry use their separate fields instead of inventory quantity");
        var deferred = factory.CreateDefault(boots with { PeriodDays = 3, UnsealPeriodDays = 7 }, 1, 10);
        Check(deferred.Durability == boots.Durability, "an after-unsealing lifetime is not started by the default creation owner");

        var state = fixture.State with { Items = [..fixture.State.Items, sealedBoots, timedPotion] };
        byte[] slot = InventoryPackets.UpdatedSlot(state, new(0, 9, 0));
        Check(BinaryPrimitives.ReadInt32LittleEndian(slot.AsSpan(9)) == sealedBoots.AdditionalInfo
            && slot[13] == sealedBoots.Attributes && BinaryPrimitives.ReadUInt16LittleEndian(slot.AsSpan(14)) == 20 && slot[16] == 1,
            "NOTI14 publishes the stored equipment seed, attributes, endurance and seal state");
        byte[] inventory = WorldPackets.Inventory(state);
        const int firstMain = 5 + 3 * 32; // source item-list header and three native currency records
        Check(BinaryPrimitives.ReadUInt16LittleEndian(inventory.AsSpan(firstMain)) == 3
            && BinaryPrimitives.ReadInt32LittleEndian(inventory.AsSpan(firstMain + 6)) == 2
            && inventory[firstMain + 10] == 160
            && BinaryPrimitives.ReadUInt16LittleEndian(inventory.AsSpan(firstMain + 11)) == expectedDate,
            "NOTI13 preserves a timed stack's amount and expiry rather than publishing an equipment-style seed");
        var restored = JsonSerializer.Deserialize<WorldState>(JsonSerializer.Serialize(state))!;
        Check(restored.Items.SequenceEqual(state.Items), "all created-item intrinsic fields survive the actual world-state JSON format");
        var gearAck = InventoryPackets.TutorialReward([new(9, sealedBoots.ItemId, 1)], state);
        var stackAck = InventoryPackets.TutorialReward([new(3, timedPotion.ItemId, 1)], state);
        Check(BinaryPrimitives.ReadInt32LittleEndian(gearAck.AsSpan(8)) == sealedBoots.AdditionalInfo
            && BinaryPrimitives.ReadInt32LittleEndian(stackAck.AsSpan(8)) == 1,
            "reward callbacks report a gear seed or the actual stack delta independently of the current total");
        Console.WriteLine("PASS 原生默认/type1物品创建、装备damage ratio、grade/upgrade/标识、堆叠期限、库存字段与JSON持久化；独立宠物/时装创建仍待其owner");
    }
    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 8, 0, 0, 0, TimeSpan.Zero);
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native item factory selftest failed: " + operation); }
}
