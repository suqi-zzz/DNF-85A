using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeAccelerationSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string config="event/fatigue/eventfatigue.etc";
        string path=Path.Combine(directory,"fatigue.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> {
            [config]=NativePvfFixture.ChangeAfter(source,config,"[max fatigue]",1,3) });
        using var resources=new NativePvfResources(path,1);
        var archive=resources.Archive;
        var template=resources.Templates[0];
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("accelerated",20,1);
        if(store.Create(account,"Rested"u8.ToArray(),template)!=0)throw new InvalidDataException("fatigue fixture");
        var role=store.Characters(account.Id).Single();
        store.LoadCharacter(account.Id,role.Id,template,archive);
        store.SetTutorialFlag(account.Id,role.Id,31);
        var character=store.LoadCharacter(account.Id,role.Id,template,archive);
        var town=resources.Towns.Towns[1];
        var flags=(byte[])character.State.ClearedQuests.Clone();
        foreach(int id in (town.JobPermissions.GetValueOrDefault(0)??town.Permission).CompletedQuests)flags[id]=1;
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=10 WHERE id=$id; UPDATE character_world_state SET document=$s WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);
            cmd.Parameters.AddWithValue("$s",JsonSerializer.Serialize(character.State with {Village=1,Area=town.GateArea,ClearedQuests=flags,Fatigue=5,UsedFatigue=5}));
            cmd.ExecuteNonQuery();
        }
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        var channel=resources.Channels.First(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        var initial=new PacketReader((await client.ReadUntil(0,487)).Body);
        if(initial.U16()!=3 || initial.Byte()!=0)throw new InvalidDataException("加速配置未生效。");
        await client.Send(556,[1]);if((await client.ReadUntil(1,556)).Body[0]!=1)throw new InvalidDataException("启用失败。");
        await client.ReadUntil(0,487);
        await client.Send(36,NativeTownDirectionWireSelfTest.Area(2,5));await client.Send(439,[]);await client.ReadUntil(1,439);
        await client.Send(15,[]);await client.ReadUntil(0,27);
        await client.Send(16,[1,0,0,0,0]);
        var buff=new PacketReader((await client.ReadUntil(0,484)).Body);
        if(buff.Byte()!=1 || buff.I32()!=resources.Acceleration.Buff || buff.I32()!=1 || buff.I32()!=0)
            throw new InvalidDataException("副本加成引用错误。");
        var statePacket=new PacketReader((await client.ReadUntil(0,487)).Body);
        if(statePacket.U16()!=3 || statePacket.Byte()!=1)throw new InvalidDataException("副本开关错误。");
        var loaded=store.LoadCharacter(account.Id,role.Id,template,archive);
        if(loaded.State.UsedFatigue!=7 || loaded.State.AccelerationRunUsed!=2)throw new InvalidDataException("首房扣费错误。");
        for(int i=0;i<2;i++) store.EnterNewRoom(account.Id,role.Id,template,archive,resources.Luck,resources.Fatigue,1);
        var capped=store.LoadCharacter(account.Id,role.Id,template,archive);
        if(capped.State.UsedFatigue!=8 || capped.State.AccelerationRunUsed!=3)throw new InvalidDataException("房间费用未封顶。");
        await client.Send(42,[]);await client.ReadUntil(0,485);
        var back=new PacketReader((await client.ReadUntil(0,487)).Body);
        if(back.U16()!=3 || back.Byte()!=1)throw new InvalidDataException("城镇开关未保留。");
        await client.Send(556,[0]);await client.ReadUntil(1,556);
        if(store.LoadCharacter(account.Id,role.Id,template,archive).State.AcceleratedFatigue)throw new InvalidDataException("关闭状态未保存。");
        Console.WriteLine("PASS fatigue toggle, modified PVF threshold, linked dungeon buff, cumulative room cap and return cleanup");
    }
}
