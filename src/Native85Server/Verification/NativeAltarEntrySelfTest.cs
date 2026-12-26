using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Client = Native85Server.Verification.NativeNetworkRecoverySelfTest.Client;

namespace Native85Server.Verification;

internal static class NativeAltarEntrySelfTest
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2026,11,28,12,59,0,TimeSpan.FromHours(8));
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal static async Task Upgrades(NativePvfArchive source,string directory)
    {
        const string script="etc/advancealtar/advancealtarshop.etc";
        string path=Path.Combine(directory,"altar-upgrades.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> {
            [script]=NativePvfFixture.ChangeAfter(source,script,"[star reset fee gold]",2,73)
        });
        using var resources=new NativePvfResources(path,1);
        var archive=resources.Archive;
        string dbPath=Path.Combine(directory,"native85.db");
        var store=new LocalStore(dbPath);
        var clock=new Clock {Now=new DateTimeOffset(2026,11,28,13,1,0,TimeSpan.FromHours(8))};
        var account=store.Login("altar-star",20,0);
        var template=resources.Templates[0];
        if(store.Create(account,"StarOwner"u8.ToArray(),template)!=0) throw new InvalidDataException("altar fixture");
        var role=store.Characters(account.Id).Single();
        var profile=resources.AltarShop.Create(resources.AltarStages.First,0);
        var owned=profile.Purchases.First(p=>resources.AltarShop.Items.Any(i=>i.Id==p.Id && i.Type==p.Type &&
            i.Levels.TryGetValue(p.Level+1,out var next) && next.Price>0 && i.Levels.ContainsKey(p.Level+2)));
        var rule=resources.AltarShop.Items.First(i=>i.Type==owned.Type && i.Id==owned.Id);
        int cost=rule.Levels[owned.Level+1].Price+rule.Levels[owned.Level+2].Price;
        var state=store.LoadCharacter(account.Id,role.Id,template,archive).State with {
            Money=73,Altar=profile with {EarnedStars=cost,AvailableStars=cost}
        };
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dbPath}.ToString());
        db.Open(); using var setup=db.CreateCommand();
        setup.CommandText="UPDATE characters SET level=50 WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
        setup.Parameters.AddWithValue("$id",role.Id); setup.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(state));
        setup.ExecuteNonQuery();
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host=new ServerHost(archive,directory,TextWriter.Null,clock);
        await using var client=await Client.Connect(host,resources.Channels.First(c=>c.ChannelId==11),limit.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(641,[]); await client.ReadUntil(1,641);
        using var w=new PacketWriter(); w.Zeros(16); w.I32(1); w.I32(owned.Type); w.I32(owned.Id);
        w.U16((ushort)(owned.Level+1)); w.U16((ushort)(owned.Level+2));
        await client.Send(642,w.ToArray());
        var bought=new PacketReader((await client.ReadUntil(1,642)).Body);
        if(bought.Byte()!=1 || bought.I32()!=0 || bought.I32()!=0) throw new InvalidDataException("altar upgrade failed");
        WorldState Reload() => store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var upgraded=Reload().Altar!;
        if(upgraded.AvailableStars!=0 || upgraded.Purchases.Single(i=>i.Id==owned.Id && i.Type==owned.Type).Level!=owned.Level+2)
            throw new InvalidDataException("altar upgrade not saved");
        var reset=client.Encode(649,new byte[20]);
        await client.Write(reset);
        var info=new PacketReader((await client.ReadUntil(0,589)).Body);
        info.Byte(); info.Bytes(24); info.U16();
        if(info.U16()!=1) throw new InvalidDataException("altar reset count");
        await client.ReadUntil(1,649);
        var saved=Reload();
        if(saved.Money!=0 || saved.Altar?.AvailableStars!=cost || !saved.Altar.Purchases.SequenceEqual(profile.Purchases))
            throw new InvalidDataException("altar refund");
        await client.Send(649,new byte[20]);
        var denied=new PacketReader((await client.ReadUntil(1,649)).Body); denied.Byte(); denied.I32();
        if(denied.I32()!=3 || Reload().Altar?.StarResets!=1) throw new InvalidDataException("altar unfunded reset");
        Console.WriteLine($"PASS altar star shop: levels {owned.Level+1} and {owned.Level+2} cost {cost}, PVF reset fee 73, defaults restored, second fee refused");
    }

    internal static async Task Reward(NativePvfArchive source,string directory)
    {
        const string script = "etc/advancealtar/advancealtarachievementreward.etc";
        var tokens = source.Tokens(script);
        var rows = Enumerable.Range(0,tokens.Count).Where(i => tokens[i].Text == "[reward item]").Take(2).ToArray();
        var bytes = NativePvfFixture.ChangeToken(source,script,tokens[rows[0]+3],17);
        foreach (int row in rows)
            NativePvfFixture.ChangeToken(source,script,tokens[row+4],NativePvfFixture.StringIndex(source,"event"),bytes);
        string path = Path.Combine(directory,"reward.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [script] = bytes });
        using var resources = new NativePvfResources(path,1);
        var rules = resources.AltarAchievements.Entries.Take(2).ToArray();
        var template = resources.Templates[4];
        string dbPath = Path.Combine(directory,"native85.db");
        var store = new LocalStore(dbPath);
        var account = store.Login("altar-reward",20,1);
        if (store.Create(account,"RewardOwner"u8.ToArray(),template) != 0) throw new InvalidDataException("altar fixture");
        var role = store.Characters(account.Id).Single();
        var progress = resources.AltarShop.Create(resources.AltarStages.First,0) with {
            Achievements = rules.ToDictionary(rule => rule.Id,rule => false)
        };
        var state = store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State with { Altar = progress };
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder{ DataSource = dbPath }.ToString());
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
        sql.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(state));
        sql.Parameters.AddWithValue("$id",role.Id);
        sql.ExecuteNonQuery();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host = new ServerHost(resources.Archive,directory,TextWriter.Null);
        await using var client = await Client.Connect(host,resources.Channels.First(c => c.ChannelId==11),limit.Token);
        await client.Login(account.Login); await client.Select();
        async Task Claim(int id, int error, NativeAltarPrize[] expected)
        {
            using var w = new PacketWriter(); w.Bytes(Enumerable.Repeat((byte)77,16).ToArray()); w.I32(id);
            await client.Send(648,w.ToArray());
            var r = new PacketReader((await client.ReadUntil(1,648)).Body);
            if (r.Byte()!=1 || r.I32()!=0 || r.I32()!=error || r.I32()!=id || r.I32()!=expected.Length)
                throw new InvalidDataException("altar achievement response");
            foreach (var prize in expected)
                if (r.I32()!=(prize.EventOnly ? 1 : 0) || r.I32()!=prize.Item || r.I32()!=prize.Count)
                    throw new InvalidDataException("altar achievement prize");
        }
        long Count(string condition)
        {
            sql.CommandText = "SELECT COUNT(*) FROM native_mail WHERE receiver_id=$id AND " + condition;
            return (long)sql.ExecuteScalar()!;
        }
        await Claim(-77,2,[]);
        sql.CommandText = "CREATE TRIGGER deny_claim BEFORE INSERT ON native_mail BEGIN SELECT RAISE(ABORT,'fixture'); END";
        sql.ExecuteNonQuery();
        await Claim(rules[0].Id,3,[]);
        if (Count("1=1")!=0 || store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Altar!.Achievements[rules[0].Id])
            throw new InvalidDataException("altar claim rollback");
        sql.CommandText = "DROP TRIGGER deny_claim"; sql.ExecuteNonQuery();
        await Claim(rules[0].Id,0,rules[0].Prizes);
        await Claim(rules[0].Id,3,[]);
        if (Count("json_extract(item,'$.Count')=17")!=1 || Count("1=1")!=1)
            throw new InvalidDataException("altar claim attachment");
        sql.CommandText = "INSERT INTO dnf_event_log(event_type,server_id,start_time,end_time,parameter1,parameter2) VALUES(119,0,0,0,0,0)";
        sql.ExecuteNonQuery();
        await Claim(rules[1].Id,0,rules[1].Prizes);
        if (Count("letter_state=1")!=3 || Count("1=1")!=3) throw new InvalidDataException("altar event letters");
        Console.WriteLine("PASS altar achievement: eligibility, rollback, retry, replay, changed PVF quantity, separate event mail");
    }

    internal static async Task Slots(NativePvfArchive source,string directory)
    {
        using var resources=new NativePvfResources(source.Path,1);
        var template=resources.Templates[5];
        var dbPath=Path.Combine(directory,"native85.db");
        var store=new LocalStore(dbPath);
        var clock=new Clock {Now=new DateTimeOffset(2026,11,28,13,5,0,TimeSpan.FromHours(8))};
        var account=store.Login("altar-slots",20,1);
        if(store.Create(account,"SlotKeeper"u8.ToArray(),template)!=0) throw new InvalidDataException("slot fixture");
        var role=store.Characters(account.Id).Single();
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dbPath}.ToString());
        db.Open(); using var setup=db.CreateCommand();
        setup.CommandText="UPDATE characters SET level=50 WHERE id=$id"; setup.Parameters.AddWithValue("$id",role.Id);
        setup.ExecuteNonQuery();
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host=new ServerHost(source,directory,TextWriter.Null,clock);
        await using var client=await Client.Connect(host,resources.Channels.First(c=>c.ChannelId==11),limit.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(641,[]); await client.ReadUntil(1,641);
        AltarRidable Reload() => store.LoadCharacter(account.Id,role.Id,template,source).State.Altar!;
        var profile=Reload();
        var first=profile.Slots.First(s=>s.Type==1 && s.Item!=0 && !s.Locked);
        var other=profile.Slots.First(s=>s.Type==1 && s.Number!=first.Number && !s.Locked);
        void Write(PacketWriter w,AltarSlot slot)
        {
            w.I32(slot.Type); w.Byte(slot.Number); w.Bytes([9,8,7]); w.I32(slot.Item);
        }
        async Task Request(AltarSlot from,AltarSlot? to,byte install,int expected)
        {
            using var w=new PacketWriter(); w.Zeros(16); w.I32(77); w.Byte(install); w.Zeros(3);
            Write(w,from);
            if(to!=null) Write(w,to);
            ushort code=to==null ? (ushort)643 : (ushort)646;
            await client.Send(code,w.ToArray());
            var r=new PacketReader((await client.ReadUntil(1,code)).Body);
            if(r.Byte()!=1 || r.I32()!=0 || r.I32()!=expected || r.I32()!=77)
                throw new InvalidDataException("祭坛槽应答错误 "+code);
        }
        await Request(first,other,0,0);
        await Request(first,other,0,3);
        var occupied=other with { Item=first.Item };
        await Request(occupied,null,1,4);
        await Request(occupied,null,0,0);
        await Request(first with { Item=first.Item },null,1,0);
        if(Reload().Slots.Single(s=>s.Type==first.Type && s.Number==first.Number).Item!=first.Item)
            throw new InvalidDataException("祭坛设置未保存");
        Console.WriteLine("PASS altar slots: exchange, stale snapshot refused, duplicate install refused, clear, reinstall, context echoed and persisted");
    }

    internal static async Task Run(NativePvfArchive original, string directory, bool stageTest = false, bool waveTest = false, bool clearTest = false,
        bool gaugeTest = false)
    {
        const string cfg = "etc/advancealtar/advancealtarconfig.etc";
        string pvf = Path.Combine(directory,"altar.pvf");
        void Write(string path, uint tickets) => NativePvfFixture.Write(original,path,new Dictionary<string,byte[]> {
            [cfg] = NativePvfFixture.ChangeAfter(original,cfg,"[daily refill ticket]",1,tickets)
        });
        Write(pvf,5);
        string database = Path.Combine(directory,"native85.db");
        var store = new LocalStore(database);
        var account = store.Login("altar-owner",20,1);
        var template = CharacterTemplates.Load(original)[11];
        if (store.Create(account,"AltarOwner"u8.ToArray(),template) != 0) throw new InvalidDataException("Altar owner");
        var role = store.Characters(account.Id).Single();
        var clock = new Clock();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var fixture = new NativePvfArchive(pvf);
        await using var host = new ServerHost(fixture,directory,TextWriter.Null,clock);
        fixture.Dispose();
        var channel = ChannelCatalog.Enabled(original).Single(c => c.ChannelId == 11);
        async Task<Client> Login()
        {
            var client = await Client.Connect(host,channel,deadline.Token);
            await client.Login(account.Login); await client.Select(); return client;
        }
        async Task<PacketReader> Open(Client client,int expected)
        {
            await client.Send(641,[]);
            var r = new PacketReader((await client.ReadUntil(1,641)).Body);
            if (r.Byte() != 1 || r.I32() != 0 || r.I32() != expected) throw new InvalidDataException("Altar admission " + expected);
            return r;
        }
        if (!stageTest && !waveTest && !clearTest && !gaugeTest)
        {
            await using var low = await Login();
            await Open(low,1);
            clock.Now = clock.Now.AddMinutes(1);
            await Open(low,4);
        }
        else clock.Now = clock.Now.AddMinutes(1);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString()))
        {
            db.Open(); using var sql = db.CreateCommand();
            sql.CommandText="UPDATE characters SET level=50 WHERE id=$role";
            sql.Parameters.AddWithValue("$role",role.Id); sql.ExecuteNonQuery();
        }
        async Task CheckRidable(Client client,int tickets)
        {
            var r = await Open(client,0);
            if (r.I32()!=1 || r.I32()!=1 || r.I32()!=tickets) throw new InvalidDataException("Altar tickets");
            r.Bytes(25);
            if (r.I32()!=1 || r.I32()!=3511 || r.I32()!=-1) throw new InvalidDataException("First altar stage");
            var owned = new HashSet<(int,int)>();
            for (int type=0;type<3;type++)
            {
                int count = r.I32();
                if (count<=0) throw new InvalidDataException("Default altar shop type " + type);
                for (int i=0;i<count;i++)
                {
                    if (r.I32()!=type || !owned.Add((type,r.I32()))) throw new InvalidDataException("Altar shop row");
                    r.U16(); r.U16();
                }
            }
            for (int type=1;type<=2;type++)
            {
                if (r.I32()!=6) throw new InvalidDataException("Altar slots");
                for (int i=0;i<6;i++)
                {
                    if (r.Byte()!=(type==2 && i>=4 ? 1 : 0) || r.I32()!=type || r.Byte()!=i) throw new InvalidDataException("Altar slot row");
                    int item = r.I32();
                    if (item!=0 && !owned.Contains((type-1,item))) throw new InvalidDataException("Unowned altar slot item");
                }
            }
            if (r.I32()!=0) throw new InvalidDataException("Altar unearned rewards");
        }
        if (stageTest || waveTest || clearTest || gaugeTest)
        {
            await using var client = await Login();
            await Open(client,0);
            async Task Select(int id)
            {
                using var select = new PacketWriter();
                select.U16((ushort)id); select.Byte(0); select.Byte(4); select.Byte(0);
                await client.Send(16,select.ToArray());
            }
            await Select(3512);
            var denied = new PacketReader((await client.ReadUntil(1,16)).Body);
            if (denied.Byte() != 0 || denied.I32() != 8) throw new InvalidDataException("Unopened stage");
            await Select(3511);
            var stage = new PacketReader((await client.ReadUntil(0,582)).Body);
            if (stage.I32() != 3511 || stage.I32() != 0) throw new InvalidDataException("Selected stage");
            var map = new PacketReader((await client.ReadUntil(0,583)).Body);
            if (map.I32()!=0 || map.I32()!=1 || map.I32()!=25081 || map.I32()!=145000 || map.I32()!=0 ||
                map.I32()!=2 || map.I32()!=0 || map.I32()!=0 || map.I32()!=0 || map.I32()!=1 || map.I32()!=125000 ||
                map.I32()!=1) throw new InvalidDataException("Map phase summary");
            int towers = map.I32();
            if (towers < 1 || towers > 2) throw new InvalidDataException("Map towers " + towers);
            for (int i=0;i<towers;i++)
            {
                if (map.I32() is not (0 or 1) || map.U16()!=i || map.U16()==0 || map.Byte()!=1) throw new InvalidDataException("Map tower");
                map.Bytes(4);
            }
            var load = client.Encode(37,new byte[8]);
            await client.Write(load); await client.ReadUntil(0,30);
            if (gaugeTest)
            {
                await client.Send(647,new byte[14]); await client.ReadUntil(1,647);
                async Task<(int Error,int Gauge)> Summon(int id, int level)
                {
                    using var w = new PacketWriter(); w.Zeros(16); w.I32(id); w.I32(level);
                    await client.Send(645,w.ToArray());
                    var r = new PacketReader((await client.ReadUntil(1,645)).Body);
                    r.Byte(); r.I32(); int error = r.I32();
                    if (r.Byte()!=0) throw new InvalidDataException("Summon slot");
                    r.Bytes(3); if (r.I32()!=id) throw new InvalidDataException("Summon item");
                    return (error,r.I32());
                }
                if (await Summon(2749171,0)!=(2,0)) throw new InvalidDataException("Summon requires gauge");
                clock.Now = clock.Now.AddSeconds(5);
                if (await Summon(2749171,0)!=(0,0)) throw new InvalidDataException("Summon cost or gauge accumulation");
                clock.Now = clock.Now.AddSeconds(8);
                var frame = client.Encode(644,new byte[24]); await client.Write(frame);
                var upgrade = new PacketReader((await client.ReadUntil(1,644)).Body);
                if (upgrade.Byte()!=1 || upgrade.I32()!=0 || upgrade.I32()!=0 || upgrade.I32()!=0 || upgrade.I32()!=1 || upgrade.I32()!=0)
                    throw new InvalidDataException("Altar gauge upgrade");
                await client.Write(frame);
                if ((await client.ReadUntil(1,644)).Body[5]!=3) throw new InvalidDataException("Gauge replay");
                clock.Now=clock.Now.AddSeconds(5);
                if (await Summon(2749171,0)!=(3,5500) || await Summon(2749171,1)!=(0,500))
                    throw new InvalidDataException("Altar gauge level or unit cost");
                Console.WriteLine("PASS altar gauge accrual, unit cost and slot match, upgrade, replay and next-level rate");
                return;
            }
            if (clearTest)
            {
                await client.Send(647,new byte[14]); await client.ReadUntil(1,647);
                clock.Now = clock.Now.AddSeconds(150);
                await Open(client,3);
                var spawns = client.Seen.Where(p => p.Class==0 && p.Id==584).Select(p => new PacketReader(p.Body).U16()).ToArray();
                if (spawns.Length!=12 || spawns.Distinct().Count()!=12) throw new InvalidDataException("Full altar spawn list");
                foreach (ushort uid in spawns[..^1])
                {
                    await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:true));
                    await client.ReadUntil(0,38);
                }
                using var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
                db.Open(); using var cmd = db.CreateCommand();
                cmd.CommandText = "CREATE TRIGGER fail_altar BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'isolated altar fault'); END";
                cmd.ExecuteNonQuery();
                var final = client.Encode(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(spawns[^1],suppressDrops:true));
                await client.Write(final);
                if ((await client.ReadUntil(1,39)).Body[0]!=0) throw new InvalidDataException("Altar rollback");
                cmd.CommandText="SELECT COUNT(*) FROM native_mail WHERE receiver_id=$role AND item IS NOT NULL";
                cmd.Parameters.AddWithValue("$role",role.Id);
                if (Convert.ToInt32(cmd.ExecuteScalar())!=0 ||
                    store.LoadCharacter(account.Id,role.Id,template,original).State.Altar?.FreeTickets!=5) throw new InvalidDataException("Altar rollback state");
                cmd.CommandText="DROP TRIGGER fail_altar"; cmd.ExecuteNonQuery();
                await client.Write(final);
                var clear = new PacketReader((await client.ReadUntil(0,588)).Body);
                clear.Bytes(13);
                if (clear.I32()!=3511 || clear.I32()!=0 || clear.I32()!=3) throw new InvalidDataException("Altar clear stars");
                clear.Bytes(3);
                if (clear.I32()!=1 || clear.I32()!=0 || clear.I32()!=2749211 || clear.I32()!=4) throw new InvalidDataException("Altar reward item");
                await client.Write(final);
                clock.Now=clock.Now.AddSeconds(4);
                await Open(client,3);
                if (!client.Seen.Any(p=>p.Class==0 && p.Id==587 && p.Body[0]==3)) throw new InvalidDataException("Altar end window");
                int menuStart=client.Seen.Count;
                await client.Send(72,[2,1]); await client.Send(439,[]); await client.ReadUntil(1,439);
                if (!client.Seen.Skip(menuStart).Any(p=>p.Class==1 && p.Id==72 && p.Body.AsSpan().StartsWith(new byte[]{1,2,1}))
                    || client.Seen.Skip(menuStart).Any(p=>p.Class==0 && p.Id==24))
                    throw new InvalidDataException("Altar menu preview must leave the completed stage open");
                async Task CheckShortcuts()
                {
                    int start=client.Seen.Count;
                    await client.Send(439,[]); await client.ReadUntil(1,439);
                    var restored=store.LoadCharacter(account.Id,role.Id,template,original).State;
                    var updates=client.Seen.Skip(start).Where(p=>p.Class==0 && p.Id==14).ToArray();
                    foreach(int slot in Enumerable.Range(3,6))
                    {
                        var expected=InventoryPackets.UpdatedSlot(restored,new(0,slot,0));
                        if(updates.Count(p=>p.Body.AsSpan().StartsWith(expected))!=1)
                            throw new InvalidDataException($"altar town return missing shortcut slot {slot}");
                    }
                }
                await client.Send(132,[]); await client.ReadUntil(0,24);
                await CheckShortcuts();
                cmd.CommandText = "SELECT id FROM native_mail WHERE receiver_id=$role AND item IS NOT NULL";
                int postal = Convert.ToInt32(cmd.ExecuteScalar());
                await client.Send(95,BitConverter.GetBytes(postal));
                if ((await client.ReadUntil(1,95)).Body[0]!=1) throw new InvalidDataException("Altar reward mail claim");
                var saved = store.LoadCharacter(account.Id,role.Id,template,original).State;
                if (saved.Altar is not { FreeTickets:4, EarnedStars:3, AvailableStars:3 } fresh ||
                    fresh.StageStars[3511]!=0 || fresh.StageStars[3512]!=-1 || saved.Items.Single(i=>i.ItemId==2749211).Count!=4)
                    throw new InvalidDataException("Altar settlement state");
                await Open(client,0);
                await Select(3512); await client.ReadUntil(0,583);
                await client.Send(37,new byte[8]); await client.ReadUntil(0,30);
                await client.Send(647,new byte[14]); await client.ReadUntil(1,647);
                int failureStart=client.Seen.Count;
                var deathFrame=client.Encode(40,new byte[4]);
                await client.Write(deathFrame); await client.Write(deathFrame);
                await client.Send(439,[]); await client.ReadUntil(1,439);
                clock.Now=clock.Now.AddSeconds(2);
                await client.Send(439,[]); await client.ReadUntil(1,439);
                if (client.Seen.Skip(failureStart).Count(p=>p.Class==0 && p.Id==587 && BitConverter.ToInt32(p.Body)==1)!=1
                    || client.Seen.Skip(failureStart).Any(p=>p.Class==0 && p.Id==588))
                    throw new InvalidDataException("Altar rider death must give one failure and no victory reward");
                await client.Send(72,[1,2]); await client.ReadUntil(1,72); await client.ReadUntil(0,24);
                await CheckShortcuts();
                Console.WriteLine("PASS altar menu preview, rider death, replay and confirmed town return");
                Console.WriteLine("PASS altar normal clear all enemies, failed commit retry, stars, ticket, mailed reward claim and next stage entry");
                return;
            }
            if (waveTest)
            {
                async Task Pause(bool paused)
                {
                    byte[] packet = new byte[14]; packet[13] = paused ? (byte)1 : (byte)0;
                    await client.Send(647,packet);
                    var ack = new PacketReader((await client.ReadUntil(1,647)).Body);
                    if (ack.Byte()!=1 || ack.I32()!=0 || ack.I32()!=0 || ack.Byte()!=packet[13]) throw new InvalidDataException("Altar pause state");
                }
                await Pause(false);
                clock.Now = clock.Now.AddSeconds(9);
                await Pause(true);
                clock.Now = clock.Now.AddSeconds(20);
                await Pause(false);
                if (client.Seen.Any(p => p.Class==0 && p.Id==584)) throw new InvalidDataException("Altar advanced while paused");
                clock.Now = clock.Now.AddSeconds(1);
                await client.Send(641,[]);
                var spawn = new PacketReader((await client.ReadUntil(0,584)).Body);
                ushort uid = spawn.U16();
                if (uid!=towers || spawn.U16()!=0 || spawn.I32()!=1 || spawn.Byte()!=1) throw new InvalidDataException("First altar summon");
                spawn.Bytes(3);
                if (spawn.I32()!=0 || spawn.I32()!=64599 || spawn.U16()!=1) throw new InvalidDataException("First enemy definition");
                byte[] death = NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:true);
                await client.Send(39,death); await client.ReadUntil(0,38);
                await client.Send(39,death); await Pause(true);
                if (client.Seen.Count(p => p.Class==0 && p.Id==38)!=1) throw new InvalidDataException("Replayed altar death");
                Console.WriteLine("PASS PVF altar wave initial delay, suspended timeline, resume, spawn UID following towers, death and replay");
            }
            await client.Write(load); await client.Send(132,[]); await client.ReadUntil(0,24);
            if (client.Seen.Count(p => p.Class==0 && p.Id==30)!=1 ||
                store.LoadCharacter(account.Id,role.Id,template,original).State.Altar?.FreeTickets != 5)
                throw new InvalidDataException("Altar loading or ticket");
            Console.WriteLine("PASS altar first room admission, locked successor, phase timing, purchased map towers, load replay and town return");
            return;
        }
        await using (var first = await Login())
        {
            await CheckRidable(first,5);
            await Open(first,3);
            await first.Send(132,[]); await first.ReadUntil(0,24);
        }
        string next = Path.Combine(directory,"next.pvf");
        Write(next,7); File.Move(next,pvf,true);
        await using (var second = await Login()) await CheckRidable(second,5);
        clock.Now = clock.Now.AddDays(1);
        await using (var third = await Login()) await CheckRidable(third,7);
        Console.WriteLine("PASS altar schedule and level errors, initial stage, three shop groups, slots, town return, relog and daily PVF refill");
    }
}
