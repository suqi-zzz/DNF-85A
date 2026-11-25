using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeDungeonRewardPacketSelfTest
{
    internal static void Run(NativePvfArchive archive, LoadedCharacter role)
    {
        var catalog = NativeItemCatalog.For(archive); var factory = new NativeItemFactory(17, 1);
        var boots = factory.CreateDefault(catalog.Get(100260012), 1, 9);
        var potion = factory.CreateDefault(catalog.Get(8474), 2, 3);
        var reward = new NativeCardReward(26, boots);
        byte[] zeroCurrency = InventoryPackets.UpdatedSlot(role.State with { Money = 0 }, new(0, 0, 0));
        Check(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(zeroCurrency.AsSpan(5)) == 0
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(zeroCurrency.AsSpan(9)) == 0,
            "native currency slot0 keeps item ID0 even at a zero balance");
        byte[] coins = InventoryPackets.UpdatedSlot(role.State with { Coins = 17 }, new(0, 1, 0));
        Check(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(coins.AsSpan(5)) == 1
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(coins.AsSpan(9)) == 17,
            "native currency slot1 updates the actual combined coin balance rather than deleting an inventory item");
        var preview = reward.Preview(role.State, catalog);
        Check(ReferenceEquals(preview, reward) && preview.Item == boots,
            "a successful native preflight keeps the same already-generated item without an inventory grant");
        var full = role.State with { Items = Enumerable.Range(3, 6).Concat(Enumerable.Range(9, 40))
            .Select(slot => boots with { Slot = slot }).ToArray() };
        Check(reward.Preview(full, catalog) == new NativeCardReward(26, null) && reward.Item == boots,
            "a full ordinary inventory clears only the preview item and retains the native money pair");

        var experience = new NativeClearExperienceResult(999, 1, 4, Enumerable.Range(1, 21).Select(value => (uint)value).ToArray());
        var presentation = new NativeClearRewardPresentation(experience, [new(3, potion, 0, 0)],
            [preview, new(0, null), null, null], NativeClearRewardRules.Load(archive).GoldCardCommission(1),
            [null, new(9, potion), null, null], 37, true, false, true);
        byte[] body = DungeonRewardPackets.ClearReward(presentation);
        using (var reader = new BinaryReader(new MemoryStream(body)))
        {
            // Follow the current 0x58F0F0 consumer: no leading ACK byte,
            // 21 independent dwords, event after the fourth, then quest rows.
            for (uint index = 1; index <= 21; index++)
            {
                Check(reader.ReadUInt32() == index, "the full native EXP component order");
                if (index == 4) Check(reader.ReadByte() == 4, "event byte follows exactly four EXP dwords");
            }
            Check(reader.ReadByte() == 1 && reader.ReadUInt16() == 3 && reader.ReadInt32() == 8474
                && reader.ReadInt32() == 2 && reader.ReadUInt16() == 0 && reader.ReadByte() == 0 && reader.ReadUInt16() == 0,
                "quest row carries slot/item/add-info/durability/amplification with native widths");
            Check(reader.ReadByte() == 2 && reader.ReadInt32() == 0 && reader.ReadInt32() == 26
                && reader.ReadInt32() == boots.ItemId && reader.ReadInt32() == boots.AdditionalInfo,
                "normal card carries money and the original generated equipment seed");
            Check(reader.ReadByte() == 1 && reader.ReadInt32() == 0 && reader.ReadInt32() == 0,
                "a present zero-money card remains distinct from an absent party slot");
            Check(reader.ReadBytes(6).All(value => value == 0) && reader.ReadInt32() == 100
                && reader.ReadBytes(8).All(value => value == 0) && reader.ReadByte() == 0,
                "normal tail padding, actual PVF fee and the independent empty eight-slot group align");
            Check(reader.ReadByte() == 2 && reader.ReadInt32() == 0 && reader.ReadInt32() == 9
                && reader.ReadInt32() == 8474 && reader.ReadInt32() == 2 && reader.ReadBytes(6).All(value => value == 0)
                && reader.ReadInt32() == 37 && reader.ReadBytes(3).SequenceEqual(new byte[] { 1, 0, 1 })
                && reader.BaseStream.Position == reader.BaseStream.Length,
                "the independent special-card group and exact hell/party/death tail consume the complete NOTI35 body");
        }
        var empty = presentation with { QuestItems = [], NormalCards = new NativeCardReward?[4], SpecialCards = new NativeCardReward?[4] };
        Check(DungeonRewardPackets.ClearReward(empty).Length == 121,
            "the empty-party NOTI35 grammar has121 body bytes, independently of actual reward amounts");
        var tired = role with { State = role.State with { Fatigue = role.State.MaximumFatigue } };
        Check(Convert.ToHexString(DungeonRewardPackets.OrdinaryCardRights([role, tired, null, null]))
            == "0101000000FFFFFFFF0000000000000000", "ordinary rights contain all eight u16 values including absent and exhausted seats");
        var lowered = role with { State = tired.State with { MaximumFatigue = (ushort)(tired.State.Fatigue - 1) } };
        Check(BitConverter.ToUInt16(DungeonRewardPackets.OrdinaryCardRights([lowered, null, null, null]), 1) == 1,
            "ordinary card rights compare for equality when a changed event cap falls below consumed fatigue");
        byte[] selected = DungeonRewardPackets.SelectedCards([new(0, 0, new(50, potion), 1),
            new(255, 255, null, 0), new(255, 255, null, 0), new(255, 255, null, 0)]);
        Check(selected.Length == 49 && selected[0] == 1 && selected[1] == 0 && selected[2] == 0 && selected[3] == 2
            && selected.AsSpan(33).SequenceEqual(Convert.FromHexString("FFFF0000FFFF0000FFFF0000FFFF0000")),
            "CMD71 ACK preserves four authoritative card rows and four empty EXE UI rows");
        Check(DungeonRewardPackets.ReadSelect([1, 3, 0xA5, 0xA5]) == new NativeCardSelectRequest(1, 3),
            "ordinary two-byte selection accepts nonzero cipher padding without a one-byte SAO shortcut");
        Console.WriteLine("PASS 完整NOTI35及CMD70/71协议、成品奖励容量预检；生产结算/费用/领奖状态机仍待接入");
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native reward packet selftest failed: " + operation); }
}
