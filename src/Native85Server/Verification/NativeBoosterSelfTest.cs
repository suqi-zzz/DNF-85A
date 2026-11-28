using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeBoosterSelfTest
{
    internal static async Task Run(NativePvfArchive original, string directory)
    {
        const int box = 1260;
        string path = Path.Combine(directory, "booster.pvf");
        NativePvfFixture.Write(original,path,new Dictionary<string,byte[]>());
        var catalog = NativeItemCatalog.For(original);
        var definition = catalog.Get(box);
        var template = CharacterTemplates.Load(original)[11];
        var store = new LocalStore(Path.Combine(directory,"native85.db"));
        var account = store.Login("booster",20,0);
        if (store.Create(account,"BoxOwner"u8.ToArray(),template) != 0) throw new InvalidDataException("Booster owner");
        var role = store.Characters(account.Id).Single();
        var added = store.PickupMonsterStackable(account.Id, role.Id, template, original,
            new WorldItem("ground",0,box,3,0,true,definition.StackLimit));
        if (added.Error != 0) throw new InvalidDataException("Booster fixture");
        int starting = added.Loaded.State.Items.Where(i => i.ItemId == 3313).Sum(i => i.Count);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        using var fixture = new NativePvfArchive(path);
        await using var host = new ServerHost(fixture, directory, log);
        fixture.Dispose();
        var channel = ChannelCatalog.Enabled(original).Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login); await client.Select();
        async Task Open(int remaining, int reward)
        {
            var frame = client.Encode(160, BitConverter.GetBytes(added.DestinationSlot));
            await client.Write(frame);
            var r = new PacketReader((await client.ReadUntil(1,160)).Body);
            if (r.Byte() != 1 || r.U16() != added.DestinationSlot || r.I32() != remaining || r.U16() != 1 ||
                r.I32() != 3313 || r.I32() != reward) throw new InvalidDataException("Booster reward receipt " + log);
            await client.Write(frame);
            await client.Send(13, []); await client.ReadUntil(1,13);
        }
        await Open(2,5);
        string replacement = Path.Combine(directory,"next.pvf");
        var bytes = NativePvfFixture.ChangeAfter(original,definition.Resource,"[etc]",4,7);
        NativePvfFixture.Write(original,replacement,new Dictionary<string,byte[]> { [definition.Resource] = bytes });
        File.Move(replacement,path,true);
        await Open(1,7);
        var state = store.LoadCharacter(account.Id,role.Id,template,original).State;
        if (state.Items.Single(i => i.ItemId == box).Count != 1 || state.Items.Where(i => i.ItemId == 3313).Sum(i => i.Count) != starting + 12)
            throw new InvalidDataException("Booster ownership after replay");
        Console.WriteLine("PASS ordinary booster, field order, PVF replacement, source decrement, reward ownership and replay");
    }
}
