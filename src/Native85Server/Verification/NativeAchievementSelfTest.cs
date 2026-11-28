using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeAchievementSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const int id = 6701;
        string path=Path.Combine(directory,"achievement.pvf");
        string script=NativeQuestCatalog.Load(source).Find(id)!.Resource;
        var bytes=NativePvfFixture.ChangeAfter(source,script,"[level]",1,1);
        bytes=NativePvfFixture.ChangeAfter(source,script,"[check count]",1,3,bytes);
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [script]=bytes });
        using var archive=new NativePvfArchive(path);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("achievement",20,0);
        var template=CharacterTemplates.Load(archive)[3];
        if (store.Create(account,"Trophy"u8.ToArray(),template)!=0) throw new InvalidDataException("achievement fixture");
        var role=store.Characters(account.Id).Single();
        using var timer=new CancellationTokenSource(TimeSpan.FromMinutes(1)); using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        using var report=new PacketWriter(); report.I32(id); report.U16(2); report.U16(0); report.U16(0);
        await using (var first=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timer.Token))
        {
            await first.Login(account.Login); await first.Select();
            var frame=first.Encode(414,report.ToArray()); await first.Write(frame);
            var ack=new PacketReader((await first.ReadUntil(1,414)).Body);
            if (ack.Byte()!=1 || ack.I32()!=id || ack.U16()!=1) throw new InvalidDataException("成就进度更新错误。");
            await first.Write(frame); await first.Send(439,[]); await first.ReadUntil(1,439);
            if (store.LoadCharacter(account.Id,role.Id,template,archive).State.Achievements[id].First!=1)
                throw new InvalidDataException("重放重复计入成就。");
        }
        await using var second=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timer.Token);
        await second.Login(account.Login); await second.Select();
        var list=new PacketReader((await second.ReadUntil(0,358)).Body);
        if (list.I32()!=1 || list.I32()!=id || list.U16()!=1) throw new InvalidDataException("重登成就进度缺失。");
        await second.Send(414,report.ToArray()); await second.ReadUntil(1,414);
        var done=new PacketReader((await second.ReadUntil(0,359)).Body);
        if (done.I32()!=id || done.I32()!=4 || done.I32()!=1 || done.I32()!=26711) throw new InvalidDataException("成就称号位置错误。");
        await second.Send(414,report.ToArray());
        if ((await second.ReadUntil(1,414)).Body[1]!=2) throw new InvalidDataException("已完成成就重复生效。");
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open(); using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT count(*) FROM native_mail WHERE receiver_id=$role AND json_extract(item,'$.ItemId')=690001517 AND json_extract(item,'$.Count')=10";
        cmd.Parameters.AddWithValue("$role",role.Id);
        if ((long)cmd.ExecuteScalar()! != 1) throw new InvalidDataException("成就附件没有恰好发出一次。");
        Console.WriteLine("PASS achievement PVF count and eligibility, replay, relog, completion, title and one postal grant");
    }
}
