using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeTournamentSelfTest
{
    internal static async Task Wire(NativePvfArchive source,string directory)
    {
        await VerifyRounds(source,directory,false,120,75,17100);
        const string path="etc/itemdropinfo_monseter.etc";
        var tokens=source.Tokens(path);
        var raw=source.Read(path);
        for(int i=NativePvfSections.FindUnique(tokens,path,"[drop prob]")+1;tokens[i].Type!=5;i+=7)
            NativePvfFixture.ChangeToken(source,path,tokens[i+2],10000,raw);
        string pvf=Path.Combine(directory,"round-gold.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]>{[path]=raw});
        using var fixture=new NativePvfArchive(pvf);
        string isolated=Path.Combine(directory,"round-gold");
        Directory.CreateDirectory(isolated);
        await VerifyRounds(fixture,isolated,true,120,75,17100);
        string blue=Path.Combine(directory,"blue-dragon");
        Directory.CreateDirectory(blue);
        await VerifyRounds(fixture,blue,true,121,80,17101);
    }

    private static async Task VerifyRounds(NativePvfArchive archive,string directory,bool checkGold,byte id,byte level,ushort mapId)
    {
        using var resources=new NativePvfResources(archive.Path,1);
        var dungeon=resources.Dungeons.Get(id);
        var template=resources.Templates[11];
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("tournament",20,1);
        Check(store.Create(account,"Tourney"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        WorldState Reload() => store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var gate=(from town in resources.Towns.Towns.Values from area in town.Areas.Values
            where resources.WorldMaps.AtArea(resources.Towns,town.Id,area.Id)?.HasDungeon(dungeon.Id)==true
            select (town,area)).First();
        var state=Reload();
        var cleared=state.ClearedQuests.ToArray();
        foreach(var quest in (gate.town.JobPermissions.GetValueOrDefault(role.Job) ?? gate.town.Permission).CompletedQuests)
            cleared[quest]=1;
        int ticket=dungeon.RequiredItem!.Value.Id;
        var gear=LocalStore.InsertNativeItems(state,[(ticket,1)],NativeItemCatalog.For(archive));
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open(); using var cmd=db.CreateCommand();
        cmd.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$level",level);
        cmd.Parameters.AddWithValue("$id",role.Id);
        cmd.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(gear.State with { Village=gate.town.Id,Area=gate.area.Id,ClearedQuests=cleared }));
        cmd.ExecuteNonQuery();
        using var log=File.CreateText(Path.Combine(directory,"tournament-session.log")); log.AutoFlush=true;
        var clock=new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        await using var host=new ServerHost(archive,directory,log,clock);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login); await client.Select();
        var move=NativeTownDirectionWireSelfTest.Area((byte)gate.area.Id,5); move[0]=(byte)gate.town.Id;
        await client.Send(36,move); await client.Send(439,[]); await client.ReadUntil(1,439);
        await client.Send(15,[]); await client.ReadUntil(0,27);
        await client.Send(16,[id,0,2,0,0]);
        var info=new PacketReader((await client.ReadUntil(0,386)).Body);
        Check(info.U16()==id && info.Byte()==2 && info.Byte()==1);
        for(int i=0;i<4;i++){ Check(info.Byte()==i+1); _=info.Bytes(7*info.Byte()); }
        var ids=new List<ushort>();
        for(int i=0;i<4;i++){ Check(info.Byte()==i+1); ids.Add(info.U16()); _=info.Bytes(6); }
        var map=new PacketReader((await client.ReadUntil(0,387)).Body);
        _=map.Bytes(8); Check(map.U16()==mapId);
        await client.Send(37,new byte[8]); await client.ReadUntil(0,30);
        await NativeRevivalPotionSelfTest.GrantAndUse(client,store,role,template,archive,2600051,255);
        Console.WriteLine($"PASS tournament {id}: G.S.D doll refused without debit");
        foreach(ushort uid in ids)
        {
            await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,false));
            var death=new PacketReader((await client.ReadUntil(0,38)).Body);
            Check(death.U16()==uid);
            if(checkGold && uid==ids[0])
            {
                Check(death.Byte()>0);
                ushort drop=death.U16();
                Check(death.I32()==0 && death.Byte()==0);
                int amount=death.I32();
                var killed=Reload();
                Check(killed.Experience>state.Experience && amount>0);
                using var pickup=new PacketWriter(); pickup.U16(drop); pickup.Zeros(14);
                await client.Send(43,pickup.ToArray());Check((await client.ReadUntil(1,43)).Body[0]==1);
                await client.Send(43,pickup.ToArray());Check((await client.ReadUntil(1,43)).Body[0]==0);
                await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,false));
                Check((await client.ReadUntil(1,39)).Body[0]==0);
                Check(Reload().Money==killed.Money+amount && Reload().Experience==killed.Experience);
                Console.WriteLine($"PASS tournament first round EXP and single gold pickup, PVF {archive.ContentHash}");
            }
        }
        var reward=new PacketReader((await client.ReadUntil(0,388)).Body);
        Check(reward.Byte()==4 && reward.I32()>0 && reward.Byte()==0);
        var pending=Reload().PendingTournament!;
        Check(pending.Cards.All(group=>group.Length==2));
        var before=Reload();
        await client.Send(455,[]); Check((await client.ReadUntil(1,455)).Body[0]==1);
        await client.Send(456,[0,0]); await client.ReadUntil(1,456);
        int payoutMark=client.Seen.Count;
        await client.Send(456,[1,0]); await client.ReadUntil(1,456);
        await client.Send(439,[]);await client.ReadUntil(1,439);
        var payout=client.Seen.Skip(payoutMark).Where(p=>p.Class==0).ToArray();
        Check(!payout.Any(p=>p.Id==13 && p.Body[0]==0) && payout.Any(p=>p.Id==260 && p.Body[0]==2));
        var after=Reload();
        Check(after.PendingTournament==null && !after.Items.Any(i=>i.ItemId==ticket) && after.UsedFatigue==7);
        foreach(var row in pending.Cards.Select(group=>group[0]).Where(p=>p.Item>0).GroupBy(p=>p.Item))
            Check(after.Items.Where(i=>i.ItemId==row.Key).Sum(i=>i.Count)==
                before.Items.Where(i=>i.ItemId==row.Key).Sum(i=>i.Count)+row.Sum(p=>p.Count));
        Check(after.Money==before.Money+pending.Cards.Select(group=>group[0]).Where(p=>p.Item==0).Sum(p=>p.Count));
        foreach(var prizeId in pending.Cards.Select(g=>g[0].Item).Where(i=>i>=0))
            Check(payout.Any(p=>p.Id==14 && BitConverter.ToInt32(p.Body,5)==prizeId &&
                BitConverter.ToInt32(p.Body,9)==(prizeId==0 ? after.Money : after.Items.Single(i=>i.ItemId==prizeId).WireAddInfo)));
        Console.WriteLine($"PASS tournament {id}: entry ticket, four reported kills, round fatigue, clear EXP, both selected reward cards and committed payout");
        var prize = NativeItemCatalog.For(archive).Get(3329);
        var maxStack = NativeItemFactory.Standalone.CreateDefault(prize,prize.StackLimit,3);
        var overflowing = pending with { Cards=[[new(3329,2)],[]], Picks=[-1,-1] };
        var full = after with { PendingTournament=overflowing, Items=[..after.Items.Where(i=>i.ItemId!=3329 &&
            !(i.Location=="main" && i.Slot==3)),maxStack] };
        cmd.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.Parameters["$doc"].Value=JsonSerializer.Serialize(full);
        cmd.ExecuteNonQuery();
        var paid = store.PickTournamentCard(role,resources,0,0,true);
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Check(paid.Paid && Reload().Items.Single(i=>i.ItemId==3329).Count==prize.StackLimit);
        Check(!store.PickTournamentCard(role,resources,0,0,true).Paid);
        var overflow = store.MailPage(account.Id,role.Id,now,new(),false).Rows.Single(r=>r.Item?.ItemId==3329);
        Check(overflow.Item?.Count==2 && store.ClaimMail(account.Id,role.Id,template,archive,(uint)overflow.Id,now).Error==4);
        cmd.Parameters["$doc"].Value=JsonSerializer.Serialize(Reload() with {Items=full.Items.Where(i=>i.ItemId!=3329).ToArray()});
        cmd.ExecuteNonQuery();
        Check(store.ClaimMail(account.Id,role.Id,template,archive,(uint)overflow.Id,now).Error==0 &&
            Reload().Items.Single(i=>i.ItemId==3329).Count==2 &&
            store.ClaimMail(account.Id,role.Id,template,archive,(uint)overflow.Id,now).Error==21);
        Console.WriteLine("PASS tournament full stack in quickbar: no duplicate stack, one overflow letter, claim after making space");
        await client.DisposeAsync();
        var retryGear=LocalStore.InsertNativeItems(Reload(),[(ticket,2)],NativeItemCatalog.For(archive));
        cmd.Parameters["$doc"].Value=JsonSerializer.Serialize(retryGear.State);cmd.ExecuteNonQuery();
        await using var retry=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await retry.Login(account.Login);await retry.Select();await retry.Send(36,move);
        await retry.Send(15,[]);await retry.ReadUntil(0,27);await retry.Send(16,[id,0,2,0,0]);await retry.ReadUntil(0,387);
        await retry.Send(37,new byte[8]);await retry.ReadUntil(0,30);
        async Task Sync(){await retry.Send(439,[]);await retry.ReadUntil(1,439);}
        async Task<byte[]> Die()
        {
            await retry.Send(40,[1,0,2,0]);
            var notice=await retry.ReadUntil(0,32);
            await Sync();
            if(notice.Body[2]!=0 || Reload().PendingTournament!=null || retry.Seen.Any(p=>p.Class==0 && p.Id==388))
                throw new InvalidDataException($"tournament {id} settled before revival window");
            return notice.Body[..2];
        }
        Check(dungeon.CoinLimit==3);
        var target=await Die();
        int balance=Reload().Coins;
        if(balance<4)
        {
            cmd.Parameters["$doc"].Value=JsonSerializer.Serialize(Reload().CreditPaidCoins(4-balance));
            cmd.ExecuteNonQuery();
            balance=4;
        }
        for(int n=1;n<=dungeon.CoinLimit;n++)
        {
            clock.Advance(9999);
            var revive=retry.Encode(41,target);
            await retry.Write(revive);
            Check((await retry.ReadUntil(1,41)).Body.AsSpan().StartsWith(new byte[]{1,target[0],target[1],0}));
            Check(retry.Seen.Last(p=>p.Class==0 && p.Id==32).Body[2]==1 && Reload().Coins==balance-n);
            await retry.Write(revive);
            Check((await retry.ReadUntil(1,41)).Body[0]==0 && Reload().Coins==balance-n);
            clock.Advance(1);await Sync();
            Check(Reload().PendingTournament==null);
            await Die();
        }
        await retry.Send(41,target);
        Check((await retry.ReadUntil(1,41)).Body.AsSpan().StartsWith(new byte[]{0,22}));
        clock.Advance(10000);await Sync();
        Check(retry.Seen.Count(p=>p.Class==0 && p.Id==388)==1 && Reload().PendingTournament!=null);
        await retry.Send(41,target);
        Check((await retry.ReadUntil(1,41)).Body.AsSpan().StartsWith(new byte[]{0,19}) &&
            Reload().Coins==balance-3 && retry.Seen.Count(p=>p.Class==0 && p.Id==32 && p.Body[2]==0)==4);
        Console.WriteLine($"PASS tournament {id} three revivals, stale timers, replay, limit and ten-second loss");
        await retry.Send(455,[]);await retry.ReadUntil(1,455);await retry.Send(456,[0,0]);await retry.ReadUntil(1,456);
        await retry.Send(439,[]);await retry.ReadUntil(1,439);
        Check(retry.Seen.Any(p=>p.Class==0 && p.Id==260 && p.Body[0]==9) && Reload().PendingTournament==null);
        Console.WriteLine($"PASS tournament {id} defeat and retry eligibility with one remaining ticket");
    }

    internal static async Task EscortCargo(NativePvfArchive source,string directory,bool finish=false)
    {
        const string file="event/goldencommerce/goldencommerce.info";
        var tokens=source.Tokens(file);
        int start=NativePvfSections.FindUnique(tokens,file,"[load item]")+1;
        int paid=tokens[start+7].ScanInt(file);
        byte[] raw=NativePvfFixture.ChangeToken(source,file,tokens[start+9],71);
        if (finish) NativePvfFixture.ChangeToken(source,file,tokens[start+8],8765,raw);
        string path=Path.Combine(directory,"cargo.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> {
            [file]=raw,
            // The shipped index selects the zombie-event map. Use its companion escort map in this fixture.
            ["worldmap/golden_road.wdm"]=source.Read("worldmap/golden_load.wdm")
        });
        using var resources=new NativePvfResources(path,1);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("escort-cargo",20,1);
        var template=resources.Templates[4];
        Check(store.Create(account,"Carrier"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        var d=resources.Dungeons.Get(3054);
        var gate=(from town in resources.Towns.Towns.Values from area in town.Areas.Values
            where resources.WorldMaps.AtArea(resources.Towns,town.Id,area.Id)?.HasDungeon(d.Id)==true
            select (town,area)).First();
        WorldState Reload()=>store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State;
        var state=Reload();
        var flags=state.ClearedQuests.ToArray();
        foreach(int q in (gate.town.JobPermissions.GetValueOrDefault(role.Job) ?? gate.town.Permission).CompletedQuests) flags[q]=1;
        var supplied=LocalStore.InsertNativeItems(state,[(paid,1)],NativeItemCatalog.For(resources.Archive)).State;
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString());
        db.Open(); using var cmd=db.CreateCommand();
        cmd.CommandText="UPDATE characters SET level=50 WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id",role.Id); cmd.Parameters.AddWithValue("$state",JsonSerializer.Serialize(supplied with {
            Village=gate.town.Id,Area=gate.area.Id,Money=71,ClearedQuests=flags})); cmd.ExecuteNonQuery();
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var log=File.CreateText(Path.Combine(directory,"escort-session.log")); log.AutoFlush=true;
        await using var host=new ServerHost(resources.Archive,directory,log);
        var channel=ChannelCatalog.Enabled(resources.Archive).First(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,limit.Token);
        await client.Login(account.Login); await client.Select();
        var move=NativeTownDirectionWireSelfTest.Area((byte)gate.area.Id,5); move[0]=(byte)gate.town.Id;
        await client.Send(36,move); await client.Send(439,[]); await client.ReadUntil(1,439);
        await client.Send(15,[]); await client.ReadUntil(0,27);
        using var select=new PacketWriter(); select.U16(3054); select.Byte(checked((byte)(d.FixedDifficulty ?? 0))); select.U16(0);
        await client.Send(16,select.ToArray()); await client.ReadUntil(0,28);
        await client.Send(37,new byte[8]); var bootstrap=await client.ReadUntil(0,476); await client.ReadUntil(0,30);
        await client.Send(547,[]); Check((await client.ReadUntil(1,547)).Body[1]==23);
        using var order=new PacketWriter(); order.I32(paid);
        await client.Send(546,order.ToArray()); Check((await client.ReadUntil(1,546)).Body[0]==1);
        var r=new PacketReader((await client.ReadUntil(0,479)).Body); Check(r.Byte()==1 && r.U16()!=0 && r.I32()==paid);
        await client.Send(546,order.ToArray()); Check((await client.ReadUntil(1,546)).Body[0]==1);
        await client.Send(547,[]); Check((await client.ReadUntil(1,547)).Body[0]==1); await client.ReadUntil(0,480);
        var saved=Reload();
        Check(saved.Money==0 && !saved.Items.Any(i=>i.ItemId==paid) && saved.UsedDungeonEntries.GetValueOrDefault(d.Id)==1);
        if (finish)
        {
            var maze=d.Mazes.First();
            var scene=NativeDungeonSceneLoader.Load(resources.Archive,role.Job,d,maze,maze.Starts.First(),maze.Bosses.First(),resources.Maps);
            var route=NativeNetworkGlobalTutorialSelfTest.Route(scene);
            ushort uid=BitConverter.ToUInt16(bootstrap.Body,1);
            await client.Send(548,[100]); // early report must not become the final result
            for(int i=1;i<route.Count;i++)
            {
                var from=route[i-1]; var to=route[i];
                byte action=(to.X-from.X,to.Y-from.Y) switch { (1,0)=>0,(-1,0)=>1,(0,1)=>2,(0,-1)=>3,_=>throw new InvalidDataException() };
                using var w=new PacketWriter(); w.U16(uid); w.Byte((byte)to.X); w.Byte((byte)to.Y); w.Zeros(12); w.Byte(action);
                await client.Send(541,w.ToArray());
                var echo=await client.ReadUntil(0,476);
                Check(echo.Body[22]==action && BitConverter.ToUInt16(echo.Body,1)==uid);
                if(i==route.Count-1)
                {
                    cmd.CommandText="CREATE TRIGGER fail_escort BEFORE INSERT ON native_mail BEGIN SELECT RAISE(ABORT,'fixture'); END";
                    cmd.ExecuteNonQuery();
                    await client.Send(548,[73]);
                }
                await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(to.X,to.Y));
                await client.ReadUntil(0,29);
                await client.Send(37,new byte[8]); await client.ReadUntil(0,476); await client.ReadUntil(0,30);
            }
            await client.Send(439,[]); await client.ReadUntil(1,439);
            Check(Reload().LastEscortReward==null);
            cmd.CommandText="DROP TRIGGER fail_escort"; cmd.ExecuteNonQuery();
            var receipt=new PacketReader((await client.ReadUntil(0,481)).Body);
            Check(receipt.I32()==8765*73/100 && receipt.Byte()==73 && receipt.U32()!=0);
            await client.ReadUntil(0,34); await client.ReadUntil(0,35);
            await client.Send(548,[73]); await client.Send(439,[]); await client.ReadUntil(1,439);
            cmd.CommandText="SELECT COUNT(*) FROM native_mail WHERE receiver_id=$id AND money=6398";
            Check((long)cmd.ExecuteScalar()! == 1 && Reload().LastEscortReward!=null);
            Console.WriteLine("PASS escort settlement: distinct cart steps across route, terminal report before final room, retry, one posted gold reward and score");
        }
        Console.WriteLine("PASS escort admission, quota debit, paid cargo at PVF fee 71, duplicate select, incomplete refusal and start");
    }

    internal static void EscortRooms(NativePvfArchive source,string directory)
    {
        var index = NativeDungeonCatalog.For(source);
        string script = "dungeon/"+index.Index[3054];
        var tokens = source.Tokens(script);
        int at = NativePvfSections.FindUnique(tokens,script,"[map move monster]")+1;
        byte[] data = source.Read(script);
        while (tokens[at].Type!=5)
        {
            NativePvfFixture.ChangeToken(source,script,tokens[at+5],344,data);
            at+=13;
        }
        string path = Path.Combine(directory,"escort.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [script]=data });
        using var resources = new NativePvfResources(path,1);
        foreach (int id in new[]{3054,3056,3057})
        {
            var d = resources.Dungeons.Get(id);
            var maze = d.Mazes.First();
            var scene = NativeDungeonSceneLoader.Load(resources.Archive,3,d,maze,maze.Starts.First(),maze.Bosses.First(),resources.Maps);
            var cart = scene.EscortCart ?? throw new InvalidDataException("护送车缺失。");
            var run = new TutorialRun(scene,700,monsterDrops:NativeTutorialMonsterDropGenerator.For(resources.Archive));
            for (int room=0;room<2;room++)
            {
                var packets = run.RoomLoadedPackets();
                Check(packets.Length==2 && packets[0].Id==476 && packets[1].Id==30);
                var r = new PacketReader(packets[0].Body);
                Check(r.Byte()==1 && r.U16()==700 && r.I32()==cart.Monster && r.U16()==cart.Level);
                Check(r.I32()==(id==3054 ? 344 : cart.X) && r.I32()==cart.Y && r.I32()==cart.Z);
                Check(r.Byte()==0 && r.Byte()==5 && !run.Current.Monsters.ContainsKey(700));
                if (room==0)
                {
                    run.FinishLoading();
                    Check(run.Move(new((byte)(run.Current.X+1),(byte)run.Current.Y,0))==0);
                }
            }
        }
        Console.WriteLine("PASS escort cart: three PVF dungeons, changed spawn position, stable UID, two consecutive room bootstraps");
    }

    internal static async Task EscortEntry(NativePvfArchive source,string directory)
    {
        var clock=new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var template=CharacterTemplates.Load(source)[4];
        var town=NativeTownCatalog.For(source).Towns[2];
        var routes=NativeGoldenCommerce.For(source);
        string path=Path.Combine(directory,"native85.db");
        var store=new LocalStore(path);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path}.ToString());
        db.Open();
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var trace=new StringWriter();
        await using var host=new ServerHost(source,directory,trace,clock);
        var channel=ChannelCatalog.Enabled(source).Single(c=>c.ChannelId==11);
        foreach(var (id,suffix) in new[]{(3054,"3054"),(3056,"3056"),(3057,"3057"),(3054,"Late"),(3054,"Load"),(3057,"Dead")})
        {
            bool lateCart=suffix is "Late" or "Load";
            var account=store.Login($"escort{suffix}",20,1);
            Check(store.Create(account,"Carrier"u8.ToArray().Concat(System.Text.Encoding.ASCII.GetBytes(suffix)).ToArray(),template)==0);
            var role=store.Characters(account.Id).Single();
            store.SetTutorialFlag(account.Id,role.Id,31);
            WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,source).State;
            var original=Load();
            foreach(int quest in (town.JobPermissions.GetValueOrDefault(role.Job) ?? town.Permission).CompletedQuests)
                original.ClearedQuests[quest]=1;
            using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$level",routes.Routes[id].Minimum);cmd.Parameters.AddWithValue("$id",role.Id);
            cmd.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(original with {Village=town.Id}));
            Check(cmd.ExecuteNonQuery()==2);
            await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,limit.Token);
            await client.Login(account.Login);await client.Select();
            async Task Sync(){await client.Send(439,[]);await client.ReadUntil(1,439);}
            var move=NativeTownDirectionWireSelfTest.Area(0,5);move[0]=(byte)town.Id;
            await client.Send(36,move);await Sync();
            Check(Load() is {Village:2,Area:0});
            await client.Send(15,[]);await Sync();
            Check(client.Seen.Any(p=>p.Class==0 && p.Id==27));
            var d=NativeDungeonCatalog.For(source).Get(id);
            using var pick=new PacketWriter();pick.U16((ushort)id);pick.Byte((byte)d.FixedDifficulty!.Value);pick.U16(0);
            await client.Send(16,pick.ToArray());await Sync();
            if(!client.Seen.Any(p=>p.Class==0 && p.Id==28))
                throw new InvalidDataException($"赫顿玛尔黄金之路 {id} 进图失败。"+trace.ToString()[^Math.Min(650,trace.GetStringBuilder().Length)..]);
            await client.Send(37,new byte[8]);var spawn=await client.ReadUntil(0,476);await client.ReadUntil(0,30);
            await client.Send(546,BitConverter.GetBytes(routes.Default(id).Item));Check((await client.ReadUntil(1,546)).Body[0]==1);
            await client.ReadUntil(0,479);await client.Send(547,[]);Check((await client.ReadUntil(1,547)).Body[0]==1);
            await client.ReadUntil(0,480);
            Check(Load().UsedDungeonEntries[id]==1 && Load().Fatigue==original.Fatigue);
            Console.WriteLine($"PASS Hendon 2/0 escort {id}: PVF gate, minimum level, free cargo, start, quota and fatigue");
            int mark=client.Seen.Count;
            int other=routes.Routes[id].Choices.First(item=>item!=routes.Default(id).Item);
            await client.Send(546,BitConverter.GetBytes(other));await Sync();
            var conflict=client.Seen.Skip(mark).Where(p=>p.Id is 480 or 546).ToArray();
            if(conflict.Length!=2 || conflict[0].Class!=0 || conflict[0].Id!=480 || conflict[1].Id!=546 ||
                !conflict[1].Body.AsSpan().StartsWith(new byte[]{0,23}) || Load().Money!=original.Money)
                throw new InvalidDataException($"护送 {id} 发车后选货冲突应先关闭选择窗口再拒绝，实际 {string.Join(',',conflict.Select(p=>p.Id))}");
            var maze=d.Mazes.First();
            var scene=NativeDungeonSceneLoader.Load(source,role.Job,d,maze,maze.Starts.First(),maze.Bosses.First(),NativeMapCatalog.For(source));
            var route=NativeNetworkGlobalTutorialSelfTest.Route(scene);
            ushort uid=BitConverter.ToUInt16(spawn.Body,1);
            for(int step=1;step<route.Count;step++)
            {
                var from=route[step-1];var to=route[step];
                byte action=(to.X-from.X,to.Y-from.Y) switch { (1,0)=>0,(-1,0)=>1,(0,1)=>2,(0,-1)=>3,_=>throw new InvalidDataException() };
                using var moveCart=new PacketWriter();
                moveCart.U16(uid);moveCart.Byte((byte)to.X);moveCart.Byte((byte)to.Y);moveCart.Zeros(12);moveCart.Byte(action);
                if(lateCart && step==route.Count-1)
                {
                    await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(to.X,to.Y));await client.ReadUntil(0,29);
                    if(suffix=="Load")
                    {
                        mark=client.Seen.Count;
                        await client.Send(541,moveCart.ToArray());await client.Send(548,[73]);await Sync();
                        if(client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id is 476 or 481) || Load().LastEscortReward!=null)
                            throw new InvalidDataException("护送终房加载完成前不应抢发货车或奖励");
                        await client.Send(37,new byte[8]);await client.ReadUntil(0,476);await client.ReadUntil(0,30);await Sync();
                        if(client.Seen.Skip(mark).Count(p=>p.Class==0 && p.Id==481)!=1)
                            throw new InvalidDataException("黄金之路换房加载期间丢失了最后一步与一次性车况");
                        Console.WriteLine("PASS final cart step during loading, one-shot report paid after bootstrap");
                        break;
                    }
                    await client.Send(37,new byte[8]);await client.ReadUntil(0,476);await client.ReadUntil(0,30);
                    mark=client.Seen.Count;
                    await client.Send(548,[73]);
                    byte[] wrong=moveCart.ToArray();wrong[16]=(byte)(action^1);
                    await client.Send(541,wrong);await Sync();
                    if(client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id is 476 or 481) || Load().LastEscortReward!=null)
                        throw new InvalidDataException("黄金之路终房错误方向不能代替货车到达");
                    await client.Send(541,moveCart.ToArray());await Sync();
                    if(client.Seen.Skip(mark).Count(p=>p.Class==0 && p.Id==476 && p.Body[22]==action)!=1 ||
                        client.Seen.Skip(mark).Count(p=>p.Class==0 && p.Id==481)!=1)
                        throw new InvalidDataException("黄金之路终房先加载后收到合法货车方向，未按已上报的车况结算");
                    Console.WriteLine("PASS terminal room before cart, queued report, wrong direction rejected and late movement accepted");
                    break;
                }
                await client.Send(541,moveCart.ToArray());var echo=await client.ReadUntil(0,476);
                Check(echo.Body[22]==action && BitConverter.ToUInt16(echo.Body,1)==uid);
                await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(to.X,to.Y));await client.ReadUntil(0,29);
                await client.Send(37,new byte[8]);await client.ReadUntil(0,476);await client.ReadUntil(0,30);
            }
            byte[]? fallen=null;
            if(suffix=="Dead")
            {
                await client.Send(40,[1,0,2,0]);
                fallen=(await client.ReadUntil(0,32)).Body[..2];
            }
            if(!lateCart) await client.Send(548,[73]);
            var paid=new PacketReader((lateCart ? client.Seen.Single(p=>p.Class==0 && p.Id==481) : await client.ReadUntil(0,481)).Body);
            int gold=routes.Default(id).Value*73/100;
            Check(paid.I32()==gold && paid.Byte()==73 && paid.U32()!=0);
            if(lateCart)
            {
                Check(client.Seen.Skip(mark).Count(p=>p.Class==0 && p.Id==34)==1 && client.Seen.Skip(mark).Count(p=>p.Class==0 && p.Id==35)==1);
            }
            else { await client.ReadUntil(0,34);await client.ReadUntil(0,35); }
            mark=client.Seen.Count;
            await client.Send(546,BitConverter.GetBytes(routes.Default(id).Item));
            await client.Send(547,[]);await client.Send(548,[73]);await Sync();
            var late=client.Seen.Skip(mark).ToArray();
            foreach(int command in new[]{546,547})
                if(!late.Single(p=>p.Class==1 && p.Id==command).Body.AsSpan().StartsWith(new byte[]{0,23}))
                    throw new InvalidDataException($"护送 {id} 已结算后仍接受 CMD{command}");
            Check(!late.Any(p=>p.Class==0 && p.Id is 479 or 480 or 481));
            cmd.CommandText="SELECT COUNT(*) FROM native_mail WHERE receiver_id=$id AND money=$money";
            cmd.Parameters.AddWithValue("$money",gold);
            Check((long)cmd.ExecuteScalar()! == 1 && Load().LastEscortReward!=null && Load().UsedDungeonEntries[id]==1);
            int menu=client.Seen.Count;
            if(id==3056)
            {
                await client.Send(40,[1,0,2,0]);await Sync();
                if(client.Seen.Skip(menu).Any(p=>p.Class==0 && p.Id==32) ||
                    !client.Seen.Skip(menu).Any(p=>p.Class==1 && p.Id==40 && p.Body.AsSpan().StartsWith(new byte[]{0,18})))
                    throw new InvalidDataException("黄金之路发奖后错误接受迟到的阵亡请求");
            }
            if(fallen!=null)
            {
                int coins=Load().Coins;
                await client.Send(41,fallen);
                if(!(await client.ReadUntil(1,41)).Body.AsSpan().StartsWith(new byte[]{0,19}) || Load().Coins!=coins)
                    throw new InvalidDataException("黄金之路结算后未拒绝复活或错误扣币");
                clock.Advance(10000);await Sync();
                if(client.Seen.Skip(menu).Any(p=>p.Class==0 && p.Id==24))
                    throw new InvalidDataException("黄金之路已结算仍按阵亡计时回城");
                menu=client.Seen.Count;
            }
            await client.Send(72,[2,2]);await Sync();
            if(!client.Seen.Skip(menu).Any(p=>p.Class==1 && p.Id==72 && p.Body.AsSpan().StartsWith(new byte[]{1,2,2})))
                throw new InvalidDataException($"黄金之路 {id} 已发奖但未响应返回菜单");
            int wait=60000;
            if(id!=3057)
            {
                byte choice=id==3054 ? (byte)2 : (byte)1;
                wait=choice==2 ? 1000 : 3000;
                await client.Send(72,[1,choice]);await Sync();
                Check(client.Seen.Last(p=>p.Class==1 && p.Id==72).Body.AsSpan().StartsWith(new byte[]{1,1,choice}));
            }
            clock.Advance(wait-1-(fallen!=null ? 10000 : 0));await Sync();
            if(id!=3057) { await client.Send(72,[1,1]);await Sync(); }
            Check(!client.Seen.Skip(menu).Any(p=>p.Class==0 && p.Id==24));
            clock.Advance(1);await Sync();
            if(client.Seen.Skip(menu).Count(p=>p.Class==0 && p.Id==24)!=1 ||
                client.Seen.Skip(menu).Any(p=>p.Class==0 && p.Id is 33 or 481) || (long)cmd.ExecuteScalar()! != 1)
                throw new InvalidDataException($"黄金之路 {id} 未按 {wait} ms 正常返回，或重复发奖");
            Console.WriteLine($"PASS escort {id}: CMD72 menu and return at {wait} ms, no weakness or duplicate reward");
            Console.WriteLine($"PASS escort {id}: conflict closes picker, terminal settlement, one {gold} gold mail and no late restart");
        }
        await EscortDuo(source,store,db,host,clock,limit.Token,false);
        await EscortDuo(source,store,db,host,clock,limit.Token,false,leave:true);
        string changed=Directory.CreateDirectory(Path.Combine(directory,"escort-benefits")).FullName;
        const string parameter="etc/serverparameter.etc";
        string variant=Path.Combine(changed,"escort-benefits.pvf");
        NativePvfFixture.Write(source,variant,new Dictionary<string,byte[]> {
            [parameter]=NativePvfFixture.ChangeAfter(source,parameter,"[pc room party exp bonus rate]",1,1)
        });
        using var updated=new NativePvfArchive(variant);
        var revisedStore=new LocalStore(Path.Combine(changed,"native85.db"),clock);
        using var revisedDb=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=Path.Combine(changed,"native85.db")}.ToString());
        revisedDb.Open();
        await using var revisedHost=new ServerHost(updated,changed,trace,clock);
        await EscortDuo(updated,revisedStore,revisedDb,revisedHost,clock,limit.Token,true);
        await EscortDuo(updated,revisedStore,revisedDb,revisedHost,clock,limit.Token,true,partyEvent:true);
    }

    private static async Task EscortDuo(NativePvfArchive source,LocalStore store,SqliteConnection db,ServerHost host,
        NativeNetworkRecoverySelfTest.ManualTime clock,CancellationToken token,bool pc,bool leave=false,bool partyEvent=false)
    {
        using var settings=new NativePvfResources(source.Path,1);
        var template=settings.Templates[4];
        var town=settings.Towns.Towns[2];
        var routes=settings.GoldenCommerce;
        var channel=settings.Channels.Single(c=>c.ChannelId==11);
        const int routeId=3054;
        var definition=NativeDungeonCatalog.For(source).Get(routeId);
        var cargo=routes.Default(routeId);
        int paidItem=routes.Routes[routeId].Choices.Single(i=>i!=cargo.Item);
        var premium=routes.Cargo(routeId,paidItem)!;
        await using var leader=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await using var partner=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        var peers=new[]{leader,partner};
        async Task SyncPeer(NativeNetworkRecoverySelfTest.Client peer)
        {
            await peer.Send(439,[]); await peer.ReadUntil(1,439);
        }
        var roles=new List<LocalCharacter>();
        foreach(var peer in peers)
        {
            string name=peer==leader ? "RoadChief" : "RoadAlly";
            if(leave) name+="B";
            if(partyEvent) name+="C";
            var account=store.Login(name,20,1);
            Check(store.Create(account,System.Text.Encoding.ASCII.GetBytes(name),template)==0);
            var role=store.Characters(account.Id).Single();
            roles.Add(role);store.SetTutorialFlag(account.Id,role.Id,31);
            var state=store.LoadCharacter(account.Id,role.Id,template,source).State;
            foreach(int quest in (town.JobPermissions.GetValueOrDefault(role.Job) ?? town.Permission).CompletedQuests)
                state.ClearedQuests[quest]=1;
            if(peer==partner) state=LocalStore.InsertNativeItems(state,[(paidItem,1)],NativeItemCatalog.For(source)).State;
            using var setup=db.CreateCommand();
            setup.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            setup.Parameters.AddWithValue("$level",routes.Routes[routeId].Minimum);setup.Parameters.AddWithValue("$id",role.Id);
            setup.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(state with {Village=town.Id,Money=premium.Fee}));
            Check(setup.ExecuteNonQuery()==2);
            if(pc) store.GmPcRoomDay(role,settings);
            if(partyEvent && peer==leader)
            {
                setup.CommandText="INSERT INTO gm_manifest(m_id,level) VALUES($account,1)";
                setup.Parameters.AddWithValue("$account",account.Id);setup.ExecuteNonQuery();
            }
            await peer.Login(account.Login);await peer.Select();
            var travel=NativeTownDirectionWireSelfTest.Area(0,5);travel[0]=(byte)town.Id;
            await peer.Send(36,travel);await SyncPeer(peer);
            using var network=new PacketWriter();network.Byte(1);network.U32(0x7f000001);network.U32(0x7f000001);
            network.U16(9100);network.I32(1400);network.Dstr([]);
            await peer.Send(2,network.ToArray());await peer.ReadUntil(1,2);
        }
        ushort partnerUid=BitConverter.ToUInt16(partner.Seen.First(p=>p.Class==0 && p.Id==2 && p.Body[0]==1).Body,3);
        var options=NativeGameOptionPackets.Defaults();
        options[6]=0; // Fresh accounts have not yet accepted invitations.
        using var allow=new PacketWriter();allow.I32(NativeGameOptionPackets.PayloadBytes);
        foreach(var value in options) allow.U16((ushort)value);
        await partner.Send(197,allow.ToArray());await SyncPeer(partner);
        using var invite=new PacketWriter();invite.U16(partnerUid);invite.Byte(0);invite.I32(9);invite.U16(7);
        await leader.Send(10,invite.ToArray());
        using var accept=new PacketWriter();accept.U16(BitConverter.ToUInt16((await partner.ReadUntil(0,7)).Body));accept.Byte(0);accept.I32(9);
        await partner.Send(11,accept.ToArray());await leader.ReadUntil(0,8);
        await leader.Send(15,[]);foreach(var peer in peers) await peer.ReadUntil(0,27);
        using var select=new PacketWriter();select.U16(routeId);select.Byte((byte)definition.FixedDifficulty!.Value);select.U16(0);
        await leader.Send(16,select.ToArray());
        async Task LoadRoom()
        {
            foreach(var peer in peers) { await peer.ReadUntil(0,29);await peer.Send(37,new byte[8]); }
            foreach(var peer in peers) { await peer.ReadUntil(0,476);await peer.ReadUntil(0,30); }
        }
        await LoadRoom();
        foreach(var peer in peers)
        {
            await peer.Send(546,BitConverter.GetBytes(peer==leader ? cargo.Item : paidItem));
            Check((await peer.ReadUntil(1,546)).Body[0]==1);
        }
        await leader.Send(547,[]);foreach(var peer in peers) await peer.ReadUntil(0,480);
        if(partyEvent)
        {
            var start=settings.GameMasterCommands.StartMode ?? throw new InvalidDataException("测试 PVF 未定义 GM 模式指令");
            foreach(string text in new[]{start,"startevent 24 50"})
            {
                using var gm=new PacketWriter();gm.Ascii("//"+text);
                await leader.Send(176,gm.ToArray());await SyncPeer(leader);
            }
        }
        bool killed=false;
        ushort cartUid=BitConverter.ToUInt16(leader.Seen.Last(p=>p.Class==0 && p.Id==476).Body,1);
        var layout=definition.Mazes.First();
        var pathToEnd=NativeNetworkGlobalTutorialSelfTest.Route(NativeDungeonSceneLoader.Load(source,roles[0].Job,definition,
            layout,layout.Starts.First(),layout.Bosses.First(),NativeMapCatalog.For(source)));
        for(int i=1;i<pathToEnd.Count;i++)
        {
            var room=leader.Seen.Last(p=>p.Class==0 && p.Id==29).Body;
            if(pc && !killed && room[16]>0)
            {
                await leader.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(BitConverter.ToUInt16(room,23),false));
                foreach(var peer in peers) await peer.ReadUntil(0,38);
                killed=true;
            }
            var from=pathToEnd[i-1];var to=pathToEnd[i];
            byte action=(to.X-from.X,to.Y-from.Y) switch { (1,0)=>0,(-1,0)=>1,(0,1)=>2,(0,-1)=>3,_=>throw new InvalidDataException() };
            using var step=new PacketWriter();step.U16(cartUid);step.Byte((byte)to.X);step.Byte((byte)to.Y);step.Zeros(12);step.Byte(action);
            await leader.Send(541,step.ToArray());foreach(var peer in peers) await peer.ReadUntil(0,476);
            await leader.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(to.X,to.Y));await LoadRoom();
        }
        int Experience(LocalCharacter role)=>store.LoadCharacter(role.AccountId,role.Id,template,source).State.Experience;
        int[] before=roles.Select(Experience).ToArray();
        await leader.Send(548,[73]);await leader.ReadUntil(0,35);
        await leader.Send(72,[1,2]);await SyncPeer(leader);
        Check(!leader.Seen.Any(p=>p.Class==1 && p.Id==72));
        if(leave)
        {
            int afterClaim=leader.Seen.Count;
            await leader.Send(40,[1,0,2,0]);await SyncPeer(leader);
            if(leader.Seen.Skip(afterClaim).Any(p=>p.Class==0 && p.Id==32) ||
                !leader.Seen.Skip(afterClaim).Any(p=>p.Class==1 && p.Id==40 && p.Body.AsSpan().StartsWith(new byte[]{0,19})))
                throw new InvalidDataException("组队护送已结算后仍接受阵亡");
            await leader.Send(42,[]);await leader.ReadUntil(0,24);
            var role=roles[1];
            Guid? Paid()=>store.LoadCharacter(role.AccountId,role.Id,template,source).State.LastEscortReward;
            await partner.Send(548,[75]);await SyncPeer(partner);
            if(Paid()!=null || partner.Seen.Any(p=>p.Class==0 && p.Id==481))
                throw new InvalidDataException("先领奖成员离开后错误接受 73% 与 75% 两份冲突报告");
            await partner.Send(548,[74]);await partner.ReadUntil(0,35);
            await partner.Send(548,[74]);await SyncPeer(partner);
            var receipt=partner.Seen.Single(p=>p.Class==0 && p.Id==481).Body;
            Check(Paid()!=null && receipt[4]==73 && BitConverter.ToInt32(receipt)==premium.Value*73/100);
            clock.Advance(60000);await partner.Send(439,[]);await partner.ReadUntil(0,24);
            Console.WriteLine("PASS escort 73% reporter left: 75% denied, 74% paid once at 73%, remaining member returned");
            return;
        }
        await partner.Send(548,[73]);await partner.ReadUntil(0,35);await SyncPeer(partner);
        await partner.Send(72,[1,2]);
        foreach(var peer in peers) Check((await peer.ReadUntil(1,72)).Body.AsSpan().StartsWith(new byte[]{0,8,2}));
        await leader.Send(72,[1,2]);
        foreach(var peer in peers) Check((await peer.ReadUntil(1,72)).Body.AsSpan().StartsWith(new byte[]{1,1,2}));
        var marks=peers.Select(p=>p.Seen.Count).ToArray();
        clock.Advance(999);
        foreach(var peer in peers)
        {
            await SyncPeer(peer);
            Check(!peer.Seen.Skip(marks[Array.IndexOf(peers,peer)]).Any(p=>p.Class==0 && p.Id==24));
        }
        clock.Advance(1);
        foreach(var peer in peers) await peer.Send(439,[]);
        foreach(var peer in peers)
        {
            await peer.ReadUntil(0,24);
            var role=roles[Array.IndexOf(peers,peer)];
            var saved=store.LoadCharacter(role.AccountId,role.Id,template,source).State;
            if(pc)
            {
                var reward=peer.Seen.Single(p=>p.Class==0 && p.Id==35).Body;
                int basis=BitConverter.ToInt32(reward),bonus=BitConverter.ToInt32(reward,29);
                var context=new NativeClearExpContext(1,definition.BasisLevel,routes.Routes[routeId].Minimum,2,
                    (byte)definition.FixedDifficulty.Value,partyEvent ? 0.5 : 0,definition.RiskDungeon);
                uint expected=settings.Economy.BaseClearExperience(definition,store.MonsterRewards,context);
                if(basis!=expected) throw new InvalidDataException($"黄金之路活动 24={partyEvent} 通关基础应为 {expected}，实际 {basis}");
                if(!killed || basis<=0 || bonus!=basis)
                    throw new InvalidDataException($"黄金之路同网吧经验应为 {basis}，实际 {bonus}，击杀 {killed}");
                int increase=Enumerable.Range(0,21).Where(n=>n!=2).Sum(n=>BitConverter.ToInt32(reward,4*n+(n>=4 ? 1 : 0)));
                Check(saved.Experience-before[Array.IndexOf(peers,peer)]==increase);
            }
            Check(saved.LastEscortReward!=null && saved.Money==(peer==leader ? premium.Fee : 0) && !saved.Items.Any(i=>i.ItemId==paidItem));
            Check(BitConverter.ToInt32(peer.Seen.Single(p=>p.Class==0 && p.Id==481).Body)==(peer==leader ? cargo.Value : premium.Value)*73/100);
        }
        Console.WriteLine($"PASS escort duo: paid cargo, wait for both results, manager-only CMD72 broadcast and return, PC room={pc}, event 24={partyEvent}");
    }

    internal static void EntryCounts(NativePvfArchive source,string directory)
    {
        const string table = "etc/dungeonetc/dungeonincountinfo.etc";
        var tokens = source.Tokens(table);
        int start = NativePvfSections.FindUnique(tokens,table,"[dungeon incount info]")+1;
        int target = start;
        while (tokens[target+1].ScanInt(table) != 122) target += 4;
        string path = Path.Combine(directory,"limits.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> {
            [table] = NativePvfFixture.ChangeToken(source,table,tokens[target+2],1)
        });
        using var settings = new NativePvfResources(path,1);
        var dungeon = settings.Dungeons.Get(122);
        var template = settings.Templates[5];
        var store = new LocalStore(Path.Combine(directory,"native85.db"));
        var account = store.Login("entry-count",20,1);
        Check(store.Create(account,"Quota"u8.ToArray(),template)==0);
        var role = store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        var region = (from town in settings.Towns.Towns.Values from area in town.Areas.Values
            where settings.WorldMaps.AtArea(settings.Towns,town.Id,area.Id)?.HasDungeon(dungeon.Id)==true
            select (town.Id,Area:area.Id)).First();
        var original = store.LoadCharacter(account.Id,role.Id,template,settings.Archive);
        var initial = original.State with { Village=region.Id,Area=region.Area,FatigueDayStartUtc=1 };
        if (dungeon.RequiredItem is { } ticket)
            initial = LocalStore.InsertNativeItems(initial,[(ticket.Id,ticket.Count*3)],NativeItemCatalog.For(settings.Archive)).State;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=Path.Combine(directory,"native85.db")}.ToString());
        db.Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE characters SET level=80 WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id",role.Id);
        cmd.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(initial)); cmd.ExecuteNonQuery();
        var entered = store.EnterTournament(role,settings,dungeon,0);
        Check(entered.Error==0 && store.EnterTournament(role,settings,dungeon,0).Error==245);
        var persisted = store.LoadCharacter(account.Id,role.Id,template,settings.Archive);
        var limits = NativeDungeonEntryCounts.For(settings.Archive);
        Check(limits.Remaining(persisted.State,122)==0);
        var body = WorldPackets.Detail(persisted,1,archive:settings.Archive);
        // Fresh role has no QP purchases. The two separate dungeon bytes, QP count, visibility and manage level follow the rows.
        int end = Enumerable.Range(start,tokens.Count-start).First(i=>tokens[i].Type==5);
        int size = (end-start)/4;
        var reader = new PacketReader(body[(body.Length-5-size*6-1)..]);
        Check(reader.Byte()==size);
        for (int i=start;i<end;i+=4)
        {
            int id=tokens[i+1].ScanInt(table), max=id==122 ? 1 : tokens[i+2].ScanInt(table);
            Check(reader.I32()==id && reader.Byte()==max && reader.Byte()==(id==122 ? 0 : max));
        }
        Check(limits.Remaining(persisted.State.AtFatigueDay(86401,156,settings.Quests),122)==1);
        Console.WriteLine($"PASS dungeon entry counts: {size} ordered detail rows, PVF limit 1, admission debit, persisted refusal and day reset");
    }

    internal static void Brackets(NativePvfArchive source,string directory)
    {
        string pvf=Path.Combine(directory,"tournament.pvf");
        string map="map/"+NativeCharacterInitialData.Index(source,"map/map.lst")[17100];
        var tokens=source.Tokens(map);
        int start=NativePvfSections.FindUnique(tokens,map,"[tournament enemies]")+3;
        int changed=tokens[start+1].ScanInt(map)+50;
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> {
            [map]=NativePvfFixture.ChangeToken(source,map,tokens[start+1],(uint)changed)
        });
        using var resources=new NativePvfResources(pvf,1);
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("tournament-bracket",20,1);
        var template=resources.Templates[0];
        Check(store.Create(account,"Bracket"u8.ToArray(),template)==0);
        var owner=store.LoadCharacter(account.Id,store.Characters(account.Id).Single().Id,template,resources.Archive);
        foreach(int id in new[]{120,121,122})
        {
            var dungeon=resources.Dungeons.Get(id);
            byte difficulty=checked((byte)dungeon.FixedDifficulty!.Value);
            var run=NativeTournamentRun.Prepare(resources,dungeon,owner,difficulty,new(123));
            var r=new PacketReader(run.Information());
            Check(r.U16()==id && r.Byte()==difficulty && r.Byte()==1);
            var expected=new List<int>();
            bool seenWeight=false;
            for(int round=0;round<4;round++)
            {
                Check(r.Byte()==round+1 && r.Byte()==16>>round);
                var seats=new int[16>>round];
                for(int i=0;i<seats.Length;i++)
                {
                    Check(r.Byte()==i);
                    seats[i]=r.I32(); int weight=r.U16();
                    if(id==120 && weight==changed) seenWeight=true;
                }
                int player=Array.IndexOf(seats,0);
                Check(player>=0 && seats.Count(v=>v==0)==1);
                expected.Add(seats[player^1]);
            }
            if(id==120) Check(seenWeight);
            for(int round=0;round<4;round++)
            {
                var fight=run.Matches[round];
                Check(r.Byte()==round+1 && r.U16()==fight.Uid && r.I32()==expected[round] && r.Byte()==fight.Level && r.Byte()==fight.Role);
            }
            Check(r.Remaining==0);
            var rewards=dungeon.Tournament!.Rewards(resources,run,4,true);
            Check(rewards.Cards.Length==2 && rewards.Cards.All(group=>group.Length==2) && rewards.Experience>0);
        }
        Console.WriteLine("PASS Shonan tournament: Yellow/Blue/Black separate maps, four elimination rounds, player opponents, all four opponent UIDs, changed PVF weight and victory cards");
    }
    private static void Check(bool value,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? expression=null)
    { if(!value) throw new InvalidDataException("Tournament: "+expression); }
}
