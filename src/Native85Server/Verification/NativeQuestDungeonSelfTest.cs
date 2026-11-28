using Microsoft.Data.Sqlite;
using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Client=Native85Server.Verification.NativeNetworkRecoverySelfTest.Client;

namespace Native85Server.Verification;

internal static class NativeQuestDungeonSelfTest
{
    internal static async Task TownActions(NativePvfArchive archive,string directory,bool pvp=false)
    {
        using var settings=new NativePvfResources(archive.Path,1);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        var cases=pvp ? new[]{(349,3,5),(6694,5,24)} : new[]{(211,0,19),(4723,11,16)};
        foreach (var (id,job,type) in cases)
        {
            var quest=settings.Quests.Find(id)!;
            var account=store.Login("town-quest"+id,20,1);
            var template=settings.Templates[(byte)job];
            if (store.Create(account,System.Text.Encoding.ASCII.GetBytes("TownQuest"+(char)('A'+job)),template)!=0)
                throw new InvalidDataException("城镇任务测试角色创建失败。");
            var role=store.Characters(account.Id).Single();
            store.SetTutorialFlag(account.Id,role.Id,31);
            WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,archive).State;
            var state=Load(); var flags=state.ClearedQuests.ToArray();
            foreach(var prerequisite in quest.Prerequisites.SelectMany(g=>g)) flags[prerequisite]=1;
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
            db.Open(); using var setup=db.CreateCommand();
            setup.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$s WHERE character_id=$id";
            setup.Parameters.AddWithValue("$level",quest.MinimumLevel); setup.Parameters.AddWithValue("$id",role.Id);
            setup.Parameters.AddWithValue("$s",JsonSerializer.Serialize(state with {ClearedQuests=flags})); setup.ExecuteNonQuery();
            await using var peer=await Client.Connect(host,settings.Channels.First(c=>c.ChannelId==11),timeout.Token);
            await peer.Login(account.Login); await peer.Select();
            byte lo=(byte)id, hi=(byte)(id>>8);
            await peer.Send(31,[31,0,lo,hi]);
            if ((await peer.ReadUntil(1,31)).Body[0]!=1) throw new InvalidDataException($"不能接取任务 {id}。");
            if(type==5)
            {
                await peer.Send(33,[33,0,lo,hi,0]);
                if ((await peer.ReadUntil(1,33)).Body[0]!=0 || Load().ActiveQuests.Single(q=>q.QuestId==id).Trigger==0)
                    throw new InvalidDataException("实际决斗段位不足仍完成任务。");
                var record=new byte[33*sizeof(int)];
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(20),quest.Conditions[0]);
                setup.CommandText="INSERT INTO character_pvp_result(character_id,result) VALUES($id,$result) ON CONFLICT(character_id) DO UPDATE SET result=excluded.result";
                setup.Parameters.AddWithValue("$result",record);setup.ExecuteNonQuery();
            }
            await peer.Send(33,[33,0,lo,hi,0]);
            var trigger=new PacketReader((await peer.ReadUntil(1,33)).Body);
            if(trigger.Byte()!=1 || trigger.U16()!=id || trigger.I32()!=0) throw new InvalidDataException($"任务 {id} 进度未归零。");
            byte[] finish=[34,0,lo,hi,255,255,1,0]; await peer.Send(34,finish);
            var receipt=new PacketReader((await peer.ReadUntil(1,34)).Body);
            if(receipt.Byte()!=1 || receipt.U16()!=id || receipt.Byte()!=type || Load().ClearedQuests[id]!=1)
                throw new InvalidDataException($"任务 {id} 提交结果错误。");
            var saved=Load(); await peer.Send(34,finish);
            if((await peer.ReadUntil(1,34)).Body[0]!=0 || Load().Money!=saved.Money)
                throw new InvalidDataException("重复结算城镇任务。");
        }
        Console.WriteLine(pvp ? "PASS PvP grade and daily PvP subtype, current grade gate and persistent turn-in" :
            "PASS custom and disjoint town quests: accept, trigger, native reward type, persistent completion and repeat rejection");
    }

    internal static async Task Run(NativePvfArchive archive,string directory)
    {
        using var settings=new NativePvfResources(archive.Path,1);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var log=File.CreateText(Path.Combine(directory,"quest-dungeon-session.log"));log.AutoFlush=true;
        await using var host=new ServerHost(archive,directory,log);
        foreach(var (dungeon,questId,job) in new[]{(501,149,0),(520,4244,6),(522,4600,11)})
        {
            var quest=settings.Quests.Find(questId)!;
            var definition=settings.Dungeons.Get(dungeon);
            var gate=(from town in settings.Towns.Towns.Values from area in town.Areas.Values
                where settings.WorldMaps.AtArea(settings.Towns,town.Id,area.Id)?.Dungeons.Any(row=>row.DungeonId==dungeon &&
                    row.InProgress && row.ConditionId==questId)==true select (town,area)).First();
            var account=store.Login("npcquest"+dungeon,20,1);
            var template=settings.Templates[(byte)job];
            if(store.Create(account,System.Text.Encoding.ASCII.GetBytes("NpcQuest"+(char)('A'+job)),template)!=0)
                throw new InvalidDataException("quest dungeon fixture");
            var role=store.Characters(account.Id).Single();store.SetTutorialFlag(account.Id,role.Id,31);
            var state=store.LoadCharacter(account.Id,role.Id,template,archive).State;
            var flags=state.ClearedQuests.ToArray();
            foreach(int q in (gate.town.JobPermissions.GetValueOrDefault(job)??gate.town.Permission).CompletedQuests) flags[q]=1;
            foreach(var alternatives in quest.Prerequisites) foreach(int q in alternatives) flags[q]=1;
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
            db.Open();using var sql=db.CreateCommand();
            sql.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
            sql.Parameters.AddWithValue("$level",Math.Max(quest.MinimumLevel,definition.MinimumRequiredLevel));sql.Parameters.AddWithValue("$id",role.Id);
            sql.Parameters.AddWithValue("$state",JsonSerializer.Serialize(state with {Village=gate.town.Id,Area=gate.area.Id,
                ClearedQuests=flags,ActiveQuests=[new(0,questId,quest.InitialTrigger())]}));sql.ExecuteNonQuery();
            var channel=settings.Channels.First(c=>c.ChannelId==11);
            await using var client=await Client.Connect(host,channel,deadline.Token);
            await client.Login(account.Login);await client.Select();
            var areaReq=NativeTownDirectionWireSelfTest.Area((byte)gate.area.Id,5);areaReq[0]=(byte)gate.town.Id;
            await client.Send(36,areaReq);await client.Send(439,[]);await client.ReadUntil(1,439);
            await client.Send(15,[]);await client.ReadUntil(0,27);
            using var pick=new PacketWriter();pick.U16((ushort)dungeon);pick.Byte((byte)(definition.FixedDifficulty??0));pick.U16(0);
            await client.Send(16,pick.ToArray());var room=await client.ReadUntil(0,29);
            var maze=definition.Mazes.First();var boss=maze.Bosses.First();
            await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
            for(int i=0;i<room.Body[16];i++)
            {
                ushort uid=BitConverter.ToUInt16(room.Body,23+16*i);
                await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,false,true));await client.ReadUntil(0,38);
            }
            await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(boss.X,boss.Y));
            room=await client.ReadUntil(0,29);await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
            var mapId=BitConverter.ToUInt16(room.Body,14);
            var mapIndex=NativeCharacterInitialData.Index(archive,"map/map.lst");
            var map=archive.Tokens("map/"+mapIndex[mapId]);
            int section=NativePvfSections.FindUnique(map,mapIndex[mapId],"[NPC]")+1;
            if(!map.Skip(section).TakeWhile(t=>t.Type!=5).Any(t=>t.Type==2 && t.Integer==quest.Conditions[0]))
                throw new InvalidDataException("quest target does not occur in the boss room");
            using var trigger=new PacketWriter();trigger.U16(33);trigger.U16((ushort)questId);trigger.Byte(0);
            await client.Send(33,trigger.ToArray());await client.ReadUntil(1,33);
            using var finish=new PacketWriter();finish.U16(34);finish.U16((ushort)questId);finish.U16(ushort.MaxValue);finish.U16(1);
            await client.Send(34,finish.ToArray());
            if((await client.ReadUntil(1,34)).Body[0]!=1 || store.LoadCharacter(account.Id,role.Id,template,archive).State.ClearedQuests[questId]!=1)
                throw new InvalidDataException("quest dungeon turn-in "+questId);
        }
        Console.WriteLine("PASS three quest NPC dungeons: world gate, assigned start and NPC room, meet trigger and persistent submission");
    }
}
