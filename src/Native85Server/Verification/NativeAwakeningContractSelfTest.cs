using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeAwakeningContractSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        Directory.CreateDirectory(directory);
        var clock = new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        string path = Path.Combine(directory,"skills.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]>());
        using var startup = new NativePvfArchive(path);
        string database = Path.Combine(directory,"native85.db");
        var template = CharacterTemplates.Load(source)[11];
        var store = new LocalStore(database,clock);
        var account = store.Login("awaken-contract",20,1);
        Check(store.Create(account,"FixedAwake"u8.ToArray(),template)==0,"create");
        var role = store.Characters(account.Id).Single();
        LoadedCharacter Load() => store.LoadCharacter(account.Id,role.Id,template,source);
        _ = Load();
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();
            using var update = db.CreateCommand();
            update.CommandText = "UPDATE characters SET level=55,grow_type=19 WHERE id=$role";
            update.Parameters.AddWithValue("$role",role.Id);
            Check(update.ExecuteNonQuery()==1,"seed awakened character");
        }
        var box = NativeItemCatalog.For(source).Get(762);
        var stock = store.PickupMonsterStackable(account.Id,role.Id,template,source,
            NativeItemFactory.Standalone.CreateDefault(box,1,0));
        Check(stock.Error==0,"grant contract box");
        var channel = ChannelCatalog.Enabled(source).First(c=>c.ChannelId==11);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var log = new StringWriter();
        await using var host = new ServerHost(startup,directory,log,clock);
        startup.Dispose();
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await client.Login(account.Login);
        async Task Select(NativeNetworkRecoverySelfTest.Client connection)
        {
            try { await connection.Select(); }
            catch (InvalidDataException error) { throw new InvalidDataException(error.Message + Environment.NewLine + log); }
        }
        await Select(client);
        var baseline = Load();
        var skill = NativeSkillCatalog.For(source).Get(11,19);
        void Verify(int rank, NativePacket packet)
        {
            var owner = Load();
            for (int i=0;i<2;i++)
            {
                var tree = owner.State.GetSkillTree(i);
                var old = baseline.State.GetSkillTree(i);
                Check(tree.Skills.Single(s=>s.Id==19) == (old.Skills.Single(s=>s.Id==19) with {Level=(byte)rank}) &&
                    tree.Sp==old.Sp && tree.Sfp==old.Sfp,"both ranks, slots and point pools");
            }
            var expected = WorldPackets.Skills(owner,NativeSkillCatalog.For(source));
            Check(packet.Body.AsSpan().StartsWith(expected), "published skill trees match SQLite");
        }
        Check(baseline.State.Skills.Single(s=>s.Id==19).Level==2,"native rank at level 55");
        int start = client.Seen.Count;
        await client.Send(160,BitConverter.GetBytes(stock.DestinationSlot));
        Check((await client.ReadUntil(1,160)).Body[0]==1,"activate");
        Verify(3,client.Seen.Skip(start).Single(p=>p.Class==0 && p.Id==19));
        var until = store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Single(c=>c.Type==27).Seconds;

        async Task ReloadPolicy(bool enabled)
        {
            string next = Path.Combine(directory,"updated.pvf");
            NativePvfFixture.Write(source,next,new Dictionary<string,byte[]> { [skill.Resource] =
                NativePvfFixture.ChangeAfter(source,skill.Resource,"[is apply contract skillmaster]",1,enabled ? 1u : 0u) });
            File.Move(next,path,true);
            await client.Send(439,[]);
            Verify(enabled ? 3 : 2,await client.ReadUntil(0,19));
            await client.ReadUntil(1,439);
        }
        await ReloadPolicy(false);
        await ReloadPolicy(true);
        await client.DisposeAsync();
        await using var reconnect = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await reconnect.Login(account.Login);
        await Select(reconnect);
        var selectBody = reconnect.Seen.Single(p=>p.Class==1 && p.Id==4).Body;
        var terms = new PacketReader(selectBody[17..]);
        Check(terms.Byte()==2,"active contract count on reconnect");
        foreach (int type in new[]{22,27}) Check(terms.Byte()==type && terms.I32()==until,"reconnected contract type and expiry");
        Verify(3,reconnect.Seen.Last(p=>p.Class==0 && p.Id==19));
        var renewal = store.PickupMonsterStackable(account.Id,role.Id,template,source,
            NativeItemFactory.Standalone.CreateDefault(box,1,0));
        Check(renewal.Error==0,"grant renewal");
        int renewalStart = reconnect.Seen.Count;
        await reconnect.Send(160,BitConverter.GetBytes(renewal.DestinationSlot));
        Check((await reconnect.ReadUntil(1,160)).Body[0]==1,"renewal success");
        Check(reconnect.Seen.Skip(renewalStart).Count(p=>p.Class==0 && p.Id==66)==2 &&
            !reconnect.Seen.Skip(renewalStart).Any(p=>p.Class==0 && p.Id==19),"renewal extends terms without changing skills");
        int oldDeadlineStart = reconnect.Seen.Count;
        clock.Advance(until*1000L);
        await reconnect.Send(439,[]);
        await reconnect.ReadUntil(1,439);
        Check(Load().State.Skills.Single(s=>s.Id==19).Level==3 &&
            !reconnect.Seen.Skip(oldDeadlineStart).Any(p=>p.Class==0 && p.Id==66),"old deadline does not remove renewed coverage");
        clock.Advance(until*1000L);
        var updatePacket = await reconnect.ReadUntil(0,19);
        Verify(2,updatePacket);
        var expiredTypes = reconnect.Seen.Skip(oldDeadlineStart).Where(p=>p.Class==0 && p.Id==66).Select(p=>new PacketReader(p.Body))
            .Where(r=>r.U16()==2).Select(r=>(Type:r.Byte(),Seconds:r.I32())).ToArray();
        Check(expiredTypes.Any(c=>c.Type==27 && c.Seconds==0),"online expiry notice");
        Console.WriteLine("PASS fixed awakening: rank 2->3 on both trees, live PVF toggle, reconnect, renewal and idle expiry back to 2 without spending or refunding points");
    }

    private static void Check(bool ok,string message)
    {
        if (!ok) throw new InvalidDataException("Awakening contract: "+message);
    }
}
