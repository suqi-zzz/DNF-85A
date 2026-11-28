using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeStrikerSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("striker-test",20,1);
        var templates = CharacterTemplates.Load(archive);
        if (store.Create(account,"Summoner"u8.ToArray(),templates[11])!=0 ||
            store.Create(account,"Partner"u8.ToArray(),templates[0])!=0) throw new InvalidDataException("支援角色夹具建角失败。");
        var roles = store.Characters(account.Id);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString());
        db.Open(); using var sql = db.CreateCommand();
        sql.CommandText="UPDATE characters SET level=50,grow_type=1 WHERE id=$id"; sql.Parameters.AddWithValue("$id",roles[1].Id);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        await using var host = new ServerHost(archive,directory,log);
        await using (var first=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token))
        {
            await first.Login(account.Login);await first.Select();
            await first.Send(482,[1]);
            if (!(await first.ReadUntil(1,482)).Body.AsSpan().StartsWith(new byte[]{0,14}))
                throw new InvalidDataException("支援等级不足未拒绝。");
            sql.ExecuteNonQuery();
            await first.Send(485,[1,9]);
            if (!(await first.ReadUntil(1,485)).Body.AsSpan().StartsWith(new byte[]{0,19}))
                throw new InvalidDataException("未查询支援角色技能也可绑定。");
            await first.Send(482,[1]);
            var list=new PacketReader((await first.ReadUntil(1,482)).Body);
            if(list.Byte()!=1 || list.Byte()!=1 || list.Byte()!=0 || list.Byte()!=1 || list.Byte()==0)
                throw new InvalidDataException("候选技能不是实际的角色职业或技能列表。");
            await first.Send(485,[1,255]);
            if (!(await first.ReadUntil(1,485)).Body.AsSpan().StartsWith(new byte[]{0,21}))
                throw new InvalidDataException("非法支援技能未拒绝。");
            await first.Send(485,[1,9]);
            Check((await first.ReadUntil(0,414)).Body);
            if ((await first.ReadUntil(1,485)).Body[0]!=1) throw new InvalidDataException("支援角色选定失败。");
        }
        await using var again=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await again.Login(account.Login);await again.Select();Check((await again.ReadUntil(0,414)).Body);
        await again.Send(485,[0,0]);await again.Send(439,[]);await again.ReadUntil(1,439);
        sql.CommandText="SELECT COUNT(*) FROM character_striker WHERE character_id=$id";sql.Parameters["$id"].Value=roles[0].Id;
        if(Convert.ToInt32(sql.ExecuteScalar())!=0)throw new InvalidDataException("点击自己未取消绑定。");
        Console.WriteLine("PASS support character levels, inspected skill list, PVF skill validation, selection, relog and cancellation");
        void Check(byte[] bytes)
        {
            var r=new PacketReader(bytes);
            if(r.U16()!=1 || r.U16()==0 || !r.Dstr(30).SequenceEqual(roles[1].Name) || r.Byte()!=50 ||
                r.Byte()!=0 || r.Byte()!=1 || r.Byte()!=9 || r.I32()!=82) throw new InvalidDataException("支援角色资料错位。");
        }
    }
}
