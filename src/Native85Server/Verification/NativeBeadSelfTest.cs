using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeBeadSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var template = CharacterTemplates.Load(archive)[0];
        var account = store.Login("bead-test", 20, 1);
        if (store.Create(account, "Enchant"u8.ToArray(), template) != 0) throw new InvalidDataException("宝珠夹具建角失败。");
        var role = store.Characters(account.Id).Single();
        LoadedCharacter Reload() => store.LoadCharacter(account.Id, role.Id, template, archive);
        var initial = Reload();
        var weapon = initial.State.Items.Single(item => item.Location == "equipment" && item.Slot == 11);
        var armor = initial.State.Items.Single(item => item.Location == "equipment" && item.Slot == 15);
        var catalog = NativeItemCatalog.For(archive);
        const int beadId = 2600294;
        var pickup = store.PickupMonsterStackable(account.Id, role.Id, template, archive,
            new WorldItem("ground", 0, beadId, 2, 0, true, catalog.Get(beadId).StackLimit));
        if (pickup.Error != 0) throw new InvalidDataException("宝珠未入包。");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
        {
            await client.Login(account.Login); await client.Select();
            async Task Unequip(WorldItem item, ushort slot)
            {
                using var w = new PacketWriter(); w.Byte(3); w.U16((ushort)item.Slot); w.I32(item.ItemId); w.I32(1);
                w.Byte(0); w.U16(slot); w.I32(0); w.I32(0); w.Byte(0); w.Byte(0);
                await client.Send(19, w.ToArray());
                if ((await client.ReadUntil(1,19)).Body[0] != 1) throw new InvalidDataException("无法将测试装备放入背包。");
            }
            await Unequip(weapon, 9); await Unequip(armor, 10);
            byte[] Request(ushort target)
            {
                using var w = new PacketWriter(); w.Byte(0); w.U16((ushort)pickup.DestinationSlot); w.Byte(0); w.U16(target);
                return w.ToArray();
            }
            await client.Send(271, Request(10));
            if ((await client.ReadUntil(1,271)).Body[1] != 23) throw new InvalidDataException("武器宝珠可用于防具。");
            byte[] frame = client.Encode(271, Request(9));
            await client.Write(frame);
            var update = new PacketReader((await client.ReadUntil(0,14)).Body);
            if (update.Byte()!=0 || update.U16()!=2 || update.U16()!=9 || update.I32()!=weapon.ItemId)
                throw new InvalidDataException("附魔双格更新不正确。");
            update.I32(); update.Byte(); update.U16(); update.Byte();
            if (update.I32()!=3600 || (await client.ReadUntil(1,271)).Body[0]!=1) throw new InvalidDataException("客户端未收到实际卡片。");
            await client.Write(frame); await client.Send(439,[]); await client.ReadUntil(1,439);
        }
        var saved = Reload().State;
        if (saved.Items.Single(i=>i.Slot==9 && i.Location=="main").Enchantment!=3600 ||
            saved.Items.Single(i=>i.ItemId==beadId).Count!=1) throw new InvalidDataException("附魔或宝珠消耗未完整保存。");
        Console.WriteLine("PASS bead target type, two-slot inventory update, exact card, persistence and replay");
    }
}
