using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeAvatarSocketSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        const int avatarId = 101500533, toolId = 10014841;
        const int weaponId=101600001;
        string weapon=NativeItemCatalog.For(source).Get(weaponId).Resource;
        string script = NativeItemCatalog.For(source).Get(avatarId).Resource;
        var tokens = source.Tokens(script);
        int selector = NativePvfSections.FindUnique(tokens, script, "[avatar type select]");
        var socket = tokens.Skip(selector + 1).TakeWhile(t => t.Type != 5).First(t => t.Text == "[C socket]");
        string pvf = Path.Combine(directory,"socket.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> {
            [weapon]=NativePvfFixture.AppendStringSections(source,weapon,"[emblem socket default]",[["[A socket]","[C socket]"]]),
            [script] = NativePvfFixture.ChangeToken(source,script,socket,NativePvfFixture.StringIndex(source,"[A socket]"))
        });
        using var archive = new NativePvfArchive(pvf);
        var catalog = NativeItemCatalog.For(archive);
        var template = CharacterTemplates.Load(archive)[0];
        string database = Path.Combine(directory,"native85.db");
        var store = new LocalStore(database);
        var gm=store.Login("socket-weapon",20,1);
        Check(store.Create(gm,"WeaponLook"u8.ToArray(),template)==0);
        var swordman=store.Characters(gm.Id).Single();
        using(var original=new NativePvfResources(source.Path,1))
        using(var updated=new NativePvfResources(pvf,2))
        {
            var plain=store.GmGiveAvatar(swordman,original,weaponId,0,0);
            var socketed=store.GmGiveAvatar(swordman,updated,weaponId,0,0);
            var items=store.LoadCharacter(gm.Id,swordman.Id,template,archive).State.Items.Where(i=>i.ItemId==weaponId).ToArray();
            Check(items.Single(i=>i.Slot==plain.Slot).Avatar!.Sockets.All(b=>b==0));
            var masks=items.Single(i=>i.Slot==socketed.Slot).Avatar!.Sockets;
            Check(BitConverter.ToUInt16(masks)==1 && BitConverter.ToUInt16(masks,6)==4 && masks.Skip(12).All(b=>b==0));
            Console.WriteLine($"PASS GM weapon avatar {weaponId}: plain and A/C sockets persisted, PVF {archive.ContentHash}");
        }
        var account = store.Login("socket-owner",20,1);
        Check(store.Create(account,"SocketOwner"u8.ToArray(),template) == 0);
        var role = store.Characters(account.Id).Single();
        WorldState Reload() => store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var seed = LocalStore.InsertNativeItems(Reload(),[(toolId,2)],catalog);
        var tool = seed.State.Items.Single(i => i.ItemId == toolId);
        var avatar = new WorldItem("avatar",0,avatarId,1,0) { AdditionalInfo=1234,
            Avatar = new AvatarInstance(0,new byte[30],0,false) };
        var state = seed.State with { Items = [..seed.State.Items, avatar] };
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = "UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        sql.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(state));
        sql.Parameters.AddWithValue("$id",role.Id);
        Check(sql.ExecuteNonQuery()==1);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);
        await client.Select();
        byte[] Request(int item)
        {
            using var w = new PacketWriter();
            w.U16(0); w.I32(item); w.U16((ushort)tool.Slot);
            return w.ToArray();
        }
        await client.Send(206,Request(avatarId+1));
        Check((await client.ReadUntil(1,206)).Body.AsSpan().StartsWith(new byte[]{0,4}));
        sql.CommandText = "CREATE TRIGGER cancel_socket BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'socket rollback'); END";
        sql.ExecuteNonQuery();
        var frame = client.Encode(206,Request(avatarId));
        await client.Write(frame);
        Check((await client.ReadUntil(1,206)).Body.AsSpan().StartsWith(new byte[]{0,17}));
        Check(Reload().Items.Single(i=>i.ItemId==toolId).Count==2 && Reload().Items.Single(i=>i.ItemId==avatarId).Avatar!.Sockets.All(b=>b==0));
        sql.CommandText = "DROP TRIGGER cancel_socket"; sql.ExecuteNonQuery();
        int before = client.Seen.Count;
        await client.Write(frame);
        var reply = new PacketReader((await client.ReadUntil(1,206)).Body);
        Check(reply.Byte()==1 && reply.U16()==0 && reply.U16()==tool.Slot);
        var saved = Reload();
        var owned = saved.Items.Single(i => i.ItemId==avatarId);
        var expected = new byte[30]; expected[0]=1; expected[6]=4;
        Check(owned.Avatar!.Sockets.SequenceEqual(expected) && owned.AdditionalInfo==avatar.AdditionalInfo);
        var update = client.Seen.Skip(before).Single(p => p.Class==0 && p.Id==14 && p.Body[0]==1);
        Check(update.Body.AsSpan().StartsWith(WorldPackets.AvatarList(saved,0)));
        await client.Send(206,Request(avatarId));
        Check((await client.ReadUntil(1,206)).Body.AsSpan().StartsWith(new byte[]{0,19}));
        Check(Reload().Items.Single(i=>i.ItemId==toolId).Count==1);
        Console.WriteLine("PASS avatar socket opening, new PVF socket colors, slot mismatch, rollback/retry and duplicate prevention");
    }

    private static void Check(bool ok,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expr=null)
    {
        if (!ok) throw new InvalidDataException("Avatar sockets: " + expr);
    }
}
