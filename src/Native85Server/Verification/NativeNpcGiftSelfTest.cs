using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeNpcGiftSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        const string path = "npc/linus.npc";
        string live = Path.Combine(directory, "npc-gift.pvf");
        byte[] Edit(uint limit, uint initial) => NativePvfFixture.ChangeAfter(source, path, "[default favor]", 1, initial,
            NativePvfFixture.ChangeAfter(source, path, "[max gift per day]", 1, limit));
        NativePvfFixture.Write(source, live, new Dictionary<string, byte[]> { [path] = Edit(1, 1200) });
        using var archive = new NativePvfArchive(live);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var account = store.Login("npc-gift", 20, 1);
        var template = CharacterTemplates.Load(archive)[0];
        if (store.Create(account, "GiftGiver"u8.ToArray(), template) != 0) throw new InvalidDataException("送礼夹具。");
        var role = store.Characters(account.Id).Single();
        var food = NativeItemCatalog.For(archive).Get(1002);
        store.SetTutorialFlag(account.Id, role.Id, 31);
        var pickup = store.PickupMonsterStackable(account.Id, role.Id, template, archive,
            new WorldItem("ground", 0, food.Id, 15, 0, true, food.StackLimit));
        if (pickup.Error != 0) throw new InvalidDataException("送礼材料未入库。");
        using var request = new PacketWriter();
        request.U16(1); request.Byte(0); request.U16((ushort)pickup.DestinationSlot); request.I32(food.Id); request.I32(5);
        byte[] gift = request.ToArray();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log = new StringWriter();
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        var npc = NativeTownTravelCatalog.For(archive).Areas[(1, 0)].ServerMap.NpcPositions.First(n => n.Id == 1);
        await using var host = new ServerHost(archive, directory, log);
        archive.Dispose();
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(222, gift);
        if (!(await client.ReadUntil(1,222)).Body.AsSpan().StartsWith(new byte[] { 0, 22 }))
            throw new InvalidDataException("隔房送礼未拒绝。");
        await client.Send(36, NativeTownDirectionWireSelfTest.Area(0,5));
        using var pos = new PacketWriter();
        pos.U16((ushort)npc.X); pos.U16((ushort)npc.Y); pos.Byte(0); pos.U16(0);
        await client.Send(35, pos.ToArray());
        async Task Check(int gifts, int remaining, int reaction, int favor)
        {
            var packet = new PacketReader((await client.ReadUntil(1, 222)).Body);
            if (packet.Byte() != 1 || packet.Byte() != 0 || packet.U16() != 1 || packet.Byte() != gifts ||
                packet.Byte() != 2 || packet.Byte() != 0 || packet.U16() != pickup.DestinationSlot ||
                packet.I32() != food.Id || packet.I32() != remaining || packet.Byte() != 0 || packet.Byte() != 0 ||
                packet.Byte() != (reaction == 2 ? 0 : 1) || packet.Byte() != reaction || packet.U16() != favor)
                throw new InvalidDataException($"送礼回执不符，期待 {gifts}/{remaining}/{favor}。{log}");
            int reward = packet.I32(), quantity = packet.I32();
            var saved = store.LoadCharacter(account.Id, role.Id, template, source).State;
            if (saved.NpcRelationships[1].Favor != favor || saved.Items.Single(i => i.ItemId == food.Id).Count != remaining ||
                reward > 0 && !saved.Items.Any(i => i.ItemId == reward && i.Count >= quantity))
                throw new InvalidDataException("送礼事务与回执不一致。");
        }
        byte[] frame = client.Encode(222, gift);
        await client.Write(frame); await Check(1, 10, 0, 1236);
        await client.Write(frame);
        if (!(await client.ReadUntil(1,222)).Body.AsSpan().StartsWith(new byte[] { 0, 17 }))
            throw new InvalidDataException("送礼重放。");
        await client.Send(222, gift); await Check(1, 10, 2, 1236);
        string next = Path.Combine(directory, "replacement.pvf");
        NativePvfFixture.Write(source, next, new Dictionary<string, byte[]> { [path] = Edit(2, 1800) });
        File.Move(next, live, true);
        await client.Send(222, gift); await Check(2, 5, 0, 1272);
        Console.WriteLine("PASS NPC range, native preference and mood, daily cap, replay, PVF replacement, saved favor and inventory");
    }
}
