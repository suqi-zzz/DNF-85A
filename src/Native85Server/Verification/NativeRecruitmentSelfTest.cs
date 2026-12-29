using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeRecruitmentSelfTest
{
    internal static Dictionary<(int X,int Y),(int X,int Y)> RouteToBoss(NativeDungeonMaze maze,(int X,int Y) boss)
    {
        var towardBoss = new Dictionary<(int X,int Y),(int X,int Y)> { [boss] = boss };
        var frontier = new Queue<(int X,int Y)>();
        frontier.Enqueue(boss);
        while (frontier.TryDequeue(out var cell))
            foreach (var (dx,dy,exit,enter) in new[]{(1,0,1,4),(-1,0,4,1),(0,1,8,2),(0,-1,2,8)})
            {
                var next = (cell.X + dx, cell.Y + dy);
                if ((maze.Grids[cell] & exit) != 0 && (maze.Grids.GetValueOrDefault(next) & enter) != 0
                    && towardBoss.TryAdd(next, cell)) frontier.Enqueue(next);
            }
        return towardBoss;
    }
    internal static async Task Run(NativePvfArchive archive, string directory, bool dungeonTest = false, bool chatTest = false,
        bool quickPartyTest = false, bool seatTest = false, bool playerDropTest = false, bool routingTest = false, bool linkTest = false, bool teleportTest = false,
        bool revivalTest=false)
    {
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var templates = CharacterTemplates.Load(archive);
        var channel = ChannelCatalog.Enabled(archive).Single(ch => ch.ChannelId == 11);
        const ushort quickDungeon = 36;
        var quickGate = quickPartyTest
            ? (from town in NativeTownCatalog.For(archive).Towns.Values from area in town.Areas.Values
               where NativeWorldMapCatalog.For(archive).AtArea(NativeTownCatalog.For(archive), town.Id, area.Id)?.HasDungeon(quickDungeon) == true
               select (Town: town.Id, Area: area.Id)).First() : default;
        var leader = store.Login("party-leader", 20, 1);
        var observer = store.Login("party-observer", 20, 0);
        Check(store.Create(leader, "Leader"u8.ToArray(), templates[0]) == 0);
        Check(store.Create(observer, "Observer"u8.ToArray(), templates[11]) == 0);
        if (chatTest)
        {
            using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = Path.Combine(directory, "native85.db") }.ToString());
            db.Open();
            using var word = db.CreateCommand();
            word.CommandText = "INSERT INTO slang_list(slang) VALUES('abc')";
            word.ExecuteNonQuery();
        }
        if (dungeonTest || chatTest || quickPartyTest || playerDropTest || routingTest || teleportTest || revivalTest)
        {
            var players=new List<LocalAccount>{leader,observer};
            if(teleportTest)
            {
                var solo=store.Login("solo-aura",20,0);
                Check(store.Create(solo,"SoloAura"u8.ToArray(),templates[0])==0);
                players.Add(solo);
            }
            foreach (var account in players)
            {
                var role = store.Characters(account.Id).Single();
                store.LoadCharacter(account.Id, role.Id, templates[role.Job], archive);
                store.SetTutorialFlag(account.Id, role.Id, 31);
                var leveled = store.TutorialLevelUp(account.Id, role.Id, templates[role.Job], archive,
                    NativeTutorial.LevelUpMapIdFor(role.Job));
                var town = NativeTownCatalog.For(archive).Towns[quickPartyTest ? quickGate.Town : 1];
                var permission = town.JobPermissions.GetValueOrDefault(role.Job) ?? town.Permission;
                var quests = leveled.State.ClearedQuests.ToArray();
                foreach (int quest in permission.CompletedQuests) quests[quest] = 1;
                if (quickPartyTest)
                    foreach (int quest in NativeWorldMapCatalog.For(archive).AtArea(NativeTownCatalog.For(archive), quickGate.Town, quickGate.Area)!.HellQuests)
                        quests[quest] = 1;
                using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    { DataSource = Path.Combine(directory, "native85.db") }.ToString());
                db.Open();
                using var setup = db.CreateCommand();
                setup.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
                if (quickPartyTest)
                    setup.CommandText += "; UPDATE characters SET level=60 WHERE id=$id";
                if(teleportTest && account.Id!=observer.Id)
                {
                    var aura=new WorldItem("equipment",9,42700,1,0) { AdditionalInfo=110,Avatar=new(0,new byte[30],0,false) };
                    leveled=leveled with {State=leveled.State with {Items=[..leveled.State.Items,aura]}};
                }
                setup.Parameters.AddWithValue("$state", System.Text.Json.JsonSerializer.Serialize(
                    leveled.State with { Village = town.Id, Area = quickPartyTest ? quickGate.Area : town.GateArea, ClearedQuests = quests,
                        Coins=revivalTest ? (account.Id==leader.Id ? 3 : 0) : leveled.State.Coins }));
                setup.Parameters.AddWithValue("$id", role.Id);
                Check(setup.ExecuteNonQuery() == (quickPartyTest ? 2 : 1));
            }
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        const string parameters = "etc/serverparameter.etc";
        string chatPvf = Path.Combine(directory, "chat.pvf");
        if (chatTest)
            NativePvfFixture.Write(archive, chatPvf, new Dictionary<string, byte[]> {
                [parameters] = NativePvfFixture.ChangeAfter(archive, parameters, "[max clean chatting count]", 1, 10)
            });
        const string pcWorld="etc/worlddroppcroom.etc";
        byte[] CouponWorld()
        {
            Check(store.GmSetEvent(22,true,0,0));
            var table=archive.Tokens(pcWorld);
            var weights=archive.Read(pcWorld);
            for(int i=0;i<table.Count-1;i++)
                if(table[i].Type==2 && table[i].Integer==7455)
                    NativePvfFixture.ChangeToken(archive,pcWorld,table[i+1],100001,weights);
            return weights;
        }
        if (dungeonTest || routingTest)
        {
            string dgn = NativeDungeonCatalog.For(archive).Get(1).Resource;
            var files = new Dictionary<string, byte[]>();
            uint tag = NativePvfFixture.EnsureString(archive, files, "[dungeon drop]");
            files[dgn] = NativePvfFixture.AppendIntegerSection(archive.Read(dgn), tag, 3055, 10001);
            if (dungeonTest)
            {
                const string gaugeFile="etc/hellparty.etc";
                files[parameters]=NativePvfFixture.ChangeAfter(archive,parameters,"[pc room party exp bonus rate]",1,1);
                using var benefits=new NativePvfResources(archive.Path,1);
                foreach(var member in new[]{leader,observer})
                    store.GmPcRoomDay(store.Characters(member.Id).Single(),benefits);
                Check(store.GmSetEvent(8,true,150,0));
                files[pcWorld]=CouponWorld();
                files[gaugeFile]=NativePvfFixture.ChangeAfter(archive,gaugeFile,"[base rising value]",1,20);
            }
            if (routingTest)
            {
                string item = NativeItemCatalog.For(archive).Get(3055).Resource;
                files[item] = NativePvfFixture.AppendIntegerSection(archive.Read(item),NativePvfFixture.EnsureString(archive,files,"[routing priority]"));
            }
            NativePvfFixture.Write(archive, chatPvf, files);
        }
        if (quickPartyTest)
        {
            using var benefits=new NativePvfResources(archive.Path,1);
            store.GmPcRoomDay(store.Characters(leader.Id).Single(),benefits);
            const string quick = "etc/quickparty.etc", hell = "etc/hellparty.etc";
            var baseRules = new NativeQuickPartyRules(archive);
            Check(baseRules.RandomHellWeights(quickDungeon, 2, 60) == (20, 80));
            Check(baseRules.RandomHellWeights(quickDungeon, 2, 59) == null);
            Check(baseRules.ResultCardGold(100, 1) == 100 && baseRules.ResultCardGold(100, 2) == 110
                && baseRules.ResultCardGold(100, 3) == 114 && baseRules.ResultCardGold(100, 4) == 120);
            byte[] quickData = NativePvfFixture.ChangeAfter(archive, quick, "[hell ratio]", 5, 0);
            NativePvfFixture.ChangeAfter(archive, quick, "[hell ratio]", 6, 100, quickData);
            NativePvfFixture.ChangeAfter(archive, quick, "[increase gold card]", 2, 125, quickData);
            byte[] hellData = NativePvfFixture.SetIntegerTags(archive, hell,
                new Dictionary<string, int> { ["[base value]"] = 100, ["[guide line value]"] = 0 });
            NativePvfFixture.Write(archive, chatPvf, new Dictionary<string, byte[]> { [quick] = quickData, [hell] = hellData, [pcWorld]=CouponWorld() });
        }
        using var chatArchive = chatTest || dungeonTest || routingTest || quickPartyTest ? new NativePvfArchive(chatPvf) : null;
        if (quickPartyTest)
        {
            var changed = new NativeQuickPartyRules(chatArchive!);
            Check(changed.RandomHellWeights(quickDungeon, 2, 60) == (100, 0) && changed.ResultCardGold(100, 2) == 225);
        }
        var routeClock = new RoutingClock();
        int generatedRuns=0;
        NativeTutorialMonsterDropGenerator TestDrops(NativePvfArchive a)
        {
            Interlocked.Increment(ref generatedRuns);
            return NativeTutorialMonsterDropGenerator.CreateForTest(a,22);
        }
        await using var host = new ServerHost(chatArchive ?? archive, directory, log, routingTest || revivalTest || quickPartyTest ? routeClock : null,
            tutorialDropGenerator:quickPartyTest ? TestDrops : null);
        // ServerHost owns its snapshots after construction. Release the fixture's source handle before replacement.
        chatArchive?.Dispose();
        if (quickPartyTest)
        {
            await CheckQuickParty(host, channel, store, archive, leader, observer, quickDungeon, quickGate, routeClock,timeout.Token);
            routeClock.Elapsed.Start(); // Four-player card settlement uses real elapsed time after the exact defeat deadline test.
            await CheckFullPartySettlement(host, channel, store, chatPvf, directory, timeout.Token);
            if(generatedRuns!=3) throw new InvalidDataException($"双人匹配、重入和四人匹配应创建 3 次掉落生成器，实际 {generatedRuns}");
            return;
        }
        await using var first = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
        await first.Login(leader.Login); await first.Select();
        var empty = new PacketReader((await first.ReadUntil(0, 9)).Body);
        Check(empty.U16() == 0);
        using var settings = new PacketWriter(); settings.Byte(0); settings.Dstr("Lorien"u8.ToArray());
        settings.Byte(4); settings.U16(1); settings.Byte(0);
        await first.Send(12, settings.ToArray());
        var created = new PacketReader((await first.ReadUntil(0, 9)).Body);
        Check(created.U16() == 1); ushort party = created.U16();
        Check(created.Byte() == 0 && created.Byte() == 0 && created.Dstr(31).SequenceEqual("Lorien"u8.ToArray()));
        await using var second = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
        await second.Login(observer.Login); await second.Select();
        var listed = new PacketReader((await second.ReadUntil(0, 9)).Body);
        Check(listed.U16() == 1 && listed.U16() == party && listed.Byte() == 0);
        await first.Send(12, [1, 2, 1, 0, 0]);
        var update = new PacketReader((await second.ReadUntil(0, 9)).Body);
        Check(update.U16() == 1 && update.U16() == party && update.Byte() == 1 && update.Byte() == 1);
        await first.Send(13, []);
        var gone = new PacketReader((await second.ReadUntil(0, 9)).Body);
        Check(gone.U16() == 1 && gone.U16() == party && gone.Byte() == 3);
        await first.Send(13, []);
        Check((await first.ReadUntil(1, 13)).Body.AsSpan().StartsWith(new byte[] {0,18}));
        await first.Send(12, settings.ToArray()); await second.ReadUntil(0, 9);
        ushort Uid(NativeNetworkRecoverySelfTest.Client client) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(
            client.Seen.First(p => p.Class == 0 && p.Id == 2 && p.Body[0] == 0 && p.Body[1] == 1).Body.AsSpan(3));
        // The last own USERINFO before the area's entry belongs to this selected character.
        ushort observerUid = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(
            second.Seen.First(p => p.Class == 0 && p.Id == 2 && p.Body[0] == 1).Body.AsSpan(3));
        ushort leaderUid = Uid(first);
        using var network = new PacketWriter(); network.Byte(1); network.U32(0x7f000001); network.U32(0x7f000001);
        network.U16(9100); network.I32(1400); network.Dstr([]);
        foreach (var participant in new[] {first, second})
        {
            await participant.Send(2, network.ToArray()); await participant.ReadUntil(1, 2);
        }
        using var options = new PacketWriter(); options.I32(NativeGameOptionPackets.PayloadBytes);
        for (int option = 0; option < NativeGameOptionPackets.Count; option++) options.U16(0);
        await second.Send(197, options.ToArray());
        await second.Send(2, network.ToArray()); await second.ReadUntil(1, 2);
        using var invite = new PacketWriter(); invite.U16(observerUid); invite.Byte(0); invite.I32(9); invite.U16(7);
        await first.Send(10, invite.ToArray());
        var invitation = new PacketReader((await second.ReadUntil(0, 7)).Body);
        Check(invitation.U16() == leaderUid && invitation.Byte() == 0 && invitation.I32() == 9);
        using var accept = new PacketWriter(); accept.U16(leaderUid); accept.Byte(0); accept.I32(9);
        await second.Send(11, accept.ToArray());
        Check((await first.ReadUntil(0, 153)).Body[0] == 2);
        var response = new PacketReader((await first.ReadUntil(0, 8)).Body);
        Check(response.U16() == observerUid && response.Byte() == 0 && response.I32() == leaderUid);
        Check((await second.ReadUntil(0, 11)).Body[0] == 2);
        var joined = new PacketReader((await second.ReadUntil(0, 9)).Body);
        Check(joined.U16() == 1 && joined.U16() != party && joined.Byte() == 2 && joined.U16() == leaderUid
            && joined.Byte() == leader.Sex && joined.U16() == observerUid && joined.Byte() == observer.Sex);
        await second.Send(12, settings.ToArray());
        Check((await second.ReadUntil(1, 12)).Body.AsSpan().StartsWith(new byte[] {0,8}));
        if (playerDropTest || routingTest || revivalTest)
        {
            foreach (var peer in new[] { first, second })
            {
                await peer.Send(36, NativeTownDirectionWireSelfTest.Area(2, 5));
                await Barrier(peer);
            }
            await first.Send(15, []);
            await first.ReadUntil(0, 27);
            await first.Send(16, [1,0,0,0,0]);
            var start = await first.ReadUntil(0, 29); await second.ReadUntil(0, 29);
            await first.Send(37, new byte[8]); await second.Send(37, new byte[8]);
            await first.ReadUntil(0, 30); await second.ReadUntil(0, 30);
            if(revivalTest)
            {
                async Task Die(NativeNetworkRecoverySelfTest.Client who,ushort target)
                {
                    await who.Send(40,new byte[4]);
                    foreach(var viewer in new[]{first,second})
                        Check((await viewer.ReadUntil(0,32)).Body.AsSpan().StartsWith(new byte[]{(byte)target,(byte)(target>>8),0}));
                }
                var targetRole=store.Characters(observer.Id).Single();
                var leaderRole=store.Characters(leader.Id).Single();
                byte[] Doll(LocalAccount acc,LocalCharacter role,int id)
                {
                    var supply=store.PickupMonsterStackable(acc.Id,role.Id,templates[role.Job],archive,
                        NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(id),2,0));
                    Check(supply.Error==0);
                    using var body=new PacketWriter();body.U16((ushort)supply.DestinationSlot);body.Byte(0);body.I32(1);body.I32(id);body.I32(0);
                    return body.ToArray();
                }
                var leaderDoll=Doll(leader,leaderRole,2600029);
                var memberDoll=Doll(observer,targetRole,2600030);
                await second.Send(44,memberDoll);
                Check((await second.ReadUntil(1,44)).Body[0]==1);
                await first.Send(44,leaderDoll);
                Check((await first.ReadUntil(1,44)).Body.AsSpan().StartsWith(new byte[]{0,7}));
                var potion=NativeItemCatalog.For(archive).Get(2600020);
                var granted=store.PickupMonsterStackable(observer.Id,targetRole.Id,templates[targetRole.Job],archive,
                    NativeItemFactory.Standalone.CreateDefault(potion,1,0));
                Check(granted.Error==0);
                using var use=new PacketWriter();use.U16((ushort)granted.DestinationSlot);use.Byte(0);use.I32(1);use.I32(potion.Id);use.I32(0);
                await second.Send(44,use.ToArray());Check((await second.ReadUntil(1,44)).Body[0]==1);
                await Die(second,observerUid);
                foreach(var viewer in new[]{first,second})
                    Check((await viewer.ReadUntil(0,32)).Body.AsSpan().StartsWith(new byte[]{(byte)observerUid,(byte)(observerUid>>8),2}));
                await Task.WhenAll(first.Send(44,leaderDoll),second.Send(44,memberDoll));
                var outcomes=await Task.WhenAll(first.ReadUntil(1,44),second.ReadUntil(1,44));
                Check(outcomes.Count(p=>p.Body[0]==1)==1 && outcomes.Count(p=>p.Body.AsSpan().StartsWith(new byte[]{0,7}))==1);
                int Left(LocalAccount acc,LocalCharacter role,int id)=>store.LoadCharacter(acc.Id,role.Id,templates[role.Job],archive)
                    .State.Items.Where(i=>i.ItemId==id).Sum(i=>i.Count);
                Check(Left(leader,leaderRole,2600029)==2-outcomes[0].Body[0] &&
                    Left(observer,targetRole,2600030)==1-outcomes[1].Body[0]);
                Console.WriteLine("PASS APC doll party cooldown: another member blocked, owner's death releases, simultaneous requests consume one item");
                await Die(second,observerUid);
                await second.Send(41,BitConverter.GetBytes(observerUid)); Check((await second.ReadUntil(1,41)).Body[1]==17);
                var charge=first.Encode(41,BitConverter.GetBytes(observerUid));
                using var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    {DataSource=Path.Combine(directory,"native85.db")}.ToString());
                db.Open();using var cmd=db.CreateCommand();
                cmd.CommandText="CREATE TRIGGER fail_revive BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'fixture'); END";
                cmd.ExecuteNonQuery();await first.Write(charge); Check((await first.ReadUntil(1,41)).Body[1]==17);
                cmd.CommandText="DROP TRIGGER fail_revive";cmd.ExecuteNonQuery();
                await first.Write(charge);Check((await first.ReadUntil(1,41)).Body.AsSpan().StartsWith(new byte[]{1,(byte)observerUid,(byte)(observerUid>>8),0}));
                await first.ReadUntil(0,32);await second.ReadUntil(0,32);
                await first.Write(charge);Check((await first.ReadUntil(1,41)).Body[1]==18);
                var payer=store.Characters(leader.Id).Single();
                Check(store.LoadCharacter(leader.Id,payer.Id,templates[payer.Job],archive).State.Coins==2);
                await Die(first,leaderUid);await Die(second,observerUid);
                routeClock.Now=routeClock.Now.AddSeconds(11);
                await first.Send(439,[]);await second.Send(439,[]);
                await first.ReadUntil(0,24);await second.ReadUntil(0,24);
                Console.WriteLine("PASS party revival: distinct payer and target, acknowledged UID, rollback/retry, replay and all-dead timeout");
                return;
            }
            if (routingTest)
            {
                ushort monster = BitConverter.ToUInt16(start.Body,23);
                await first.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(monster,suppressDrops:false));
                var report=(await first.ReadUntil(0,38)).Body;
                int row = Enumerable.Range(0,report[2]).Select(n=>3+29*n).First(n=>BitConverter.ToInt32(report,n+2)==3055);
                ushort drop = BitConverter.ToUInt16(report,row); var pickup = new byte[16];
                BitConverter.GetBytes(drop).CopyTo(pickup,0);
                async Task StartVote()
                {
                    await first.Send(43,pickup);
                    Check(BitConverter.ToInt32((await second.ReadUntil(0,281)).Body)==3055);
                    Check((await first.ReadUntil(1,43)).Body[0]==1);
                }
                await StartVote();
                await first.Send(297,[1]); await first.ReadUntil(1,297);
                await second.Send(297,[1]); await second.ReadUntil(1,297);
                Check((await first.ReadUntil(0,282)).Body.AsSpan().StartsWith(new byte[]{0,0}));
                await StartVote();
                await second.Send(297,[0]); await second.ReadUntil(1,297);
                routeClock.Now = routeClock.Now.AddSeconds(36);
                await first.Send(439,[]);
                var won = new PacketReader((await first.ReadUntil(0,282)).Body);
                Check(won.Byte()==1 && won.Byte()==1 && won.I32()==drop && won.Byte()==0);
                int slot = won.U16();
                var role=store.Characters(observer.Id).Single();
                Check(store.LoadCharacter(observer.Id,role.Id,templates[role.Job],archive).State.Items.Any(i=>i.Slot==slot && i.ItemId==3055 && i.Count==1));
                await first.Send(43,pickup);
                Check((await first.ReadUntil(1,43)).Body[1]==21);
                Console.WriteLine("PASS party special loot vote, all decline, timeout, claimant inventory and consumed room UID");
                return;
            }
            await CheckPlayerDrop(first, second, store, archive, store.Characters(leader.Id).Single(),
                store.Characters(observer.Id).Single(), directory, leaderUid, observerUid);
            return;
        }
        if (seatTest)
        {
            await second.Send(14, [0]);
            Check((await second.ReadUntil(1, 14)).Body.AsSpan().StartsWith(new byte[] { 0, 8 }));
            await first.Send(332, [0, 2]);
            Check((await first.ReadUntil(1, 332)).Body.AsSpan().StartsWith(new byte[] { 0, 0, 2 }));
            byte[] change = first.Encode(332, [0, 1]);
            await first.Write(change);
            Check((await first.ReadUntil(1, 332)).Body.AsSpan().StartsWith(new byte[] { 1, 0, 1 }));
            await first.Write(change);
            await Barrier(first);
            await first.Send(14, [3]);
            Check((await first.ReadUntil(1, 14)).Body.AsSpan().StartsWith(new byte[] { 0, 4 }));
            await first.Send(14, [0]);
            Check((await second.ReadUntil(0, 10)).Body.AsSpan().StartsWith(new byte[] { 0, 0 }));
            await second.Send(14, [0]);
            Check((await second.ReadUntil(1, 14)).Body.AsSpan().StartsWith(new byte[] { 0, 19 }));
            await first.Send(332, [1, 3]);
            Check((await first.ReadUntil(1, 332)).Body.AsSpan().StartsWith(new byte[] { 1, 1, 0 }));
            Console.WriteLine("PASS party seat swap preserves leader, replay, authority, kick and empty seat rejection");
            return;
        }
        if(teleportTest)
        {
            var town=NativeTownCatalog.For(archive).Towns[1];
            var dest=town.Areas.Values.First(a=>a.Id!=town.GateArea && a.Type=="[normal]");
            using var travel=new PacketWriter();
            travel.Byte(1); travel.Byte((byte)dest.Id); travel.U16(164); travel.U16(212); travel.Byte(1);
            await second.Send(432,travel.ToArray()); Check((await second.ReadUntil(1,432)).Body[1]==23);
            await first.Send(432,travel.ToArray()); Check((await first.ReadUntil(1,432)).Body[0]==1);
            var travelInvite=new PacketReader((await second.ReadUntil(0,377)).Body);
            Check(travelInvite.Byte()==1 && travelInvite.Byte()==0 && travelInvite.U16()==leaderUid && travelInvite.Byte()==1);
            await second.Send(433,[0]); Check((await second.ReadUntil(1,433)).Body[0]==1);
            WorldState TravelState(LocalAccount a)
            {
                var who=store.Characters(a.Id).Single();
                return store.LoadCharacter(a.Id,who.Id,templates[who.Job],archive).State;
            }
            Check(TravelState(leader).PartyTeleportUntil==0);
            await first.Send(432,travel.ToArray()); await first.ReadUntil(1,432);
            await second.Send(433,[1]); Check((await second.ReadUntil(1,433)).Body[0]==1);
            await first.ReadUntil(0,378); await second.ReadUntil(0,378);
            Check(TravelState(leader).Area==dest.Id && TravelState(observer).Area==dest.Id &&
                TravelState(leader).X==164 && TravelState(observer).Y==212 && TravelState(leader).PartyTeleportUntil>0 &&
                TravelState(observer).PartyTeleportUntil==0);
            await first.Send(432,travel.ToArray()); var failed=new PacketReader((await first.ReadUntil(1,432)).Body);
            Check(failed.Byte()==0 && failed.Byte()==22 && failed.Byte()==1 && failed.I32()>0);
            Console.WriteLine("PASS party aura teleport: leader-only request, refusal, all-member arrival, cooldown persisted only on equipped leader");
            var solo=store.Login("solo-aura",20,0);
            await using var alone=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await alone.Login(solo.Login);await alone.Select();
            await alone.Send(432,travel.ToArray());
            var ack=(await alone.ReadUntil(1,432)).Body;
            if(ack[0]!=1) throw new InvalidDataException($"solo aura travel rejected {ack[1]}");
            await alone.ReadUntil(0,378);
            var arrived=TravelState(solo);
            Check(arrived.Area==dest.Id && arrived.X==164 && arrived.Y==212 && arrived.PartyTeleportUntil>0);
            await alone.Send(432,travel.ToArray());
            var wait=new PacketReader((await alone.ReadUntil(1,432)).Body);
            Check(wait.Byte()==0 && wait.Byte()==22 && wait.Byte()==1 && wait.I32() is >0 and <=600);
            Console.WriteLine("PASS solo equipped aura 42700: movement, arrival and cooldown without recruitment");
            return;
        }
        if (linkTest)
        {
            byte[] links = Enumerable.Range(0,312).Select(i => (byte)i).ToArray();
            byte[] Chat(byte type,ushort uid)
            {
                using var w = new PacketWriter();
                w.Byte(type); w.U16(uid); w.U32(0); w.Dstr("gear"u8.ToArray());
                if (type == 1) { w.Dstr("Leader"u8.ToArray()); w.Byte(0); }
                w.Byte(3); w.Bytes(links);
                return w.ToArray();
            }
            await second.Send(422,Chat(2,0));
            var group = new PacketReader((await first.ReadUntil(0,370)).Body);
            Check(group.Byte()==2 && group.U16()==observerUid && group.Byte()==channel.ServerGroup &&
                group.Dstr(255).SequenceEqual("gear"u8) && group.Byte()==3 && group.Bytes(312).SequenceEqual(links));
            Check((await second.ReadUntil(1,422)).Body[0]==1);
            await second.Send(422,Chat(1,leaderUid));
            var whisper = new PacketReader((await first.ReadUntil(0,371)).Body);
            Check(whisper.Byte()==1 && whisper.Byte()==0 && whisper.Dstr(29).SequenceEqual("Observer"u8) &&
                whisper.Byte()==0 && whisper.Dstr(255).SequenceEqual("gear"u8) &&
                whisper.Byte()==3 && whisper.Bytes(312).SequenceEqual(links));
            await second.ReadUntil(1,422);
            await second.Send(422,Chat(7,0));
            Check((await second.ReadUntil(1,422)).Body.AsSpan().StartsWith(new byte[]{0,255}));
            Console.WriteLine("PASS item hyperlinks: three records in party chat, named whisper, restricted chat refusal");
            return;
        }
        if (chatTest)
        {
            using var partyText = new PacketWriter();
            partyText.Byte(2); partyText.U16(0); partyText.U32(0);
            partyText.Dstr([97,98,99,0x1e,0x20,0xfe]);
            await first.Send(17, partyText.ToArray());
            var own = (await first.ReadUntil(0,12)).Body;
            var received = (await second.ReadUntil(0,12)).Body;
            var decoded = new PacketReader(received);
            Check(received.SequenceEqual(own) && decoded.Byte() == 2 && decoded.U16() == leaderUid
                && decoded.Byte() == channel.ServerGroup && decoded.Dstr(255).SequenceEqual(new byte[] {42,42,42,0x1e,0x20,0xff}));
            using var whisper = new PacketWriter();
            whisper.Byte(1); whisper.U16(leaderUid); whisper.U32(0); whisper.Dstr("hello"u8.ToArray());
            whisper.Dstr("Leader"u8.ToArray()); whisper.Byte(0);
            await second.Send(17, whisper.ToArray());
            decoded = new PacketReader((await first.ReadUntil(0,65)).Body);
            Check(decoded.Byte() == 1 && decoded.Byte() == 0 && decoded.Dstr(29).SequenceEqual("Observer"u8)
                && decoded.Byte() == 0 && decoded.Dstr(255).SequenceEqual("hello"u8));
            await Barrier(second);
            Check(!second.Seen.Any(p => p.Class == 0 && p.Id == 65));
            using var repeat=new PacketWriter();
            repeat.Byte(3);repeat.U16(0);repeat.U32(0);repeat.Dstr("/re"u8.ToArray());
            int repeatAt=first.Seen.Count;
            await second.Send(17,repeat.ToArray());await Barrier(second);await Barrier(first);
            var replay=first.Seen.Skip(repeatAt).SingleOrDefault(p=>p.Class==0 && p.Id==65);
            Check(replay!=null && replay.Body.AsSpan().IndexOf("hello"u8)>=0 &&
                !first.Seen.Skip(repeatAt).Any(p=>p.Class==0 && p.Id==12));
            await first.Send(17,repeat.ToArray()); await Barrier(first); await Barrier(second);
            Check(second.Seen.Last(p=>p.Class==0 && p.Id==12).Body.AsSpan().StartsWith(received.AsSpan(0,14)));
            await first.Send(36, NativeTownDirectionWireSelfTest.Area(2, 5)); await Barrier(first);
            using var areaText = new PacketWriter();
            areaText.Byte(3); areaText.U16(0); areaText.U32(0); areaText.Dstr("test"u8.ToArray());
            int outside = second.Seen.Count;
            await first.Send(17, areaText.ToArray()); await first.ReadUntil(0,12);
            await Barrier(second);
            Check(!second.Seen.Skip(outside).Any(p => p.Class == 0 && p.Id == 12));
            await second.Send(36, NativeTownDirectionWireSelfTest.Area(2, 5)); await Barrier(second);
            int limited = first.Seen.Count;
            await first.Send(17, areaText.ToArray()); await Barrier(first);
            Check(!first.Seen.Skip(limited).Any(p => p.Class == 0 && p.Id == 12));
            string nextPvf = Path.Combine(directory, "chat-next.pvf");
            NativePvfFixture.Write(archive, nextPvf, new Dictionary<string, byte[]> {
                [parameters] = NativePvfFixture.ChangeAfter(archive, parameters, "[max clean chatting count]", 1, 40)
            });
            File.Move(nextPvf, chatPvf, true);
            await first.Send(17, areaText.ToArray());
            var delivered = new PacketReader((await second.ReadUntil(0,12)).Body);
            Check(delivered.Byte() == 3 && delivered.U16() == leaderUid && delivered.Byte() == channel.ServerGroup
                && delivered.Dstr(255).SequenceEqual("test"u8));
            Console.WriteLine("PASS encrypted party, whisper and area chat, filters, area isolation, duplicate cost and live PVF limit change");
            return;
        }
        if (dungeonTest)
        {
            foreach (var peer in new[] { first, second })
            {
                await peer.Send(36, NativeTownDirectionWireSelfTest.Area(2, 5));
                await Barrier(peer);
            }
            await first.Send(15, []);
            var selector = (await first.ReadUntil(0, 27)).Body;
            var selectionReader=new PacketReader(selector);
            Check(selectionReader.I32()==1);
            int missing=selectionReader.Byte();
            for(int i=0;i<missing;i++) selectionReader.U16();
            Check(selectionReader.Byte()==0 && selectionReader.Byte()==2);
            var secondSelector=await second.ReadUntil(0,27);
            Check(selector.SequenceEqual(secondSelector.Body));
            await first.Send(132, []);
            await first.ReadUntil(0, 24); await second.ReadUntil(0, 24);
            await first.Send(15, []);
            await first.ReadUntil(0, 27); await second.ReadUntil(0, 27);
            await second.Send(16, [1,0,0,0,0]); await Barrier(second);
            Check(!second.Seen.Any(p => p.Id == 29 && p.Class == 0));
            ushort Used(LocalAccount account)
            {
                var role = store.Characters(account.Id).Single();
                return store.LoadCharacter(account.Id, role.Id, templates[role.Job], archive).State.UsedFatigue;
            }
            var before = new[] { Used(leader), Used(observer) };
            await first.Send(16, [1,0,1,0,0]);
            Check((await first.ReadUntil(1,16)).Body[0] == 0);
            Check(before.SequenceEqual(new[] { Used(leader), Used(observer) }));
            using (var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
            {
                db.Open();
                using var fault = db.CreateCommand();
                int observerRole = store.Characters(observer.Id).Single().Id;
                fault.CommandText = $"CREATE TRIGGER fail_party_charge BEFORE UPDATE ON character_world_state WHEN OLD.character_id={observerRole} AND json_extract(NEW.document,'$.UsedFatigue') > json_extract(OLD.document,'$.UsedFatigue') BEGIN SELECT RAISE(ABORT,'isolated party entry failure'); END";
                fault.ExecuteNonQuery();
                await first.Send(16, [1,0,0,0,0]);
                Check((await first.ReadUntil(1,16)).Body[1] == 21);
                Check(before.SequenceEqual(new[] { Used(leader), Used(observer) }));
                fault.CommandText = "DROP TRIGGER fail_party_charge";
                fault.ExecuteNonQuery();
            }
            await first.Send(16, [1,0,0,0,0]);
            await Barrier(first);
            if (!first.Seen.Any(p => p.Class == 0 && p.Id == 29))
                throw new InvalidDataException("Party dungeon admission failed. " + log.ToString());
            var room = first.Seen.Last(p => p.Class == 0 && p.Id == 29);
            Check(Enumerable.SequenceEqual(room.Body, (await second.ReadUntil(0, 29)).Body));
            Check(first.Seen.Last(p => p.Id == 28 && p.Class == 0).Body.SequenceEqual(
                second.Seen.Last(p => p.Id == 28 && p.Class == 0).Body));
            Check(Used(leader) == before[0] + 1 && Used(observer) == before[1] + 1);
            await first.Send(37, new byte[8]); await first.ReadUntil(1, 37);
            await first.Send(37, new byte[8]); await Barrier(first);
            Check(!first.Seen.Any(p => p.Id == 30 && p.Class == 0) && first.Seen.Count(p => p.Id == 37 && p.Class == 1) == 1);
            await second.Send(37, new byte[8]); await second.ReadUntil(1,37);
            Check(Enumerable.SequenceEqual((await second.ReadUntil(0,30)).Body, (await first.ReadUntil(0,30)).Body));
            var layout = NativeDungeonCatalog.For(archive).Get(1).Mazes.Single(m =>
                m.Index == first.Seen.Last(p => p.Class == 0 && p.Id == 28).Body[3]);
            bool Connected((int X,int Y) from,(int X,int Y) to)
            {
                var (outgoing,incoming)=(to.X-from.X,to.Y-from.Y) switch
                {
                    (1,0)=>(1,4), (-1,0)=>(4,1), (0,1)=>(8,2), (0,-1)=>(2,8), _=>(0,0)
                };
                return (layout.Grids[from]&outgoing)!=0 && (layout.Grids[to]&incoming)!=0;
            }
            var adjacent = layout.Grids.Keys.First(cell=>Connected((room.Body[0],room.Body[1]),cell));
            var move = NativeNetworkGlobalTutorialSelfTest.Move(adjacent.X, adjacent.Y);
            for (int i = 0; i < room.Body[16]; i++)
            {
                ushort monster = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(23 + i * 16));
                byte[] death = NativeNetworkGlobalTutorialSelfTest.DieMonster(monster, suppressDrops: i != 0);
                await second.Send(39, death);
                var report = (await first.ReadUntil(0,38)).Body;
                Check(Enumerable.SequenceEqual(report, (await second.ReadUntil(0,38)).Body));
                if (i == 0)
                {
                    int at = Enumerable.Range(0, report[2]).Select(n => 3 + 29 * n).First(n =>
                        System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(report.AsSpan(n + 2)) == 3055);
                    ushort drop = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(report.AsSpan(at));
                    var pickup = new byte[16];
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(pickup, drop);
                    await second.Send(43, pickup);
                    Check((await second.ReadUntil(1,43)).Body[0] == 1);
                    var shared = (await first.ReadUntil(0,39)).Body;
                    Check(System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(shared) == drop);
                    await first.Send(43, pickup);
                    Check((await first.ReadUntil(1,43)).Body[1] == 21);
                    int acquired = 0;
                    foreach (var participant in new[] { leader, observer })
                    {
                        var role = store.Characters(participant.Id).Single();
                        acquired += store.LoadCharacter(participant.Id, role.Id, templates[role.Job], archive).State.Items
                            .Where(item => item.ItemId == 3055).Sum(item => item.Count);
                    }
                    Check(acquired == 1);
                    Check(room.Body[29]==1 && !Enumerable.Range(0,report[2]).Any(n=>BitConverter.ToInt32(report,5+29*n)==7455));
                    await first.Send(39, death);
                    Check((await first.ReadUntil(1,39)).Body[0] == 0);
                }
            }
            await second.Send(45, move);
            var nextMap = (await second.ReadUntil(0,29)).Body;
            Check(Enumerable.SequenceEqual(nextMap, (await first.ReadUntil(0,29)).Body) &&
                nextMap[0] == adjacent.X && nextMap[1] == adjacent.Y);
            Check(Used(leader) == before[0] + 2 && Used(observer) == before[1] + 2);
            await second.Send(37, new byte[8]); await first.Send(37, new byte[8]);
            await first.ReadUntil(0,30); await second.ReadUntil(0,30);
            Console.WriteLine("PASS shared death, duplicate exclusion, member-triggered room change and one fatigue per participant");
            var mapInfo = first.Seen.Last(p => p.Class == 0 && p.Id == 28).Body;
            var bossCell = (X: (int)mapInfo[4], Y: (int)mapInfo[5]);
            var distance = new Dictionary<(int X,int Y),int> { [bossCell] = 0 };
            var queue = new Queue<(int X,int Y)>(); queue.Enqueue(bossCell);
            while (queue.TryDequeue(out var cell))
                foreach (var edge in layout.Grids.Where(g => Connected(g.Key,cell)))
                    if (distance.TryAdd(edge.Key,distance[cell]+1)) queue.Enqueue(edge.Key);
            while (true)
            {
                for (int i = 0; nextMap[13] != 0 && i < nextMap[16]; i++)
                {
                    ushort uid = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(nextMap.AsSpan(23+i*16));
                    await second.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:true));
                    await second.ReadUntil(0,38);
                }
                var location = (X:(int)nextMap[0],Y:(int)nextMap[1]);
                if (location == bossCell) break;
                var step = distance.Keys.First(c => distance[c] < distance[location] && Connected(location,c));
                await second.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(step.X,step.Y));
                nextMap = (await second.ReadUntil(0,29)).Body; await first.ReadUntil(0,29);
                await first.Send(37,new byte[8]); await second.Send(37,new byte[8]);
                await first.ReadUntil(0,30); await second.ReadUntil(0,30);
            }
            await first.ReadUntil(0,31); await second.ReadUntil(0,31);
            int gauge=BitConverter.ToInt32(first.Seen.Last(p=>p.Class==0 && p.Id==207).Body);
            Check(gauge==28 && BitConverter.ToInt32(second.Seen.Last(p=>p.Class==0 && p.Id==207).Body)==gauge);
            using var score = new PacketWriter(); score.Byte(0); score.U16(0); score.Byte(2);
            foreach (var uid in new[] {leaderUid,observerUid}) { score.U16(uid); score.I32(0); score.Byte(95); }
            score.Byte(95); score.I32(1); score.I32(0); score.Zeros(20); score.Byte(0);
            await first.Send(46,score.ToArray()); await Barrier(first);
            if (!first.Seen.Any(p => p.Class == 0 && p.Id == 35)) throw new InvalidDataException("缺少双人奖励。"+log);
            Check(first.Seen.Last(p => p.Class == 0 && p.Id == 34).Body[8] == 2);
            await second.ReadUntil(0,35);
            foreach(var peer in new[]{first,second})
            {
                var exp=peer.Seen.Last(p=>p.Class==0 && p.Id==35).Body;
                uint basis=BitConverter.ToUInt32(exp),bonus=BitConverter.ToUInt32(exp,29);
                if(basis==0 || bonus!=basis) throw new InvalidDataException($"PC room party EXP expected {basis}, got {bonus}");
                if(exp[16]!=2 || BitConverter.ToUInt32(exp,17)!=basis*3/2)
                    throw new InvalidDataException($"活动 8 的队员经验应为 {basis*3/2}，实际 {BitConverter.ToUInt32(exp,17)} 类型 {exp[16]}");
            }
            foreach (ushort command in new ushort[] {69,70})
            {
                await first.Send(command,[]); await second.Send(command,[]);
                await first.ReadUntil(1,command); await second.ReadUntil(1,command);
            }
            await first.Send(71,[0,0]); await first.ReadUntil(1,71);
            await second.Send(71,[0,1]); await second.ReadUntil(1,71);
            using (var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = Path.Combine(directory,"native85.db") }.ToString()))
            {
                db.Open(); using var count = db.CreateCommand();
                count.CommandText = "SELECT COUNT(DISTINCT character_id) FROM native_dungeon_round_members";
                Check((long)count.ExecuteScalar()! == 2);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(12));
                count.CommandText = "SELECT COUNT(*) FROM native_dungeon_reward_receipts";
                while ((long)count.ExecuteScalar()! < 2)
                    await Task.Delay(100,deadline.Token);
                Check((long)count.ExecuteScalar()! == 2);
            }
            Console.WriteLine("PASS two-seat boss clear, host score, both reward previews, separate card selections and two payout receipts");
            foreach (var peer in new[] {first,second})
            {
                await peer.Send(72, [1,2]); await peer.ReadUntil(1,72);
            }
            await first.ReadUntil(0,24); await second.ReadUntil(0,24);
            await first.Send(15, []);
            int reopened = first.Seen.Count;
            await Barrier(first);
            if (!first.Seen.Skip(reopened).Any(p => p.Class == 0 && p.Id == 27))
                throw new InvalidDataException("Party failed to reopen after both returned. " + log.ToString());
            var nextSelector=await second.ReadUntil(0,27);
            Check(BitConverter.ToInt32(nextSelector.Body)==gauge &&
                BitConverter.ToInt32(first.Seen.Last(p=>p.Class==0 && p.Id==27).Body)==gauge);
            Console.WriteLine($"PASS party Hell gauge: revised PVF clear gain, both seats received {gauge}% and the next selector retained it");
            await first.Send(16, [1,0,0,0,0]);
            await first.ReadUntil(0,29); await second.ReadUntil(0,29);
            await first.Send(37, new byte[8]); await first.ReadUntil(1,37);
            await second.DisposeAsync();
            await first.ReadUntil(0,30);
            Console.WriteLine("PASS shared party selector, cancellation, second seat failure and rollback, identical first room, fatigue, load barrier and disconnect");
            return;
        }
        await first.DisposeAsync();
        Check((await second.ReadUntil(0, 26)).Body[0] == 1);
        await second.ReadUntil(0, 9); await second.Send(13, []);
        gone = new PacketReader((await second.ReadUntil(0, 9)).Body);
        Check(gone.U16() == 1 && gone.U16() != party && gone.Byte() == 3);
        Console.WriteLine("PASS town party recruitment, invitation, acceptance, two seats, peer endpoints, manager succession and dissolution");
    }

    private sealed class RoutingClock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        internal readonly System.Diagnostics.Stopwatch Elapsed=new();
        public override DateTimeOffset GetUtcNow() => Now+Elapsed.Elapsed;
    }

    private static async Task CheckPlayerDrop(NativeNetworkRecoverySelfTest.Client first, NativeNetworkRecoverySelfTest.Client second,
        LocalStore store, NativePvfArchive archive, LocalCharacter source, LocalCharacter recipient, string directory, ushort sourceUid, ushort pickerUid)
    {
        var templates = CharacterTemplates.Load(archive);
        var catalog = NativeItemCatalog.For(archive);
        WorldState Reload(LocalCharacter role) => store.LoadCharacter(role.AccountId, role.Id, templates[role.Job], archive).State;
        static byte[] Request(int slot, int count)
        {
            using var w = new PacketWriter();
            w.U16(175); w.U16(240); w.Byte(0); w.U16(checked((ushort)slot)); w.I32(count); w.Byte(0);
            return w.ToArray();
        }
        using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = Path.Combine(directory, "native85.db") }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"UPDATE character_world_state SET document=json_set(document,'$.Money',5000) WHERE character_id={source.Id}";
        Check(cmd.ExecuteNonQuery() == 1);
        await first.Send(47, Request(0, 1000));
        Check((await first.ReadUntil(1,47)).Body.AsSpan().StartsWith(new byte[] {0,70,0}));
        var material = new WorldItem("ground", 0, 3299, 4, 0, true, catalog.Get(3299).StackLimit);
        var added = store.PickupMonsterStackable(source.AccountId, source.Id, templates[source.Job], archive, material);
        Check(added.Error == 0);
        int Total(LocalCharacter role) => Reload(role).Items.Where(i => i.ItemId == material.ItemId).Sum(i => i.Count);
        int before = Total(source), other = Total(recipient);
        var frame = first.Encode(47, Request(added.DestinationSlot, 3));
        cmd.CommandText = $"CREATE TRIGGER fail_drop BEFORE UPDATE ON character_world_state WHEN NEW.character_id={source.Id} BEGIN SELECT RAISE(ABORT,'isolated drop fault'); END";
        cmd.ExecuteNonQuery();
        await first.Write(frame);
        Check((await first.ReadUntil(1,47)).Body[0] == 0 && Total(source) == before);
        cmd.CommandText = "DROP TRIGGER fail_drop"; cmd.ExecuteNonQuery();
        async Task Transfer(byte[] encoded, int key, int slot, int count, int addInfo, int enchantment)
        {
            await first.Write(encoded);
            byte[] announced = (await first.ReadUntil(0,40)).Body;
            Check(Enumerable.SequenceEqual(announced, (await second.ReadUntil(0,40)).Body));
            var r = new PacketReader(announced);
            Check(r.U16() == sourceUid && r.U16() == 175 && r.U16() == 240);
            ushort uid = r.U16();
            Check(r.I32() == key); r.Byte();
            Check(r.I32() == addInfo); r.U16(); Check(r.I32() == enchantment);
            var ack = new PacketReader((await first.ReadUntil(1,47)).Body);
            Check(ack.Byte() == 1 && ack.Byte() == 0 && ack.U16() == slot && ack.I32() == count);
            await first.Write(encoded);
            Check((await first.ReadUntil(1,47)).Body[0] == 0);
            byte[] pickup = new byte[16];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(pickup, uid);
            await second.Send(43, pickup);
            Check((await second.ReadUntil(1,43)).Body[0] == 1);
            var receipt = new PacketReader((await first.ReadUntil(0,39)).Body);
            Check(receipt.U16() == uid && receipt.U16() == pickerUid);
            if (key != 0)
            {
                for (int seat = 0; seat < 8; seat++) Check(receipt.Byte() == 0);
                Check(receipt.U16() == pickerUid);
            }
            await first.Send(43, pickup);
            Check((await first.ReadUntil(1,43)).Body[1] == 21);
        }
        await Transfer(frame, material.ItemId, added.DestinationSlot, 3, 3, 0);
        Check(Total(source) == before - 3 && Total(recipient) == other + 3);
        int oldGold = Reload(recipient).Money;
        await Transfer(first.Encode(47, Request(0,1001)), 0, 0, 1001, 1001, 0);
        Check(Reload(source).Money == 4499 && Reload(recipient).Money == oldGold + 501);
        var boots = new NativeItemFactory(1,5490).CreateMonsterEquipment(catalog.Get(100260012),0,23207,3,0) with { Enchantment = 55 };
        var gear = store.PickupMonsterEquipment(source.AccountId, source.Id, templates[source.Job], archive, boots);
        Check(gear.Error == 0);
        var locked = store.ChangeItemLock(source.AccountId, source.Id, templates[source.Job], archive, 0, (ushort)gear.DestinationSlot,
            CommandType.ENUM_CMDPACKET_REQUEST_ITEM_LOCK, 10);
        Check(locked.Error == 0);
        await first.Send(47, Request(gear.DestinationSlot,1));
        Check((await first.ReadUntil(1,47)).Body[1] == 213);
        var unlocking = store.ChangeItemLock(source.AccountId, source.Id, templates[source.Job], archive, 0, (ushort)gear.DestinationSlot,
            CommandType.ENUM_CMDPACKET_REQUEST_ITEM_UNLOCK, 10);
        Check(unlocking.Error == 0);
        store.ReleaseDueItemLocks(source.AccountId, unlocking.Loaded, templates[source.Job], archive, long.MaxValue);
        await Transfer(first.Encode(47, Request(gear.DestinationSlot,1)), boots.ItemId, gear.DestinationSlot, 1, boots.AdditionalInfo, 55);
        var acquired = Reload(recipient).Items.Single(i => i.Identity == boots.Identity);
        Check(acquired == (boots with { Location = "main", Slot = acquired.Slot }));
        Console.WriteLine("PASS CMD47/NOTI40/CMD43 shared room, stack conservation, fault retry, replay, gold division, locked and enchanted equipment identity");
    }

    private static async Task CheckQuickParty(ServerHost host, ChannelDefinition channel, LocalStore store,
        NativePvfArchive archive, LocalAccount leader,
        LocalAccount observer, ushort dungeon, (int Town, int Area) gate, RoutingClock clock,CancellationToken token)
    {
        await using var first = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await using var second = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        async Task EnterSelector(NativeNetworkRecoverySelfTest.Client client, string login)
        {
            await client.Login(login);
            await client.Select();
            byte[] travel = NativeTownDirectionWireSelfTest.Area((byte)gate.Area, 5);
            travel[0] = (byte)gate.Town;
            await client.Send(36, travel);
            await client.Send(15, []);
            await client.ReadUntil(0,27);
        }
        async Task Queue(NativeNetworkRecoverySelfTest.Client client)
        {
            await client.Send(441,[(byte)dungeon,(byte)(dungeon >> 8),0]);
            Check((await client.ReadUntil(1,441)).Body[0] == 1);
        }
        await EnterSelector(first, leader.Login);
        await Queue(first);
        await first.Send(443,[]);
        Check((await first.ReadUntil(1,443)).Body.AsSpan().StartsWith(new byte[]{0,245}));
        await first.Send(442,[]);
        Check((await first.ReadUntil(1,442)).Body[0] == 1);
        await Queue(first);
        await EnterSelector(second, observer.Login);
        await Queue(second);
        await first.Send(443,[]);
        Check((await first.ReadUntil(1,443)).Body[0] == 1);
        byte[] room = (await first.ReadUntil(0,29)).Body;
        byte[] otherRoom = (await second.ReadUntil(0,29)).Body;
        Check(room.SequenceEqual(otherRoom) && room[7] == 1);
        await first.Send(37,new byte[8]);
        await second.Send(37,new byte[8]);
        byte[] firstLoaded = (await first.ReadUntil(0,30)).Body;
        byte[] secondLoaded = (await second.ReadUntil(0,30)).Body;
        Check(firstLoaded.SequenceEqual(secondLoaded));
        var templates=CharacterTemplates.Load(archive);
        Check(room[16]>0 && room[29]>1);
        ushort uid=BitConverter.ToUInt16(room,23);
        await second.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:false));
        var report=(await second.ReadUntil(0,38)).Body;
        Check(Enumerable.SequenceEqual(report,(await first.ReadUntil(0,38)).Body));
        int coupon=Enumerable.Range(0,report[2]).Select(n=>3+29*n).Single(n=>BitConverter.ToInt32(report,n+2)==7455);
        ushort couponUid=BitConverter.ToUInt16(report,coupon);
        var claim=new byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(claim,couponUid);
        await first.Send(43,claim);
        Check((await first.ReadUntil(1,43)).Body[0]==1);
        await second.Send(43,claim);
        Check((await second.ReadUntil(1,43)).Body[1]==21);
        int coupons=new[]{leader,observer}.Sum(member=>{
            var recipient=store.Characters(member.Id).Single();
            return store.LoadCharacter(member.Id,recipient.Id,templates[recipient.Job],archive).State.Items
                .Where(item=>item.ItemId==7455).Sum(item=>item.Count);
        });
        Check(coupons==1);
        Console.WriteLine("PASS event 22: shared 7455 drop, one pickup and other member duplicate refused");
        byte Stamina(LocalAccount account)
        {
            var role=store.Characters(account.Id).Single();
            return store.LoadCharacter(account.Id,role.Id,templates[role.Job],archive).State.Stamina;
        }
        Check(Stamina(leader)==100 && Stamina(observer)==100);
        var members=new[]{first,second};
        foreach(var member in members)
        {
            await member.Send(40,new byte[4]);
            foreach(var peer in members) Check((await peer.ReadUntil(0,32)).Body[2]==0);
        }
        clock.Now=clock.Now.AddMilliseconds(9999);
        foreach(var peer in members)
        {
            await peer.Send(439,[]); await peer.ReadUntil(1,439);
            Check(!peer.Seen.Any(p=>p.Class==0 && p.Id==33));
        }
        clock.Now=clock.Now.AddMilliseconds(1);
        foreach(var peer in members) await peer.Send(439,[]);
        foreach(var peer in members) await peer.ReadUntil(0,24);
        if(Stamina(leader)!=100 || Stamina(observer)!=10)
            throw new InvalidDataException($"全灭体力应为网吧 100、普通 10，实际 {Stamina(leader)}、{Stamina(observer)}");
        foreach(var peer in members) { await peer.Send(439,[]); await peer.ReadUntil(1,439); }
        Check(!first.Seen.Any(p=>p.Class==0 && p.Id==33));
        Check(second.Seen.Single(p=>p.Class==0 && p.Id==33).Body[0]==10);
        Console.WriteLine("PASS party defeat at 10000 ms: type 12 exempt, normal stamina 10 persisted and one NOTI33");
        await first.Send(15,[]);
        foreach(var peer in members) await peer.ReadUntil(0,27);
        await first.Send(16,[(byte)dungeon,(byte)(dungeon>>8),0,0,0]);
        foreach(var peer in members) { await peer.ReadUntil(0,29); await peer.Send(37,new byte[8]); }
        foreach(var peer in members) await peer.ReadUntil(0,30);
        await second.Send(42,[]);
        Check((await second.ReadUntil(0,33)).Body[0]==10);
        await first.Send(42,[]); await first.ReadUntil(0,24);
        await first.Send(439,[]); await first.ReadUntil(1,439);
        Check(!first.Seen.Any(p=>p.Class==0 && p.Id==33) && Stamina(leader)==100);
        Console.WriteLine("PASS party CMD42 follows the same individual exemptions");
        Console.WriteLine("PASS quick party register, cancel, requeue and two level-60 members entering a shared random Hell Party with difficulty A from the changed PVF");
    }

    private static async Task CheckFullPartySettlement(ServerHost host, ChannelDefinition channel, LocalStore store,
        string pvfPath, string directory, CancellationToken token)
    {
        using var archive = new NativePvfArchive(pvfPath);
        var clients = new List<NativeNetworkRecoverySelfTest.Client>();
        var characters = new List<LocalCharacter>();
        var templates = CharacterTemplates.Load(archive);
        var town = NativeTownCatalog.For(archive).Towns[1];
        try
        {
            foreach (byte job in new byte[] { 0, 3, 7, 11 })
            {
                var account = store.Login("full-party-" + job, 20, 1);
                var name = System.Text.Encoding.ASCII.GetBytes("LootHero" + (char)('A' + job));
                Check(store.Create(account, name, templates[job]) == 0);
                var role = store.Characters(account.Id).Single();
                characters.Add(role);
                store.SetTutorialFlag(account.Id, role.Id, 31);
                var owner = store.TutorialLevelUp(account.Id, role.Id, templates[job], archive, NativeTutorial.LevelUpMapIdFor(job));
                var flags = owner.State.ClearedQuests.ToArray();
                foreach (int q in (town.JobPermissions.GetValueOrDefault(job) ?? town.Permission).CompletedQuests) flags[q] = 1;
                using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    { DataSource = Path.Combine(directory, "native85.db") }.ToString());
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
                command.Parameters.AddWithValue("$state", System.Text.Json.JsonSerializer.Serialize(owner.State with
                    { Village = town.Id, Area = town.GateArea, ClearedQuests = flags }));
                command.Parameters.AddWithValue("$id", role.Id);
                Check(command.ExecuteNonQuery() == 1);
                var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
                clients.Add(client);
                await client.Login(account.Login); await client.Select();
                await client.Send(36, NativeTownDirectionWireSelfTest.Area(2, 5));
                await client.Send(15, []); await client.ReadUntil(0, 27);
                await client.Send(441, [1, 0, 0]);
                Check((await client.ReadUntil(1, 441)).Body[0] == 1);
            }
            var leader = clients[0];
            byte[] room = (await leader.ReadUntil(0, 29)).Body;
            foreach (var peer in clients.Skip(1)) Check((await peer.ReadUntil(0, 29)).Body.SequenceEqual(room));
            var info = leader.Seen.Last(p => p.Class == 0 && p.Id == 28).Body;
            var maze = NativeDungeonCatalog.For(archive).Get(1).Mazes.Single(m => m.Index == info[3]);
            var boss = (X: (int)info[4], Y: (int)info[5]);
            var towardBoss = RouteToBoss(maze,boss);
            while (true)
            {
                foreach (var peer in clients) await peer.Send(37, new byte[8]);
                foreach (var peer in clients) await peer.ReadUntil(0, 30);
                for (int i = 0; i < room[16]; i++)
                {
                    var uid = BitConverter.ToUInt16(room, 23 + i * 16);
                    await leader.Send(39, NativeNetworkGlobalTutorialSelfTest.DieMonster(uid, suppressDrops: true));
                    foreach (var peer in clients) await peer.ReadUntil(0, 38);
                }
                var here = ((int)room[0], (int)room[1]);
                if (here == boss) break;
                var next = towardBoss[here];
                await leader.Send(45, NativeNetworkGlobalTutorialSelfTest.Move(next.Item1, next.Item2));
                room = (await leader.ReadUntil(0, 29)).Body;
                foreach (var peer in clients.Skip(1)) await peer.ReadUntil(0, 29);
            }
            foreach (var peer in clients) await peer.ReadUntil(0, 31);
            using var score = new PacketWriter();
            score.Byte(0); score.U16(0); score.Byte(4);
            foreach (var client in clients)
            {
                var detail = client.Seen.First(p => p.Class == 0 && p.Id == 2 && p.Body[0] == 1);
                score.U16(BitConverter.ToUInt16(detail.Body, 3)); score.I32(0); score.Byte(95);
            }
            score.Byte(95); score.I32(1); score.I32(0); score.Zeros(20); score.Byte(0);
            await leader.Send(46, score.ToArray());
            foreach (var peer in clients) await peer.ReadUntil(0, 35);
            var runId = store.PendingDungeonRounds(characters[0].AccountId, characters[0].Id).Single().RunId;
            var prepared = store.LoadDungeonRound(runId, archive);
            Check(prepared.Document.Members.All(member => member is { Normal.Gold: 0 }));
            foreach (ushort op in new ushort[] { 69, 70 })
            {
                foreach (var peer in clients) await peer.Send(op, []);
                foreach (var peer in clients) await peer.ReadUntil(1, op);
            }
            for (int seat = 0; seat < clients.Count; seat++)
            {
                await clients[seat].Send(71, [0, (byte)seat]);
                await clients[seat].ReadUntil(1, 71);
            }
            while (!store.LoadDungeonRound(runId, archive).Settled) await Task.Delay(100, token);
            Check(store.LoadDungeonRound(runId, archive).Document.ExperienceCredits.Select(c => c.CharacterId)
                .Order().SequenceEqual(characters.Select(c => c.Id).Order()));
            Console.WriteLine("PASS four quick-party seats clear Lorien: four reward previews, zero-gold cards, four EXP credits and settled round");
        }
        finally { foreach (var peer in clients) await peer.DisposeAsync(); }
    }

    private static void Check(bool ok,[System.Runtime.CompilerServices.CallerLineNumber] int line=0)
    {
        if (!ok) throw new InvalidDataException($"Party recruitment self-test failed at line {line}.");
    }

    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client peer)
    {
        await peer.Send(439, []);
        Check((await peer.ReadUntil(1, 439)).Body[0] == 1);
    }
}
