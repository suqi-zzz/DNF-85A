using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeCapacityTicketSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var template = CharacterTemplates.Load(archive)[0];
        var account = store.Login("capacity-ticket", 20, 1);
        if (store.Create(account, "Capacity"u8.ToArray(), template) != 0) throw new InvalidDataException("容量夹具。");
        var role = store.Characters(account.Id).Single();
        short Grant(int id, int count)
        {
            var definition = NativeItemCatalog.For(archive).Get(id);
            var pickup = store.PickupMonsterStackable(account.Id, role.Id, template, archive,
                new WorldItem("ground", 0, id, count, 0, true, definition.StackLimit));
            if (pickup.Error != 0) throw new InvalidDataException("扩容券未放入夹具背包。");
            return checked((short)pickup.DestinationSlot);
        }
        short cargoSlot = Grant(2660417, 1), inventorySlot = Grant(2660298, 3);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await client.Login(account.Login); await client.Select();
        async Task Capacity(ushort type, ushort slots)
        {
            var r = new PacketReader((await client.ReadUntil(0,66)).Body);
            if (r.U16() != type || r.U16() != slots) throw new InvalidDataException("扩容通知的容量或空间不正确。");
        }
        await client.Send(405, BitConverter.GetBytes(inventorySlot));
        if (!(await client.ReadUntil(1,405)).Body.AsSpan().StartsWith(new byte[] { 0, 17 }))
            throw new InvalidDataException("背包扩容券可用于金库。");
        await client.Send(405, BitConverter.GetBytes(cargoSlot)); await Capacity(1, 24);
        var first = client.Encode(428, BitConverter.GetBytes(inventorySlot));
        await client.Write(first); await Capacity(11, 8);
        await client.Write(first);
        if (!(await client.ReadUntil(1,428)).Body.AsSpan().StartsWith(new byte[] { 0, 19 }))
            throw new InvalidDataException("背包扩容重放。");
        await client.Send(428, BitConverter.GetBytes(inventorySlot)); await Capacity(11, 16);
        await client.Send(428, BitConverter.GetBytes(inventorySlot));
        if (!(await client.ReadUntil(1,428)).Body.AsSpan().StartsWith(new byte[] { 0, 19 }))
            throw new InvalidDataException("背包超过最大容量。");
        var state = store.LoadCharacter(account.Id, role.Id, template, archive).State;
        if (state.CargoCapacity != 24 || state.InventoryCapacity != 16 ||
            state.Items.Any(i => i.ItemId == 2660417) || state.Items.Single(i => i.ItemId == 2660298).Count != 1)
            throw new InvalidDataException("扩容后物品和容量存档不一致。");
        Console.WriteLine("PASS cargo and inventory tickets, native capacity notifications, cap, replay and inventory persistence");
    }
}
