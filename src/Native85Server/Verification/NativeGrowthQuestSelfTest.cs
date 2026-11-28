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
        var store = new LocalStore(dbPath);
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
            cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(loaded.State with { ClearedQuests=cleared }));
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
        using var log = new StringWriter(); await using var host = new ServerHost(archive,directory,log);
        foreach (ushort quest in new ushort[] {7803,977,4730})
        {
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await client.Login(account.Login); await client.Select();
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
        }
        Console.WriteLine($"PASS {advancement.Length} PVF growth reward layouts; encrypted swordsman advance, first and second awakening, reconnect and persistence");
    }
}
