using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeGrowthQuestSelfTest
{
    internal static async Task Run(NativePvfArchive archive,string directory)
    {
        var catalog = NativeQuestCatalog.Load(archive);
        var templates = CharacterTemplates.Load(archive);
        var advancement = catalog.Quests.Values.Where(q => q.RewardType is "[grow type]" or "[awakening type]").ToArray();
        string dbPath = Path.Combine(directory,"native85.db");
        var clock = new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var store = new LocalStore(dbPath,clock);
        var account = store.Login("growth-quest",20,1);
        if (store.Create(account,"GrowthQuest"u8.ToArray(),templates[0])!=0) throw new InvalidDataException("growth fixture");
        var role = store.Characters(account.Id).Single();
        var loaded = store.LoadCharacter(account.Id,role.Id,templates[0],archive);
        foreach (var q in advancement)
        {
            var target = q.Targets.First(t => templates.ContainsKey((byte)t.Job));
            var character = role with { Job = (byte)target.Job, Level = (byte)q.MinimumLevel,
                GrowType = checked((byte)(q.RewardType=="[grow type]" ? q.RewardData[0] : target.GrowType | q.RewardData[0]<<4)) };
            _ = NativeCharacterSkillGrants.For(archive).ChangeGrowth(character,templates[character.Job],loaded.State);
        }
        var cleared = loaded.State.ClearedQuests.ToArray();
        foreach (int id in new[] {977,4730})
            foreach (var group in catalog.Find(id)!.Prerequisites)
                foreach (int prerequisite in group) cleared[prerequisite]=1;
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=dbPath}.ToString()))
        {
            db.Open(); using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=75 WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);
            cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(loaded.State with { ClearedQuests=cleared, SkillTreeIndex=0 }));
            cmd.ExecuteNonQuery();
        }
        foreach (ushort id in new ushort[] {977,4730})
        {
            var q=catalog.Find(id)!;
            for(int i=0;i<q.Conditions.Length;i+=2)
            {
                int item=q.Conditions[i], quantity=q.Conditions[i+1];
                var definition=NativeItemCatalog.For(archive).Get(item);
                if (store.PickupMonsterStackable(account.Id,role.Id,templates[0],archive,
                    new WorldItem("ground",0,item,quantity,0,true,definition.StackLimit)).Error!=0)
                    throw new InvalidDataException("觉醒材料夹具错误。");
            }
        }
        var channel = ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter(); await using var host = new ServerHost(archive,directory,log,clock);
        foreach (ushort quest in new ushort[] {7803,977,4730})
        {
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await client.Login(account.Login); await client.Select();
            var box = store.PickupMonsterStackable(account.Id,role.Id,templates[0],archive,
                NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(10086522),1,0));
            if (box.Error!=0) throw new InvalidDataException($"成长任务 {quest} 遗忘礼包入包错误 {box.Error}。");
            await client.Send(160,BitConverter.GetBytes(checked((ushort)box.DestinationSlot)));
            var opened=(await client.ReadUntil(1,160)).Body;
            if (opened[0]!=1) throw new InvalidDataException($"成长任务 {quest} 开包失败 {Convert.ToHexString(opened)}。");
            byte low=(byte)quest, high=(byte)(quest>>8);
            await client.Send(31,[31,0,low,high]);
            if ((await client.ReadUntil(1,31)).Body[0]!=1) throw new InvalidDataException($"无法接取 {quest}。"+log);
            await client.Send(33,[33,0,low,high,0]); await client.ReadUntil(1,33);
            await client.Send(34,[34,0,low,high,255,255,1,0]);
            var response=(await client.ReadUntil(1,34)).Body;
            if (response[0]!=1) throw new InvalidDataException($"成长任务 {quest} 失败。{Convert.ToHexString(response)} "+log);
            var persisted=store.LoadCharacter(account.Id,role.Id,templates[0],archive);
            if (persisted.Character.GrowType != (quest switch {7803=>1,977=>17,_=>33}) ||
                persisted.State.ClearedQuests[quest]!=1 || persisted.State.Skills.Length==0)
                throw new InvalidDataException("成长阶段、技能或完成记录不一致。");
            await client.DisposeAsync();
            int seconds=store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Single(c=>c.Type==33).Seconds;
            clock.Advance(seconds*1000L);
            await using var reconnect=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await reconnect.Login(account.Login);await reconnect.Select();
            var restored=store.LoadCharacter(account.Id,role.Id,templates[0],archive);
            var required=NativeCharacterSkillGrants.For(archive).Mandatory(restored);
            for(int index=0;index<2;index++)
            {
                var tree=restored.State.GetSkillTree(index);
                foreach(var (id,minimum) in required)
                    if(minimum>0 && !tree.Skills.Any(s=>s.Id==id && s.Level>=minimum))
                        throw new InvalidDataException($"成长任务 {quest} 契约到期后技能树 {index} 缺少赠送技能 {id} 等级 {minimum}。");
            }
            var published=reconnect.Seen.Last(p=>p.Class==0 && p.Id==19);
            if(!published.Body.AsSpan().StartsWith(WorldPackets.Skills(restored,NativeSkillCatalog.For(archive))))
                throw new InvalidDataException($"成长任务 {quest} 到期选角的双树技能通知与角色库不符。");
            Console.WriteLine($"PASS Lethe expiry after growth quest {quest}: both saved trees and skill notification");
        }
        Console.WriteLine($"PASS {advancement.Length} PVF growth reward layouts; encrypted swordsman advance, first and second awakening, reconnect and persistence");
    }
}
