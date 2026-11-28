using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeExtractionSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var templates = CharacterTemplates.Load(archive);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        var catalog = NativeItemCatalog.For(archive);
        foreach (var (job, baseJob, toolId) in new[] { (1,0,2600482), (2,3,2600463), (4,11,2600474) })
        {
            var template = templates[(byte)baseJob];
            var account = store.Login($"extract-{job}",20,1);
            if (store.Create(account,System.Text.Encoding.ASCII.GetBytes($"Extractor{job}"),template)!=0)
                throw new InvalidDataException("提取器建角失败。");
            var role = store.Characters(account.Id).Single();
            var initial = store.LoadCharacter(account.Id, role.Id, template, archive);
            var seed = LocalStore.InsertNativeItems(initial.State, [(10020,1), (toolId,1)], catalog);
            int gearSlot = seed.Changed.Single(i=>i.ItemId==10020).Slot;
            int toolSlot = seed.Changed.Single(i=>i.ItemId==toolId).Slot;
            var state = seed.State with { ExpertJobType = (byte)job };
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString()))
            {
                db.Open(); using var cmd=db.CreateCommand();
                cmd.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
                cmd.Parameters.AddWithValue("$state",JsonSerializer.Serialize(state)); cmd.Parameters.AddWithValue("$id",role.Id);
                cmd.ExecuteNonQuery();
            }
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
            await client.Login(account.Login); await client.Select();
            using var w = new PacketWriter(); w.Byte((byte)job); w.U16((ushort)toolSlot); w.U16((ushort)gearSlot);
            var request = w.ToArray();
            var wrong = request.ToArray(); wrong[0]=(byte)(job==2 ? 1 : 2);
            await client.Send(413,wrong);
            if (!(await client.ReadUntil(1,413)).Body.AsSpan().StartsWith(new byte[] { 0,19 }))
                throw new InvalidDataException("副职业资格校验失败。");
            byte[] frame = client.Encode(413,request); await client.Write(frame);
            var reply = new PacketReader((await client.ReadUntil(1,413)).Body);
            if (reply.Byte()!=1 || reply.U16()!=gearSlot || reply.Byte()!=1) throw new InvalidDataException($"提取应答错误，副职业 {job}。{log}");
            int slot=reply.U16(), product=reply.I32(), count=reply.I32();
            if (count != (job==2 ? 4 : 2) || job==1 && product!=3227 || job==4 && product!=2610042)
                throw new InvalidDataException("提取物或数量错误。");
            await client.Write(frame); await client.Send(439,[]); await client.ReadUntil(1,439);
            var saved=store.LoadCharacter(account.Id,role.Id,template,archive).State;
            if (saved.Items.Any(i=>i.Location=="main" && i.Slot==gearSlot && i.ItemId==10020) ||
                saved.Items.Single(i=>i.ItemId==toolId).Count!=1 ||
                saved.Items.Single(i=>i.Location=="main" && i.Slot==slot && i.ItemId==product).Count!=count)
                throw new InvalidDataException("三种提取器的物品归属错误。");
        }
        Console.WriteLine("PASS enchanter, alchemist and doll-controller extraction, reusable tools, grade counts, rejection and replay");
    }
}
