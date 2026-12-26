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
        var batteryAccount=store.Login("battery",20,1);
        if(store.Create(batteryAccount,"Battery"u8.ToArray(),template)!=0) throw new InvalidDataException("battery character");
        var battery=store.Characters(batteryAccount.Id).Single();
        var initialState=store.LoadCharacter(batteryAccount.Id,battery.Id,template,archive).State;
        const long start=1796400000;
        using var conn=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        conn.Open();using var update=conn.CreateCommand();
        update.CommandText="UPDATE characters SET level=30 WHERE id=$id; UPDATE character_world_state SET document=$s WHERE character_id=$id";
        update.Parameters.AddWithValue("$id",battery.Id);
        update.Parameters.AddWithValue("$s",JsonSerializer.Serialize(initialState with {FatigueDayStartUtc=start,UsedFatigue=6,Fatigue=6}));
        update.ExecuteNonQuery();
        LoadedCharacter Enter(long day)=>store.EnterTownOnSelection(batteryAccount.Id,battery.Id,template,archive,resources.Towns,
            day,156,resources.Blacklist,day+1);
        var offline=Enter(start+86400);
        int Bonus(WorldState state)=>BitConverter.ToUInt16(WorldPackets.Fatigue(state),6);
        // VM 0x8297EE0 passes the reset-day difference as well as the unused points.
        if(Bonus(offline.State)!=61 || Bonus(Enter(start+86400).State)!=61)
            throw new InvalidDataException($"battery expected (156-6+156)/5=61 after one offline day, got {Bonus(offline.State)}");
        var select=LobbyPackets.SelectResult(offline,start,1,0);
        if(BitConverter.ToUInt16(select,select.Length-5)!=0 || BitConverter.ToUInt16(select,select.Length-3)!=61)
            throw new InvalidDataException("battery selection fields");
        var spent=store.EnterNewRoom(batteryAccount.Id,battery.Id,template,archive,resources.Luck,resources.Fatigue,1);
        if(Bonus(spent.Owner.State)!=60 || Bonus(store.LoadCharacter(batteryAccount.Id,battery.Id,template,archive).State)!=60)
            throw new InvalidDataException("battery room charge");
        WorldState Reset(long day)=>store.RefreshDailyFatigue(batteryAccount.Id,battery.Id,template,archive,day,156,new HashSet<int>()).Character.State;
        var online=Reset(start+2*86400);
        var charging=LobbyPackets.SelectResult(offline with {State=online},start,1,0);
        if(BitConverter.ToUInt16(charging,charging.Length-5)!=155 || Bonus(online)!=60 ||
            Bonus(Reset(start+3*86400))!=122) throw new InvalidDataException("online battery reset/threshold");
        update.CommandText="UPDATE character_world_state SET document=json_set(document,'$.UsedFatigue',120,'$.Fatigue',120) WHERE character_id=$id";
        update.ExecuteNonQuery();
        store.GmSetEvent(15,true,0,0);
        var burning=store.EnterNewRoom(batteryAccount.Id,battery.Id,template,archive,resources.Luck,resources.Fatigue,1);
        if(!burning.Refilled || burning.Owner.State is not {UsedFatigue:121,Fatigue:77} ||
            !store.ClearRewardEvents.BurningFatigue || resources.Fatigue.BurningBonus(121)!=100)
            throw new InvalidDataException("burning event 15 crossed 121 without PVF refill or bonus");
        store.GmSetEvent(15,false,0,0);
        if(store.ClearRewardEvents.BurningFatigue) throw new InvalidDataException("burning event did not end");
        Console.WriteLine("PASS online battery accumulation and event 15 burning fatigue 121 -> 77");
        Console.WriteLine("PASS fatigue battery offline activation, duplicate selection, CMD4 and NOTI36, room debit");
    }
}
