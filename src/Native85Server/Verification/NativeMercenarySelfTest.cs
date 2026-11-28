using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeMercenarySelfTest
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string script="etc/mercenary.etc";
        var tokens=source.Tokens(script);
        var levelRow=tokens.ToList().FindIndex(t=>t.Text=="[level base GoldItem Prob]");
        byte[] SetGold(uint amount)
        {
            var bytes=NativePvfFixture.ChangeAfter(source,script,"[base time unit]",1,5);
            bytes=NativePvfFixture.ChangeToken(source,script,tokens[levelRow+2],amount,bytes);
            return NativePvfFixture.ChangeToken(source,script,tokens[levelRow+3],0,bytes);
        }
        string live=Path.Combine(directory,"mercenary.pvf");
        NativePvfFixture.Write(source,live,new Dictionary<string,byte[]> { [script]=SetGold(100) });
        using var archive=new NativePvfArchive(live);
        var time=new Clock();
        var database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database,time); var template=CharacterTemplates.Load(archive)[0];
        var account=store.Login("mercenary",20,1);
        if(store.Create(account,"Expedition"u8.ToArray(),template)!=0)throw new InvalidDataException("mercenary fixture");
        var role=store.Characters(account.Id).Single();
        store.LoadCharacter(account.Id,role.Id,template,archive);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open();using var sql=db.CreateCommand();sql.CommandText="UPDATE characters SET level=70 WHERE id=$id";
        sql.Parameters.AddWithValue("$id",role.Id);sql.ExecuteNonQuery();
        using var expire=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log=new StringWriter(); var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        await using var host=new ServerHost(archive,directory,log,time);
        archive.Dispose();
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,expire.Token);
        await client.Login(account.Login);await client.Select();
        using var start=new PacketWriter();start.I32(role.Id);start.Byte(0);start.Byte(0);
        using var recall=new PacketWriter();recall.Byte(1);recall.I32(role.Id);
        await client.Send(440,start.ToArray());
        if((await client.ReadUntil(1,440)).Body[0]!=1)throw new InvalidDataException("派遣失败。"+log);
        await client.Send(438,recall.ToArray());
        if((await client.ReadUntil(1,438)).Body[0]!=1)throw new InvalidDataException("提前召回未受理。");
        await client.Send(440,start.ToArray());await client.ReadUntil(1,440);
        var pending=store.MercenaryRoster(account.Id,70).Single();
        if(pending.End-pending.Start!=10)throw new InvalidDataException("派遣时长未读取修改后的 PVF。");
        string next=Path.Combine(directory,"next.pvf");
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]> { [script]=SetGold(2000) });
        File.Move(next,live,true);
        time.Now=time.Now.AddSeconds(11);
        await client.Send(439,[]);
        var info=new PacketReader((await client.ReadUntil(1,439)).Body);
        info.Byte();info.Byte();info.I32();
        if(info.Byte()!=1 || info.I32()!=role.Id || !info.Dstr(30).SequenceEqual(role.Name) || info.Byte()!=2)
            throw new InvalidDataException("到期名单缺失。");
        byte[] frame=client.Encode(438,recall.ToArray());await client.Write(frame);
        var reward=new PacketReader((await client.ReadUntil(1,438)).Body);
        if(reward.Byte()!=1 || reward.Byte()!=1 || reward.I32()!=role.Id)throw new InvalidDataException("召回错误。");
        int gold=reward.I32()+reward.I32();
        if(gold is <250 or >530)throw new InvalidDataException("已派遣任务未继承旧资源报酬。");
        await client.Write(frame); await client.Send(439,[]);await client.ReadUntil(1,439);
        sql.CommandText="SELECT count(*) FROM native_mail WHERE receiver_id=$id AND money=$gold";
        sql.Parameters.AddWithValue("$gold",gold);
        if((long)sql.ExecuteScalar()! != 1 || store.MercenaryRoster(account.Id,70).Single().Area!=-1)throw new InvalidDataException("佣兵货款或状态异常。");
        Console.WriteLine("PASS mercenary eligibility, immediate recall, timed deployment, live PVF replacement, old reward and one mail");
    }
}
