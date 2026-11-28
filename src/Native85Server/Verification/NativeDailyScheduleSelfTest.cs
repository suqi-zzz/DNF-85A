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
}
