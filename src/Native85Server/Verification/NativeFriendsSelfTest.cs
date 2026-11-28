using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeFriendsSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        var templates = CharacterTemplates.Load(archive);
        var channel = ChannelCatalog.Enabled(archive).Single(row => row.ChannelId == 11);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var a = store.Login("friend-a", 20, 0); var b = store.Login("friend-b", 20, 1);
        byte[] name = "FriendB"u8.ToArray();
        Check(store.Create(a, "FriendA"u8.ToArray(), templates[0]) == 0 && store.Create(b, name, templates[11]) == 0);
        var alice = store.Characters(a.Id).Single(); var bob = store.Characters(b.Id).Single();
        using var request = new PacketWriter(); request.Dstr(name);
        using var log = new StringWriter(); using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host = new ServerHost(archive, directory, log);
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token))
        {
            await client.Login(a.Login); await client.Select();
            await client.Send(60, request.ToArray());
            var add = new PacketReader((await client.ReadUntil(1, 60)).Body);
            Check(add.Byte() == 1 && add.Dstr(29).SequenceEqual(name) && add.Byte() == bob.Level
                && add.Byte() == bob.Job && add.Byte() == bob.GrowType && add.I32() == bob.Id
                && add.Byte() == b.Sex && add.Byte() == 255);
            await client.Send(60, request.ToArray());
            Check((await client.ReadUntil(1, 60)).Body.AsSpan().StartsWith(new byte[] {0,18}));
            await using (var other = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token))
            {
                await other.Login(b.Login); await other.Select();
                var online = new PacketReader((await client.ReadUntil(0, 54)).Body);
                Check(online.Byte() == channel.ChannelId && online.I32() == bob.Id && online.Dstr(29).SequenceEqual(name) && online.Byte() == 0);
            }
            var offline = new PacketReader((await client.ReadUntil(0, 55)).Body);
            Check(offline.Byte() == channel.ChannelId && offline.I32() == bob.Id && offline.Dstr(29).SequenceEqual(name));
        }
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token))
        {
            await client.Login(a.Login); await client.Select();
            var row = new PacketReader(client.Seen.Single(packet => packet.Class == 0 && packet.Id == 56).Body);
            Check(row.Byte() == 1 && row.Byte() == 255 && row.Byte() == 0 && row.Byte() == 0
                && row.Bytes(30).AsSpan().StartsWith(name) && row.U16() == bob.Level && row.Byte() == bob.Job
                && row.Byte() == bob.GrowType && row.I32() == bob.Id && row.Byte() == b.Sex);
            Check(store.Friends(bob.Id).Count == 0);
            await client.Send(61, request.ToArray()); var remove = new PacketReader((await client.ReadUntil(1, 61)).Body);
            Check(remove.Byte() == 1 && remove.Dstr(29).SequenceEqual(name));
            await client.Send(61, request.ToArray());
            Check((await client.ReadUntil(1, 61)).Body.AsSpan().StartsWith(new byte[] {0,21}) && store.Friends(alice.Id).Count == 0);
        }
        Console.WriteLine("PASS directed friends: offline add, duplicate, online/offline notifications, saved list, delete and missing relation");
    }
    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expression = null)
    {
        if (!ok) throw new InvalidDataException("Friend test failed: " + expression);
    }
}
