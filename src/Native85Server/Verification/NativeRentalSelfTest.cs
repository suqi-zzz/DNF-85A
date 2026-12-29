using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeRentalSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string file="event/dimensionactivationevent.evt";
        var t=source.Tokens(file);
        int at=NativePvfSections.FindUnique(t,file,"[section]");
        byte[] raw=NativePvfFixture.ChangeToken(source,file,t[at+2],0);
        int coin=NativePvfSections.FindUnique(t,file,"[coin info]")+1;
        int medium=Enumerable.Range(coin,t.Count-coin).First(i=>t[i].Text=="[medium]");
        NativePvfFixture.ChangeToken(source,file,t[medium+2],0,raw);
        int first=Enumerable.Range(at,t.Count-at).First(i=>t[i].Text=="[package selection]")+1;
        NativePvfFixture.ChangeToken(source,file,t[first+1],7,raw);
        string path=Path.Combine(directory,"rental.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [file]=raw });
        using var resources=new NativePvfResources(path,1);
        string database=Path.Combine(directory,"native85.db");
        var clock=new NativeNetworkRecoverySelfTest.ManualTime((NativeChannelSchedule.Load(directory).DayStart(DateTimeOffset.UtcNow)+3600)*1000);
        var store=new LocalStore(database,clock);
        var account=store.Login("dimension-rent",20,1);
        var template=resources.Templates[0];
        if(store.Create(account,"Renter"u8.ToArray(),template)!=0) throw new InvalidDataException("rental fixture");
        var role=store.Characters(account.Id).Single();
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open(); using var sql=db.CreateCommand();
        sql.CommandText="UPDATE characters SET level=65,grow_type=1 WHERE id=$id";
        sql.Parameters.AddWithValue("$id",role.Id); sql.ExecuteNonQuery();
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(50));
        using var log=File.CreateText(Path.Combine(directory,"rental-session.log"));log.AutoFlush=true;
        string live=Path.Combine(directory,"shop.pvf");
        File.Copy(path,live);
        using var startup=new NativePvfArchive(live);
        await using var host=new ServerHost(startup,directory,log,clock);
        startup.Dispose();
        var pcAccount=store.Login("pc-spaced",20,1);
        if(store.Create(pcAccount,"PcSpaced"u8.ToArray(),template)!=0) throw new InvalidDataException("网吧指令建角失败");
        var pcRole=store.Characters(pcAccount.Id).Single();
        LoadedCharacter ReadPc()=>store.LoadCharacter(pcAccount.Id,pcRole.Id,template,resources.Archive);
        using(var setup=db.CreateCommand())
        {
            setup.CommandText="UPDATE characters SET level=20 WHERE id=$role; INSERT INTO gm_manifest(m_id,level) VALUES($account,1)";
            setup.Parameters.AddWithValue("$role",pcRole.Id);setup.Parameters.AddWithValue("$account",pcAccount.Id);
            setup.ExecuteNonQuery();
        }
        var pcChannel=resources.Channels.First(c=>c.ChannelId==11);
        await using(var gmClient=await NativeNetworkRecoverySelfTest.Client.Connect(host,pcChannel,limit.Token))
        {
            await gmClient.Login(pcAccount.Login);await gmClient.Select();
            async Task Command(string command)
            {
                using var text=new PacketWriter();text.Ascii("//"+command);
                await gmClient.Send(176,text.ToArray());await gmClient.Send(439,[]);await gmClient.ReadUntil(1,439);
            }
            await Command("add item - 1");
            if(ReadPc().Character.PcRoomUntil!=0) throw new InvalidDataException("未进入 GM 模式时授予了网吧权益");
            await Command(resources.GameMasterCommands.StartMode!);
            async Task Mileage(string command,string expected)
            {
                int mark=gmClient.Seen.Count;
                await Command(command);
                var notice=gmClient.Seen.Skip(mark).Single(p=>p.Class==0 && p.Id==12);
                var reader=new PacketReader(notice.Body);_=reader.U32();
                string actual=reader.Ascii(200);
                if(!actual.Contains(expected,StringComparison.Ordinal))
                    throw new InvalidDataException($"里程命令 {command} 预期 {expected}，实际 {actual}");
            }
            await Mileage("showmgs","[mileage item]");
            const string shop="etc/newcashshop.etc";
            var withMileage=NativePvfFixture.AppendCopiedSection(source,shop,"[mileage item]",
                [new(2,4900001,null),new(2,2,null),new(2,8474,null),new(2,1,null),new(2,1,null),
                 new(7,NativePvfFixture.StringIndex(source,"[etc]"),null),new(2,0,null),
                 new(5,NativePvfFixture.StringIndex(source,"[/mileage item]"),null)],source.Read(shop));
            string replacement=Path.Combine(directory,"mileage.pvf");
            NativePvfFixture.Write(source,replacement,new Dictionary<string,byte[]>{[file]=raw,[shop]=withMileage});
            File.Move(replacement,live,true);
            await Mileage("showmileageshop","disabled for 1");
            await Mileage("showmgs","enabled for 1");
            Console.WriteLine("PASS empty mileage section preserves checkout, both aliases use hot product count");
            await Command("add item - 2");
            if(ReadPc().Character.PcRoomUntil!=0) throw new InvalidDataException("无效编号授予了网吧权益");
            await Command("add item - 1");
            if(ReadPc().Character.PcRoomUntil!=clock.GetUtcNow().ToUnixTimeSeconds()+86400 ||
                gmClient.Seen.Last(p=>p.Class==0 && p.Id==654).Body[0]!=4)
                throw new InvalidDataException("反馈表写法 //add item - 1 未激活网吧权益");
        }
        await using(var relog=await NativeNetworkRecoverySelfTest.Client.Connect(host,pcChannel,limit.Token))
        {
            await relog.Login(pcAccount.Login);await relog.Select();await relog.Send(491,[1,1,0,0]);
            if((await relog.ReadUntil(1,491)).Body[0]!=1 || ReadPc().State.Items.Single(i=>i.RentalType==1).ItemId!=27164)
                throw new InvalidDataException("网吧权益重登后 20 级租赁失败");
        }
        Console.WriteLine("PASS spaced PC entitlement: GM mode, exact argument, relog and level 20 weapon");
        store.GmSetLevel(pcRole,25,resources);
        if(store.PickupMonsterGold(pcAccount.Id,pcRole.Id,template,source,1).Error!=0)
            throw new InvalidDataException("网吧租赁契约测试发放金币失败");
        var purchase=store.BuyCeraItems(pcAccount.Id,pcRole.Id,template,resources.Archive,
            new(0,0,[],[new(0,0,30050,[],[])]),"rental-overequip",clock.GetUtcNow());
        if(purchase.ActivatedContracts.Single().Type!=22) throw new InvalidDataException("商城 30050 未激活霸王契约");
        await using(var contracted=await NativeNetworkRecoverySelfTest.Client.Connect(host,pcChannel,limit.Token))
        {
            await contracted.Login(pcAccount.Login);await contracted.Select();
            async Task RentWeapon(int expected)
            {
                await contracted.Send(491,[1,1,0,0]);
                var response=(await contracted.ReadUntil(1,491)).Body;
                var gear=ReadPc().State.Items.Single(i=>i.RentalType==1);
                if(response[0]!=1 || gear.ItemId!=expected)
                    throw new InvalidDataException($"25 级网吧租赁按契约应得 {expected}，实际 {gear.ItemId}");
            }
            await RentWeapon(27165);
            const string premium="etc/premiumlist_new.etc";
            var rows=source.Tokens(premium);
            int type22=Enumerable.Range(0,rows.Count-1).Single(i=>rows[i].Text=="[type]" && rows[i+1].Integer==22);
            int over=Enumerable.Range(type22,rows.Count-type22).First(i=>rows[i].Text=="[over equipinfo]");
            string revised=Path.Combine(directory,"rental-limits.pvf");
            NativePvfFixture.Write(source,revised,new Dictionary<string,byte[]> {
                [file]=raw,[premium]=NativePvfFixture.ChangeToken(source,premium,rows[over+3],2)});
            File.Move(revised,live,true);
            await RentWeapon(27164);
            if(ReadPc().Character.ContractEquipmentLevels!["[weapon]"]!=5)
                throw new InvalidDataException("旧快照的穿戴等级发生变化");
            Console.WriteLine("PASS rental: 25 plus 5 selects level 30, live plus 2 selects level 20, old snapshot unchanged");
            var schedule=new Dictionary<string,byte[]>{[file]=raw};
            int tomorrow=(int)clock.GetUtcNow().ToOffset(TimeSpan.FromHours(8)).AddDays(1).DayOfWeek;
            int boundary=Enumerable.Range(over,rows.Count-over).First(i=>rows[i].Text=="[type]");
            var bytes=source.Read(premium);
            int cut=rows[boundary].SourceOffset;
            var weekday=NativePvfFixture.EnsureString(source,schedule,"[apply date]");
            schedule[premium]=[..NativePvfFixture.AppendIntegerSection(bytes[..cut],weekday,tomorrow),..bytes[cut..]];
            NativePvfFixture.Write(source,revised,schedule);
            File.Move(revised,live,true);
            await RentWeapon(27164);
            using var weekdayRules=new NativePvfArchive(live);
            var today=store.LoadCharacter(pcAccount.Id,pcRole.Id,template,weekdayRules).Character;
            var nextDay=new LocalStore(database,new NativeNetworkRecoverySelfTest.ManualTime(clock.GetUtcNow().AddDays(1).ToUnixTimeMilliseconds()));
            var tomorrowRole=nextDay.LoadCharacter(pcAccount.Id,pcRole.Id,template,weekdayRules).Character;
            var weapon=NativeItemCatalog.For(weekdayRules).Get(27165);
            if(weapon.CanEquip(today,11) || !weapon.CanEquip(tomorrowRole,11))
                throw new InvalidDataException("非生效日不应允许越级穿戴，生效日应恢复");
            Console.WriteLine("PASS rental: weekday gate matches weapon eligibility and reloaded account");
        }
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,resources.Channels.First(c=>c.ChannelId==11),limit.Token);
        async Task CheckRoster(NativeNetworkRecoverySelfTest.Client connection,byte expected)
        {
            await connection.Send(8,[0,0,2]);
            var list=(await connection.ReadUntil(0,2)).Body;
            int equipment=10+2+4+role.Name.Length+6;
            int pcFlag=equipment+1+list[equipment]*22+5;
            if(list[pcFlag]!=expected || BitConverter.ToInt32(list,pcFlag+1)!=expected)
                throw new InvalidDataException($"PC room roster expected {expected}, got {list[pcFlag]}/{BitConverter.ToInt32(list,pcFlag+1)}");
        }
        await client.Login(account.Login);await CheckRoster(client,0);await client.Select();
        var missions=store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.PvpMissions!;
        if(!missions.Active.Keys.Any(k=>k is 31 or 32)) throw new InvalidDataException("missing combo fixture");
        if(client.Seen.Any(p=>p.Class==0 && p.Id==320))
            throw new InvalidDataException("combo missions sent before the local town actor exists");
        await client.Send(35,[220,0,0,1,5,100,0]);await client.Send(35,[221,0,0,1,5,100,0]);
        await client.Send(439,[]);await client.ReadUntil(1,439);
        if(!client.Seen.Single(p=>p.Class==0 && p.Id==320).Body.AsSpan().StartsWith(resources.PvpMissions.Packet(missions)))
            throw new InvalidDataException("missing full combo list after town movement");
        async Task<PacketReader> Rent(byte kind,byte choice)
        {
            await client.Send(491,[kind,1,0,choice]);
            return new((await client.ReadUntil(1,491)).Body);
        }
        var denied=await Rent(2,0);
        if(denied.Byte()!=0 || denied.Byte()!=8) throw new InvalidDataException("rental event inactive");
        var noPc=await Rent(1,0);
        if(noPc.Byte()!=0 || noPc.Byte()!=8) throw new InvalidDataException("rental without PC room");
        async Task Claim(NativeNetworkRecoverySelfTest.Client player,LocalCharacter actor,int item,byte error,byte remaining)
        {
            int start=player.Seen.Count;
            var frame=player.Encode(697,BitConverter.GetBytes(item));
            await player.Write(frame);
            await player.Send(439,[]);await player.ReadUntil(1,439);
            var notices=player.Seen.Skip(start).Where(p=>p.Class==1 && p.Id==697 || p.Class==0 && p.Id is 14 or 654).ToArray();
            if(error!=0)
            {
                if(notices.Length!=1 || notices[0].Id!=697 || !notices[0].Body.AsSpan().StartsWith(new byte[]{0,error}))
                    throw new InvalidDataException($"CMD697 expected refusal {error}, received {string.Join(',',notices.Select(p=>p.Id))}");
                return;
            }
            if(!notices.Select(p=>p.Id).SequenceEqual(new ushort[]{697,14,654}) || notices[0].Body[0]!=1 ||
                notices[2].Body[0]!=remaining || BitConverter.ToInt32(notices[1].Body,5)!=item)
                throw new InvalidDataException($"CMD697 missing award {item}, remaining {remaining}");
            int slot=BitConverter.ToUInt16(notices[1].Body,3);
            var saved=store.LoadCharacter(actor.AccountId,actor.Id,template,resources.Archive).State;
            if(saved.Items.Single(i=>i.ItemId==item && i.Location=="main") is not {Count:1} granted || granted.Slot!=slot)
                throw new InvalidDataException("PC scroll not saved at announced slot");
            start=player.Seen.Count;
            await player.Write(frame);await player.Send(439,[]);await player.ReadUntil(1,439);
            if(player.Seen.Skip(start).Any(p=>p.Class==0 && p.Id is 14 or 654 || p.Class==1 && p.Id==697 && p.Body[0]==1))
                throw new InvalidDataException("duplicate PC scroll grant");
        }
        await Claim(client,role,8495,7,0);
        store.GmSetPvpGrade(role,resources,20);
        var pc=store.GmPcRoomDay(role,resources);
        var frame=client.Encode(491,[1,1,0,0]);
        await client.Write(frame);
        var pcReply=(await client.ReadUntil(1,491)).Body;
        WorldItem PcGear()=>store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Single(i=>i.RentalType==1);
        var pcFields=new PacketReader(pcReply);
        if(resources.PcRoomRental.Resolve(role,new(1,0,0),20)?.Single().Item!=27164 ||
            resources.PcRoomRental.Resolve(role,new(1,0,1),20)?.Single().Item!=27361 ||
            resources.PcRoomRental.Resolve(role,new(1,0,0),0)!=null)
            throw new InvalidDataException("PC room rental PVF section boundaries");
        if(pcFields.Byte()!=1 || pcFields.Byte()!=0 || PcGear().ItemId!=27169 || PcGear().Attributes%32!=7)
            throw new InvalidDataException($"PC room rental level 65, PVP 20: {Convert.ToHexString(pcReply)}, actual={PcGear().ItemId}");
        pcFields.EndWithCipherTail();
        await client.Write(frame);
        var bad=await Rent(1,255);
        if(bad.Byte()!=0 || bad.Byte()!=1 || PcGear().ItemId!=27169) throw new InvalidDataException("PC rental replay or invalid choice");
        var held=PcGear();
        var wearing=store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items
            .SingleOrDefault(i=>i.Location=="equipment" && i.Slot==11);
        var equip=store.MoveInventory(account.Id,role.Id,template,resources.Archive,
            new(0,(short)held.Slot,(uint)held.ItemId,0,3,11,(uint)(wearing?.ItemId??0),0,0,0));
        if(equip.Error!=0 || store.SwitchEquipmentSet(role,resources,0,0,0).Error!=0 || PcGear().Location!="reserve_equipment")
            throw new InvalidDataException($"PC rental equipment switch {equip.Error}");
        var reserveSwap=await Rent(1,1);
        if(store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Any(i=>i.RentalType==1 && i.Location=="reserve_equipment"))
            throw new InvalidDataException("PC replacement left a rental weapon in the alternate set");
        var reserve=(await client.ReadUntil(0,339)).Body;
        var expectedReserve=equip.Loaded.State.Items.Where(i=>i.Location=="equipment" && i.Slot is >=11 and <=22 and not 12 && i.RentalType!=1).ToArray();
        var savedReserve=store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Where(i=>i.Location=="reserve_equipment").ToArray();
        if(reserveSwap.Byte()!=1 || reserveSwap.Byte()!=0 || reserve[2]!=0 || reserve[3]!=expectedReserve.Length ||
            !savedReserve.OrderBy(i=>i.Slot).SequenceEqual(expectedReserve.OrderBy(i=>i.Slot).Select(i=>i with {Location="reserve_equipment"})) ||
            PcGear().ItemId!=27366)
            throw new InvalidDataException($"PC replacement must retain {expectedReserve.Length} unrelated pieces, received {reserve[3]}, set {reserve[2]}");
        var swap=await Rent(1,1);
        if(swap.Byte()!=1 || swap.Byte()!=1 || PcGear().ItemId!=27366) throw new InvalidDataException("PC rental replacement");
        store.GmSetPvpGrade(role,resources,0);
        var now=clock.GetUtcNow();
        var reselected=store.EnterTownOnSelection(account.Id,role.Id,template,resources.Archive,resources.Towns,
            pc.State.FatigueDayStartUtc!.Value,resources.Fatigue.Maximum(store.MaximumFatigueFactor,store.WeekendFatigueEvent),
            resources.Blacklist,now.ToUnixTimeSeconds());
        if(reselected.State.Items.Any(i=>i.RentalType==1) || reselected.Character.PcRoomUntil<=now.ToUnixTimeSeconds())
            throw new InvalidDataException("PC rental must return on selection without removing entitlement");
        var below=await Rent(1,0);
        if(below.Byte()!=1 || below.Byte()!=0 || PcGear().ItemId!=27169) throw new InvalidDataException("PC rental level 65, PVP 0");
        var renewed=PcGear();
        sql.CommandText="INSERT INTO dnf_event_log(event_type,server_id,start_time,end_time,parameter1,parameter2) VALUES(94,0,0,0,0,0)";
        sql.ExecuteNonQuery();
        var life=new NativeRevivalState();
        var dimension=resources.Dungeons.Get(62);
        long current=now.ToUnixTimeSeconds();
        if(life.Rules(dimension,1,1,resources,store,current)!=(true,(int?)null) ||
            life.Rules(dimension,2,3,resources,store,current)!=(false,(int?)null) ||
            life.Rules(resources.Dungeons.Get(1500),1,1,resources,store,current).Free)
            throw new InvalidDataException("event 94 free revival must follow the active difficulty and dungeon");
        Console.WriteLine("PASS event 94 changed PVF: medium free, hard paid, ancient dungeon unaffected");
        var rented=await Rent(2,0);
        if(rented.Byte()!=1 || rented.Byte()!=0) throw new InvalidDataException("rental acquisition");
        WorldItem[] Gear()=>store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Where(i=>i.RentalType==2).ToArray();
        var before=Gear();
        if(before.Length<=1 || before.Single(i=>i.ItemId==t[first].ScanInt(file)).Attributes%32!=7)
            throw new InvalidDataException("rental PVF upgrade and class package");
        var invalid=await Rent(2,255);
        if(invalid.Byte()!=0 || Gear().Length!=before.Length) throw new InvalidDataException("invalid replacement");
        var replaced=await Rent(2,1);
        if(replaced.Byte()!=1 || replaced.Byte()!=before.Length || Gear().Length!=before.Length ||
            Gear().Any(i=>i.ItemId==t[first].ScanInt(file))) throw new InvalidDataException("rental replacement");
        if(PcGear()!=renewed) throw new InvalidDataException("dimension rental changed PC gear");
        await client.DisposeAsync();
        await using var reconnect=await NativeNetworkRecoverySelfTest.Client.Connect(host,resources.Channels.First(c=>c.ChannelId==11),limit.Token);
        await reconnect.Login(account.Login);
        await CheckRoster(reconnect,1);
        await reconnect.Select();
        await reconnect.Send(439,[]);await reconnect.ReadUntil(1,439);
        if(!reconnect.Seen.Any(p=>p.Class==0 && p.Id==654 && p.Body[0]==4))
            throw new InvalidDataException("missing four daily PC scrolls on login");
        await Claim(reconnect,role,3037,1,4);
        sql.CommandText="CREATE TRIGGER refuse_scroll BEFORE INSERT ON event_ingame_history WHEN NEW.type=-697 BEGIN SELECT RAISE(ABORT,'scroll quota'); END";
        sql.ExecuteNonQuery();
        try
        {
            await Claim(reconnect,role,8495,1,4);
            if(store.PcScrollsLeft(account.Id)!=4 || store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Any(i=>i.ItemId==8495))
                throw new InvalidDataException("PC scroll transaction did not roll back");
        }
        finally {sql.CommandText="DROP TRIGGER refuse_scroll";sql.ExecuteNonQuery();}
        await Claim(reconnect,role,8495,0,3);
        await Claim(reconnect,role,8495,4,3);
        await Claim(reconnect,role,8496,0,2);
        var ownedScroll=store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Single(i=>i.ItemId==8495);
        using var use=new PacketWriter();
        use.U16((ushort)ownedScroll.Slot);use.Byte(0);use.I32(1);use.I32(8495);use.I32(0);
        await reconnect.Send(44,use.ToArray());
        if(!(await reconnect.ReadUntil(1,44)).Body.AsSpan().StartsWith(new byte[]{0,19}))
            throw new InvalidDataException("PC battle scroll accepted in town");
        if(store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Any(i=>i.RentalType==1) ||
            Gear().Length!=before.Length) throw new InvalidDataException("PC rental return on reconnect changed dimension gear or left weapon");
        await reconnect.Send(491,[1,1,0,0]);
        if((await reconnect.ReadUntil(1,491)).Body[0]!=1 || PcGear().ItemId!=27169)
            throw new InvalidDataException("PC rental not available directly after login");
        await reconnect.Send(15,[]);await reconnect.ReadUntil(0,27);
        await reconnect.Send(16,[..BitConverter.GetBytes((ushort)NativeTutorial.DungeonIdFor(role.Job)),0,0,0]);
        await reconnect.ReadUntil(0,29);
        await reconnect.Send(37,new byte[8]);await reconnect.ReadUntil(0,30);
        await Claim(reconnect,role,8496,1,2);
        await reconnect.Send(44,use.ToArray());
        var used=(await reconnect.ReadUntil(1,44)).Body;
        if(used[0]!=1) throw new InvalidDataException($"PC scroll use refused {used[1]}");
        var applied=store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State;
        if(applied.Items.Any(i=>i.ItemId==8495) || !applied.EffectItems.Any(e=>e.ItemId==8495 && e.ExpireUtcSecond==clock.GetUtcNow().ToUnixTimeSeconds()+1800))
            throw new InvalidDataException("PC scroll consumption or PVF duration");
        await reconnect.DisposeAsync();
        await using(var restored=await NativeNetworkRecoverySelfTest.Client.Connect(host,resources.Channels.First(c=>c.ChannelId==11),limit.Token))
        {
            await restored.Login(account.Login);await restored.Select();await restored.Send(439,[]);await restored.ReadUntil(1,439);
            var effect=new PacketReader(restored.Seen.Single(p=>p.Class==0 && p.Id==174).Body);
            if(effect.Byte()!=1 || effect.I32()!=8495 || effect.I32()!=1800)
                throw new InvalidDataException("PC scroll effect missing after reconnect");
        }
        if(store.Create(account,"ScrollAlt"u8.ToArray(),template)!=0) throw new InvalidDataException("PC scroll alt");
        var alt=store.Characters(account.Id).Single(c=>c.Id!=role.Id);
        await using(var switched=await NativeNetworkRecoverySelfTest.Client.Connect(host,resources.Channels.First(c=>c.ChannelId==11),limit.Token))
        {
            await switched.Login(account.Login);await switched.Select(1);
            await switched.Send(439,[]);await switched.ReadUntil(1,439);
            if(!switched.Seen.Any(p=>p.Class==0 && p.Id==654 && p.Body[0]==2))
                throw new InvalidDataException("PC remaining not shared on relog");
            await Claim(switched,alt,8495,0,1);
            await Claim(switched,alt,8496,0,0);
            await Claim(switched,alt,8495,22,0);
            var day=NativeChannelSchedule.Load(directory).DayStart(clock.GetUtcNow());
            int atReset=switched.Seen.Count;
            clock.Advance((day+86400)*1000-clock.GetUtcNow().ToUnixTimeMilliseconds());
            await switched.Send(439,[]);await switched.ReadUntil(1,439);
            if(!switched.Seen.Skip(atReset).Any(p=>p.Class==0 && p.Id==654 && p.Body[0]==4))
                throw new InvalidDataException("PC scrolls not refreshed at fatigue reset");
            if(store.PcScrollsLeft(account.Id)!=4) throw new InvalidDataException("PC scroll quota not reset in storage");
            clock.Advance(pc.Character.PcRoomUntil*1000-clock.GetUtcNow().ToUnixTimeMilliseconds());
            await switched.Send(439,[]);await switched.ReadUntil(1,439);
            if(switched.Seen.Last(p=>p.Class==0 && p.Id==654).Body[0]!=0) throw new InvalidDataException("PC scroll eligibility not cleared");
            await Claim(switched,alt,8495,7,0);
            using var gm=db.CreateCommand();
            gm.CommandText="INSERT INTO gm_manifest(m_id,level) VALUES($id,1)";
            gm.Parameters.AddWithValue("$id",account.Id);gm.ExecuteNonQuery();
            foreach(string text in new[]{resources.GameMasterCommands.StartMode!,"pcroom on"})
            {
                using var message=new PacketWriter();message.Ascii("//"+text);
                await switched.Send(176,message.ToArray());
            }
            await switched.Send(439,[]);await switched.ReadUntil(1,439);
            if(switched.Seen.Last(p=>p.Class==0 && p.Id==654).Body[0]!=4)
                throw new InvalidDataException("PC room realm activation left online character at zero scrolls");
        }
        Console.WriteLine("PASS daily PC scrolls: entitlement, two choices, duplicate, shared quota, reconnect and online reset");
        var later=new LocalStore(database,new NativeNetworkRecoverySelfTest.ManualTime(pc.Character.PcRoomUntil*1000));
        var expired=later.RefreshContractSkills(role,resources);
        if(expired.State.Items.Any(i=>i.RentalType==1) || Gear().Length!=before.Length ||
            later.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Any(i=>i.RentalType==1))
            throw new InvalidDataException("PC rental expiry");
        Console.WriteLine($"PASS dimension rental: event gating, active PVF weapon +7 and {before.Length-1} class items, invalid choice and replacement");
        Console.WriteLine("PASS PC room rental: contract, level, replay, swap, reselection, expiry and dimension isolation");
    }
}
