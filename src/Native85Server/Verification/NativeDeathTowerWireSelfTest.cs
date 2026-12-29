using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDeathTowerWireSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory, bool settlement = false)
    {
        const int id = 11000;
        string dgn = NativeDungeonCatalog.For(source).Get(id).Resource;
        string archivePath = Path.Combine(directory, "tower.pvf");
        var changed = NativePvfFixture.ChangeAfter(source, dgn, "[minimum required level]", 1, 1);
        NativePvfFixture.ChangeAfter(source, dgn, "[required item]", 2, 2, changed);
        string mob = NativeMonsterDropScriptCatalog.For(source).Get(55001).Resource;
        var script = source.Tokens(mob);
        int at = script[NativePvfSections.FindUnique(script,mob,"[/death tower item]")].SourceOffset;
        var bytes = source.Read(mob);
        using var drop = new MemoryStream();
        using var rows = new BinaryWriter(drop);
        rows.Write(bytes,0,at);
        rows.Write((byte)2); rows.Write(6500);
        rows.Write((byte)2); rows.Write(10001);
        rows.Write(bytes,at,bytes.Length-at);
        var files = new Dictionary<string, byte[]> { [dgn] = changed, [mob] = drop.ToArray() };
        if (!settlement)
        {
            string apc = "aicharacter/" + NativeCharacterInitialData.Index(source,"aicharacter/aicharacter.lst")[600];
            files[apc] = NativePvfFixture.PrependIntegerList(source,apc,"[pvp win point]",[17,17]);
        }
        // This fixture tests the level-20 tower gate independently of the current PVF's
        // separate daily script, which also grants the same item below level 20.
        const string dailyItems="etc/chn_server_limititemusageinfo.etc";
        var dailyTokens=source.Tokens(dailyItems);
        int refill=NativePvfSections.FindUnique(dailyTokens,dailyItems,"[refill item]")+1;
        for(int row=refill;dailyTokens[row].Type!=5;row+=3)
            if(dailyTokens[row].Integer==LocalStore.TowerInvitationId)
                files[dailyItems]=NativePvfFixture.ChangeToken(source,dailyItems,dailyTokens[row+2],
                    NativePvfFixture.EnsureString(source,files,"2014-09-25 06:00:00"),files.GetValueOrDefault(dailyItems));
        if (settlement)
        {
            // Keep only the original first map, making this fixture's third monster the final kill.
            var tokens = source.Tokens(dgn);
            int start = NativePvfSections.FindUnique(tokens,dgn,"[death tower map indexes]");
            int end = NativePvfSections.FindUnique(tokens,dgn,"[/death tower map indexes]");
            NativePvfFixture.ChangeToken(source,dgn,tokens[start+1],1,changed);
            files[dgn] = [..changed[..tokens[start+4].SourceOffset], ..changed[tokens[end].SourceOffset..]];
            const string rules = "etc/deathtower.etc";
            files[rules] = NativePvfFixture.ChangeAfter(source,rules,"[reward item prob]",1,1001);
        }
        NativePvfFixture.Write(source, archivePath, files);
        using var settings = new NativePvfResources(archivePath, 1);
        string database = Path.Combine(directory, "native85.db");
        var clock=new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        TimeProvider towerTime=settlement ? TimeProvider.System : clock;
        var store = new LocalStore(database,towerTime);
        var account = store.Login("tower-wire", 20, 1);
        var template = settings.Templates[11];
        Check(store.Create(account, "TowerWire"u8.ToArray(), template) == 0);
        var role = store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id, role.Id, 31);
        var gate = (from t in settings.Towns.Towns.Values
                    from a in t.Areas.Values
                    where settings.WorldMaps.AtArea(settings.Towns,t.Id,a.Id)?.HasDungeon(id) == true
                    select (Town:t, Area:a)).First();
        WorldState Reload() => store.LoadCharacter(account.Id, role.Id, template, settings.Archive).State;
        var state = Reload();
        var quests = state.ClearedQuests.ToArray();
        foreach (int quest in (gate.Town.JobPermissions.GetValueOrDefault(role.Job) ?? gate.Town.Permission).CompletedQuests)
            quests[quest] = 1;
        int ticket = settings.Dungeons.Get(id).RequiredItem!.Value.Id;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open();
        using (var level = db.CreateCommand())
        {
            level.CommandText = "UPDATE characters SET level=70 WHERE id=$id";
            level.Parameters.AddWithValue("$id", role.Id);
            Check(level.ExecuteNonQuery() == 1);
        }
        void Seed(WorldState next)
        {
            using var sql = db.CreateCommand();
            sql.CommandText = "UPDATE character_world_state SET document=$s WHERE character_id=$id";
            sql.Parameters.AddWithValue("$s", JsonSerializer.Serialize(next));
            sql.Parameters.AddWithValue("$id", role.Id);
            Check(sql.ExecuteNonQuery() == 1);
        }
        Seed(state with { Village=gate.Town.Id, Area=gate.Area.Id, ClearedQuests=quests,
            Items=state.Items.Where(i => i.ItemId != ticket).ToArray() });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var log = new StringWriter();
        string live=Path.Combine(directory,"live-tower.pvf");
        File.Copy(archivePath,live);
        using var startup=new NativePvfArchive(live);
        await using var host = new ServerHost(startup, directory, log,towerTime);
        startup.Dispose();
        var channel = settings.Channels.Single(c => c.ChannelId == 11);
        if(!settlement) await VerifyInvitationLevel(store,settings,db,host,channel,deadline.Token);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await client.Login(account.Login);
        await client.Select();
        byte[] move = NativeTownDirectionWireSelfTest.Area((byte)gate.Area.Id, 5);
        move[0] = checked((byte)gate.Town.Id);
        await client.Send(36, move);
        await client.Send(439, []); await client.ReadUntil(1, 439);
        await client.Send(15, []); await client.ReadUntil(0, 27);
        byte[] select = [(byte)(id & 255), (byte)(id >> 8), 0, 0, 0];
        await client.Send(16, select);
        var failure = await client.ReadUntil(1, 16);
        if (!failure.Body.AsSpan().StartsWith(new byte[] {0,17,0}))
            throw new InvalidDataException("塔门票不足应答 " + Convert.ToHexString(failure.Body) + " " + log);
        if(settlement) Seed(LocalStore.InsertNativeItems(Reload(),[(ticket,3)],NativeItemCatalog.For(settings.Archive)).State);
        else
        {
            int beforeDay=client.Seen.Count;
            clock.Advance(86400000);await client.Send(439,[]);await client.ReadUntil(1,439);
            Check(Reload().Items.SingleOrDefault(i=>i.ItemId==ticket)?.Count==3);
            Check(HasStackNotice(client,beforeDay,ticket,3));
        }
        var enter = client.Encode(16, select);
        await client.Write(enter);
        var info = new PacketReader((await client.ReadUntil(0, 142)).Body);
        Check(info.I32() == id && info.U16() == (settlement ? 1 : 45) && info.Byte() == 0 && info.Byte() == 0);
        var floor = new PacketReader((await client.ReadUntil(0, 143)).Body);
        Check(floor.U16() == 1); floor.I32();
        Check(floor.U16() == 30001 && floor.Byte() == 3);
        var uids = new List<ushort>();
        for (int i = 0; i < 3; i++)
        {
            Check(floor.I32() == i);
            uids.Add(floor.U16());
            Check(floor.I32() == 55001);
            floor.I32(); // Four one-byte monster attributes.
        }
        if(!settlement)
        {
            var revisions=new Dictionary<string,byte[]>(files){[dgn]=NativePvfFixture.ChangeAfter(source,dgn,"[required item]",2,1,changed.ToArray())};
            string next=Path.Combine(directory,"one-ticket.pvf");
            NativePvfFixture.Write(source,next,revisions);File.Move(next,live,true);
        }
        await client.Write(enter);
        await client.Send(37, new byte[8]); await client.ReadUntil(1,37); await client.ReadUntil(0,30);
        if(!settlement)
        {
            await NativeRevivalPotionSelfTest.GrantAndUse(client,store,role,template,settings.Archive,2600020,19);
            await NativeRevivalPotionSelfTest.GrantAndUse(client,store,role,template,settings.Archive,6501,0);
            Console.WriteLine("PASS death tower: restricted blessing retained, tower consumable accepted");
            using var grant=db.CreateCommand();
            grant.CommandText="INSERT INTO gm_manifest(m_id,level) VALUES($account,1)";
            grant.Parameters.AddWithValue("$account",account.Id);grant.ExecuteNonQuery();
            using var mode=new PacketWriter();mode.Ascii("//"+settings.GameMasterCommands.StartMode);
            await client.Send(176,mode.ToArray());
            using var setHp=new PacketWriter();setHp.Ascii("//sethp 321");
            var frame=client.Encode(176,setHp.ToArray());
            int firstHp=client.Seen.Count;
            await client.Write(frame);await client.Write(frame);
            await client.Send(439,[]);await client.ReadUntil(1,439);
            var hp=client.Seen.Skip(firstHp).Where(p=>p.Class==0 && p.Id==136).ToArray();
            ushort expected=BitConverter.ToUInt16(client.Seen.Single(p=>p.Class==1 && p.Id==4).Body,9);
            if(hp.Length!=1 || BitConverter.ToUInt16(hp[0].Body)!=expected || BitConverter.ToInt32(hp[0].Body,2)!=321)
                throw new InvalidDataException("tower GM HP update missing or duplicated");
            await client.Send(107,[0]);await client.Send(439,[]);await client.ReadUntil(1,439);
        }
        Check(Reload().Items.Single(i => i.ItemId == ticket).Count == 1);
        int initialExperience = Reload().Experience;
        await client.Send(159,[1]);
        foreach (ushort uid in uids)
        {
            var kill = client.Encode(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:false));
            await client.Write(kill);
            var death = new PacketReader((await client.ReadUntil(0,38)).Body);
            Check(death.U16() == uid);
            Check(death.Byte() == 1);
            ushort dropUid = death.U16();
            Check(death.I32() == 6500);
            var pickup = new byte[16];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(pickup,dropUid);
            await client.Send(43,pickup);
            Check((await client.ReadUntil(1,43)).Body[0]==1);
            int experience = Reload().Experience;
            Check(experience > initialExperience);
            await client.Write(kill);
            Check((await client.ReadUntil(1,39)).Body.AsSpan().StartsWith(new byte[] {0,19}));
            Check(Reload().Experience == experience);
            initialExperience = experience;
        }
        if (settlement)
        {
            var pending = Reload().PendingDeathTower ?? throw new InvalidDataException("终层击杀未准备奖励。");
            var ranking = new PacketReader((await client.ReadUntil(0,144)).Body);
            ranking.I32(); Check(ranking.I32() == 1 && ranking.Byte() == 0 && ranking.I32() == 1 && ranking.Byte() == 1);
            var preview = new PacketReader((await client.ReadUntil(0,145)).Body);
            Check(preview.I32() == pending.Reward.Experience && preview.Byte() == 1 && preview.I32() == 0);
            int gold = preview.I32();
            Check(gold > 0 && preview.Byte() == 0 && preview.Byte() == 0 && preview.Byte() == 0);
            var before = Reload();
            await client.DisposeAsync();
            var material=NativeItemCatalog.For(settings.Archive).Get(8474);
            var full=NativeItemFactory.Standalone.CreateDefault(material,material.StackLimit,3);
            var prize=NativeItemFactory.Standalone.CreateDefault(material,1,0);
            var overflow=pending with {Reward=pending.Reward with {Prizes=[..pending.Reward.Prizes,new(8474,1,prize)]}};
            using(var fixture=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
            {
                fixture.Open(); using var seed=fixture.CreateCommand();
                seed.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
                seed.Parameters.AddWithValue("$id",role.Id);
                seed.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(before with {PendingDeathTower=overflow,
                    Items=[..before.Items.Where(i=>i.Location!="main" || i.Slot!=3 && i.ItemId!=8474),full]}));
                Check(seed.ExecuteNonQuery()==1);
            }
            await using (var recovery = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token))
            {
                await recovery.Login(account.Login); await recovery.Select();
                var paid = Reload();
                Check(paid.Experience == before.Experience + pending.Reward.Experience && paid.Money == before.Money + gold);
                Check(paid.PendingDeathTower == null && !paid.InDeathTower);
            }
            await using var repeat = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await repeat.Login(account.Login); await repeat.Select();
            Check(Reload().Items.Single(i=>i.ItemId==8474).Count==material.StackLimit);
            if(store.MailPage(account.Id,role.Id,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),new(),false)
                .Rows.Count(m=>m.Item is {ItemId:8474,Count:1})!=1)
                throw new InvalidDataException("death tower overflow lost or duplicated across recovery");
            Check(Reload().Experience == before.Experience + pending.Reward.Experience && Reload().Money == before.Money + gold);
            Seed(LocalStore.InsertNativeItems(Reload(), [(ticket,2)], NativeItemCatalog.For(settings.Archive)).State);
            await repeat.Send(36,move);
            await repeat.Send(15,[]); await repeat.ReadUntil(0,27);
            await repeat.Send(16,select); await repeat.ReadUntil(0,143);
            await repeat.Send(37,new byte[8]); await repeat.ReadUntil(0,30);
            await repeat.Send(159,[1]);
            await repeat.Send(40,new byte[4]); await repeat.ReadUntil(0,32);
            var defeated = Reload();
            Check(defeated.PendingDeathTower != null);
            await repeat.ReadUntil(0,144);
            var defeatReward = new PacketReader((await repeat.ReadUntil(0,145)).Body);
            int defeatExp = defeatReward.I32();
            Check(defeatExp > 0 && defeatReward.Byte() == 1 && defeatReward.I32() == 0);
            int defeatGold = defeatReward.I32();
            await repeat.ReadUntil(0,146);
            Check(Reload().PendingDeathTower == null && Reload().Experience == defeated.Experience + defeatExp &&
                Reload().Money == defeated.Money + defeatGold);
            await repeat.Send(72,[1,2]); await repeat.ReadUntil(1,72); await repeat.ReadUntil(0,23);
            Check(!Reload().InDeathTower);
            Console.WriteLine("PASS terminal tower ranking and preview, disconnect, exactly-once reconnect payout, defeat rewards and EPLP town return");
            return;
        }
        byte[] finished = new byte[17]; finished[0] = 2; finished[1] = 1;
        await client.Send(159,finished);
        await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(0,0));
        var second = new PacketReader((await client.ReadUntil(0,143)).Body);
        Check(second.U16() == 2);
        second.I32();
        Check(second.U16() == settings.Dungeons.Get(id).DeathTowerMaps[1]);
        Check(Reload().Items.Where(i => i.ItemId == 6500).Sum(i => i.Count) == 3);
        Check(second.Byte()>0);
        _=second.I32();
        ushort apcUid=second.U16();
        Check(second.I32()==600);
        await client.Send(37,new byte[8]); await client.ReadUntil(0,30);
        await client.Send(159,[1]);
        int beforePoints=Reload().WinPoints, beforeKill=client.Seen.Count;
        var apcKill=client.Encode(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(apcUid));
        await client.Write(apcKill); await client.ReadUntil(0,38);
        Check(Reload().WinPoints==beforePoints+17 && HasStackNotice(client,beforeKill,2,beforePoints+17));
        var awardPackets=client.Seen.Skip(beforeKill).Where(p=>p.Class==0).ToList();
        int expIndex=awardPackets.FindIndex(p=>p.Id==37);
        int pointsSlot=awardPackets.FindIndex(p=>p.Id==14 && p.Body[0]==0 && BitConverter.ToUInt16(p.Body,3)==2);
        int displayedPoints=BitConverter.ToInt32(awardPackets[expIndex].Body,21);
        if(displayedPoints!=beforePoints+17 || expIndex>=pointsSlot)
            throw new InvalidDataException($"APC win points expected {beforePoints+17} in EXP before slot 2, received {displayedPoints}, order {expIndex}/{pointsSlot}");
        await client.Write(apcKill); await client.ReadUntil(1,39);
        Check(Reload().WinPoints==beforePoints+17);
        Check(client.Seen.Skip(beforeKill).Count(p=>p.Class==0 && p.Id==12 &&
            p.Body.AsSpan().IndexOf("胜点 +17"u8)>=0)==1);
        Console.WriteLine("PASS tower floor 2 APC 600: isolated PVF +17 win points, wallet update, replay rejection");
        var baseline=new NativeDeathTowerStages(source);
        var enemy=new TutorialMonster(600,20,5,100,0);
        int balance=Reload().WinPoints;
        void VerifyTowerPoints(int expected)
        {
            foreach(int towerId in new[]{11000,11001})
            {
                var tower=settings.Dungeons.Get(towerId);
                int points=baseline.KillReward(tower,enemy,0).WinPoints;
                if(points!=1 || baseline.KillReward(tower,enemy with {Team=0},0).WinPoints!=0)
                    throw new InvalidDataException($"tower {towerId} APC default expected 1, got {points}");
                store.AwardDeathTowerKill(role,settings,towerId,0,enemy,0,points,channel,store.CharacterManage(account.Id,settings.CharacterManage),null);
                balance+=expected;
                if(Reload().WinPoints!=balance) throw new InvalidDataException($"tower {towerId} expected balance {balance}");
                var current=store.LoadCharacter(account.Id,role.Id,settings.Templates[role.Job],settings.Archive);
                if(BitConverter.ToInt32(WorldPackets.Experience(current),21)!=balance)
                    throw new InvalidDataException($"tower {towerId} subsequent EXP reset the win point balance");
            }
        }
        VerifyTowerPoints(1);
        Check(store.GmSetEvent(39,true,1000,0));
        VerifyTowerPoints(10);
        Check(store.GmSetEvent(39,false,0,0));
        VerifyTowerPoints(1);
        Console.WriteLine("PASS 11000/11001 default APC +1, event 39 at 1000% +10, disabled +1, allies +0");
        using(var events=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            events.Open();using var change=events.CreateCommand();
            change.CommandText="INSERT INTO dnf_event_log(event_type,server_id,start_time,end_time,parameter1,parameter2) VALUES(39,0,0,0,150,0)";
            change.ExecuteNonQuery();
            var apc=new TutorialMonster(600,20,5,100,0,0,0);
            var manage=store.CharacterManage(account.Id,settings.CharacterManage);
            int Award(int points)=>store.AwardDeathTowerKill(role,settings,id,0,apc,0,points,channel,manage,null).Owner.State.WinPoints;
            if(Award(0)!=balance || Award(17)!=balance+25 || Reload().WinPoints!=balance+25)
                throw new InvalidDataException("death tower event 39 must multiply 17 by 150% and truncate to 25");
            change.CommandText="UPDATE dnf_event_log SET end_time=1 WHERE event_type=39";change.ExecuteNonQuery();
            if(Award(17)!=balance+42) throw new InvalidDataException("ended event must restore base win points");
            Console.WriteLine("PASS death tower event 39: zero stays zero, 17 to 25, end restored 17");
        }
        int leaving=client.Seen.Count;
        await client.Send(42, []); await client.ReadUntil(0, 23);
        Check(!Reload().InDeathTower && !Reload().Items.Any(i => i.ItemId == 6500));
        Check(Reload().WinPoints==balance+42);
        var inventory=client.Seen.Skip(leaving).Single(p=>p.Class==0 && p.Id==13 && p.Body[0]==0).Body;
        if(BitConverter.ToInt32(inventory,5+2*32+6)!=balance+42)
            throw new InvalidDataException("tower exit inventory lost win points");
        Console.WriteLine("PASS APC win points in EXP, slot update, subsequent EXP and exit inventory");
        Check(Reload().Fatigue == state.Fatigue);
        int afterTower=client.Seen.Count;
        clock.Advance(86400000);await client.Send(439,[]);await client.ReadUntil(1,439);
        Check(Reload().Items.Single(i=>i.ItemId==ticket).Count==3 && HasStackNotice(client,afterTower,ticket,3));
        await client.Send(36,move);await client.Send(439,[]);await client.ReadUntil(1,439);
        await client.Send(15,[]);await client.ReadUntil(0,27);await client.Send(16,select);await client.ReadUntil(0,143);
        Check(Reload().Items.Single(i=>i.ItemId==ticket).Count==2);
        using var published=new NativePvfArchive(live);
        Console.WriteLine($"PASS tower daily refill, old entry cost two, new entry cost one; PVFs {settings.Archive.ContentHash}/{published.ContentHash}");
        Console.WriteLine("PASS death tower ticket, three committed kills, replay rejection, second floor and town return");
    }

    private static bool HasStackNotice(NativeNetworkRecoverySelfTest.Client client,int mark,int id,int count) =>
        client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==14 && p.Body.Length>=13 && p.Body[0]==0 &&
            BitConverter.ToInt32(p.Body,5)==id && BitConverter.ToInt32(p.Body,9)==count);

    private static async Task VerifyInvitationLevel(LocalStore store,NativePvfResources settings,SqliteConnection db,
        ServerHost host,ChannelDefinition channel,CancellationToken token)
    {
        var archive=settings.Archive;var template=settings.Templates[0];
        var account=store.Login("tower-level",20,1);
        Check(store.Create(account,"TowerLevel"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        LoadedCharacter Load()=>store.LoadCharacter(account.Id,role.Id,template,archive);
        var baseState=Load().State;
        var catalog=NativeItemCatalog.For(archive);
        var staged=LocalStore.InsertNativeItems(baseState,[(1034,1)],catalog).State;
        int bookSlot=staged.Items.Single(i=>i.ItemId==1034).Slot;
        using var sql=db.CreateCommand();
        sql.CommandText="UPDATE characters SET level=19 WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
        sql.Parameters.AddWithValue("$id",role.Id);
        int levelBoundary=NativeCharacterInitialData.LevelExperience(archive,20);
        sql.Parameters.AddWithValue("$state",JsonSerializer.Serialize(staged with {Experience=levelBoundary-1,
            FatigueDayStartUtc=NativeChannelSchedule.Load(Path.GetDirectoryName(db.DataSource)!).DayStart(DateTimeOffset.UtcNow.AddDays(-2))}));
        Check(sql.ExecuteNonQuery()==2);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await client.Login(account.Login);await client.Select();
        var level19=Load();
        Check(!level19.State.Items.Any(i=>i.ItemId==4183));
        var jumped=NativeExperience.Add(level19,NativeCharacterInitialData.LevelExperience(archive,21)-level19.State.Experience,template,archive);
        Check(jumped.Character.Level==21 && jumped.State.Items.Single(i=>i.ItemId==4183).Count==3);
        int mark=client.Seen.Count;
        var use=client.Encode(30,BitConverter.GetBytes((ushort)bookSlot));
        sql.CommandText="CREATE TRIGGER fail_invitation BEFORE INSERT ON character_items WHEN NEW.item_id=4183 BEGIN SELECT RAISE(ABORT,'invitation fixture'); END";
        sql.ExecuteNonQuery();
        try
        {
            await client.Write(use);Check((await client.ReadUntil(1,30)).Body.AsSpan().StartsWith(new byte[]{0,17}));
            var rolled=Load();
            Check(rolled.Character.Level==19 && rolled.State.Items.Any(i=>i.ItemId==1034) && !rolled.State.Items.Any(i=>i.ItemId==4183));
        }
        finally {sql.CommandText="DROP TRIGGER fail_invitation";sql.ExecuteNonQuery();}
        await client.Write(use);Check((await client.ReadUntil(1,30)).Body[0]==1);
        var after=Load();
        if(after.Character.Level!=20 || after.State.Items.SingleOrDefault(i=>i.ItemId==4183)?.Count!=3)
            throw new InvalidDataException($"Tower invitation at level {after.Character.Level}: expected 3, stored {after.State.Items.Where(i=>i.ItemId==4183).Sum(i=>i.Count)}");
        Check(HasStackNotice(client,mark,4183,3));
        await client.Write(use);await client.Send(439,[]);await client.ReadUntil(1,439);
        Check(Load().State.Items.Single(i=>i.ItemId==4183).Count==3);
        var first=after.State.Items.Single(i=>i.ItemId==4183);
        var original=after.State.Items.Where(i=>i!=first && !(i.Location=="main" && i.Slot is >=3 and <=8)).ToArray();
        async Task<WorldState> CrossDay(WorldItem[] items)
        {
            await client.Send(7,[]);await client.ReadUntil(1,7);
            sql.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
            sql.Parameters["$state"].Value=JsonSerializer.Serialize(after.State with {
                FatigueDayStartUtc=after.State.FatigueDayStartUtc-86400, Items=items});
            Check(sql.ExecuteNonQuery()==1);await client.Select();return Load().State;
        }
        var enough=await CrossDay([..original,first with {Count=5},first with {Slot=3,Count=1}]);
        Check(enough.Items.Single(i=>i.Slot==first.Slot && i.Location=="main").Count==5 &&
            enough.Items.Single(i=>i.Slot==3 && i.Location=="main").Count==1);
        var topped=await CrossDay([..original,first with {Count=1},first with {Slot=3,Count=1}]);
        Check(topped.Items.Single(i=>i.Slot==first.Slot && i.Location=="main").Count==3 &&
            topped.Items.Single(i=>i.Slot==3 && i.Location=="main").Count==1);
        var slots=catalog.Get(4183).StorageSlots(after.State.InventoryCapacity).Concat(Enumerable.Range(3,6)).ToHashSet();
        var full=original.Where(i=>i.Location!="main" || !slots.Contains(i.Slot)).Concat(slots.Select(s=>
            NativeItemFactory.Standalone.CreateDefault(catalog.Get(s<=8 ? 1055 : 4182),1,s))).ToArray();
        var packed=await CrossDay(full);
        Check(!packed.Items.Any(i=>i.ItemId==4183) && packed.Items.Length==full.Length &&
            store.MailPage(account.Id,role.Id,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),new(),false).Rows.All(m=>m.Item?.ItemId!=4183));
        Console.WriteLine("PASS tower invitations: EXP book rollback and retry, replay, old stacks, first matching quest slot, full inventory and reselection");
    }

    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expr=null)
    {
        if (!ok) throw new InvalidDataException("Death tower failed: " + expr);
    }
}
