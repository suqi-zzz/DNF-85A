using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Microsoft.Data.Sqlite;

namespace Native85Server.Verification;

internal static class NativeMemberRelationsSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        string path = Path.Combine(directory,"native85.db");
        var store = new LocalStore(path);
        var templates = CharacterTemplates.Load(archive);
        var low = store.Login("learner",20,0);
        var high = store.Login("mentor",20,1);
        var name = "Mentor"u8.ToArray();
        Check(store.Create(low,"Learner"u8.ToArray(),templates[0]) == 0 && store.Create(high,name,templates[11]) == 0);
        var mentor = store.Characters(high.Id).Single();
        store.LoadCharacter(high.Id,mentor.Id,templates[11],archive);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=path }.ToString()))
        {
            db.Open(); using var seed = db.CreateCommand();
            seed.CommandText = "UPDATE characters SET level=25 WHERE id=$id";
            seed.Parameters.AddWithValue("$id",mentor.Id); seed.ExecuteNonQuery();
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        using var n = new PacketWriter(); n.Dstr(name);
        await using var a = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await a.Login(low.Login); await a.Select();
        await using (var b = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token))
        {
            await b.Login(high.Login); await b.Select();
            using var options = new PacketWriter(); options.I32(NativeGameOptionPackets.PayloadBytes);
            for (int i=0;i<NativeGameOptionPackets.Count;i++) options.U16(0);
            await b.Send(197,options.ToArray()); await b.Send(439,[]); await b.ReadUntil(1,439);
            await a.Send(76,n.ToArray());
            Check((await a.ReadUntil(1,76)).Body[0]==1);
            var invitation = new PacketReader((await b.ReadUntil(0,73)).Body);
            Check(invitation.U16()==1 && invitation.Dstr(29).SequenceEqual("Learner"u8));
            await b.Send(77,[1]);
            var confirm = new PacketReader((await b.ReadUntil(1,77)).Body);
            Check(confirm.Byte()==1 && confirm.Byte()==2 && confirm.Byte()==1 && confirm.Dstr(29).SequenceEqual("Learner"u8));
            var accepted = new PacketReader((await a.ReadUntil(0,74)).Body);
            Check(accepted.Byte()==1 && accepted.Byte()==1 && accepted.Byte()==25 && accepted.Dstr(29).SequenceEqual(name));
        }
        await using var again = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await again.Login(high.Login); await again.Select();
        await a.Send(79,[]);
        var list = new PacketReader((await a.ReadUntil(1,79)).Body);
        Check(list.Byte()==1 && list.Byte()==channel.ChannelId && list.Byte()==25 && list.Dstr(29).SequenceEqual(name));
        Check(list.Byte()==0 && list.Byte()==1 && list.U32()==0 && list.U32()==3 && list.Byte()==0);
        await a.Send(78,n.ToArray());
        var leave = new PacketReader((await a.ReadUntil(1,78)).Body);
        Check(leave.Byte()==1 && leave.Dstr(29).SequenceEqual(name) && leave.Byte()==1);
        Check(new PacketReader((await again.ReadUntil(0,77)).Body).Dstr(29).SequenceEqual("Learner"u8));
        Check(store.MemberList(mentor.Id,new Dictionary<int,byte>(),new NativeMemberRules(directory))==null);
        Console.WriteLine("PASS mentor application, acceptance, reconnect roster, separation and peer notification");
    }
    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expr=null)
    {
        if (!ok) throw new InvalidDataException("Member relation test failed: "+expr);
    }
}
