using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDungeonMissionSelfTest
{
    internal static async Task Run(NativePvfArchive original, string directory)
    {
        const string path = "etc/dungeonetc/dungeonmission.etc";
        var tokens = original.Tokens(path);
        byte[] data = NativePvfFixture.ChangeAfter(original,path,"[mission force start count]",1,1);
        // Use a boss mission for the three-cell Lorien fixture. Each of its rooms has a distinct role.
        int dungeonTag = tokens.ToList().FindIndex(t=>t.Text=="[dungeon index]");
        NativePvfFixture.ChangeToken(original,path,tokens[dungeonTag+1],1,data);
        int boss = tokens.ToList().FindIndex(t=>t.Text=="boss attack");
        int firstRate = tokens.ToList().FindIndex(t=>t.Text=="[rate]");
        // Put boss attack first, giving it the entire first row's probability. The other native definitions
        // remain valid in the original archive. This fixture replaces the first cohort's mission records.
        int firstMission = tokens.ToList().FindIndex(t=>t.Text=="[mission]");
        int bossStart = tokens.Take(boss).ToList().FindLastIndex(t=>t.Text=="[mission]");
        int bossEnd = tokens.ToList().FindIndex(boss,t=>t.Text=="[/mission]");
        if (bossStart <= firstRate || bossEnd >= dungeonTag) throw new InvalidDataException("首领任务夹具区段异常。");
        byte[] bossOnly = [..data.AsSpan(0,tokens[firstMission].SourceOffset),
            ..data.AsSpan(tokens[bossStart].SourceOffset,tokens[bossEnd+1].SourceOffset-tokens[bossStart].SourceOffset),
            ..data.AsSpan(tokens[dungeonTag].SourceOffset)];
        string live=Path.Combine(directory,"mission.pvf");
        NativePvfFixture.Write(original,live,new Dictionary<string,byte[]> { [path]=bossOnly });
        using var resources=new NativePvfResources(live,1);
        var archive=resources.Archive;
        var template=resources.Templates[0];
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("mission",20,1);
        if(store.Create(account,"MissionHero"u8.ToArray(),template)!=0) throw new InvalidDataException("任务夹具建角失败。");
        var role=store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        var owner=store.LoadCharacter(account.Id,role.Id,template,archive);
        var town=resources.Towns.Towns[1];
        var flags=owner.State.ClearedQuests.ToArray();
        foreach (int q in (town.JobPermissions.GetValueOrDefault(0)??town.Permission).CompletedQuests) flags[q]=1;
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open(); using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=10 WHERE id=$id; UPDATE character_world_state SET document=$s WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id); cmd.Parameters.AddWithValue("$s",JsonSerializer.Serialize(owner.State with {
                Village=1,Area=town.GateArea,ClearedQuests=flags }));
            cmd.ExecuteNonQuery();
        }
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        var channel=resources.Channels.Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        await client.Send(36,NativeTownDirectionWireSelfTest.Area(2,5));await client.Send(439,[]);await client.ReadUntil(1,439);
        await client.Send(15,[]);await client.ReadUntil(0,27);await client.Send(16,[1,0,0,0,0]);
        var desc=(await client.ReadUntil(0,28)).Body;
        var rr=new PacketReader(desc);rr.Bytes(14);
        int npc=rr.I32(); byte type=rr.Byte(); var contact=(X:(int)rr.Byte(),Y:(int)rr.Byte());
        if (npc!=28 || type!=4) throw new InvalidDataException($"随机任务描述不符：{Convert.ToHexString(desc)}");
        byte[] room=(await client.ReadUntil(0,29)).Body;
        var dungeon=resources.Dungeons.Get(1);
        var scene=NativeDungeonSceneLoader.Load(archive,0,dungeon,dungeon.Mazes.Single(m=>m.Index==desc[3]),
            (room[0],room[1]),(desc[4],desc[5]));
        var approach = NativeNetworkGlobalTutorialSelfTest.Route(scene with { BossX=contact.X, BossY=contact.Y });
        var finish = NativeNetworkGlobalTutorialSelfTest.Route(scene with { StartX=contact.X, StartY=contact.Y });
        foreach(var cell in approach.Concat(finish.Skip(1)))
        {
            if ((room[0],room[1])!=cell)
            {
                await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(cell.X,cell.Y));room=(await client.ReadUntil(0,29)).Body;
            }
            await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
            if (cell==contact || cell==(scene.StartX,scene.StartY))
            {
                await client.Send(552,[]);
                if ((await client.ReadUntil(1,552)).Body[0]!=0) throw new InvalidDataException("提前接取了随机任务。");
            }
            for(int i=0;i<room[16];i++)
            {
                ushort uid=BinaryPrimitives.ReadUInt16LittleEndian(room.AsSpan(23+16*i));
                await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:true));await client.ReadUntil(0,38);
            }
            if(cell==contact)
            {
                await client.Send(552,[]);
                var start=new PacketReader((await client.ReadUntil(1,552)).Body);
                if(start.Byte()!=1 || start.U16()!=200 || start.Byte()!=4 || start.I32()<=0) throw new InvalidDataException("任务未正确开始。");
                await client.Send(554,[]);
                if(!(await client.ReadUntil(1,554)).Body.AsSpan().StartsWith(new byte[]{1,0})) throw new InvalidDataException("提前领取了任务奖励。");
            }
        }
        await client.Send(554,[]);
        var claim=new PacketReader((await client.ReadUntil(1,554)).Body);
        if(claim.Byte()!=1 || claim.Byte()!=1) throw new InvalidDataException("首领任务领奖失败。");
        int reward=claim.I32();
        await client.Send(554,[]);
        var replay=new PacketReader((await client.ReadUntil(1,554)).Body);
        if(replay.Byte()!=1 || replay.Byte()!=1 || replay.I32()!=reward ||
            store.LoadCharacter(account.Id,role.Id,template,archive).State.Items.Where(i=>i.ItemId==reward).Sum(i=>i.Count)!=1)
            throw new InvalidDataException("任务重复领奖。");
        Console.WriteLine("PASS offered mission, NPC room gating, native APC, boss requirement, one reward and replay");
    }
}
