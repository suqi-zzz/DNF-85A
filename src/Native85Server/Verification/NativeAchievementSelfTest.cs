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
        const int cubeQuest=6532;
        var cubeScript=NativeQuestCatalog.Load(source).Find(cubeQuest)!.Resource;
        var cubeRules=NativePvfFixture.ChangeAfter(source,cubeScript,"[check count]",1,3);
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [script]=bytes,[cubeScript]=cubeRules });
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
        await VerifyCubeTitle(store,archive,template,host,channel,database,timer.Token);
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

    private static async Task VerifyCubeTitle(LocalStore store,NativePvfArchive archive,CharacterTemplate template,
        ServerHost host,ChannelDefinition channel,string database,CancellationToken token)
    {
        const int cubeQuest=6532;
        var account=store.Login("title-cube",20,0);
        if(store.Create(account,"CubeTitle"u8.ToArray(),template)!=0) throw new InvalidDataException("title cube role");
        var role=store.Characters(account.Id).Single();
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open();using var cmd=db.CreateCommand();cmd.Parameters.AddWithValue("$role",role.Id);
        cmd.CommandText="UPDATE characters SET level=10 WHERE id=$role";cmd.ExecuteNonQuery();
        store.LoadCharacter(account.Id,role.Id,template,archive);
        await using var second=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await second.Login(account.Login);await second.Select();
        var cube=NativeItemCatalog.For(archive).Get(3037);
        var added=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(cube,5,0) with {Location="ground"});
        if(added.Error!=0) throw new InvalidDataException("title cube grant");
        WorldState Fresh()=>store.LoadCharacter(account.Id,role.Id,template,archive).State;
        async Task Consume(ushort reason,int count)
        {
            using var w=new PacketWriter();
            w.Byte(0);w.Byte(1);w.U16(reason);w.U16((ushort)added.DestinationSlot);w.I32(3037);w.I32(count);w.I32(0);
            var packet=second.Encode(18,w.ToArray());
            await second.Write(packet);
            if((await second.ReadUntil(1,18)).Body[0]!=1) throw new InvalidDataException("cube debit failed");
            await second.Write(packet);
            if((await second.ReadUntil(1,18)).Body[0]!=0) throw new InvalidDataException("cube duplicate");
        }
        await Consume(1,1);
        if(Fresh().Achievements.ContainsKey(cubeQuest)) throw new InvalidDataException("discard awarded cube progress");
        await Consume(4,2);
        if(Fresh().Achievements.GetValueOrDefault(cubeQuest)?.First!=1)
            throw new InvalidDataException("two consumed cubes did not count toward title");
        using var repeated=new PacketWriter();repeated.I32(cubeQuest);repeated.U16(2);repeated.U16(0);repeated.U16(0);
        await second.Send(414,repeated.ToArray());await second.ReadUntil(1,414);
        if(Fresh().Achievements[cubeQuest].First!=1) throw new InvalidDataException("duplicate client progress");
        await Consume(2,1);
        await Consume(3,1);
        var final=Fresh();
        if(!final.Achievements[cubeQuest].Complete || final.BookTitles.Count(t=>t.Item.ItemId==26648)!=1 ||
            second.Seen.Count(p=>p.Class==0 && p.Id==359 && BitConverter.ToInt32(p.Body)==cubeQuest)!=1)
            throw new InvalidDataException("cube title completion and single reward");
        Console.WriteLine("PASS CMD18 cube title: PVF goal 3, discard excluded, duplicate and completion");
    }
}
