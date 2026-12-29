using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDespairTowerSelfTest
{
    private sealed class TestClock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    internal static async Task Run(NativePvfArchive source, string directory, bool namedFloor = false)
    {
        const int rewardId = 3055;
        const string probabilities = "etc/itemdropinfo_clearreward.etc";
        int testFloor = namedFloor ? 10 : 1;
        string firstFloorFile = NativeDungeonCatalog.For(source).Get(new NativeDespairTower(source).Dungeon(testFloor)).Resource;
        var replacements = new Dictionary<string,byte[]>();
        uint itemTag = NativePvfFixture.EnsureString(source,replacements,"[item]");
        replacements[firstFloorFile] = NativePvfFixture.AppendIntegerSection(source.Read(firstFloorFile),itemTag,rewardId,101);
        replacements[probabilities] = NativePvfFixture.ChangeAfter(source,probabilities,"[drop kind prob]",1,0);
        string path = Path.Combine(directory,"despair.pvf");
        NativePvfFixture.Write(source,path,replacements);
        using var resources = new NativePvfResources(path,1);
        string database = Path.Combine(directory,"native85.db");
        var clock = new TestClock();
        var store = new LocalStore(database,clock);
        var account = store.Login("despair",20,1);
        var template = resources.Templates[0];
        if (store.Create(account,"TowerHero"u8.ToArray(),template)!=0) throw new InvalidDataException("进塔夹具建角失败。");
        var role = store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        var gate = (from town in resources.Towns.Towns.Values
                    from area in town.Areas.Values
                    where resources.WorldMaps.AtArea(resources.Towns,town.Id,area.Id)?.HasDungeon(resources.Tower.BaseDungeon)==true
                    select (Town:town, Area:area)).First();
        WorldState Reload() => store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State;
        var state = Reload();
        byte[] flags = state.ClearedQuests.ToArray();
        foreach (var q in (gate.Town.JobPermissions.GetValueOrDefault(role.Job)??gate.Town.Permission).CompletedQuests) flags[q]=1;
        using (var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open(); using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=70 WHERE id=$id; UPDATE character_world_state SET document=$s WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);
            cmd.Parameters.AddWithValue("$s",JsonSerializer.Serialize(state with { Village=gate.Town.Id,Area=gate.Town.GateArea,Money=100000,
                ClearedQuests=flags, Despair=state.Despair with { LastFloor=testFloor-1 } }));
            cmd.ExecuteNonQuery();
        }
        int Owned(WorldState s)=>s.Items.Where(i=>i.ItemId==rewardId).Sum(i=>i.Count);
        int before=Owned(Reload());
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log=new StringWriter();
        await using var host=new ServerHost(resources.Archive,directory,log,clock);
        var channel=resources.Channels.First(c=>c.ChannelId==11);
        byte[] selectFloor=[(byte)(resources.Tower.BaseDungeon&255),(byte)(resources.Tower.BaseDungeon>>8),0,0,0];
        ushort SelectedUid(NativeNetworkRecoverySelfTest.Client client)
        {
            ushort uid=BinaryPrimitives.ReadUInt16LittleEndian(client.Seen.Single(p=>p.Class==1 && p.Id==4).Body.AsSpan(9));
            // Existing users are sent before the selected character's own minimum record.
            var own=client.Seen.First(p=>p.Class==0 && p.Id==2 && p.Body[0]==0 &&
                p.Body.AsSpan(9).StartsWith(role.Name));
            var party=client.Seen.Last(p=>p.Class==0 && p.Id==2 && p.Body[0]==1);
            if(BitConverter.ToUInt16(own.Body,3)!=uid || BitConverter.ToUInt16(party.Body,3)!=uid)
                throw new InvalidDataException($"Tower UID differs between selection {uid}, town and dungeon");
            return uid;
        }
        async Task ToGate(NativeNetworkRecoverySelfTest.Client client,string? login=null)
        {
            await client.Login(login ?? account.Login);await client.Select();
            byte[] area=NativeTownDirectionWireSelfTest.Area((byte)gate.Area.Id,5);
            area[0]=(byte)gate.Town.Id;
            await client.Send(36,area);await client.Send(439,[]);await client.ReadUntil(1,439);
            await client.Send(15,[]);await client.ReadUntil(0,27);
        }
        if (!namedFloor)
        {
            byte[] selectSao=[..BitConverter.GetBytes((ushort)3600),0,0,0];
            if(DungeonRewardPackets.ReadSelect([2,1])!=new NativeCardSelectRequest(1,1))
                throw new InvalidDataException("SAO keyboard lower card");
            using var report=new PacketWriter();
            report.Byte(0);report.U16(37);report.Byte(1);report.U16(1);report.U32(0);report.Byte(95);
            report.Byte(95);report.I32(1);report.I32(0);report.Zeros(20);report.Byte(0);
            async Task<NativeStoredDungeonRound> Score(NativeNetworkRecoverySelfTest.Client client,LocalCharacter player)
            {
                await client.Send(46,report.ToArray());await client.Send(439,[]);await client.ReadUntil(1,439);
                var preview=client.Seen.SingleOrDefault(p=>p.Class==0 && p.Id==35);
                if(preview==null || client.Seen.Any(p=>p.Class==0 && p.Id is 347 or 673) ||
                    !client.Seen.Any(p=>p.Class==0 && p.Id==31) || client.Seen.Count(p=>p.Class==0 && p.Id==34)!=1)
                    throw new InvalidDataException("SAO requires 31, 34 and 35. "+log.ToString().Split('\n').LastOrDefault(s=>s.Contains("DUNGEON_RESULT")));
                var pending=store.PendingDungeonRounds(player.AccountId,player.Id).Single();
                var round=store.LoadDungeonRound(pending.RunId,resources.Archive);
                var awards=round.Document.Members[0]!;
                int start=86+preview.Body[85]*15;
                if(preview.Body[start]!=2 || BitConverter.ToInt32(preview.Body,start+9)!=10086505 ||
                    awards.Normal.Item is not {ItemId:10086505,Count:>=1 and <=5} ||
                    BitConverter.ToInt32(preview.Body,start+13)!=awards.Normal.Item.Count ||
                    BitConverter.ToInt32(preview.Body,start+24)!=awards.PaidCost || awards.PaidCost<=0 ||
                    awards.Paid.Item is not {ItemId:10086505,Count:>=2 and <=7} ||
                    round.Document.Cards.StageDeadlineMilliseconds!=clock.Now.ToUnixTimeMilliseconds()+2000)
                    throw new InvalidDataException($"SAO card preview or price {awards.PaidCost}");
                return round;
            }
            await using(var noTicket=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
            {
                await ToGate(noTicket); int start=noTicket.Seen.Count;
                await noTicket.Send(16,selectSao);
                var denied=await noTicket.ReadUntil(1,16);
                if(denied.Body[0]!=0 || denied.Body[1]!=17)
                    throw new InvalidDataException($"SAO missing ticket expected 17 got {Convert.ToHexString(denied.Body)}");
                await noTicket.Send(439,[]);await noTicket.ReadUntil(1,439);
                var notices=noTicket.Seen.Skip(start).Where(p=>p.Class==0 && p.Id==12).ToArray();
                if(denied.Body[2]!=0 || notices.Length!=1 || notices[0].Body.AsSpan().IndexOf("妮亞的庇護"u8)<0 ||
                    noTicket.Seen.Skip(start).Any(p=>p.Class==0 && p.Id is 28 or 29) || Reload().Aincrad.Entries!=0)
                    throw new InvalidDataException("SAO missing ticket notice, seat 0 or rejected admission state");
            }
            var pass=NativeItemCatalog.For(resources.Archive).Get(10086504);
            var seeded=store.PickupMonsterStackable(account.Id,role.Id,template,resources.Archive,
                NativeItemFactory.Standalone.CreateDefault(pass,2,0));
            if(seeded.Error!=0) throw new InvalidDataException($"SAO ticket grant {seeded.Error}");
            var peerAccount=store.Login("sao-peer",20,1);
            if(store.Create(peerAccount,"OtherHero"u8.ToArray(),template)!=0) throw new InvalidDataException("SAO peer create");
            var peerRole=store.Characters(peerAccount.Id).Single();
            store.SetTutorialFlag(peerAccount.Id,peerRole.Id,31);
            using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
            {
                db.Open();using var seed=db.CreateCommand();
                seed.CommandText="UPDATE characters SET level=70 WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
                seed.Parameters.AddWithValue("$id",peerRole.Id);
                var peerState=store.LoadCharacter(peerAccount.Id,peerRole.Id,template,resources.Archive).State;
                seed.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(peerState with {Village=gate.Town.Id,Area=gate.Town.GateArea,ClearedQuests=flags}));
                seed.ExecuteNonQuery();
            }
            if(store.PickupMonsterStackable(peerAccount.Id,peerRole.Id,template,resources.Archive,
                NativeItemFactory.Standalone.CreateDefault(pass,2,0)).Error!=0) throw new InvalidDataException("SAO peer tickets");
            await using var peer=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await ToGate(peer,peerAccount.Login);await peer.Send(16,selectSao);
            var firstRoom=(await peer.ReadUntil(0,29)).Body;
            await peer.Send(37,new byte[8]);await peer.ReadUntil(0,30);
            await using(var climb=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
            {
                await ToGate(climb); await climb.Send(16,selectSao);
                var room=(await climb.ReadUntil(0,29)).Body;
                if(BitConverter.ToUInt16(room,14)!=27000) throw new InvalidDataException("SAO first map");
                await climb.Send(37,new byte[8]); await climb.ReadUntil(0,30);
                await climb.Send(37,new byte[8]);
                int coins=Reload().Coins;
                await climb.Send(40,[1,0,2,0]);await climb.Send(439,[]);await climb.ReadUntil(1,439);
                var death=climb.Seen.LastOrDefault(p=>p.Class==0 && p.Id==32 && p.Body[2]==0);
                if(death==null) throw new InvalidDataException("SAO death missing");
                if(BinaryPrimitives.ReadUInt16LittleEndian(death.Body)!=SelectedUid(climb))
                    throw new InvalidDataException("SAO death UID differs from selected character");
                var target=death.Body[..2];
                await climb.Send(41,target);
                if(!(await climb.ReadUntil(1,41)).Body.AsSpan().StartsWith(new byte[]{0,17}))
                    throw new InvalidDataException("SAO should require a stone");
                var stone=NativeItemCatalog.For(resources.Archive).Get(10086507);
                var given=store.PickupMonsterStackable(account.Id,role.Id,template,resources.Archive,
                    NativeItemFactory.Standalone.CreateDefault(stone,1,0));
                if(given.Error!=0) throw new InvalidDataException("SAO stone fixture");
                var revive=climb.Encode(41,target);
                await climb.Write(revive);
                if(!(await climb.ReadUntil(1,41)).Body.AsSpan().StartsWith(new byte[]{1,target[0],target[1],1}) ||
                    !climb.Seen.Any(p=>p.Class==0 && p.Id==14 && BitConverter.ToInt16(p.Body,3)==given.DestinationSlot && BitConverter.ToInt32(p.Body,5)==-1))
                    throw new InvalidDataException("SAO revival or stone slot notification");
                await climb.Write(revive);
                if((await climb.ReadUntil(1,41)).Body[0]!=0 || Reload().Items.Any(i=>i.ItemId==stone.Id) || Reload().Coins!=coins)
                    throw new InvalidDataException("SAO revival replay or ordinary coin charged");
                await climb.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(BitConverter.ToUInt16(room,23),suppressDrops:true));
                await climb.ReadUntil(0,38);
                var prepared=await Score(climb,role);
                var awards=prepared.Document.Members[0]!;
                var beforeCards=Reload();
                if(beforeCards.Items.Any(i=>i.ItemId==10086505)) throw new InvalidDataException("SAO preview credited early");
                await climb.Send(69,[]);await climb.ReadUntil(1,69);
                if(store.LoadDungeonRound(prepared.Document.RunId,resources.Archive).Document.Cards.StageDeadlineMilliseconds!=clock.Now.ToUnixTimeMilliseconds()+3000)
                    throw new InvalidDataException("SAO score scroll timer");
                await climb.Send(70,[]);
                if((await climb.ReadUntil(1,70)).Body[0]!=1) throw new InvalidDataException("SAO card rights");
                var choose=climb.Encode(71,[0,0]);
                await climb.Write(choose);await climb.ReadUntil(1,71);await climb.Write(choose);
                var buy=climb.Encode(71,[1,1]);
                await climb.Write(buy);await climb.ReadUntil(1,71);await climb.Write(buy);
                await climb.Send(439,[]);await climb.ReadUntil(1,439);
                var afterCards=Reload();
                if(!climb.Seen.Any(p=>p.Class==0 && p.Id==260 && p.Body[0]==9))
                    throw new InvalidDataException("SAO next floor with a ticket must not report exhausted fatigue");
                if(afterCards.Items.Single(i=>i.ItemId==10086505).Count!=awards.Normal.Item!.Count+awards.Paid.Item!.Count ||
                    afterCards.Money!=beforeCards.Money-awards.PaidCost || !store.LoadDungeonRound(prepared.Document.RunId,resources.Archive).Settled)
                    throw new InvalidDataException("SAO duplicate card charge or incorrect reward");
                if(Reload().Items.SingleOrDefault(i=>i.ItemId==10086514)?.Count!=1)
                    throw new InvalidDataException("SAO advancing party missing first clear reward");
                if(!climb.Seen.Any(p=>p.Class==0 && p.Id==672 && BitConverter.ToInt32(p.Body,4)==1))
                    throw new InvalidDataException("SAO missing floor on entry");
            }
            await peer.Send(439,[]);await peer.ReadUntil(1,439);
            if(!peer.Seen.Any(p=>p.Class==0 && p.Id==672 && BitConverter.ToInt32(p.Body)==0 && BitConverter.ToInt32(p.Body,4)==2))
                throw new InvalidDataException("SAO other party missing advance broadcast");
            await peer.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(BitConverter.ToUInt16(firstRoom,23),suppressDrops:true));
            await peer.ReadUntil(0,38);
            var peerRound=await Score(peer,peerRole);
            foreach(var (seconds,command) in new[]{(2,69),(3,70),(4,71)})
            {
                clock.Now=clock.Now.AddSeconds(seconds);await peer.Send(439,[]);await peer.ReadUntil(1,439);
                await peer.ReadUntil(1,(ushort)command);
            }
            await peer.ReadUntil(0,14);
            var late=store.LoadCharacter(peerAccount.Id,peerRole.Id,template,resources.Archive).State;
            if(late.Items.Any(i=>i.ItemId==10086514) || late.Items.Single(i=>i.ItemId==10086505).Count!=peerRound.Document.Members[0]!.Normal.Item!.Count)
                throw new InvalidDataException("SAO concurrent clear must give normal reward only");
            if(Reload().Despair!=state.Despair || Reload().Items.Single(i=>i.ItemId==pass.Id).Count!=1)
                throw new InvalidDataException("SAO ticket debit or crossed normal tower progress");
            await using var next=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await ToGate(next);
            // The paired server normalizes every configured tower ID to the current shared floor.
            await next.Send(16,[..BitConverter.GetBytes((ushort)resources.Aincrad.Dungeon(resources.Aincrad.Top)),0,0,0]);
            await next.Send(439,[]);await next.ReadUntil(1,439);
            if(next.Seen.Any(p=>p.Class==1 && p.Id==16 && p.Body[0]==0))
                throw new InvalidDataException("SAO selector must resolve non-base IDs to the current shared floor");
            var secondRoom=next.Seen.Single(p=>p.Class==0 && p.Id==29).Body;
            if(BitConverter.ToUInt16(secondRoom,14)!=27001)
                throw new InvalidDataException("SAO resume second floor");
            Console.WriteLine("PASS SAO gate, required ticket, repeated load, first floor clear and second floor after reconnect");
            var persisted=Reload();
            if(persisted.Aincrad is not {LastFloor:1,Entries:1} || persisted.Aincrad.LastEntryRun!=persisted.Aincrad.LastClearRun)
                throw new InvalidDataException("SAO clear was not persisted exactly once");
            long nextDay=persisted.Aincrad.Day+86400;
            var daily=persisted.AtFatigueDay(nextDay,persisted.MaximumFatigue,resources.Quests);
            if(daily.Aincrad!=(persisted.Aincrad with {Day=nextDay,Entries=0}) || resources.Aincrad.Next(daily.Aincrad)!=2)
                throw new InvalidDataException("SAO daily reset must retain cleared floor and reset entry count");
            var exhausted=store.LoadCharacter(account.Id,role.Id,template,resources.Archive);
            exhausted=exhausted with {State=persisted with {Aincrad=persisted.Aincrad with {Entries=3}}};
            if(resources.Aincrad.Admission(exhausted,resources,2,nextDay-86400,false,null)!=245 ||
                resources.Aincrad.Admission(exhausted,resources,2,nextDay,false,null)!=0)
                throw new InvalidDataException("SAO three entries per day and next day unlock");
            for(int floor=1;floor<=resources.Aincrad.Top;floor++)
            {
                var dgn=resources.Dungeons.Get(resources.Aincrad.Dungeon(floor));
                var maze=dgn.Mazes.Single();
                var roomScene=NativeDungeonSceneLoader.Load(resources.Archive,0,dgn,maze,maze.Starts[0],maze.Bosses[0],resources.Maps);
                var run=new TutorialRun(roomScene,1000,monsterDrops:NativeTutorialMonsterDropGenerator.For(resources.Archive));
                if(run.Current.EnemiesRemaining==0 || WorldPackets.TutorialMap(roomScene,run.Current).Length<=17)
                    throw new InvalidDataException($"SAO floor {floor} has no battle");
                if(floor==62 && !NativeMapAiCharacters.For(resources.Archive).Contains(1682) &&
                    run.Current.Monsters.Values.Count(m=>m.Id==1631)!=4)
                    throw new InvalidDataException("SAO missing APC must not remove the four valid actors");
            }
            Console.WriteLine($"PASS SAO configured battle rooms {resources.Aincrad.Top}");
            await next.Send(37,new byte[8]);await next.ReadUntil(0,30);
            await next.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(BitConverter.ToUInt16(secondRoom,23),suppressDrops:true));
            await next.ReadUntil(0,38);
            var interrupted=await Score(next,role);
            await next.DisposeAsync();
            var remaining=Reload();
            clock.Now=clock.Now.AddSeconds(9);
            var recovery=new NativeDungeonRecovery(new LocalStore(database,clock),clock);
            var result=recovery.RecoverDue(account.Id,role.Id);
            var recovered=Reload();
            if(result.Failures.Count!=0 || result.Rounds.Single(r=>r.RunId==interrupted.Document.RunId) is not {Settled:true,Transitions:3} ||
                recovered.Items.Single(i=>i.ItemId==10086505).Count!=remaining.Items.Single(i=>i.ItemId==10086505).Count+
                    interrupted.Document.Members[0]!.Normal.Item!.Count || recovered.Money!=remaining.Money ||
                recovered.Items.Single(i=>i.ItemId==10086514).Count!=2 || recovery.RecoverDue(account.Id,role.Id).Rounds.Count!=0)
                throw new InvalidDataException("SAO disconnected score must settle once without purchasing a paid card");
            Console.WriteLine("PASS SAO paid selection, 2/3/4s timeout, two first clears, disconnect recovery and replay");
        }
        if(!namedFloor)
        {
            await using var denied=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await ToGate(denied);
            int mark=denied.Seen.Count;
            await denied.Send(16,selectFloor);
            await denied.Send(439,[]);await denied.ReadUntil(1,439);
            if(!denied.Seen.Any(p=>p.Class==1 && p.Id==16 && p.Body.AsSpan().StartsWith(new byte[]{0,19})) ||
                denied.Seen.Any(p=>p.Class==0 && p.Id==29) || Reload().Despair.Entries!=0)
                throw new InvalidDataException("TOD first entry without 4473 must be refused");
            var refusal=denied.Seen.Skip(mark).Where(p=>p.Class==0 && p.Id==12 || p.Class==1 && p.Id==16).ToArray();
            if(refusal.Length!=2 || refusal[0].Id!=12 || refusal[1].Id!=16 ||
                !refusal[0].Body.AsSpan().StartsWith(new byte[4]) ||
                refusal[0].Body.AsSpan().IndexOf("絕望之邀請函"u8)<0 || refusal[0].Body.AsSpan().IndexOf("现有 0"u8)<0)
                throw new InvalidDataException("TOD 缺票时应先告知 4473 名称和持有量，再回错误 19");
            var empty=store.LoadCharacter(account.Id,role.Id,template,resources.Archive);
            long day=empty.State.FatigueDayStartUtc!.Value;
            var repeated=empty with {State=empty.State with {Despair=empty.State.Despair with {Day=day,Entries=1,LastClear=day}}};
            if(resources.Tower.Admission(repeated,resources,1,day,false,null,out var missing)!=19 ||
                missing is not {Id:4473,Count:1,Have:0} || resources.Tower.Admission(repeated,resources,1,day,true,null)!=19)
                throw new InvalidDataException("TOD 当日已通关或 GM 也应先提示缺票");
            Console.WriteLine("PASS TOD first refusal: personal ticket count before CMD16 error, no entry or charge");
        }
        var ticket=NativeItemCatalog.For(resources.Archive).Get(4473);
        if(store.PickupMonsterStackable(account.Id,role.Id,template,resources.Archive,
            NativeItemFactory.Standalone.CreateDefault(ticket,2,0)).Error!=0) throw new InvalidDataException("TOD tickets");
        if (namedFloor)
        {
            var modelAccount=store.Login("tower-model",20,1);
            if (store.Create(modelAccount,"TowerModel"u8.ToArray(),resources.Templates[11])!=0)
                throw new InvalidDataException("动态 APC 夹具建角失败。");
            var model=store.Characters(modelAccount.Id).Single();
            var modelState=store.LoadCharacter(model.AccountId,model.Id,resources.Templates[model.Job],resources.Archive).State;
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString());
            db.Open();
            using var assign=db.CreateCommand();
            assign.CommandText="INSERT INTO charac_tower_despair_apc(charac_no) VALUES(0),(0),($id)";
            assign.Parameters.AddWithValue("$id",model.Id); assign.ExecuteNonQuery();
            await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await ToGate(client);
            await client.Send(16,selectFloor);
            if (!(await client.ReadUntil(1,16)).Body.AsSpan().StartsWith(new byte[]{0,19}) ||
                store.ReadTowerApc(resources.Tower,20,clock.Now.ToUnixTimeSeconds())?.Name.SequenceEqual(model.Name)!=true)
                throw new InvalidDataException("名单空位导致后续动态楼层错配。");
            assign.CommandText="UPDATE charac_tower_despair_apc SET charac_no=$id WHERE rowid=2";
            assign.ExecuteNonQuery();
            await client.Send(16,selectFloor);
            var zero=new PacketReader((await client.ReadUntil(0,346)).Body);
            if(zero.Byte()!=0 || zero.Dstr(30).Length!=0) throw new InvalidDataException("第零层清除记录错误。");
            var apc=new PacketReader((await client.ReadUntil(0,346)).Body);
            if (apc.Byte()!=10 || !apc.Dstr(30).SequenceEqual(model.Name) || apc.Byte()!=model.Level ||
                apc.Byte()!=model.Job || apc.Byte()!=model.GrowType || !apc.Dstr(30).SequenceEqual(modelState.GuildName) || apc.I32()!=0)
                throw new InvalidDataException("动态层资料不是配置位置上的角色。");
            for (int slot=0;slot<23;slot++)
            {
                int item=apc.I32();
                if (slot==11 && item!=modelState.Items.Single(i=>i.Location=="equipment" && i.Slot==11).ItemId)
                    throw new InvalidDataException("动态 APC 武器错位。");
            }
            var desc=(await client.ReadUntil(0,28)).Body;
            if (BinaryPrimitives.ReadUInt16LittleEndian(desc.AsSpan(10))!=10) throw new InvalidDataException("动态层号错误。");
            var room=(await client.ReadUntil(0,29)).Body;
            assign.CommandText="UPDATE charac_tower_despair_apc SET charac_no=0 WHERE rowid=2";
            assign.ExecuteNonQuery();
            await client.Send(37,new byte[8]); await client.ReadUntil(0,30);
            ushort boss=BinaryPrimitives.ReadUInt16LittleEndian(room.AsSpan(23));
            await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(boss,suppressDrops:true)); await client.ReadUntil(0,38);
            clock.Now=clock.Now.AddSeconds(3);
            await client.Send(439,[]);
            var receipt=new PacketReader((await client.ReadUntil(0,347)).Body);
            receipt.I32();
            if(receipt.U16()!=10 || receipt.Byte()!=10) throw new InvalidDataException("动态层结算头错误。");
            for(int i=0;i<9;i++)
                if(receipt.I32()!=rewardId || receipt.I32()!=1) throw new InvalidDataException("动态层九次奖励错误。");
            var cleared=Reload();
            if(receipt.I32()!=1252 || receipt.I32()!=1 || Owned(cleared)!=before+9 || cleared.Despair.LastFloor!=10 ||
                cleared.Items.Where(i=>i.ItemId==1252).Sum(i=>i.Count)!=state.Items.Where(i=>i.ItemId==1252).Sum(i=>i.Count)+1)
                throw new InvalidDataException("动态层阶段奖励未到账。");
            Console.WriteLine("PASS dynamic tower roster hole, selected profile packet, pinned admission, nine drops and period reward");
            return;
        }
        await using(var retry=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            await ToGate(retry);await retry.Send(16,selectFloor);await retry.ReadUntil(0,29);
            var initial=Reload();
            int mark=retry.Seen.Count;
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
            db.Open();using var fault=db.CreateCommand();
            fault.CommandText="""
                CREATE TRIGGER reject_tower_debit BEFORE UPDATE OF document ON character_world_state
                WHEN json_extract(NEW.document,'$.Despair.Entries')>json_extract(OLD.document,'$.Despair.Entries')
                BEGIN SELECT RAISE(ABORT,'isolated tower debit'); END
                """;
            fault.ExecuteNonQuery();
            try
            {
                await retry.Send(37,new byte[8]);await retry.Send(439,[]);await retry.ReadUntil(1,439);
            }
            finally { fault.CommandText="DROP TRIGGER reject_tower_debit";fault.ExecuteNonQuery(); }
            var rejected=retry.Seen.Skip(mark).ToArray();
            var after=Reload();
            if(!rejected.Any(p=>p.Class==0 && p.Id==24) || rejected.Any(p=>p.Class==0 && p.Id is 30 or 33 ||
                p.Class==1 && p.Id==37 && p.Body[0]==1) || after.Despair!=initial.Despair ||
                after.Items.Single(i=>i.ItemId==4473)!=initial.Items.Single(i=>i.ItemId==4473))
                throw new InvalidDataException("绝望塔首房扣票异常后应完整回滚并回城");
            await retry.Send(15,[]);await retry.ReadUntil(0,27);
            await retry.Send(16,selectFloor);await retry.ReadUntil(0,29);
            await retry.Send(42,[]);await retry.ReadUntil(0,24);
            if(Reload().Despair!=initial.Despair) throw new InvalidDataException("重新选层未完成加载却计入次数");
            Console.WriteLine("PASS TOD: failed first-room debit rolls back, returns to town and permits re-entry on the same connection");
        }
        await using(var first=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            await ToGate(first);await first.Send(16,selectFloor);
            var desc=(await first.ReadUntil(0,28)).Body;
            if (BinaryPrimitives.ReadUInt16LittleEndian(desc.AsSpan(10))!=1 || Reload().Despair.Entries!=0)
                throw new InvalidDataException("选层或入场计次时机有误。");
            var room=(await first.ReadUntil(0,29)).Body;
            await first.Send(37,new byte[8]);await first.ReadUntil(0,30);
            await first.Send(37,new byte[8]);await first.Send(439,[]);await first.ReadUntil(1,439);
            if (Reload().Despair.Entries!=1 || Reload().Items.Single(i=>i.ItemId==4473).Count!=1)
                throw new InvalidDataException("首次进塔计次或扣票错误。");
            ushort boss=BinaryPrimitives.ReadUInt16LittleEndian(room.AsSpan(23));
            await first.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(boss,suppressDrops:true));
            await first.ReadUntil(0,38);
            // Disconnect as soon as the client can observe the death, without waiting for the result screen.
        }
        await using var again=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await ToGate(again);
        var saved=Reload();
        if(saved.Despair.LastFloor!=1 || saved.Despair.LastClearRun==Guid.Empty ||
            saved.Despair.LastClearRun!=saved.Despair.LastEntryRun || Owned(saved)!=before+5)
            throw new InvalidDataException("结算前断线丢失楼层或奖励。");
        await again.Send(16,selectFloor);
        if(!(await again.ReadUntil(1,16)).Body.AsSpan().StartsWith(new byte[]{0,245}) || Owned(Reload())!=before+5)
            throw new InvalidDataException("重登后重复奖励或同日重入。");
        await again.DisposeAsync();
        clock.Now=clock.Now.AddDays(1);
        await using var tomorrow=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await ToGate(tomorrow);
        var rollover=Reload().Despair;
        int refill=NativeDailyItemRules.For(resources.Archive).ActiveRefills(clock.Now.ToUnixTimeSeconds()).Single(i=>i.Id==4473).Count;
        if(Reload().Items.Single(i=>i.ItemId==4473).Count!=refill)
            throw new InvalidDataException("TOD next-day refill did not match the active PVF");
        if (rollover.Entries!=0 || rollover.LastFloor!=1 || rollover.WeeklyEntries!=saved.Despair.WeeklyEntries ||
            rollover.LastClearRun!=saved.Despair.LastClearRun || rollover.LastClear!=saved.Despair.LastClear)
            throw new InvalidDataException("跨日后未独立重置每日进塔次数。");
        await tomorrow.Send(16,selectFloor);
        var nextFloor=(await tomorrow.ReadUntil(0,28)).Body;
        if (BinaryPrimitives.ReadUInt16LittleEndian(nextFloor)!=resources.Tower.Dungeon(2) ||
            BinaryPrimitives.ReadUInt16LittleEndian(nextFloor.AsSpan(10))!=2)
            throw new InvalidDataException("次日选图未从同一入口进入 PVF 第二层。");
        await tomorrow.ReadUntil(0,29);
        await tomorrow.Send(37,new byte[8]); await tomorrow.ReadUntil(0,30);
        var entered=Reload().Despair;
        if (entered.Entries!=1 || entered.WeeklyEntries!=rollover.WeeklyEntries+1 || entered.LastFloor!=1 ||
            Owned(Reload())!=before+5)
            throw new InvalidDataException("第二层首次加载计次或已有奖励异常。");
        if(Reload().Items.Single(i=>i.ItemId==4473).Count!=refill-resources.Dungeons.Get(resources.Tower.Dungeon(2)).RequiredItem!.Value.Count)
            throw new InvalidDataException("TOD second day debit");
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString()))
        {
            db.Open();using var grant=db.CreateCommand();
            grant.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
            grant.Parameters.AddWithValue("$state",JsonSerializer.Serialize(Reload().CreditPaidCoins(4)));
            grant.Parameters.AddWithValue("$id",role.Id);grant.ExecuteNonQuery();
        }
        int towerCoins=Reload().Coins;
        await NativeRevivalPotionSelfTest.GrantAndUse(tomorrow,store,role,template,resources.Archive,2600020,19);
        Console.WriteLine("PASS TOD: restricted blessing remains in inventory, normal revival window follows");
        ushort selectedUid=SelectedUid(tomorrow);
        var floorRule=resources.Dungeons.Get(resources.Tower.Dungeon(2));
        if(floorRule.CoinLimit!=3) throw new InvalidDataException("TOD floor 2 coin limit");
        for(int n=0;n<=floorRule.CoinLimit;n++)
        {
            int mark=tomorrow.Seen.Count;
            await tomorrow.Send(40,[1,0,2,0]);var dead=(await tomorrow.ReadUntil(0,32)).Body;
            await tomorrow.Send(439,[]);await tomorrow.ReadUntil(1,439);
            if(dead[2]!=0 || Reload().Despair!=entered) throw new InvalidDataException("TOD death state");
            if(BinaryPrimitives.ReadUInt16LittleEndian(dead)!=selectedUid)
                throw new InvalidDataException($"TOD death expected UID {selectedUid}, got {BitConverter.ToUInt16(dead)}");
            if(n<floorRule.CoinLimit) clock.Now=clock.Now.AddMilliseconds(9999);
            var revive=tomorrow.Encode(41,dead[..2]);await tomorrow.Write(revive);
            var response=(await tomorrow.ReadUntil(1,41)).Body;
            if(n==floorRule.CoinLimit)
            {
                if(response[0]!=0 || response[1]!=22 || Reload().Coins!=towerCoins-n)
                    throw new InvalidDataException("TOD coin limit failed");
            }
            else
            {
                if(!response.AsSpan().StartsWith(new byte[]{1,dead[0],dead[1],0}) || Reload().Coins!=towerCoins-n-1 ||
                    tomorrow.Seen.Last(p=>p.Class==0 && p.Id==32).Body[2]!=1)
                    throw new InvalidDataException($"TOD paid revival {n+1}");
                if(tomorrow.Seen.Skip(mark).Count(p=>p.Class==0 && p.Id==32 &&
                    BinaryPrimitives.ReadUInt16LittleEndian(p.Body)==selectedUid && p.Body[2]==1)!=1)
                    throw new InvalidDataException($"TOD revival {n+1} missing or repeated for UID {selectedUid}");
                await tomorrow.Write(revive);
                if((await tomorrow.ReadUntil(1,41)).Body[0]!=0 || Reload().Coins!=towerCoins-n-1)
                    throw new InvalidDataException("TOD duplicate revival charged again");
            }
            string message=n==floorRule.CoinLimit ? "复活次数已用尽" : $"剩余复活次数 {floorRule.CoinLimit-n}";
            if(!tomorrow.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==12 &&
                p.Body.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(message))>=0))
                throw new InvalidDataException($"TOD missing death notice: {message}");
        }
        clock.Now=clock.Now.AddSeconds(10);await tomorrow.Send(439,[]);await tomorrow.ReadUntil(0,23);
        if(Reload().Despair!=entered || Owned(Reload())!=before+5) throw new InvalidDataException("TOD defeat credited rewards");
        Console.WriteLine("PASS TOD admission, repeat loading, next day debit, death timeout, first floor paid once");
    }
}
