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

    private static async Task VerifySelectionMissions(NativePvfArchive source,string directory)
    {
        Directory.CreateDirectory(directory);
        using var resources=new NativePvfResources(source.Path,1);
        var channel=resources.Channels.Single(c=>c.ChannelId==11);
        var schedule=NativeChannelSchedule.Load(directory);
        var morning=new DateTimeOffset(2026,11,28,schedule.ResetHour,0,0,TimeSpan.FromHours(8));
        var clock=new NativeNetworkRecoverySelfTest.ManualTime(morning.AddSeconds(-2).ToUnixTimeMilliseconds());
        var template=resources.Templates[0];
        var store=new LocalStore(Path.Combine(directory,"native85.db"),clock);
        var account=store.Login("mission-selection",20,1);
        if(store.Create(account,"SoloMission"u8.ToArray(),template)!=0) throw new InvalidDataException("mission selection fixture");
        var role=store.Characters(account.Id).Single();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host=new ServerHost(source,directory,TextWriter.Null,clock);
        async Task<NativeNetworkRecoverySelfTest.Client> Select()
        {
            var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await client.Login(account.Login);await client.Select();
            // Combo missions are sent when the first position confirms the town actor exists.
            await client.Send(35,[220,0,0,1,5,0,0]);await client.Send(439,[]);await client.ReadUntil(1,439);
            return client;
        }
        WorldPvpMissions VerifyNotice(NativeNetworkRecoverySelfTest.Client client,int start)
        {
            var saved=store.LoadCharacter(account.Id,role.Id,template,source).State.PvpMissions
                ?? throw new InvalidDataException("选角后没有持久化决斗任务");
            var notices=client.Seen.Skip(start).Where(p=>p.Class==0 && p.Id==320).ToArray();
            if(notices.Length!=1 || !notices[0].Body.AsSpan().StartsWith(resources.PvpMissions.Packet(saved)))
                throw new InvalidDataException("决斗任务通知与已提交的存档不符");
            return saved;
        }
        void SetProgress(int kind,int amount)
        {
            var result=store.GmPvpMission(role,resources,NativeGmOperation.Mission,kind,amount);
            if(result.Missions.Active[kind].Current!=amount) throw new InvalidDataException("设置隔离任务进度失败");
        }
        await using var first=await Select();
        var initial=VerifyNotice(first,0);
        if(!initial.Active.ContainsKey(1) || initial.Active[18].Id!=101 || initial.Active[23].Id!=106 ||
            initial.Active.ContainsKey(6)) throw new InvalidDataException("首次选角的常规、每日或段位任务不符");
        await first.DisposeAsync();
        SetProgress(1,3);SetProgress(18,2);
        await using var same=await Select();
        var retained=VerifyNotice(same,0);
        if(retained.Active[1].Current!=3 || retained.Active[18].Current!=2 ||
            !retained.Active.Values.Select(m=>m.Id).Order().SequenceEqual(initial.Active.Values.Select(m=>m.Id).Order()))
            throw new InvalidDataException("同日重登改变了任务进度或重抽了任务");
        int mark=same.Seen.Count;
        clock.Advance(3000);
        await same.Send(439,[]);await same.ReadUntil(1,439);
        var online=VerifyNotice(same,mark);
        if(online.Active[18].Current!=0 || online.Active[1].Current!=3) throw new InvalidDataException("在线日切没有保留常规或重置每日任务");
        await same.DisposeAsync();
        SetProgress(18,2);
        clock.Advance(86400000);
        await using var offline=await Select();
        var next=VerifyNotice(offline,0);
        if(next.Active[18].Current!=0 || next.Active[1].Current!=3) throw new InvalidDataException("离线跨日选角未正确重置任务");
        Console.WriteLine("PASS town mission selection: fresh character, same-day progress, online and offline fatigue-day rollover, NOTI320 and SQLite agree");
        await offline.DisposeAsync();
        var repeated=store.GmPvpMission(role,resources,NativeGmOperation.ClearMissionKind,8,0);
        int repeatId=next.Active[8].Id;
        if(!repeated.Cleared || !repeated.Missions.Cleared.Contains(repeatId) ||
            !repeated.Missions.Active.TryGetValue(8,out var issued) || issued.Id!=repeatId || issued.Current!=0)
            throw new InvalidDataException($"可重复任务 {repeatId} 完成后应再次发放同一段位的任务");
        var daily=store.GmPvpMission(role,resources,NativeGmOperation.ClearMissionKind,18,0);
        if(!daily.Cleared || daily.Missions.Active.ContainsKey(18)) throw new InvalidDataException("完成的每日任务不应当场重发");
        var promoted=store.GmSetPvpGrade(role,resources,10);
        await using var afterPromotion=await Select();
        var available=VerifyNotice(afterPromotion,0);
        if(available.Active.ContainsKey(18) || available.Active.GetValueOrDefault(30)?.Id!=60)
            throw new InvalidDataException("10 段选角应取得尚未完成前置的跨频道任务 60，并保留当日每日任务完成状态");
        await afterPromotion.DisposeAsync();
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString());
        db.Open();using var cmd=db.CreateCommand();
        cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.PvpMissions.Active',json('{}'),'$.PvpMissions.Cleared',json('[56,101]')) WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id",promoted.Character.Id);
        if(cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("设置只有完成位的旧角色失败");
        await using var old=await Select();
        var repaired=VerifyNotice(old,0);
        if(!repaired.Active.ContainsKey(1) || repaired.Active.ContainsKey(18) || repaired.Active.ContainsKey(30) ||
            !repaired.Cleared.SequenceEqual(new[]{56,101})) throw new InvalidDataException("旧角色补发时没有保留完成位或误发跨频道任务");
        Console.WriteLine($"PASS repeatable mission {repeatId}, cleared daily held until reset, grade 10 mission 60 and cleared-only old save");
    }

    private static async Task VendingFatigue(NativePvfArchive source,string directory)
    {
        var tables=new Dictionary<string,byte[]>();
        var machines=new[]{(Path:"etc/pcroom.vm",Id:7456),(Path:"etc/pcroom3.vm",Id:10000540)};
        foreach(var (path,id) in machines)
        {
            var rows=source.Tokens(path);
            int first=rows.ToList().FindIndex(t=>t.Text=="[output]")+1;
            byte[] data=source.Read(path);
            for(int i=first;i<rows.Count && rows[i].Type!=5;i+=4)
                NativePvfFixture.ChangeToken(source,path,rows[i+1],rows[i].Integer==id ? 1u : 0u,data);
            tables.Add(path,data);
        }
        string live=Path.Combine(directory,"potions.pvf"),database=Path.Combine(directory,"native85.db");
        NativePvfFixture.Write(source,live,tables);
        using var archive=new NativePvfArchive(live);
        var clock=new Clock();
        var store=new LocalStore(database,clock);var account=store.Login("potion",20,1);
        var template=CharacterTemplates.Load(archive)[0];
        if(store.Create(account,"PotionDay"u8.ToArray(),template)!=0) throw new InvalidDataException("疲劳药建角失败");
        var role=store.Characters(account.Id).Single();
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,source).State;
        using var trace=File.CreateText(Path.Combine(directory,"potions.log"));
        await using var host=new ServerHost(archive,directory,trace,clock);
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel=LocalChannelTable.Channels.Single(c=>c.ChannelId==11);
        await using(var draw=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            await draw.Login(account.Login);await draw.Select();
            var catalog=NativeItemCatalog.For(archive);
            async Task Draw(int i)
            {
                var tokens=archive.Tokens(machines[i].Path);
                int at=tokens.ToList().FindIndex(t=>t.Text=="[material]");
                var token=NativeItemFactory.Standalone.CreateDefault(catalog.Get(tokens[at+1].Integer),tokens[at+2].Integer,0);
                var pickup=store.PickupMonsterStackable(account.Id,role.Id,template,archive,token with {Location="ground"});
                if(pickup.Error!=0) throw new InvalidDataException($"售货机代币入包 {pickup.Error}");
                using var req=new PacketWriter();req.I32(i+1);req.I32(1);req.U16((ushort)pickup.DestinationSlot);
                await draw.Send(215,req.ToArray());var reply=(await draw.ReadUntil(1,215)).Body;
                if(reply[0]!=1 || BitConverter.ToInt32(reply,7)!=machines[i].Id)
                    throw new InvalidDataException($"售货机 {i+1} 未抽到原表药剂 {machines[i].Id}");
            }
            for(int i=0;i<machines.Length;i++) await Draw(i);
            var firstPotion=Load().Items.Single(i=>i.ItemId==7456);
            using var move=new PacketWriter();
            move.Byte(0);move.U16((ushort)firstPotion.Slot);move.I32(7456);move.I32(1);
            move.Byte(0);move.U16(65);move.I32(0);move.I32(0);move.Byte(0);move.Byte(0);
            await draw.Send(19,move.ToArray());
            if((await draw.ReadUntil(1,19)).Body[0]!=1) throw new InvalidDataException("7456 转入消耗品格失败");
            await Draw(0);
            var before=Load();
            int mark=draw.Seen.Count;
            clock.Now=clock.Now.AddDays(1);await draw.Send(439,[]);await draw.ReadUntil(1,439);
            if(before.Items.Single(i=>i.ItemId==7456).Slot!=65 ||
                draw.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==14 && p.Body[0]==0 &&
                    BitConverter.ToUInt16(p.Body,3)==65 && BitConverter.ToInt32(p.Body,5)!=7456))
                throw new InvalidDataException("在线日切冲掉了背包第 65 格的 7456");
            var after=Load();
            if(after.FatigueDayStartUtc==before.FatigueDayStartUtc || machines.Any(m=>
                after.Items.SingleOrDefault(i=>i.ItemId==m.Id)!=before.Items.Single(i=>i.ItemId==m.Id)))
                throw new InvalidDataException("售货机疲劳药在日切后变化");
        }
        clock.Now=clock.Now.AddDays(1);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        var held=Load();
        if(!machines.All(m=>held.Items.Any(i=>i.ItemId==m.Id && i.Count==1))) throw new InvalidDataException("疲劳药离线跨日丢失");
        Console.WriteLine("PASS both vending fatigue prizes survive online reset and offline reset");
        if(!client.Seen.Single(p=>p.Class==0 && p.Id==13 && p.Body[0]==0).Body.AsSpan().StartsWith(WorldPackets.Inventory(held)))
            throw new InvalidDataException("离线日切后背包列表与存档不同");
        var mail=store.MailPage(account.Id,role.Id,clock.Now.ToUnixTimeSeconds(),new(),false).Rows.Single(m=>m.Item?.ItemId==7456);
        async Task Use(int id,int error)
        {
            ushort slot=(ushort)Load().Items.Single(i=>i.ItemId==id).Slot;
            using var req=new PacketWriter();req.U16(slot);req.Byte(0);req.I32(0);req.Byte(55);req.Zeros(8);
            int mark=client.Seen.Count;
            await client.Send(513,req.ToArray());await client.Send(439,[]);await client.ReadUntil(1,439);
            var reply=client.Seen.Skip(mark).SingleOrDefault(p=>p.Class==1 && p.Id==513);
            if(reply==null || (error==0 ? reply.Body[0]!=1 || BitConverter.ToUInt16(reply.Body,1)!=slot || reply.Body[3]!=0 :
                !reply.Body.AsSpan().StartsWith(new byte[]{0,(byte)error,(byte)slot,(byte)(slot>>8),0})))
                throw new InvalidDataException($"疲劳药 {id} CMD513 未收到预期结果 {error}");
        }
        // 0x857F020 accepts the village tag in Seria's room. Only full fatigue prevents this first use.
        await Use(7456,95);
        if(Load().Items.Single(i=>i.ItemId==7456).Slot!=65) throw new InvalidDataException("房间内满疲劳请求不应扣药");
        await client.Send(36,NativeTownDirectionWireSelfTest.Area(0,5));await client.Send(439,[]);await client.ReadUntil(1,439);
        if(Load().Area!=0) throw new InvalidDataException("疲劳药测试未进入村庄");
        await Use(7456,95);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open();using var seed=db.CreateCommand();
        seed.CommandText="UPDATE character_world_state SET document=json_set(document,'$.Fatigue',61,'$.UsedFatigue',61) WHERE character_id=$id";
        seed.Parameters.AddWithValue("$id",role.Id);seed.ExecuteNonQuery();
        var beforeUse=Load();
        using var stale=new PacketWriter();stale.U16(65);stale.Byte(0);stale.I32(1);stale.I32(10000540);stale.I32(0);
        await client.Send(44,stale.ToArray());
        var refused=(await client.ReadUntil(1,44)).Body;
        var afterStale=Load();
        if(!refused.AsSpan().StartsWith(new byte[]{0,23}) || afterStale.Fatigue!=beforeUse.Fatigue ||
            !afterStale.Items.SequenceEqual(beforeUse.Items) || !afterStale.CoolTimeItems.SequenceEqual(beforeUse.CoolTimeItems))
            throw new InvalidDataException($"跨日后格号 65 中的 7456 被其他物品的 CMD44 误用，结果 {refused[0]} 疲劳 {afterStale.Fatigue}");
        Console.WriteLine("PASS 7456: stale item request after daily reset preserves slot, fatigue and cooldown");
        await Use(7456,0);
        if(Load().Fatigue!=21) throw new InvalidDataException("原包 40 点疲劳药恢复错误");
        const string potion="stackable/event/vendingmachine/nostrum_recovery_10000540.stk";
        tables[potion]=NativePvfFixture.ChangeAfter(source,potion,"[action type]",2,7);
        string update=Path.Combine(directory,"potion-update.pvf");
        NativePvfFixture.Write(source,update,tables);archive.Dispose();File.Move(update,live,true);
        await Use(10000540,0);
        var final=Load();
        if(final.Fatigue!=14 || final.UsedFatigue!=61 || final.Items.Any(i=>i.ItemId is 7456 or 10000540))
            throw new InvalidDataException("疲劳药热更新后扣药或实际疲劳错误");
        await client.Send(96,[]);await client.ReadUntil(1,96);
        using var claim=new PacketWriter();claim.U32((uint)mail.Id);await client.Send(95,claim.ToArray());
        if((await client.ReadUntil(1,95)).Body[0]!=1 || Load().Items.Single(i=>i.ItemId==7456).Count!=1)
            throw new InvalidDataException("7456 重复中奖邮件无法领取");
        await Use(7456,19);
        seed.ExecuteNonQuery();
        await Use(7456,19);
        clock.Now=clock.Now.AddDays(1);await client.Send(439,[]);await client.ReadUntil(1,439);
        if(Load().Items.Single(i=>i.ItemId==7456).Count!=1) throw new InvalidDataException("7456 冷却结束时物品丢失");
        seed.ExecuteNonQuery();
        await Use(7456,0);
        if(Load().Fatigue!=21 || Load().Items.Any(i=>i.ItemId==7456)) throw new InvalidDataException("7456 冷却结束后使用失败");
        await client.DisposeAsync();
        clock.Now=clock.Now.AddDays(1);
        await using var rejoin=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await rejoin.Login(account.Login);await rejoin.Select();
        var fresh=store.PickupMonsterStackable(account.Id,role.Id,template,source,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(source).Get(7456),1,0));
        if(fresh.Error!=0 || Load().Area!=1) throw new InvalidDataException("房间内疲劳药入包夹具错误");
        seed.ExecuteNonQuery();
        using var potionUse=new PacketWriter();potionUse.U16((ushort)fresh.DestinationSlot);potionUse.Byte(0);
        potionUse.I32(0);potionUse.Byte(55);potionUse.Zeros(8);
        await rejoin.Send(513,potionUse.ToArray());
        var used=(await rejoin.ReadUntil(1,513)).Body;
        if(used[0]!=1 || BitConverter.ToUInt16(used,1)!=fresh.DestinationSlot || Load().Fatigue!=21 || Load().Items.Any(i=>i.ItemId==7456))
            throw new InvalidDataException("赛丽亚房间使用 7456 未实际恢复 40 点");
        Console.WriteLine("PASS 7456 Seria use, slot-specific denial and cooldown before fatigue");
        Console.WriteLine("PASS 7456 bag 65, NOTI14/13, duplicate mail, cooldown and next-day use");
        Console.WriteLine("PASS vending fatigue action: no debit at full fatigue, 40 and revised 7 restored");
    }

    internal static async Task RefillStacks(NativePvfArchive source,string directory)
    {
        await VendingFatigue(source,Directory.CreateDirectory(Path.Combine(directory,"vending-fatigue")).FullName);
        const int id=10093393;
        var template=CharacterTemplates.Load(source)[0];
        var item=NativeItemCatalog.For(source).Get(id);
        string live=Path.Combine(directory,"refill.pvf"), next=Path.Combine(directory,"next.pvf");
        void Publish(int limit)
        {
            NativePvfFixture.Write(source,next,new Dictionary<string,byte[]> {
                [item.Resource]=NativePvfFixture.SetIntegerTags(source,item.Resource,new Dictionary<string,int>{{"[stack limit]",limit}})
            });
            File.Move(next,live,true);
        }
        Publish(2);
        var clock=new Clock {Now=new DateTimeOffset(2029,12,20,7,0,0,TimeSpan.FromHours(8))};
        var store=new LocalStore(Path.Combine(directory,"native85.db"),clock);
        var account=store.Login("daily-stacks",20,1);
        if(store.Create(account,"DailyStacks"u8.ToArray(),template)!=0) throw new InvalidDataException("daily stack fixture");
        var role=store.Characters(account.Id).Single();
        WorldItem[] Stacks()=>store.LoadCharacter(account.Id,role.Id,template,source).State.Items
            .Where(i=>i.ItemId==id && i.Location=="main").OrderBy(i=>i.Slot).ToArray();
        using var archive=new NativePvfArchive(live);
        await using var host=new ServerHost(archive,directory,TextWriter.Null,clock);
        archive.Dispose();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel=LocalChannelTable.Channels.Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        async Task Tick(int limit,params int[] expected)
        {
            int mark=client.Seen.Count;
            clock.Now=clock.Now.AddDays(1);
            await client.Send(439,[]);await client.ReadUntil(1,439);
            var stacks=Stacks();
            if(!stacks.Select(i=>i.Count).SequenceEqual(expected) || stacks.Any(i=>i.StackLimit!=limit))
                throw new InvalidDataException($"daily refill at PVF limit {limit}: {string.Join(',',stacks.Select(i=>i.Count))}");
            foreach(var stack in stacks)
                if(!client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==14 && p.Body[0]==0 &&
                    BitConverter.ToUInt16(p.Body,3)==stack.Slot && BitConverter.ToInt32(p.Body,5)==id &&
                    BitConverter.ToInt32(p.Body,9)==stack.Count)) throw new InvalidDataException("missing refreshed daily stack slot");
        }
        await Tick(2,2,1);
        await Tick(2,2,1);
        Publish(1);await Tick(1,1,1,1);
        Publish(4);await Tick(4,3);
        await client.DisposeAsync();
        await using var login=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await login.Login(account.Login);await login.Select();
        if(Stacks() is not [{ Count:3, StackLimit:4 }]) throw new InvalidDataException("daily stack lost on relog");
        // Only one empty quest slot for a three-item grant at a limit of two.
        await login.DisposeAsync();
        Publish(2);
        using var small=new NativePvfArchive(live);
        var saved=store.LoadCharacter(account.Id,role.Id,template,small).State;
        var page=item.StorageSlots(saved.InventoryCapacity).ToArray();
        var filler=NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(small).Get(3080),1,0);
        var filled=saved.Items.Where(i=>i.Location!="main" || !page.Contains(i.Slot)).Concat(
            page.Skip(1).Select(slot=>filler with {Slot=slot})).ToArray();
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString());
        db.Open();using var cmd=db.CreateCommand();
        cmd.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(saved with {Items=filled}));
        cmd.Parameters.AddWithValue("$id",role.Id);cmd.ExecuteNonQuery();
        clock.Now=clock.Now.AddDays(1);
        await using var full=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await full.Login(account.Login);await full.Select();
        if(Stacks().Length!=0) throw new InvalidDataException("daily refill partially granted with one free slot");
        Console.WriteLine("PASS daily refill: live PVF stack limits 2/1/4, slot notices, repeat day, relog and atomic full-page refusal");
    }

    internal static async Task Run(NativePvfArchive source, string directory)
    {
        await VerifySelectionMissions(source,Path.Combine(directory,"selection-missions"));
        await VerifyScriptRefill(source,Path.Combine(directory,"refill"));
        await VerifyTimedTitles(source,Path.Combine(directory,"timed-titles"));
        const string script = "etc/chn_servercheckschedule.etc";
        var sourceSchedule=source.Tokens(script);
        int altarRow=Enumerable.Range(0,sourceSchedule.Count-9).First(i=>
            sourceSchedule[i].Text=="[schedule]" && sourceSchedule[i+1].Integer==0
            && sourceSchedule[i+2].Integer==4 && sourceSchedule[i+3].Integer==10);
        string pvf = Path.Combine(directory,"schedule.pvf");
        byte[] altarWindow=NativePvfFixture.ChangeToken(source,script,sourceSchedule[altarRow+8],
            NativePvfFixture.StringIndex(source,"13:59:59"));
        const int bossTower=3505;
        string towerScript=NativeDungeonCatalog.For(source).Get(bossTower).Resource;
        byte[] towerWindow=NativePvfFixture.ChangeStringAfter(source,towerScript,"[schedule]",6,"13:59:59");
        const int linked=3500;
        var linkedScript=NativeDungeonCatalog.For(source).Get(linked).Resource;
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]>{[script]=altarWindow,[towerScript]=towerWindow,
            [linkedScript]=NativePvfFixture.ChangeAfter(source,linkedScript,"[schedule]",1,22)});
        using var archive = new NativePvfArchive(pvf);
        var clock = new Clock();
        var store = new LocalStore(Path.Combine(directory,"native85.db"));
        var template = CharacterTemplates.Load(source)[0];
        var account = store.Login("schedule",20,0);
        if (store.Create(account,"Calendar"u8.ToArray(),template) != 0) throw new InvalidDataException("Schedule fixture");
        var role=store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        var tower=NativeDungeonCatalog.For(source).Get(bossTower);
        var stages=new NativeDeathTowerStages(source);
        for(int stage=1;stage<=tower.BossTowerStages.Count;stage++)
        {
            uint seed=checked((uint)stage);
            int roll=new NativeLibcRandom(seed).GetRandInt(10000);
            int cumulative=0;
            ushort expectedMap=tower.BossTowerStages[stage].First(candidate=>(cumulative+=candidate.Weight)>roll).Map;
            var prepared=stages.Prepare(bossTower,stage,new NativeLibcRandom(seed));
            if(prepared.Map!=expectedMap || prepared.Stage!=stage || prepared.Monsters.Count==0 ||
                !NativeMapCatalog.For(source).BelongsToDungeon(prepared.Map,bossTower))
                throw new InvalidDataException($"首领塔第 {stage} 层预期地图 {expectedMap}，实际 {prepared.Map}");
        }
        var ticket=tower.RequiredItem!.Value;
        var grant=store.PickupMonsterStackable(account.Id,role.Id,template,source,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(source).Get(ticket.Id),ticket.Count,0));
        if(grant.Error!=0) throw new InvalidDataException("首领塔门票夹具发放失败");
        var towns=NativeTownCatalog.For(source);
        var gate=(from town in towns.Towns.Values from area in town.Areas.Values
            where NativeWorldMapCatalog.For(source).AtArea(towns,town.Id,area.Id)?.HasDungeon(bossTower)==true
            select (Town:town,Area:area)).First();
        var state=grant.Loaded.State;
        var cleared=(byte[])state.ClearedQuests.Clone();
        foreach(int id in (gate.Town.JobPermissions.GetValueOrDefault(role.Job)??gate.Town.Permission).CompletedQuests) cleared[id]=1;
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString()))
        {
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);
            cmd.Parameters.AddWithValue("$level",tower.MinimumRequiredLevel-1);
            cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(state with {Village=gate.Town.Id,ClearedQuests=cleared}));
            if(cmd.ExecuteNonQuery()!=2) throw new InvalidDataException("设置首领塔入口城镇失败");
        }
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log,clock);
        archive.Dispose();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel = ChannelCatalog.Enabled(source).Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(13,[]); await client.ReadUntil(1,13);
        static void CheckWindow(IEnumerable<NativePacket> packets,int kind,int id,int state,int seconds)
        {
            var matches=packets.Where(p=>p.Class==0 && p.Id==554).Select(p=>
            {
                var r=new PacketReader(p.Body);return (Kind:r.I32(),State:r.I32(),Id:r.I32(),Seconds:r.I32());
            }).Where(row=>row.Kind==kind && row.Id==id).ToArray();
            if(matches.Length!=1 || matches[0].State!=state || matches[0].Seconds!=seconds)
                throw new InvalidDataException($"Daily schedule {kind}/{id} expected {state}/{seconds}, received {string.Join(',',matches)}");
        }
        CheckWindow(client.Seen,4,10,2,0);
        CheckWindow(client.Seen,0,bossTower,2,0);
        var admin=store.Login("schedule-admin",20,1);
        if(store.Create(admin,"AdminDay"u8.ToArray(),template)!=0) throw new InvalidDataException("活动管理员建角失败");
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString()))
        {
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="INSERT INTO gm_manifest(m_id,level) VALUES($account,1)";
            cmd.Parameters.AddWithValue("$account",admin.Id);cmd.ExecuteNonQuery();
        }
        await using(var gm=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            await gm.Login(admin.Login);await gm.Select();
            async Task Command(string name)
            {
                using var text=new PacketWriter();text.Ascii("//"+name);
                await gm.Send(176,text.ToArray());await gm.Send(439,[]);await gm.ReadUntil(1,439);
                await client.Send(439,[]);await client.ReadUntil(1,439);
            }
            await Command(NativeGameMasterCommands.Load(source).StartMode ?? throw new InvalidDataException("缺少 GM 模式指令"));
            foreach(bool open in new[]{true,false})
            {
                int gmAt=gm.Seen.Count,playerAt=client.Seen.Count;
                var command=open ? "startevent 22" : "endevent 22";
                await Command(command);await Command(command);
                foreach(var packets in new[]{gm.Seen.Skip(gmAt),client.Seen.Skip(playerAt)})
                {
                    CheckWindow(packets,0,linked,open ? 1 : 0,open ? 36059 : 0);
                    if(packets.Count(p=>p.Class==0 && p.Id==554)!=1) throw new InvalidDataException("重复开关不应重发无关日程");
                }
            }
            Console.WriteLine("PASS schedule event: both GM and observer receive one open and one close without unrelated notices");
        }
        var move=NativeTownDirectionWireSelfTest.Area((byte)gate.Area.Id,5);
        move[0]=checked((byte)gate.Town.Id);
        async Task OpenSelector(NativeNetworkRecoverySelfTest.Client player)
        {
            await player.Send(36,move);await player.Send(439,[]);await player.ReadUntil(1,439);
            await player.Send(15,[]);await player.ReadUntil(0,27);
        }
        async Task ExpectTowerDenial(NativeNetworkRecoverySelfTest.Client player,int reason,int expectedTickets)
        {
            using var request=new PacketWriter();request.U16(bossTower);request.Byte((byte)tower.FixedDifficulty!.Value);request.Byte(0);request.Byte(0);
            await player.Send(16,request.ToArray());
            var denied=new PacketReader((await player.ReadUntil(1,16)).Body);
            byte result=denied.Byte();int actualReason=denied.I32();
            if(result!=0 || actualReason!=reason || reason==17 && denied.Byte()!=0)
                throw new InvalidDataException($"首领塔入场预期原因 {reason}，实际 {result}/{actualReason}");
            denied.EndWithCipherTail();
            var loaded=store.LoadCharacter(account.Id,role.Id,template,source);
            if(loaded.State.Items.Where(i=>i.ItemId==ticket.Id).Sum(i=>i.Count)!=expectedTickets)
                throw new InvalidDataException("拒绝入塔后门票数量改变");
            await player.Send(132,[]);await player.Send(439,[]);await player.ReadUntil(1,439);
        }
        await OpenSelector(client);
        await ExpectTowerDenial(client,14,ticket.Count);
        async Task Tick(DateTimeOffset date)
        {
            clock.Now = date;
            await client.Send(439,[]);
            await client.ReadUntil(1,439);
        }
        int mark=client.Seen.Count;
        await Tick(clock.Now.AddMinutes(1));
        CheckWindow(client.Seen.Skip(mark),4,10,0,0);
        CheckWindow(client.Seen.Skip(mark),0,bossTower,0,0);
        await OpenSelector(client);
        string replacement = Path.Combine(directory,"next.pvf");
        byte[] extended=NativePvfFixture.ChangeToken(source,script,sourceSchedule[altarRow+8],
            NativePvfFixture.StringIndex(source,"19:59:59"),altarWindow);
        var reopened=NativePvfFixture.ChangeStringAfter(source,towerScript,"[schedule]",6,"19:59:59");
        const string goldRules="etc/goldlimitbylevel.etc";
        var goldTokens=source.Tokens(goldRules);
        int capLevel=tower.MinimumRequiredLevel;
        int capAt=NativePvfSections.FindUnique(goldTokens,goldRules,"[gold limit from level]")+1;
        int limitRow=Enumerable.Range(0,100).Select(n=>capAt+2*n).Single(n=>goldTokens[n].Integer==capLevel+1);
        int startingLimit=NativeGoldLimits.Load(source).AtLevel(capLevel),limit=startingLimit+100;
        var newLimits=NativePvfFixture.ChangeToken(source,goldRules,goldTokens[limitRow+1],checked((uint)limit));
        NativePvfFixture.Write(source,replacement,new Dictionary<string,byte[]> { [script] = extended,[towerScript]=reopened,[goldRules]=newLimits });
        File.Move(replacement,pvf,true);
        mark=client.Seen.Count;
        await Tick(clock.Now.AddMinutes(1));
        CheckWindow(client.Seen.Skip(mark),4,10,1,21539);
        CheckWindow(client.Seen.Skip(mark),0,bossTower,1,21539);
        // The clock notification follows the new archive while CMD15 still owns its closed schedule.
        await ExpectTowerDenial(client,21,ticket.Count);
        await OpenSelector(client);
        await ExpectTowerDenial(client,14,ticket.Count);
        await client.DisposeAsync();
        using(var live=new NativePvfResources(pvf,1)) store.GmSetLevel(role,tower.MinimumRequiredLevel,live);
        var sold=store.SellNpcItem(account.Id,role.Id,template,source,new(0,(short)grant.DestinationSlot,checked((short)ticket.Count),0));
        if(sold.Error!=0) throw new InvalidDataException($"移除隔离角色的测试门票失败 {sold.Error}");
        await using var noTicket=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await noTicket.Login(account.Login);await noTicket.Select();
        await OpenSelector(noTicket);
        await ExpectTowerDenial(noTicket,17,0);
        // The tower dispatcher receives the dungeon and mode, not the selector's difficulty byte.
        await noTicket.DisposeAsync();
        await using(var defaultPick=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            var pass=NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(source).Get(ticket.Id),ticket.Count,0);
            if(store.PickupMonsterStackable(account.Id,role.Id,template,source,pass).Error!=0)
                throw new InvalidDataException("首领塔普通选择测试补票失败");
            await defaultPick.Login(account.Login);await defaultPick.Select();await OpenSelector(defaultPick);
            await defaultPick.Send(16,[..BitConverter.GetBytes((ushort)bossTower),0,0,0]);
            await defaultPick.Send(439,[]);await defaultPick.ReadUntil(1,439);
            if(!defaultPick.Seen.Any(p=>p.Class==0 && p.Id==543) ||
                store.LoadCharacter(account.Id,role.Id,template,source).State.Items.Any(i=>i.ItemId==ticket.Id))
                throw new InvalidDataException("首领塔默认难度请求未进入首层并扣票");
            await defaultPick.Send(37,new byte[8]);await defaultPick.ReadUntil(0,30);
            await defaultPick.Send(42,[]);await defaultPick.ReadUntil(0,24);
            Console.WriteLine("PASS boss tower default difficulty, one ticket, load and return");
        }
        await using var qualified=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await qualified.Login(account.Login);await qualified.Select();
        var newTickets=NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(source).Get(ticket.Id),ticket.Count*2,0);
        if(store.PickupMonsterStackable(account.Id,role.Id,template,source,newTickets).Error!=0)
            throw new InvalidDataException("发放两次入场所需门票失败");
        await OpenSelector(qualified);
        using var enter=new PacketWriter();enter.U16(bossTower);enter.Byte((byte)tower.FixedDifficulty!.Value);enter.Byte(0);enter.Byte(0);
        var frame=qualified.Encode(16,enter.ToArray());
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString()))
        {
            db.Open();using var fault=db.CreateCommand();
            fault.CommandText="CREATE TRIGGER fail_boss_entry BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'isolated tower entry failure'); END";
            fault.ExecuteNonQuery();
            await qualified.Write(frame);
            var failed=(await qualified.ReadUntil(1,16)).Body;
            var afterFailure=store.LoadCharacter(account.Id,role.Id,template,source);
            if(!failed.AsSpan().StartsWith(new byte[]{0,21}) || afterFailure.State.Items.Single(i=>i.ItemId==ticket.Id).Count!=newTickets.Count ||
                qualified.Seen.Any(p=>p.Class==0 && p.Id is 542 or 543))
                throw new InvalidDataException("首领塔扣票失败却开始楼层或改变库存");
            fault.CommandText="DROP TRIGGER fail_boss_entry";fault.ExecuteNonQuery();
        }
        await qualified.Write(frame);await qualified.Send(439,[]);await qualified.ReadUntil(1,439);
        var header=qualified.Seen.LastOrDefault(p=>p.Class==0 && p.Id==542)
            ?? throw new InvalidDataException("首领塔合格单人入场缺少 NOTI542");
        var start=new PacketReader(header.Body);
        if(start.I32()!=bossTower || start.U16()!=8 || start.Byte()!=0 || start.Byte()!=0) throw new InvalidDataException("首领塔单人开场字段错误");
        var floor=new PacketReader(qualified.Seen.Single(p=>p.Class==0 && p.Id==543).Body);
        if(floor.U16()!=1 || (floor.I32() & 0x40000)!=0 || floor.U16()!=25044 || floor.Byte()!=3)
            throw new InvalidDataException("首领塔第一层地图/种子/数量错误");
        var monsters=new[]{64524,64530,64524};
        var uids=new HashSet<ushort>();
        for(int index=0;index<monsters.Length;index++)
            if(floor.I32()!=index || !uids.Add(floor.U16()) || floor.U16()!=monsters[index] ||
                floor.Byte()!=68 || floor.Byte()!=0 || floor.Byte()!=0 || floor.Byte()!=0)
                throw new InvalidDataException($"首领塔第一层怪物 {index} 错误");
        if(floor.Byte()!=0) throw new InvalidDataException("首层未配置地图物品");
        floor.EndWithCipherTail();
        await qualified.Write(frame);await qualified.Send(37,new byte[8]);await qualified.ReadUntil(1,37);await qualified.ReadUntil(0,30);
        var beforeFight=store.LoadCharacter(account.Id,role.Id,template,source).State;
        int fragmentCount=beforeFight.Items.Where(i=>i.Location=="main" && i.ItemId==2749094).Sum(i=>i.Count);
        var moveFloor=NativeNetworkGlobalTutorialSelfTest.Move(0,0);
        await qualified.Send(45,moveFloor);await qualified.Send(439,[]);await qualified.ReadUntil(1,439);
        if(qualified.Seen.Count(p=>p.Class==0 && p.Id==543)!=1) throw new InvalidDataException("首领塔有怪物时提前换层");
        foreach(ushort uid in uids)
        {
            int killMark=qualified.Seen.Count;
            var deathFrame=qualified.Encode(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:false));
            if(uid==uids.First())
            {
                using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString());
                db.Open();using var fault=db.CreateCommand();
                fault.CommandText="CREATE TRIGGER fail_boss_kill BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'isolated tower kill failure'); END";
                fault.ExecuteNonQuery();
                await qualified.Write(deathFrame);
                var failed=await qualified.ReadUntil(1,39);
                if(!failed.Body.AsSpan().StartsWith(new byte[]{0,19}) || qualified.Seen.Skip(killMark).Any(p=>p.Class==0 && p.Id==38) ||
                    store.LoadCharacter(account.Id,role.Id,template,source).State.Experience!=beforeFight.Experience)
                    throw new InvalidDataException("首领塔击杀回滚后经验或地面物品已改变");
                fault.CommandText="DROP TRIGGER fail_boss_kill";fault.ExecuteNonQuery();
            }
            await qualified.Write(deathFrame);await qualified.Send(439,[]);await qualified.ReadUntil(1,439);
            var death=qualified.Seen.Skip(killMark).SingleOrDefault(p=>p.Class==0 && p.Id==38)
                ?? throw new InvalidDataException("首领塔首层击杀没有返回 NOTI38");
            var killed=new PacketReader(death.Body);
            if(killed.U16()!=uid || killed.Byte()!=1) throw new InvalidDataException("首层怪物独立掉落数量错误");
            ushort drop=killed.U16();
            if(killed.I32()!=2749094) throw new InvalidDataException("首层怪物独立掉落物品错误");
            var paid=store.LoadCharacter(account.Id,role.Id,template,source).State;
            await qualified.Write(deathFrame);await qualified.Send(439,[]);await qualified.ReadUntil(1,439);
            if(paid.Experience<=beforeFight.Experience || store.LoadCharacter(account.Id,role.Id,template,source).State.Experience!=paid.Experience ||
                qualified.Seen.Skip(killMark).Count(p=>p.Class==0 && p.Id==38)!=1) throw new InvalidDataException("首领塔击杀重放改变了经验或重复发放掉落");
            beforeFight=paid;
            byte[] pickup=new byte[16];System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(pickup,drop);
            await qualified.Send(43,pickup);if((await qualified.ReadUntil(1,43)).Body[0]!=1) throw new InvalidDataException("首领塔碎片拾取失败");
        }
        await qualified.Send(45,moveFloor);
        var second=new PacketReader((await qualified.ReadUntil(0,543)).Body);
        if(second.U16()!=2) throw new InvalidDataException("清层后未进入第二层");
        _=second.I32();ushort secondMap=second.U16();
        if(!tower.BossTowerStages[2].Any(choice=>choice.Map==secondMap)) throw new InvalidDataException("第二层地图不在该层 PVF 权重表");
        for(int stage=2;stage<=tower.BossTowerStages.Count;stage++)
        {
            var occupants=new List<ushort>();
            int count=second.Byte();
            for(int row=0;row<count;row++)
            {
                _=second.I32();occupants.Add(second.U16());_=second.U16();second.Bytes(4);
            }
            if(occupants.Count==0 || second.Byte()!=0) throw new InvalidDataException($"首领塔第 {stage} 层地图记录不符");
            await qualified.Send(37,new byte[8]);await qualified.ReadUntil(1,37);await qualified.ReadUntil(0,30);
            foreach(var occupant in occupants)
            {
                await qualified.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(occupant,suppressDrops:false));
                var dead=await qualified.ReadUntil(0,38);
                if(BitConverter.ToUInt16(dead.Body)!=occupant) throw new InvalidDataException("首领塔后续层怪物 UID 不符");
            }
            if(stage==tower.BossTowerStages.Count) break;
            await qualified.Send(45,moveFloor);
            second=new PacketReader((await qualified.ReadUntil(0,543)).Body);
            if(second.U16()!=stage+1) throw new InvalidDataException("首领塔后续层号错误");
            _=second.I32();secondMap=second.U16();
            if(!tower.BossTowerStages[stage+1].Any(c=>c.Map==secondMap)) throw new InvalidDataException("首领塔后续层地图与 PVF 不符");
        }
        var finalOwner=store.LoadCharacter(account.Id,role.Id,template,source);
        var receipt=finalOwner.State.PendingDeathTower ?? throw new InvalidDataException("首领塔末次击杀没有在同笔事务保存结算奖励");
        if(receipt.Reward.Prizes.Length!=10 || receipt.Reward.Experience<=0) throw new InvalidDataException("首领塔末层奖励数量或经验错误");
        clock.Now=clock.Now.AddSeconds(5);
        await qualified.Send(439,[]);await qualified.ReadUntil(1,439);
        var preview=new PacketReader(qualified.Seen.Single(p=>p.Class==0 && p.Id==544).Body);
        if(preview.I32()!=receipt.Reward.Experience || preview.Byte()!=receipt.Reward.Prizes.Length) throw new InvalidDataException("首领塔奖励预览错误");
        foreach(var prize in receipt.Reward.Prizes)
            if(preview.I32()!=prize.Id || preview.I32()!=prize.Amount) throw new InvalidDataException("首领塔奖励预览与已提交凭据不符");
        preview.EndWithCipherTail();
        var settled=store.LoadCharacter(account.Id,role.Id,template,source);
        if(qualified.Seen.Single(p=>p.Class==0 && p.Id==545).Body[0]!=1 || settled.State.PendingDeathTower!=null ||
            settled.State.Experience!=finalOwner.State.Experience+receipt.Reward.Experience ||
            settled.State.Money-finalOwner.State.Money!=receipt.Reward.Prizes.Where(p=>p.Id==0).Sum(p=>p.Amount))
            throw new InvalidDataException("首领塔终局入账或再次挑战状态错误");
        foreach(var items in receipt.Reward.Prizes.Where(p=>p.Id>0).GroupBy(p=>p.Id))
            if(settled.State.Items.Where(i=>i.ItemId==items.Key).Sum(i=>i.Count)-finalOwner.State.Items.Where(i=>i.ItemId==items.Key).Sum(i=>i.Count)!=
                items.Sum(p=>p.Item!.Count)) throw new InvalidDataException("首领塔预览道具未到账");
        int returnMark=qualified.Seen.Count;
        clock.Now=clock.Now.AddSeconds(20);
        await qualified.Send(439,[]);await qualified.ReadUntil(1,439);
        if(!qualified.Seen.Skip(returnMark).Any(p=>p.Class==0 && p.Id==24)) throw new InvalidDataException("结算后没有限时回城");
        if(store.LoadCharacter(account.Id,role.Id,template,source).State.Items.Where(i=>i.Location=="main" && i.ItemId==2749094).Sum(i=>i.Count)!=fragmentCount+3)
            throw new InvalidDataException("回城后首领塔实际掉落的三份碎片未持久化");
        if(store.LoadCharacter(account.Id,role.Id,template,source).State.Items.Single(i=>i.ItemId==ticket.Id).Count!=ticket.Count ||
            qualified.Seen.Count(p=>p.Class==0 && p.Id==542)!=1)
            throw new InvalidDataException("首领塔入场重放、加载或回城重复扣票");
        await OpenSelector(qualified);
        await qualified.Send(16,enter.ToArray());await qualified.ReadUntil(0,543);
        await qualified.Send(37,new byte[8]);await qualified.ReadUntil(1,37);await qualified.ReadUntil(0,30);
        Task TowerItem(int item,byte error) =>
            NativeRevivalPotionSelfTest.GrantAndUse(qualified,store,role,template,source,item,error);
        await TowerItem(2600020,0);
        await TowerItem(2600029,0);
        await TowerItem(2600030,7);
        int blessedMark=qualified.Seen.Count;
        int previousCoins=store.LoadCharacter(account.Id,role.Id,template,source).State.Coins;
        var blessedDeath=qualified.Encode(40,[1,0,2,0]);
        await qualified.Write(blessedDeath);await qualified.Send(439,[]);await qualified.ReadUntil(1,439);
        var changes=qualified.Seen.Skip(blessedMark).Where(p=>p.Class==0 && p.Id==32).Select(p=>p.Body).ToArray();
        var recovered=store.LoadCharacter(account.Id,role.Id,template,source).State;
        if(changes.Length!=2 || changes[0][2]!=0 || changes[1][2]!=2 || BitConverter.ToUInt16(changes[0])!=BitConverter.ToUInt16(changes[1]) ||
            recovered.PendingDeathTower!=null || recovered.Coins!=previousCoins)
            throw new InvalidDataException($"领主塔祝福应先阵亡再原地复活，实际 {string.Join(',',changes.Select(p=>p[2]))}，结算={recovered.PendingDeathTower!=null}");
        await qualified.Write(blessedDeath);
        if(!(await qualified.ReadUntil(1,40)).Body.AsSpan().StartsWith(new byte[]{0,18}) ||
            store.LoadCharacter(account.Id,role.Id,template,source).State.PendingDeathTower!=null)
            throw new InvalidDataException("领主塔重复阵亡包不应进入失败结算");
        var blockedDoll=store.LoadCharacter(account.Id,role.Id,template,source).State.Items.Single(i=>i.ItemId==2600030);
        using var summon=new PacketWriter();summon.U16((ushort)blockedDoll.Slot);summon.Byte(0);summon.I32(1);summon.I32(2600030);summon.I32(0);
        await qualified.Send(44,summon.ToArray());
        if((await qualified.ReadUntil(1,44)).Body[0]!=1) throw new InvalidDataException("领主塔祝福复活后人偶占用未释放");
        Console.WriteLine("PASS boss tower blessing: 0/2, no coin or defeat, replay refused and APC released");
        await qualified.Send(40,[1,0,2,0]);await qualified.ReadUntil(0,32);
        var loss=store.LoadCharacter(account.Id,role.Id,template,source);
        var pendingLoss=loss.State.PendingDeathTower ?? throw new InvalidDataException("首领塔首层死亡没有保存结算");
        if(pendingLoss.Reward.Prizes.Length!=1) throw new InvalidDataException("首层失败奖励数未取自 PVF");
        await qualified.DisposeAsync();
        // Keep the real defeat receipt and add an identified equipment attachment to exercise a full-page payout deterministically.
        var catalog=NativeItemCatalog.For(source);
        var equipment=catalog.Get(100260012);
        var builder=NativeItemFactory.Standalone;
        var unclaimed=builder.CreateDefault(equipment,1,0);
        var occupied=equipment.StorageSlots(loss.State.InventoryCapacity).Concat(Enumerable.Range(3,6)).ToHashSet();
        var packed=loss.State.Items.Where(i=>i.Location!="main" || !occupied.Contains(i.Slot)).Concat(
            occupied.Select(slot=>builder.CreateDefault(catalog.Get(slot<=8 ? 1055 : 100260012),1,slot))).ToArray();
        var artifact=builder.CreateDefault(catalog.Get(64505),1,0);
        packed=[..packed,..Enumerable.Range(140,48).Select(slot=>artifact with {Location="creature",Slot=slot})];
        // This fixture tests the already-committed payout, independently of the probabilistic equipment draw.
        int startingExp=NativeCharacterInitialData.LevelExperience(source,capLevel+1)-1;
        int headroom=limit-startingLimit+3;
        var artifactPrize=new DeathTowerPrize(artifact.ItemId,artifact.WireAddInfo,artifact);
        var mailReceipt=pendingLoss with {Reward=pendingLoss.Reward with {Prizes=[new(0,headroom+7,null),new(0,7,null),new(unclaimed.ItemId,unclaimed.WireAddInfo,unclaimed),artifactPrize,artifactPrize]}};
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString()))
        {
            db.Open();using var seed=db.CreateCommand();
            seed.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            seed.Parameters.AddWithValue("$id",role.Id);
            seed.Parameters.AddWithValue("$level",capLevel);
            seed.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(loss.State with {Experience=startingExp,Money=startingLimit-3,Items=packed,PendingDeathTower=mailReceipt}));
            if(seed.ExecuteNonQuery()!=2) throw new InvalidDataException("设置满页首领塔已承诺奖励失败");
        }
        NativePvfFixture.Write(source,replacement,new Dictionary<string,byte[]>());File.Move(replacement,pvf,true);
        for(int loginIndex=0;loginIndex<2;loginIndex++)
        {
            await using var reconnect=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await reconnect.Login(account.Login);await reconnect.Select();
            await reconnect.Send(439,[]);await reconnect.ReadUntil(1,439);
            var warnings=reconnect.Seen.Where(p=>p.Class==0 && p.Id==51).Select(p=>new PacketReader(p.Body)).ToArray();
            if(warnings.Length!=(loginIndex==0 ? 2 : 0)) throw new InvalidDataException($"首领塔重登 {loginIndex+1} 金币上限提示数实际 {warnings.Length}");
            if(loginIndex==0)
            {
                foreach(var (packet,requested,credited) in new[]{(warnings[0],headroom+7,headroom),(warnings[1],7,0)})
                {
                    if(packet.Byte()!=0 || packet.I32()!=requested || packet.I32()!=credited)
                        throw new InvalidDataException("首领塔金币提示原因、请求或实发数错误");
                    packet.EndWithCipherTail();
                }
            }
            var after=store.LoadCharacter(account.Id,role.Id,template,source).State;
            if(after.PendingDeathTower!=null || after.Experience!=startingExp+pendingLoss.Reward.Experience ||
                after.Money!=limit ||
                after.Items.Any(i=>i.ItemId==ticket.Id)) throw new InvalidDataException("跨 PVF 重登补发首领塔奖励不一致");
            var sent=store.MailPage(account.Id,role.Id,clock.Now.ToUnixTimeSeconds(),new(),false).Rows.Single(m=>m.Item?.Identity==unclaimed.Identity);
            if(sent.Item?.ItemId!=unclaimed.ItemId || after.Items.Any(i=>i.Identity==unclaimed.Identity))
                throw new InvalidDataException("满包首领塔奖品的实例未唯一保存在邮件中");
            var artifactMail=store.MailPage(account.Id,role.Id,clock.Now.ToUnixTimeSeconds(),new(),false).Rows.Single(m=>m.Item?.ItemId==artifact.ItemId);
            if(after.Items.Count(i=>i.Location=="creature" && i.ItemId==artifact.ItemId)!=49)
                throw new InvalidDataException("首领塔宠物装备没有进入最后一个空位");
            await reconnect.Send(95,BitConverter.GetBytes(artifactMail.Id));
            if(!(await reconnect.ReadUntil(1,95)).Body.AsSpan().StartsWith(new byte[]{0,4}))
                throw new InvalidDataException("满宠物装备栏领取邮件应保留附件");
            if(loginIndex==1)
            {
                using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString());
                db.Open();using var free=db.CreateCommand();
                free.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
                free.Parameters.AddWithValue("$id",role.Id);
                free.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(after with {Items=after.Items.Where(i=>!(i.Location=="creature" && i.Slot==140)).ToArray()}));
                free.ExecuteNonQuery();
                int claimMark=reconnect.Seen.Count;
                await reconnect.Send(95,BitConverter.GetBytes(artifactMail.Id));
                if((await reconnect.ReadUntil(1,95)).Body[0]!=1 || !reconnect.Seen.Skip(claimMark).Any(p=>p.Class==0 && p.Id==14 &&
                    p.Body[0]==7 && BitConverter.ToUInt16(p.Body,3)==140 && BitConverter.ToInt32(p.Body,5)==artifact.ItemId))
                    throw new InvalidDataException("宠物装备邮件领取后缺少宠物栏更新");
                await reconnect.Send(95,BitConverter.GetBytes(artifactMail.Id));
                if((await reconnect.ReadUntil(1,95)).Body[0]!=0 || store.LoadCharacter(account.Id,role.Id,template,source).State.Items
                    .Count(i=>i.Location=="creature" && i.ItemId==artifact.ItemId)!=49)
                    throw new InvalidDataException("已领取宠物装备重复入库");
            }
        }
        Console.WriteLine("PASS boss tower settlement: ten final slots, EXP and items paid once, 20-second return; floor-one defeat and exactly-once recovery after PVF replacement");
        Console.WriteLine("PASS boss tower single entry: rollback and retry, 542/543 map 25044, three 16-bit monster IDs, load, replay and one ticket after return");
        Console.WriteLine("PASS boss tower combat: kill rollback/retry, three persisted fragments, no duplicate experience, encrypted clear of all eight floors");
        Console.WriteLine("PASS boss tower 3505: DGN schedule opens, closes and reloads; CMD16 eligibility and missing ticket preserve inventory");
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
        // The legacy fixture ends these grants in 2014; the VM variants extend them to 2030.
        // Reaching the end stops future grants and preserves quantities already delivered.
        var initialRefills=NativeDailyItemRules.For(source).ActiveRefills(clock.Now.ToUnixTimeSeconds()).ToDictionary(r=>r.Id,r=>r.Count);
        void Counts(int first,int second)
        {
            var bag=Load().Items.Where(i=>i.Location=="main").ToArray();
            int Count(int id)=>bag.Where(i=>i.ItemId==id).Sum(i=>i.Count);
            if(Count(helix)!=first || Count(dragon)!=second)
                throw new InvalidDataException($"PVF daily grants: expected {first}/{second}, found {Count(helix)}/{Count(dragon)}");
            foreach(int id in new[]{10086504,10086544})
                if(Count(id)!=initialRefills.GetValueOrDefault(id))
                    throw new InvalidDataException($"PVF daily grant {id}: expected {initialRefills.GetValueOrDefault(id)}, found {Count(id)}");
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
        const string periodTag="[usable period]";
        var originalItems=NativeItemCatalog.For(source);
        var titleChanges=new Dictionary<string,byte[]>();
        uint periodIndex=NativePvfFixture.EnsureString(source,titleChanges,periodTag);
        void AddPeriod(int id,int days)=>titleChanges[originalItems.Get(id).Resource]=
            NativePvfFixture.AppendIntegerSection(source.Read(originalItems.Get(id).Resource),periodIndex,days);
        AddPeriod(limited,7);AddPeriod(longerTerm,30);AddPeriod(sharedTitle,3);
        AddPeriod(7583,7);AddPeriod(7833,30);AddPeriod(601000000,30);
        const string skillTicket="stackable/cash/skilltree_plusitem_event.stk";
        foreach(string path in new[]{originalItems.Get(28).Resource,skillTicket})
            titleChanges[path]=NativePvfFixture.SetIntegerTags(source,path,
                new Dictionary<string,int>{{"[expiration date]",(int)deadline.ToUnixTimeSeconds()}});
        string initial=Path.Combine(directory,"title-prototypes.pvf");
        NativePvfFixture.Write(source,initial,titleChanges);
        using var timedSource=new NativePvfArchive(initial);
        var clock=new Clock {Now=deadline.AddSeconds(-1)};
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database,clock);
        var template=CharacterTemplates.Load(timedSource)[0];
        var items=NativeItemCatalog.For(timedSource);
        if(items.Get(limited).PeriodDays!=7 || items.Get(longerTerm).PeriodDays!=30 || items.Get(sharedTitle).PeriodDays!=3 ||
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
        WorldState Read(int index)=>store.LoadCharacter(account.Id,roles[index].Id,template,timedSource).State;
        var encoded=NativeItemFactory.EncodeExpiration((int)deadline.ToUnixTimeSeconds());
        using(var cargo=db.CreateCommand())
        {
            cargo.CommandText="INSERT INTO account_cargo(m_id,capacity,money) VALUES($id,8,321)";
            cargo.Parameters.AddWithValue("$id",account.Id);cargo.ExecuteNonQuery();
        }
        foreach(var role in roles)
        {
            var state=store.LoadCharacter(account.Id,role.Id,template,timedSource).State;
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
        NativePvfFixture.Write(timedSource,live,new Dictionary<string,byte[]>());
        using var startup=new NativePvfArchive(live);
        using var log=new StringWriter();await using var host=new ServerHost(startup,directory,log,clock);
        startup.Dispose();
        var channel=ChannelCatalog.Enabled(timedSource).Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        void Verify(int index,bool expired)
        {
            var state=Read(index);
            if(state.Items.Count(i=>i.ItemId==limited)!=(expired ? 0 : 3) || state.Items.Count(i=>i.ItemId==permanent)!=1 ||
                state.Items.Count(i=>i.ItemId==longerTerm)!=1 ||
                state.BookTitles.Length!=(expired ? 0 : 1) || state.RedeemItems.Length!=(expired ? 0 : 1) ||
                state.VisibleCloneTitle(timedSource)!=(expired ? 0 : limited))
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
        using(var settings=new NativePvfResources(timedSource.Path,1))
        using(var fault=db.CreateCommand())
        {
            fault.CommandText="CREATE TRIGGER fail_title_reset BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'daily title fixture'); END";
            fault.ExecuteNonQuery();
            try
            {
                store.EnterTownOnSelection(account.Id,roles[1].Id,template,timedSource,settings.Towns,schedule.DayStart(clock.Now),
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
        string replacement=Path.Combine(directory,"permanent.pvf");
        NativePvfFixture.Write(timedSource,replacement,new Dictionary<string,byte[]>{
            [resource]=NativePvfFixture.ChangeAfter(timedSource,resource,periodTag,1,0),
            [skillTicket]=NativePvfFixture.ChangeAfter(timedSource,skillTicket,"[expiration date]",1,checked((uint)clock.Now.AddDays(1).ToUnixTimeSeconds()))});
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
