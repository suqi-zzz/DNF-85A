using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDailyScheduleSelfTest
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2026,11,28,13,59,0,TimeSpan.FromHours(8));
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal static async Task KiriCargo(NativePvfArchive source,string directory)
    {
        const string script="etc/kiricargo.evt";
        string pvf=Path.Combine(directory,"cargo.pvf");
        void Write(string target,uint price,uint days,uint item)
        {
            var raw=NativePvfFixture.ChangeAfter(source,script,"[purchase gold]",1,price);
            NativePvfFixture.ChangeAfter(source,script,"[day for expiration]",1,days,raw);
            NativePvfFixture.ChangeAfter(source,script,"[reward item]",1,item,raw);
            NativePvfFixture.Write(source,target,new Dictionary<string,byte[]> { [script]=raw });
        }
        Write(pvf,30,1,3055);
        var clock=new Clock();
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database,clock);
        var account=store.Login("kiri-cargo",20,1);
        var templates=CharacterTemplates.Load(source);
        if(store.Create(account,"KiriOne"u8.ToArray(),templates[0])!=0 ||
            store.Create(account,"KiriTwo"u8.ToArray(),templates[1])!=0) throw new InvalidDataException("kiri fixture");
        var roles=store.Characters(account.Id).OrderBy(r=>r.Slot).ToArray();
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open(); using var cmd=db.CreateCommand();
        foreach(var role in roles)
        {
            store.LoadCharacter(account.Id,role.Id,templates[role.Job],source);
            cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.Money',100) WHERE character_id=$id";
            cmd.Parameters.Clear(); cmd.Parameters.AddWithValue("$id",role.Id); cmd.ExecuteNonQuery();
        }
        using var archive=new NativePvfArchive(pvf);
        using var log=new StringWriter(); await using var host=new ServerHost(archive,directory,log,clock);
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        archive.Dispose();
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        async Task<NativeNetworkRecoverySelfTest.Client> Connect(byte slot)
        {
            var c=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await c.Login(account.Login); await c.Select(slot); return c;
        }
        async Task<uint> Info(NativeNetworkRecoverySelfTest.Client c) =>
            new PacketReader((await c.ReadUntil(0,602)).Body).U32();
        await using(var first=await Connect(0))
        {
            if(!first.Seen.Any(p=>p.Class==0 && p.Id==602) && await Info(first)!=uint.MaxValue) throw new InvalidDataException("kiri initial");
            await first.Send(542,[]); if((await first.ReadUntil(1,542)).Body[0]!=1 || await Info(first)!=86400) throw new InvalidDataException("kiri purchase");
            await first.Send(542,[]); if((await first.ReadUntil(1,542)).Body[1]!=20) throw new InvalidDataException("kiri duplicate");
        }
        string replacement=Path.Combine(directory,"changed.pvf"); Write(replacement,41,2,3056); File.Move(replacement,pvf,true);
        await using var second=await Connect(1);
        await second.Send(543,[]); if((await second.ReadUntil(1,543)).Body[1]!=21) throw new InvalidDataException("kiri early claim");
        clock.Now=clock.Now.AddDays(1);
        await second.Send(543,[]); if((await second.ReadUntil(1,543)).Body[0]!=1 || await Info(second)!=uint.MaxValue) throw new InvalidDataException("kiri mature");
        await second.Send(543,[]); if((await second.ReadUntil(1,543)).Body[1]!=21) throw new InvalidDataException("kiri duplicate claim");
        await second.Send(542,[]); if((await second.ReadUntil(1,542)).Body[0]!=1 || await Info(second)!=172800) throw new InvalidDataException("kiri changed term");
        var paid=store.LoadCharacter(account.Id,roles[0].Id,templates[0],source).State;
        var claimed=store.LoadCharacter(account.Id,roles[1].Id,templates[1],source).State;
        if(paid.Money!=70 || claimed.Money!=59 || !claimed.Items.Any(i=>i.ItemId==3055 && i.Count==1))
            throw new InvalidDataException("kiri ownership");
        Console.WriteLine("PASS Kiri cargo: account countdown, original reward after PVF replacement, cross-character claim, replay and new price/term");
    }

    internal static void Attendance(NativePvfArchive source,string directory)
    {
        const string script="event/attendance.evt";
        string path=Path.Combine(directory,"attendance.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> {
            [script]=NativePvfFixture.ChangeAfter(source,script,"[fatigue]",1,2)
        });
        using var settings=new NativePvfResources(path,1);
        var rules=settings.Fatigue.Events.Attendance ?? throw new InvalidDataException("attendance calendar missing");
        var clock=new Clock { Now=new DateTimeOffset(2014,1,23,12,0,0,TimeSpan.FromHours(8)) };
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database,clock);
        var account=store.Login("attendance",20,1);
        var template=settings.Templates[3];
        if(store.Create(account,"Attendance"u8.ToArray(),template)!=0) throw new InvalidDataException("attendance fixture");
        var role=store.Characters(account.Id).Single();
        byte[] Claim() => store.ClaimAttendance(role,settings,42,true,false).Reply;
        void Denied(byte expected)
        {
            var r=new PacketReader(Claim());
            if (r.Byte()!=0 || r.Byte()!=expected || r.U16()!=42) throw new InvalidDataException($"attendance refusal {expected}");
        }
        Denied(7);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open(); using var cmd=db.CreateCommand();
        cmd.CommandText="INSERT INTO dnf_event_log VALUES(1,86,0,1,0,0,0)";
        cmd.ExecuteNonQuery();
        void Spend() => store.EnterNewRoom(account.Id,role.Id,template,settings.Archive,settings.Luck,settings.Fatigue,1);
        Spend(); Denied(22); Spend();
        cmd.CommandText="CREATE TRIGGER stop_attendance BEFORE INSERT ON event_ingame_history BEGIN SELECT RAISE(ABORT,'rollback'); END";
        cmd.ExecuteNonQuery();
        try { Claim(); throw new InvalidDataException("attendance transaction did not roll back"); }
        catch(SqliteException) { }
        cmd.CommandText="SELECT COUNT(*) FROM native_mail";
        if(Convert.ToInt32(cmd.ExecuteScalar())!=0) throw new InvalidDataException("mail escaped rollback");
        cmd.CommandText="DROP TRIGGER stop_attendance"; cmd.ExecuteNonQuery();
        var reply=new PacketReader(Claim());
        if(reply.Byte()!=1 || reply.U16()!=42 || reply.U32()!=(1u<<22) || reply.I32()!=20140123)
            throw new InvalidDataException("attendance receipt");
        Denied(18);
        cmd.CommandText="SELECT json_extract(item,'$.ItemId') FROM native_mail";
        if(Convert.ToInt32(cmd.ExecuteScalar())!=rules.Rewards[0].Item) throw new InvalidDataException("wrong daily mail");
        clock.Now=clock.Now.AddDays(1); Denied(22);
        clock.Now=clock.Now.AddMonths(1); Denied(7);
        Console.WriteLine($"PASS attendance: repeat event gate, PVF fatigue threshold {rules.Fatigue}, room charges, mail {rules.Rewards[0].Item}, rollback/replay and day boundary");
    }

    internal static async Task AttendancePanel(NativePvfArchive archive,string directory)
    {
        var clock=new Clock {Now=new DateTimeOffset(2014,1,23,12,0,0,TimeSpan.FromHours(8))};
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database,clock);
        var account=store.Login("attendance-panel",20,1);
        var template=CharacterTemplates.Load(archive)[1];
        if(store.Create(account,"AttPanel"u8.ToArray(),template)!=0) throw new InvalidDataException("attendance fixture");
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            INSERT INTO dnf_event_log VALUES(1,86,0,1,0,0,0);
            INSERT INTO native_attendance_fatigue VALUES($id,20140123,20);
            INSERT INTO event_ingame_history VALUES($id,15,2,100),($id,16,7,8);
            """;
        cmd.Parameters.AddWithValue("$id",account.Id); cmd.ExecuteNonQuery();
        using var log=new StringWriter();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host=new ServerHost(archive,directory,log,clock);
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        async Task<NativeNetworkRecoverySelfTest.Client> Connect()
        {
            var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await client.Login(account.Login); await client.Select(); return client;
        }
        async Task<PacketReader> Packet(NativeNetworkRecoverySelfTest.Client c,ushort id)
        {
            var seen=c.Seen.LastOrDefault(p=>p.Class==0 && p.Id==id);
            return new PacketReader((seen ?? await c.ReadUntil(0,id)).Body);
        }
        await using (var client=await Connect())
        {
            var init=await Packet(client,374);
            if(init.I32()!=20140123 || init.Byte()!=1 || init.U16()!=86 || init.U16()!=20 ||
                (await Packet(client,375)).Byte()!=0) throw new InvalidDataException("initial calendar");
            await client.Send(426,[86,0]);
            var ack=new PacketReader((await client.ReadUntil(1,426)).Body);
            if(ack.Byte()!=1 || ack.U16()!=86 || ack.U32()!=(1u<<22) || ack.I32()!=20140123)
                throw new InvalidDataException("wire attendance receipt");
        }
        await using var relog=await Connect();
        var saved=await Packet(relog,375);
        if(saved.Byte()!=1 || saved.U16()!=1 || saved.U32()!=(1u<<22)) throw new InvalidDataException("calendar history");
        Console.WriteLine("PASS event panel: selected character sees fatigue, CMD426 claims, relog restores history and excludes rainbow/cargo records");
    }

    internal static async Task Run(NativePvfArchive source, string directory)
    {
        await VerifyScriptRefill(source,Path.Combine(directory,"refill"));
        await VerifyTimedTitles(source,Path.Combine(directory,"timed-titles"));
        const string script = "etc/chn_servercheckschedule.etc";
        string pvf = Path.Combine(directory,"schedule.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]>());
        using var archive = new NativePvfArchive(pvf);
        var clock = new Clock();
        var store = new LocalStore(Path.Combine(directory,"native85.db"));
        var template = CharacterTemplates.Load(source)[0];
        var account = store.Login("schedule",20,0);
        if (store.Create(account,"Calendar"u8.ToArray(),template) != 0) throw new InvalidDataException("Schedule fixture");
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log,clock);
        archive.Dispose();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel = ChannelCatalog.Enabled(source).Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(13,[]); await client.ReadUntil(1,13);
        static void Check(byte[] body, int state, int seconds)
        {
            var r = new PacketReader(body);
            if (r.I32() != 4 || r.I32() != state || r.I32() != 10 || r.I32() != seconds)
                throw new InvalidDataException("Daily schedule notice " + Convert.ToHexString(body));
        }
        Check(client.Seen.Single(p => p.Class == 0 && p.Id == 554).Body,2,0);
        async Task Tick(DateTimeOffset date)
        {
            clock.Now = date;
            await client.Send(13,[]);
            await client.ReadUntil(1,13);
        }
        await Tick(clock.Now.AddMinutes(1));
        Check(client.Seen.Last(p => p.Class == 0 && p.Id == 554).Body,0,0);
        var tokens = source.Tokens(script);
        var time = tokens.First(t => t.Type == 7 && t.Text == "13:59:59");
        string replacement = Path.Combine(directory,"next.pvf");
        var extended = NativePvfFixture.ChangeToken(source,script,time,NativePvfFixture.StringIndex(source,"19:59:59"));
        NativePvfFixture.Write(source,replacement,new Dictionary<string,byte[]> { [script] = extended });
        File.Move(replacement,pvf,true);
        await Tick(clock.Now.AddMinutes(1));
        Check(client.Seen.Last(p => p.Class == 0 && p.Id == 554).Body,1,21539);
        Console.WriteLine("PASS weekend altar schedule, selected-character notice, minute boundary and hot replacement of active window");
    }

    private static async Task VerifyScriptRefill(NativePvfArchive source,string directory)
    {
        Directory.CreateDirectory(directory);
        const int helix=10093393,dragon=10002520;
        const string resource="etc/chn_server_limititemusageinfo.etc";
        var clock=new Clock {Now=new DateTimeOffset(2029,12,29,6,0,0,TimeSpan.FromHours(8))};
        var store=new LocalStore(Path.Combine(directory,"native85.db"),clock);
        var account=store.Login("refill-test",20,1);var template=CharacterTemplates.Load(source)[0];
        if(store.Create(account,"Refill"u8.ToArray(),template)!=0) throw new InvalidDataException("refill fixture");
        var role=store.Characters(account.Id).Single();store.SetTutorialFlag(account.Id,role.Id,31);
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,source).State;
        const int resetItem=4182;
        var old=LocalStore.InsertNativeItems(Load(),[(helix,7),(resetItem,2)],NativeItemCatalog.For(source)).State;
        var questItem=old.Items.Single(i=>i.ItemId==resetItem);
        old=old with {Items=[..old.Items,questItem with {Location="cargo",Slot=0}]};
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString());
        db.Open();using var seed=db.CreateCommand();
        seed.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
        seed.Parameters.AddWithValue("$id",role.Id);seed.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(old with {
            FatigueDayStartUtc=clock.Now.AddDays(-1).ToUnixTimeSeconds()}));
        if(seed.ExecuteNonQuery()!=1) throw new InvalidDataException("refill fixture seed");
        string live=Path.Combine(directory,"live.pvf");
        NativePvfFixture.Write(source,live,new Dictionary<string,byte[]>());
        using var archive=new NativePvfArchive(live);
        await using var host=new ServerHost(archive,directory,TextWriter.Null,clock);
        archive.Dispose();
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,ChannelCatalog.Enabled(source).Single(c=>c.ChannelId==11),deadline.Token);
        await client.Login(account.Login);await client.Select();
        void Counts(int first,int second)
        {
            var bag=Load().Items.Where(i=>i.Location=="main").ToArray();
            int Count(int id)=>bag.Where(i=>i.ItemId==id).Sum(i=>i.Count);
            if(Count(helix)!=first || Count(dragon)!=second || Count(10086504)!=0 || Count(10086544)!=0)
                throw new InvalidDataException($"PVF daily grants: expected {first}/{second}, found {Count(helix)}/{Count(dragon)}");
        }
        Counts(3,3);
        byte[] table=NativePvfFixture.ChangeAfter(source,resource,"[refill item]",2,5);
        NativePvfFixture.ChangeAfter(source,resource,"[refill item]",5,0,table);
        var tokens=source.Tokens(resource);
        int at=tokens[NativePvfSections.FindUnique(tokens,resource,"[/reset item]")].SourceOffset;
        using var resetRow=new MemoryStream();
        using(var w=new BinaryWriter(resetRow,System.Text.Encoding.UTF8,leaveOpen:true))
        {
            w.Write((byte)2);w.Write(resetItem);
            w.Write((byte)7);w.Write(NativePvfFixture.StringIndex(source,"2030-01-01 06:00:00"));
        }
        table=[..table[..at],..resetRow.ToArray(),..table[at..]];
        string next=Path.Combine(directory,"new.pvf");
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>{[resource]=table});File.Move(next,live,true);
        await client.Send(439,[]);await client.ReadUntil(1,439);Counts(3,3);
        int mark=client.Seen.Count;
        clock.Now=clock.Now.AddDays(1);
        await client.Send(439,[]);await client.ReadUntil(1,439);Counts(5,0);
        if(Load().Items.Count(i=>i.ItemId==resetItem)!=2) throw new InvalidDataException("scheduled deletion ran early");
        var updates=client.Seen.Skip(mark).Where(p=>p.Class==0 && p.Id==14 && p.Body[0]==0).ToArray();
        if(!updates.Any(p=>BitConverter.ToInt32(p.Body,5)==helix && BitConverter.ToInt32(p.Body,9)==5) ||
            !updates.Any(p=>BitConverter.ToInt32(p.Body,5)==-1)) throw new InvalidDataException("daily refill slot updates");
        var originalStack=Load().Items.Single(i=>i.ItemId==helix);
        var sold=store.SellNpcItem(account.Id,role.Id,template,source,new(0,(short)originalStack.Slot,1,0));
        if(sold.Error!=0) throw new InvalidDataException($"refill sale {sold.Error}");
        using(var tx=db.BeginTransaction())
        {
            LocalStore.InsertMail(db,tx,role.Id,0,"System"u8.ToArray(),"Reset"u8.ToArray(),0,
                questItem with {Location="mail",Slot=0},clock.Now.ToUnixTimeSeconds(),0);
            tx.Commit();
        }
        await client.Send(96,[]);await client.ReadUntil(1,96);
        using var runtime=new NativePvfRuntime(live);
        using var pinned=runtime.Acquire();
        var cutoff=new DateTimeOffset(2030,1,1,6,0,0,TimeSpan.FromHours(8));
        seed.CommandText="CREATE TRIGGER fail_script_reset BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'refill reset fixture'); END";
        seed.ExecuteNonQuery();
        try
        {
            store.EnterTownOnSelection(account.Id,role.Id,template,pinned.Resources.Archive,pinned.Resources.Towns,
                cutoff.ToUnixTimeSeconds(),156,pinned.Resources.Blacklist,cutoff.ToUnixTimeSeconds());
            throw new InvalidDataException("script reset failed to roll back");
        }
        catch(SqliteException ex) when(ex.SqliteExtendedErrorCode==1811)
        {
            if(Load().Items.Count(i=>i.ItemId==resetItem)!=2) throw new InvalidDataException("script reset escaped rollback");
        }
        finally {seed.CommandText="DROP TRIGGER fail_script_reset";seed.ExecuteNonQuery();}
        clock.Now=cutoff;
        await client.Send(439,[]);await client.ReadUntil(1,439);Counts(4,0);
        if(Load().Items.Any(i=>i.ItemId==resetItem) || store.MailPage(account.Id,role.Id,clock.Now.ToUnixTimeSeconds(),new(),false)
            .Rows.Single(r=>r.Text.AsSpan().SequenceEqual("Reset"u8)) is not {Claimed:true,Item:null})
            throw new InvalidDataException("reset row failed to clear inventory, cargo and loaded mail at its timestamp");
        await client.DisposeAsync();
        int dateAt=NativePvfSections.FindUnique(tokens,resource,"[refill item]")+3;
        var bad=NativePvfFixture.ChangeToken(source,resource,tokens[dateAt],NativePvfFixture.StringIndex(source,"[reset item]"));
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>{[resource]=bad});File.Move(next,live,true);
        try {using var unexpected=runtime.Acquire();throw new InvalidOperationException("published malformed daily item timestamp");}
        catch(InvalidDataException ex) when(ex.Message.Contains(resource,StringComparison.OrdinalIgnoreCase)) { }
        if(NativeDailyItemRules.For(pinned.Resources.Archive).ActiveRefills(clock.Now.AddSeconds(-1).ToUnixTimeSeconds()).Single(r=>r.Id==helix).Count!=5)
            throw new InvalidDataException("invalid candidate changed pinned daily rules");
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>());File.Move(next,live,true);
        using var restored=runtime.Acquire();
        if(NativeDailyItemRules.For(restored.Resources.Archive).ActiveRefills(clock.Now.AddSeconds(-1).ToUnixTimeSeconds()).Single(r=>r.Id==helix).Count!=3)
            throw new InvalidDataException("corrected daily rules were not published");
        Console.WriteLine($"PASS script daily refill: selection, reduced old stack, hot replacement, zero count, slot notices, reset and expiry boundaries, rejected date; PVF {pinned.Resources.Archive.ContentHash}");
    }

    private static async Task VerifyTimedTitles(NativePvfArchive source,string directory)
    {
        Directory.CreateDirectory(directory);
        const int limited=26526,longerTerm=26527,permanent=26001,sharedTitle=26076;
        var deadline=new DateTimeOffset(2026,12,12,0,0,0,TimeSpan.FromHours(8));
        var clock=new Clock {Now=deadline.AddSeconds(-1)};
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database,clock);
        var template=CharacterTemplates.Load(source)[0];
        var items=NativeItemCatalog.For(source);
        if(items.Get(limited).PeriodDays!=7 || items.Get(longerTerm).PeriodDays!=30 ||
            items.Get(permanent) is not {PeriodDays:0,ExpirationDate:0})
            throw new InvalidDataException("Timed and permanent title fixture definitions");
        var factory=new NativeItemFactory(1,42,clock);
        WorldItem Title(int id,int slot,string location)=>factory.CreateDefault(items.Get(id),1,slot) with {Location=location};
        var schedule=NativeChannelSchedule.Load(directory);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());db.Open();
        var account=store.Login("daily-title",20,1);
        foreach(string name in new[]{"TitleOne","TitleTwo","TitleThree","TitleLegacy"})
        {
            if(store.Create(account,System.Text.Encoding.ASCII.GetBytes(name),template)!=0) throw new InvalidDataException("title fixture creation");
        }
        var roles=store.Characters(account.Id).OrderBy(r=>r.Slot).ToArray();
        WorldState Read(int index)=>store.LoadCharacter(account.Id,roles[index].Id,template,source).State;
        var encoded=NativeItemFactory.EncodeExpiration((int)deadline.ToUnixTimeSeconds());
        using(var cargo=db.CreateCommand())
        {
            cargo.CommandText="INSERT INTO account_cargo(m_id,capacity,money) VALUES($id,8,321)";
            cargo.Parameters.AddWithValue("$id",account.Id);cargo.ExecuteNonQuery();
        }
        foreach(var role in roles)
        {
            var state=store.LoadCharacter(account.Id,role.Id,template,source).State;
            WorldItem Timed(int slot,string location)=>Title(limited,slot,location) with {Durability=encoded};
            var bag=state.Items.Concat(new[]{Timed(42,"main"),Timed(12,"equipment"),Timed(0,"cargo"),Title(longerTerm,43,"main"),
                Title(permanent,46,"main")}).ToArray();
            if(role.Slot==0) bag=[..bag,Title(sharedTitle,44,"main") with {Durability=encoded},
                Title(sharedTitle,45,"main") with {Durability=encoded+1}];
            if(role.Slot==1)
            {
                WorldItem Stack(int id,int slot,int date)=>factory.CreateDefault(items.Get(id),1,slot) with {Durability=date};
                bag=[..bag,Stack(7583,92,encoded),Stack(7833,93,encoded+1),Stack(28,94,encoded+7),
                    Stack(2660233,95,encoded+7),factory.CreateDefault(items.Get(601000000),1,47) with {Durability=encoded+7}];
            }
            if(role.Slot==2) bag=[..bag,factory.CreateDefault(items.Get(2660233),1,95) with {Durability=encoded-1}];
            using var seed=db.CreateCommand();
            seed.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
            seed.Parameters.AddWithValue("$id",role.Id);
            seed.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(state with {
                Items=bag,FatigueDayStartUtc=role.Slot==3 ? null : schedule.DayStart(clock.Now.AddDays(-1)),CloneTitle=limited,
                BookTitles=[new(4,0,Timed(0,"main"))],RedeemItems=[new(Guid.NewGuid(),1000,Timed(42,"main"))]}));
            if(seed.ExecuteNonQuery()!=1) throw new InvalidDataException("title fixture state");
        }
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        string live=Path.Combine(directory,"titles.pvf");
        NativePvfFixture.Write(source,live,new Dictionary<string,byte[]>());
        using var startup=new NativePvfArchive(live);
        using var log=new StringWriter();await using var host=new ServerHost(startup,directory,log,clock);
        startup.Dispose();
        var channel=ChannelCatalog.Enabled(source).Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        void Verify(int index,bool expired)
        {
            var state=Read(index);
            if(state.Items.Count(i=>i.ItemId==limited)!=(expired ? 0 : 3) || state.Items.Count(i=>i.ItemId==permanent)!=1 ||
                state.Items.Count(i=>i.ItemId==longerTerm)!=1 ||
                state.BookTitles.Length!=(expired ? 0 : 1) || state.RedeemItems.Length!=(expired ? 0 : 1) ||
                state.VisibleCloneTitle(source)!=(expired ? 0 : limited))
                throw new InvalidDataException($"Title expiry role {index}, expected expired={expired}, inventory {state.Items.Count(i=>i.ItemId==limited)}, book {state.BookTitles.Length}, redeem {state.RedeemItems.Length}");
        }
        Verify(0,false);
        async Task Deposit(int sourceSlot,int cargoSlot)
        {
            using var move=new PacketWriter();move.Byte(0);move.U16((ushort)sourceSlot);move.U32(sharedTitle);move.I32(1);
            move.Byte(12);move.U16((ushort)cargoSlot);move.I32(0);move.I32(0);move.Byte(0);move.Byte(0);
            await client.Send(19,move.ToArray());
            var result=(await client.ReadUntil(1,19)).Body;
            if(result[0]!=1) throw new InvalidDataException($"title deposit {sourceSlot} failed {Convert.ToHexString(result)}");
        }
        void Cargo(params int[] slots)
        {
            var cargo=store.AccountCargo(account.Id)!;
            if(cargo.Money!=321 || cargo.Capacity!=8 || !cargo.Items.Select(i=>i.Slot).SequenceEqual(slots))
                throw new InvalidDataException($"Expected timed title cargo slots [{string.Join(',',slots)}], found [{string.Join(',',cargo.Items.Select(i=>i.Slot))}]");
        }
        await Deposit(44,4);await Deposit(45,5);Cargo(4,5);
        clock.Now=deadline;
        using(var settings=new NativePvfResources(source.Path,1))
        using(var fault=db.CreateCommand())
        {
            fault.CommandText="CREATE TRIGGER fail_title_reset BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'daily title fixture'); END";
            fault.ExecuteNonQuery();
            try
            {
                store.EnterTownOnSelection(account.Id,roles[1].Id,template,source,settings.Towns,schedule.DayStart(clock.Now),
                    156,settings.Blacklist,clock.Now.ToUnixTimeSeconds());
                throw new InvalidDataException("title reset must roll back");
            }
            catch(SqliteException ex) when(ex.SqliteExtendedErrorCode==1811) { Verify(1,false);Cargo(4,5); }
            finally { fault.CommandText="DROP TRIGGER fail_title_reset";fault.ExecuteNonQuery(); }
        }
        await client.Send(7,[]);await client.ReadUntil(1,7);await client.Select(1);Verify(1,true);Cargo(5);
        var ordinary=Read(1).Items;
        if(ordinary.Any(i=>i.ItemId is 7583 or 28 or 2660233 or 601000000) || !ordinary.Any(i=>i.ItemId==7833))
            throw new InvalidDataException($"Daily item timeout left {string.Join(',',ordinary.Where(i=>i.Slot is >=92 and <=95 or 47).Select(i=>i.ItemId))}");
        Console.WriteLine("PASS daily expiry: 7583, type-11 items 28/2660233 and weapon 601000000 expired; later-dated 7833 retained");
        await client.Send(7,[]);await client.ReadUntil(1,7);await client.Select();Verify(0,false);
        clock.Now=deadline.AddHours(schedule.ResetHour);
        int mark=client.Seen.Count;
        await client.Send(439,[]);await client.ReadUntil(1,439);Verify(0,true);
        var notes=client.Seen.Skip(mark).Where(p=>p.Class==0).ToArray();
        foreach(var (space,slot) in new[]{(0,42),(3,12),(2,0)})
            if(!notes.Any(p=>p.Id==14 && p.Body[0]==space && BitConverter.ToUInt16(p.Body,3)==slot && BitConverter.ToInt32(p.Body,5)==-1))
                throw new InvalidDataException($"missing timed title removal {space}/{slot}");
        if(!notes.Any(p=>p.Id==(ushort)NotificationType.ENUM_NOTIPACKET_REDEEM_LIST && p.Body[0]==0) ||
            !notes.Any(p=>p.Id==(ushort)NotificationType.ENUM_NOTIPACKET_TITLE_BOOK_LIST && BitConverter.ToInt32(p.Body,3)==4 && BitConverter.ToInt32(p.Body,7)==0))
            throw new InvalidDataException("missing cargo, buyback or event title page refresh");
        using(var mirror=db.CreateCommand())
        {
            mirror.CommandText="SELECT COUNT(*),SUM(item_id=$permanent) FROM character_items WHERE character_id=$id AND item_id IN ($limited,$permanent)";
            mirror.Parameters.AddWithValue("$id",roles[0].Id);mirror.Parameters.AddWithValue("$limited",limited);mirror.Parameters.AddWithValue("$permanent",permanent);
            using var rows=mirror.ExecuteReader();
            if(!rows.Read() || rows.GetInt32(0)!=1 || rows.GetInt32(1)!=1) throw new InvalidDataException("title inventory rows diverged");
        }
        await client.Send(7,[]);await client.ReadUntil(1,7);await client.Select(3);Verify(3,false);
        const string resource="equipment/character/common/title/imseria_cast_7.equ";
        const string skillTicket="stackable/cash/skilltree_plusitem_event.stk";
        string replacement=Path.Combine(directory,"permanent.pvf");
        NativePvfFixture.Write(source,replacement,new Dictionary<string,byte[]>{
            [resource]=NativePvfFixture.ChangeAfter(source,resource,"[usable period]",1,0),
            [skillTicket]=NativePvfFixture.ChangeAfter(source,skillTicket,"[expiration date]",1,checked((uint)clock.Now.AddDays(1).ToUnixTimeSeconds()))});
        File.Move(replacement,live,true);
        await client.Send(7,[]);await client.ReadUntil(1,7);await client.Select(2);Verify(2,false);
        using var published=new NativePvfArchive(live);
        if(!Read(2).Items.Any(i=>i.ItemId==2660233)) throw new InvalidDataException("new absolute cutoff was not used on selection");
        int SendItemMail(int owner,int id)
        {
            using var tx=db.BeginTransaction();
            var item=Title(id,0,"mail") with {Durability=encoded+1};
            int postal=LocalStore.InsertMail(db,tx,owner,0,"System"u8.ToArray(),"Daily title"u8.ToArray(),13,item,
                clock.Now.ToUnixTimeSeconds(),0);
            tx.Commit();return postal;
        }
        async Task OpenMailbox()
        {
            await client.Send(96,[]);await client.ReadUntil(1,96);
        }
        async Task<byte[]> Claim(int id)
        {
            using var w=new PacketWriter();w.U32((uint)id);await client.Send(95,w.ToArray());
            return (await client.ReadUntil(1,95)).Body;
        }
        int expiredMail=SendItemMail(roles[2].Id,sharedTitle),claimedMail=SendItemMail(roles[2].Id,sharedTitle);
        int longerMail=SendItemMail(roles[2].Id,longerTerm),permanentMail=SendItemMail(roles[2].Id,permanent);
        int potionMail=SendItemMail(roles[2].Id,7583);
        await OpenMailbox();
        if((await Claim(claimedMail))[0]!=1) throw new InvalidDataException("initial title claim");
        int pendingMail=SendItemMail(roles[2].Id,sharedTitle);
        int money=Read(2).Money;
        mark=client.Seen.Count;
        clock.Now=clock.Now.AddDays(1);
        await client.Send(439,[]);await client.ReadUntil(1,439);Cargo();
        if(!client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==14 && p.Body[0]==12 &&
            BitConverter.ToUInt16(p.Body,3)==5 && BitConverter.ToInt32(p.Body,5)==-1))
            throw new InvalidDataException("missing timed account cargo slot");
        var letters=store.MailPage(account.Id,roles[2].Id,clock.Now.ToUnixTimeSeconds(),new(),false).Rows;
        if(letters.Single(m=>m.Id==expiredMail) is not {Claimed:true,Item:null,LetterState:1} ||
            letters.Single(m=>m.Id==longerMail) is not {Claimed:true,Item:null,LetterState:1} ||
            letters.Single(m=>m.Id==potionMail) is not {Claimed:true,Item:null,LetterState:1} ||
            letters.Single(m=>m.Id==permanentMail).Item?.ItemId!=permanent || letters.Single(m=>m.Id==pendingMail).Item?.ItemId!=sharedTitle)
            throw new InvalidDataException("Loaded timed mail attachment was not retired independently of pending mail and letter text");
        var removal=client.Seen.Skip(mark).Single(p=>p.Class==0 && p.Id==98);
        if(BitConverter.ToInt32(removal.Body)!=3 || BitConverter.ToInt32(removal.Body,4)!=expiredMail ||
            BitConverter.ToInt32(removal.Body,8)!=longerMail || BitConverter.ToInt32(removal.Body,12)!=potionMail ||
            !(await Claim(expiredMail)).AsSpan().StartsWith(new byte[]{0,21}) || Read(2).Money!=money || Read(2).Items.Any(i=>i.ItemId==sharedTitle))
            throw new InvalidDataException("expired attachment claim, gold or NOTI98");
        if(Read(2).Items.Any(i=>i.ItemId==2660233)) throw new InvalidDataException("type-11 ticket survived its exact PVF timestamp");
        Console.WriteLine("PASS loaded equipment and potion mail removal, pending and permanent packages, prior claim, retained letter and rejected gold");
        Console.WriteLine("PASS shared title deposits, cross-character expiration, rollback, next-day shared slot notification and retained balance");
        Console.WriteLine($"PASS timed title rollback, old undated state and hot removal of usable period; PVF {published.ContentHash}");
        Console.WriteLine("PASS timed titles: immediately before expiry, offline expiry at midnight, same-day selection, online reset, inventory/equipment/cargo/book/buyback and permanent control");
    }
}
