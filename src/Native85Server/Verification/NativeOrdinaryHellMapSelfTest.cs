using Microsoft.Data.Sqlite;
using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeOrdinaryHellMapSelfTest
{
    private static void VerifyObjectRoomKills(NativePvfResources resources)
    {
        foreach(var (id,x,y) in new[]{(3,0,3),(6,4,1)})
        {
            var dungeon=resources.Dungeons.Get(id);
            var maze=dungeon.Mazes.First(m=>m.Bosses.Contains((x,y)));
            var scene=NativeDungeonSceneLoader.Load(resources.Archive,0,dungeon,maze,maze.Starts[0],(x,y),resources.Maps)
                with {OrdinaryDungeon=true};
            foreach(int map in scene.BossMaps[(x,y)])
            {
                var actors=scene.Monsters[map];
                var roster=scene.Monsters.ToDictionary(p=>p.Key,p=>p.Value);
                // Pin one object spawn so the check does not depend on the map-load lottery.
                if(!actors.Any(a=>a.SpecialObjectIndex.HasValue))
                    roster[map]=[..actors,new TutorialMonster(id==3 ? 3 : 5002,4,1,100,0,0,0){SpecialObjectIndex=0}];
                var room=scene with { StartX=x,StartY=y,Monsters=roster };
                TutorialRun Start()
                {
                    var run=new TutorialRun(room,1000,monsterDrops:NativeTutorialMonsterDropGenerator.For(resources.Archive),startMapForTest:map);
                    run.FinishLoading();
                    return run;
                }
                foreach(var mode in new[]{NativeGmOperation.KillRoom,NativeGmOperation.KillEnemies,NativeGmOperation.KillAllActors})
                {
                    var run=Start();
                    var killed=run.GmKillCurrentRoom(mode);
                    foreach(var target in killed.Where(k=>NativeDungeonKillStatistics.MonsterRole(k.Monster.Kind)==3))
                        if(target.Confirmation is not [1,_,_,_] || BitConverter.ToUInt16(target.Confirmation,2)!=target.Uid ||
                           run.CheckBossDeath(new((ushort)target.Monster.Id,target.Uid,0)).Accepted)
                            throw new InvalidDataException($"GM left pending boss UID {target.Uid} in map {map}");
                    if(killed.Count(k=>k.Confirmation is [1,1,_,_])!=1 || run.GmKillCurrentRoom(mode).Count!=0)
                        throw new InvalidDataException($"GM final boss check count in map {map}");
                    if(killed.Any(k=>k.Monster.SpecialObjectIndex.HasValue) || !run.TryComplete() || run.TryComplete())
                        throw new InvalidDataException($"GM cleanup of object spawns in dungeon {id} map {map}");
                }
                var normal=Start();
                foreach(var (uid,mob) in normal.Current.Monsters.Where(p=>p.Value.Team==100 && !p.Value.IsSpecialMapActor).ToArray())
                    if(!normal.TryKill(new(uid,(ushort)mob.Id,0,0,1,0,0,0),out _)) throw new InvalidDataException($"kill {uid}");
                if(normal.HasBossCleanupTargets || !normal.TryComplete())
                    throw new InvalidDataException($"boss cleanup of object spawns in dungeon {id} map {map}");
            }
            Console.WriteLine($"PASS dungeon {id} boss ({x},{y}) GM and normal clearance, maps {string.Join(',',scene.BossMaps[(x,y)])}");
        }
    }
    private static void VerifySealExit(TutorialScene scene)
    {
        var seal = scene.SealCell!.Value;
        int map = scene.Maps[seal].Single();
        var run = new TutorialRun(scene with { StartX = seal.X, StartY = seal.Y }, 1000, startMapForTest: map);
        run.FinishLoading();
        var room = run.Current;
        ushort[] special = room.Monsters.Where(p => p.Value.HellGroupOrder != 0).Select(p => p.Key).ToArray();
        if (special.Length == 0) throw new InvalidDataException("封印房夹具没有深渊怪物。");
        foreach (var (uid, mob) in room.Monsters.Where(p => p.Value.Team == 100 && !p.Value.IsSpecialMapActor).ToArray())
        {
            if (room.Cleared || !run.TryKill(new(uid, (ushort)mob.Id, 0, 0, 1, 0, 0, 0), out _))
                throw new InvalidDataException("普通敌人必须先清理。");
        }
        if (!room.Cleared || special.Any(uid => !room.Monsters.ContainsKey(uid)))
            throw new InvalidDataException("清图应保留未击杀的封印组。");
        foreach (var (dx,dy,mask) in new[]{(1,0,1),(-1,0,4),(0,1,8),(0,-1,2)})
        {
            if ((scene.GridTypes[seal] & mask) == 0) continue;
            var move = new TutorialMoveMapRequest((byte)(seal.X + dx), (byte)(seal.Y + dy), 0);
            if (run.Move(move) != 0) continue;
            run.FinishLoading();
            Console.WriteLine($"PASS seal room {map}: left with {special.Length} unengaged Hell Party actors");
            return;
        }
        throw new InvalidDataException("封印房没有可通行的出口。");
    }

    private static async Task VerifySealDrops(NativePvfArchive archive, string directory, TutorialScene scene)
    {
        const string file = "etc/itemdropinfo_monster_hell.etc";
        var tokens = archive.Tokens(file);
        int first = NativePvfSections.FindUnique(tokens, file, "[dungeon difficulty drop prob]") + 1;
        byte[] changed = archive.Read(file);
        for (int i = first; i < tokens.Count && tokens[i].Type != 5; i += 7)
            NativePvfFixture.ChangeToken(archive, file, tokens[i + 2 + scene.Difficulty], 1000, changed);
        string path = Path.Combine(directory, "seal-drops.pvf");
        NativePvfFixture.Write(archive, path, new Dictionary<string, byte[]> { [file] = changed });
        using var modified = new NativePvfArchive(path);
        string inventoryRoot=Path.Combine(directory,"seal-inventory");
        Directory.CreateDirectory(inventoryRoot);
        var store = new LocalStore(Path.Combine(inventoryRoot, "native85.db"));
        var template = CharacterTemplates.Load(modified)[11];
        var account = store.Login("seal-loot", 20, 1);
        if (store.Create(account, "SealLoot"u8.ToArray(), template) != 0) throw new InvalidDataException("掉落夹具建角失败。");
        var role = store.Characters(account.Id).Single();
        var seal = scene.SealCell!.Value;
        int map = scene.Maps[seal].Single();
        TutorialMonster example = scene.Monsters[map].First(m => m.HellGroupOrder != 0);
        var monster = example with { Id = 1, Kind = 0, SpecificDropCount = 8 };
        var mapMonsters = scene.Monsters.ToDictionary(k => k.Key, v => v.Value);
        mapMonsters[map] = [monster, monster with { SpawnOrder = monster.SpawnOrder + 1 }];
        var fixture = scene with { ArchiveHash = modified.ContentHash, StartX = seal.X, StartY = seal.Y, Monsters = mapMonsters };
        var generator=NativeTutorialMonsterDropGenerator.CreateForTest(modified,11,new NativeItemFactory(17,1));
        var run = new TutorialRun(fixture, 1000, monsterDrops: generator, startMapForTest: map);
        run.FinishLoading();
        var ids = run.Current.Monsters.Keys.ToArray();
        var ordinaryEquipment=new List<WorldItem>();
        for (int i = 0; i < ids.Length; i++)
        {
            var death = new TutorialDieMonsterRequest(ids[i], 1, 0, 0, 0, 0, 0, 0);
            run.Current.DropLimitExcluded.Add(ids[i]);
            if (!run.CanKill(death, out var mob) || mob == null) throw new InvalidDataException("封印组成员缺失。");
            var drops = run.GenerateMonsterDrops(death, mob, scene.BasisLevel, 0, 100);
            var ground = run.PrepareGroundItems(drops, 1, amplifierResolved: true);
            var catalog = NativeItemCatalog.For(modified);
            var rows = MonsterDropPackets.DropList(ground, catalog);
            if (!run.CommitGroundItems(ground)) throw new InvalidDataException("深渊掉落未落地。");
            foreach (var drop in ground.Where(d => d.Item.ItemId > 0 && !d.Item.Stackable))
            {
                var pickup = store.PickupMonsterEquipment(account.Id, role.Id, template, modified, drop.Item);
                if (pickup.Error != 0 || !run.RemoveGroundItemAfterCommit(drop.UniqueId, drop))
                    throw new InvalidDataException($"深渊掉落拾取失败 {drop.Item.ItemId} / {pickup.Error}");
                var definition=catalog.Get(drop.Item.ItemId);
                if (!definition.IsCreatureArtifact)
                {
                    var stored=store.LoadCharacter(account.Id,role.Id,template,modified).State.Items
                        .Single(item=>item.Location=="main" && item.Slot==pickup.DestinationSlot);
                    int row=1+Array.IndexOf(ground,drop)*29;
                    if (BitConverter.ToInt32(rows,row+7)!=stored.AdditionalInfo || stored!=
                        (drop.Item with {Location="main",Slot=pickup.DestinationSlot}))
                        throw new InvalidDataException($"深渊装备 {stored.ItemId} 的地面、拾取与重载记录不一致。");
                    ordinaryEquipment.Add(stored);
                    continue;
                }
                var saved = store.LoadCharacter(account.Id, role.Id, template, modified).State;
                var page = WorldPackets.CreatureFeedList(saved, pickup.DestinationSlot);
                if (pickup.NotificationCategory != 7 || pickup.DestinationSlot is < 140 or > 188
                    || page[0] != 7 || BitConverter.ToInt32(page, 5) != drop.Item.ItemId)
                    throw new InvalidDataException("重载后的宠物装备背包与拾取回执不符。");
                Console.WriteLine($"PASS seal artifact {drop.Item.ItemId}: ground row, pickup and persisted pet inventory slot {pickup.DestinationSlot}");
            }
            int equipment = drops.Count(item => !item.Stackable);
            if ((i == 0 && equipment != 0) || (i == 1 && equipment == 0))
                throw new InvalidDataException($"封印组击杀 {i+1} 装备数异常 {equipment}。");
            if (!run.TryKill(death, out _) || run.CanKill(death, out _)) throw new InvalidDataException("深渊死亡重放。");
            if (i == 1) Console.WriteLine($"PASS final Hell Party group kill on drop-limited map: {equipment} equipment drops; duplicate death rejected");
        }
        if (!ordinaryEquipment.Any(item=>item.AdditionalInfo>1))
            throw new InvalidDataException($"深渊组末普通装备未得到原型随机附加值，实际 {string.Join(',',ordinaryEquipment.Select(item=>$"{item.ItemId}={item.AdditionalInfo}"))}。");
        var prototype=NativeItemCatalog.For(modified).Get(ordinaryEquipment[0].ItemId);
        var seeded=new NativeItemFactory(17,1).CreateHellEquipment(prototype,100,modified);
        if (seeded.AdditionalInfo!=new NativeLibcRandom(1).GetRandInt(0) || seeded.Durability!=prototype.Durability)
            throw new InvalidDataException("深渊装备原型附加值与原生种子首抽或满耐久不符。");
        using var log=new StringWriter();
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host=new ServerHost(modified,inventoryRoot,log);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,ChannelCatalog.Enabled(modified).Single(c=>c.ChannelId==11),deadline.Token);
        await client.Login(account.Login);await client.Select();
        var inventory=client.Seen.Single(p=>p.Class==0 && p.Id==13 && p.Body[0]==0);
        foreach(var item in ordinaryEquipment)
        {
            using var prefix=new PacketWriter();
            prefix.U16((ushort)item.Slot);prefix.I32(item.ItemId);prefix.I32(item.AdditionalInfo);
            prefix.Byte(item.Attributes);prefix.U16((ushort)item.Durability);prefix.Byte(item.SealState);
            if(inventory.Body.AsSpan().IndexOf(prefix.ToArray())<0)
                throw new InvalidDataException($"选角背包缺少深渊装备 {item.ItemId} 的原始实例字段。");
        }
        Console.WriteLine($"PASS final Hell Party equipment: {ordinaryEquipment.Count} prototype seeds, ground/pickup/selection, seed 1 gives {seeded.AdditionalInfo}; PVF {modified.ContentHash}");
    }

    internal static async Task DragonRanking(NativePvfArchive source,string directory)
    {
        const string refill="etc/chn_server_limititemusageinfo.etc";
        var map=NativeWorldMapCatalog.For(source).Maps[98];
        if(map.HasDungeon(3539)) throw new InvalidDataException("rank fixture expects the packaged map without trial entry");
        var row=source.Tokens(map.Resource).Single(t=>t.Type==2 && t.Integer==3538);
        var daily=NativePvfFixture.ChangeAfter(source,refill,"[refill item]",4,10002519);
        NativePvfFixture.ChangeAfter(source,refill,"[refill item]",5,2,daily);
        var path=Path.Combine(directory,"dragon-trial.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]>{[map.Resource]=NativePvfFixture.ChangeToken(source,map.Resource,row,3539),[refill]=daily});
        using var variant=new NativePvfArchive(path);
        await Run(variant,directory,ranking:true);
        VerifyDragonRankingOrder(variant,directory);
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var restoredHost=new ServerHost(source,directory,TextWriter.Null);
        await using var restoredClient=await NativeNetworkRecoverySelfTest.Client.Connect(restoredHost,
            ChannelCatalog.Enabled(source).Single(c=>c.ChannelId==11),deadline.Token);
        await restoredClient.Login("rank-order-0");await restoredClient.Select();
        await restoredClient.Send(696,[1,0]);
        var restored=new PacketReader((await restoredClient.ReadUntil(1,696)).Body);
        if(restored.Byte()!=1 || restored.Byte()!=100) throw new InvalidDataException("reopened Dragon board size");
        for(int place=1;place<=100;place++) {restored.Dstr(29);restored.Bytes(4);restored.I32();}
        if(restored.I32()!=2000000 || restored.I32()!=102) throw new InvalidDataException("reopened Dragon personal record");
        Console.WriteLine($"PASS Dragon time attack isolated entry and ticket PVF {variant.ContentHash}");
    }

    private static void VerifyDragonRankingOrder(NativePvfArchive archive,string directory)
    {
        var time=new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        string path=Path.Combine(directory,"native85.db");
        var store=new LocalStore(path,time);
        var template=CharacterTemplates.Load(archive)[0];
        LocalCharacter NewRunner(int number)
        {
            var account=store.Login($"rank-order-{number}",20,1);
            if(store.Create(account,System.Text.Encoding.ASCII.GetBytes($"Rank{number:D3}"),template)!=0)
                throw new InvalidDataException("Create Dragon ranking role "+number);
            return store.Characters(account.Id).Single();
        }
        var slow=NewRunner(0);
        var result=new NativeDungeonResult(3539,2,2000000,0,0,95,false);
        void Score(LocalCharacter role, NativeDungeonResult score)=>store.RecordDungeonBestTime(role.AccountId,role.Id,template,archive,score);
        var account=store.Login("DragonRank",20,1);
        var real=store.Characters(account.Id).Single();
        int original=store.LoadCharacter(account.Id,real.Id,template,archive).State.DragonTimeAttack!.Milliseconds;
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path}.ToString());
        db.Open();using var sql=db.CreateCommand();
        sql.CommandText="UPDATE characters SET name=$newName WHERE id=$id";
        sql.Parameters.AddWithValue("$newName","Renamed"u8.ToArray());sql.Parameters.AddWithValue("$id",real.Id);
        if(sql.ExecuteNonQuery()!=1) throw new InvalidDataException("Dragon ranking rename fixture");
        Score(real,result with {ClearMilliseconds=original});Score(real,result with {ClearMilliseconds=original+1});
        var old=store.LoadCharacter(account.Id,real.Id,template,archive).State.DragonTimeAttack!;
        if(!old.Name.SequenceEqual(real.Name) || old.Milliseconds!=original) throw new InvalidDataException("equal/slower run replaced best identity");
        Score(slow,result with {Difficulty=1});Score(slow,result with {DungeonId=3538});
        Score(slow,result with {QuestMaze=true});Score(slow,result with {ClearMilliseconds=0});
        if(store.LoadCharacter(slow.AccountId,slow.Id,template,archive).State.DragonTimeAttack!=null)
            throw new InvalidDataException("out-of-scope score entered Dragon ranking");
        sql.CommandText="CREATE TRIGGER reject_dragon_best BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'dragon ranking fixture'); END";
        sql.ExecuteNonQuery();
        try {Score(real,result with {ClearMilliseconds=original-1});throw new InvalidDataException("Dragon ranking expected storage failure");}
        catch(SqliteException e) when(e.SqliteExtendedErrorCode==1811) { }
        finally {sql.CommandText="DROP TRIGGER reject_dragon_best";sql.ExecuteNonQuery();}
        if(store.LoadCharacter(account.Id,real.Id,template,archive).State.DragonTimeAttack!.Milliseconds!=original)
            throw new InvalidDataException("Dragon best escaped rollback");
        Score(real,result with {ClearMilliseconds=original-1});
        var improved=store.LoadCharacter(account.Id,real.Id,template,archive).State.DragonTimeAttack!;
        if(!improved.Name.AsSpan().SequenceEqual("Renamed"u8) || improved.Milliseconds!=original-1)
            throw new InvalidDataException("better time did not capture current identity");
        Score(slow,result);
        var tiedA=NewRunner(1);var tiedB=NewRunner(2);var tiedC=NewRunner(3);
        int tied=1000000;
        Score(tiedC,result with {ClearMilliseconds=tied});
        time.Advance(1000);Score(tiedB,result with {ClearMilliseconds=tied});Score(tiedA,result with {ClearMilliseconds=tied});
        for(int n=4;n<=100;n++) Score(NewRunner(n),result with {ClearMilliseconds=tied+n});
        var board=new PacketReader(new LocalStore(path).DragonRanking(slow.Id,0));
        if(board.Byte()!=1 || board.Byte()!=100) throw new InvalidDataException("Dragon ranking top 100");
        var ties=new List<string>();
        for(int n=0;n<100;n++)
        {
            var name=board.Ascii(29);board.Bytes(4);if(board.I32()==tied) ties.Add(name);
        }
        if(!ties.SequenceEqual(new[]{"Rank003","Rank001","Rank002"}) || board.I32()!=result.ClearMilliseconds || board.I32()!=102)
            throw new InvalidDataException("Dragon ranking time, timestamp, character ID or personal rank outside top 100");
        Console.WriteLine("PASS Dragon ranking: record-time name, slower/equal runs, rollback and improvement, time/ID ties, top 100 and personal rank 102");
    }

    private static void VerifyEventReload(NativePvfArchive archive,string directory,string restored,string world)
    {
        const string effects="etc/variousbufflist.etc";
        string live=Path.Combine(directory,"event-live.pvf");
        File.Copy(archive.Path,live);
        using var runtime=new NativePvfRuntime(live);
        using var original=runtime.Acquire();
        NativeWorldMapDefinition Map(NativePvfRuntime.Lease lease)=>lease.Resources.WorldMaps.Maps.Values
            .Single(m=>m.Resource.Equals(world,StringComparison.OrdinalIgnoreCase));
        var before=Map(original);
        var entries=archive.Tokens(effects);
        int start=entries.First(t=>t.Text=="[name]").SourceOffset;
        int end=entries.First(t=>t.Text=="[/index]").SourceOffset;
        var raw=archive.Read(effects);
        string broken=Path.Combine(directory,"event-broken.pvf");
        NativePvfFixture.Write(archive,broken,new Dictionary<string,byte[]> { [effects]=[..raw[..(start+5)],..raw[end..]] });
        File.Move(broken,live,true);
        bool rejected=false;
        try { using var invalid=runtime.Acquire(); }
        catch(InvalidDataException error) when(error.Message.Contains(effects,StringComparison.OrdinalIgnoreCase)) { rejected=true; }
        if(!rejected) throw new InvalidDataException("truncated Champion Break definition was published");
        string next=Path.Combine(directory,"event-restored.pvf");
        File.Copy(restored,next);File.Move(next,live,true);
        using var current=runtime.Acquire();
        var after=Map(current);
        if(current.Resources.Generation!=original.Resources.Generation+1 || !ReferenceEquals(before,Map(original)) ||
            !Enumerable.Range(3500,3).All(id=>after.HasDungeon(id) && before.HasDungeon(id)==NativeWorldMapCatalog.For(archive).Maps[before.Id].HasDungeon(id)))
            throw new InvalidDataException("restored event entrances did not respect PVF generations");
        Console.WriteLine("PASS event PVF reload: invalid buff rejected, restored 3500-3502 published, previous map retained");
        var past=new DateTimeOffset(2031,1,1,12,0,0,TimeSpan.FromHours(8));
        var future=new DateTimeOffset(2010,12,31,12,0,0,TimeSpan.FromHours(8));
        var store=new LocalStore(Path.Combine(directory,"event-timing.db"));
        var restoredWindows=current.Resources.Schedules.Active(past,_=>false);
        foreach(int id in Enumerable.Range(3500,3))
        {
            var dungeon=current.Resources.Dungeons.Get(id);
            if(!restoredWindows.ContainsKey(new(0,id)) || !store.EventDungeonOpen(dungeon,current.Resources,past))
                throw new InvalidDataException($"恢复入口的活动 {id} 已过期，选角公告和实际入场应同时开放");
            if(store.EventDungeonOpen(dungeon,current.Resources,future) ||
                original.Resources.Schedules.Active(past,_=>false).ContainsKey(new(0,id)))
                throw new InvalidDataException($"活动 {id} 未开始或未恢复入口却被开放");
        }
        Console.WriteLine("PASS restored event schedule: expired entrance open, future and unmapped closed");
        const string first="dungeon/towers/chn_event_01.dgn";
        var restricted=NativePvfFixture.ChangeAfter(archive,first,"[schedule]",1,22);
        NativePvfFixture.ChangeStringAfter(archive,first,"[schedule]",6,"13:59:59",restricted);
        NativePvfFixture.Write(archive,next,new Dictionary<string,byte[]>{[world]=current.Resources.Archive.Read(world),[first]=restricted});
        File.Move(next,live,true);
        using var timed=runtime.Acquire();
        var schedules=timed.Resources.Schedules;
        var key=new NativeScheduleKey(0,3500);
        if(schedules.Active(past,_=>false).ContainsKey(key) || !schedules.Active(past,id=>id==22).ContainsKey(key) ||
            schedules.Active(past.AddHours(2),_=>true).ContainsKey(key) || !current.Resources.Schedules.Active(past,_=>false).ContainsKey(key))
            throw new InvalidDataException("恢复过期活动时不应绕过活动开关、每日时段或覆盖旧资源");
        Console.WriteLine("PASS restored event: repeat flag and hour still enforced, old generation retained");
    }

    internal static async Task Run(NativePvfArchive archive, string directory, bool blood=false, bool fight=false,bool hell=false,bool ranking=false)
    {
        if(!blood && !ranking && !hell)
        {
            // The live WDM files have no swamp entry. Exercise the client-script contract in an isolated WDM.
            const string path="worldmap/GranFlorisHillside.wdm";
            var rows=archive.Tokens(path);
            int end=rows[NativePvfSections.FindUnique(rows,path,"[/dungeon]")].SourceOffset;
            using var extra=new MemoryStream();
            using var writer=new BinaryWriter(extra);
            foreach(int id in new[]{3500,3501,3502})
            { writer.Write((byte)2);writer.Write(id);writer.Write((byte)2);writer.Write(-1); }
            var raw=archive.Read(path);
            string testPath=Path.Combine(directory,"swamp.pvf");
            var restored=new Dictionary<string,byte[]> { [path]=[..raw[..end],..extra.ToArray(),..raw[end..]] };
            var index=NativeDungeonCatalog.For(archive);
            uint expired=NativePvfFixture.EnsureString(archive,restored,"2020-01-01 00:00:00");
            foreach(int id in Enumerable.Range(3500,3))
            {
                string dungeonPath="dungeon/"+index.Index[id];
                restored[dungeonPath]=NativePvfFixture.ChangeAfter(archive,dungeonPath,"[schedule]",3,expired);
            }
            NativePvfFixture.Write(archive,testPath,restored);
            VerifyEventReload(archive,directory,testPath,path);
            using var mapped=new NativePvfArchive(testPath);
            string swampDir=Path.Combine(directory,"swamp");Directory.CreateDirectory(swampDir);
            await RunCases(mapped,swampDir,false,false,false,false,true);
        }
        await RunCases(archive,directory,blood,fight,hell,ranking,false);
    }

    private static void VerifyRevivalPermission(NativePvfResources resources,string directory,LoadedCharacter prototype,ChannelDefinition channel)
    {
        var archive=resources.Archive;
        var dungeon=resources.Dungeons.Get(62);
        var template=resources.Templates[prototype.Character.Job];
        string path=Path.Combine(directory,"revive-permission.db");
        var store=new LocalStore(path);
        LoadedCharacter Member(string name)
        {
            var account=store.Login(name,20,1);
            if(store.Create(account,System.Text.Encoding.ASCII.GetBytes(name),template)!=0)
                throw new InvalidDataException("异界权限夹具建角失败");
            var role=store.Characters(account.Id).Single();
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path}.ToString());
            db.Open();using var seed=db.CreateCommand();
            var initial=store.LoadCharacter(account.Id,role.Id,template,archive).State;
            seed.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
            seed.Parameters.AddWithValue("$level",dungeon.MinimumRequiredLevel);seed.Parameters.AddWithValue("$id",role.Id);
            seed.Parameters.AddWithValue("$state",JsonSerializer.Serialize(initial with { Village=prototype.State.Village,
                Area=prototype.State.Area,ClearedQuests=prototype.State.ClearedQuests,TutorialFlags=prototype.State.TutorialFlags,
                DungeonPermissions=new(){[62]=2} }));
            seed.ExecuteNonQuery();
            return store.LoadCharacter(account.Id,role.Id,template,archive);
        }
        var payer=Member("RevivePayer");var fallen=Member("ReviveTarget");
        var scene=NativeSoloDungeon.Load(resources,payer,dungeon,2,members:[payer,fallen]);
        var run=new TutorialRun(scene,1000,monsterDrops:NativeTutorialMonsterDropGenerator.For(archive));
        var route=NativeRecruitmentSelfTest.RouteToBoss(dungeon.Mazes.Single(m=>m.Index==scene.MazeIndex),(scene.BossX,scene.BossY));
        while(true)
        {
            run.FinishLoading();run.GmKillCurrentRoom();
            var here=(run.Current.X,run.Current.Y);
            if(here==(scene.BossX,scene.BossY)) break;
            var next=route[here];
            if(run.Move(new((byte)next.X,(byte)next.Y,0))!=0) throw new InvalidDataException($"哥布林王国换房失败 {here}");
        }
        if(!run.TryComplete()) throw new InvalidDataException("哥布林王国未通关");
        var report=new PlayResultReport(0,0,[(22,0,0),(11,50,0)],90,1,0,new int[5],0);
        var result=NativeDungeonResult.FromCompletedRun(run,resources.Ranks,report,2) with {GradeScore=90};
        var gold=resources.Economy.GenerateClearGold(resources.ClearRewards,
            run.Kills.GoldContext(scene.BasisLevel,2,2,resources.Ranks.RewardBonusIndex(result.GradeScore)),NativeLibcRandom.Shared);
        NativeDungeonMemberPreparation Score(LoadedCharacter player,ushort uid,PlayResultReport stats,int score)=>
            new NativeSoloClearPlan(stats,0).GenerateMember(run,result with {GradeScore=score},player,channel,resources,
                store.MonsterRewards,store.ClearRewardEvents,store.CharacterManage(player.Character.AccountId,resources.CharacterManage),
                uid,[payer.State.LuckPoint,fallen.State.LuckPoint],gold[player==payer ? 0 : 1]);
        if(Score(payer,11,report,90).UnlockedDifficulty!=3) throw new InvalidDataException("异界 90 分受击 50 次应解锁最高难度");
        if(Score(payer,11,report,80).UnlockedDifficulty!=0 ||
            Score(payer,11,report with {Members=[(11,51,0)]},99).UnlockedDifficulty!=0 ||
            Score(payer,33,report,99).UnlockedDifficulty!=0) throw new InvalidDataException("异界评级、受击或缺席校验失败");
        run.Life.Count(22,true);
        if(Score(fallen,22,report,99).UnlockedDifficulty!=0)
            throw new InvalidDataException("复活对象即使满评级也不能解锁最高难度");
        var a=Score(payer,11,report,90);var b=Score(fallen,22,report,90);
        if(a.UnlockedDifficulty!=3 || b.UnlockedDifficulty!=0) throw new InvalidDataException("代付者应保留资格，仅复活对象失去资格");
        store.PrepareDungeonClear(run,result,archive,resources.Templates,[a,b,null,null]);
        byte Enter(LoadedCharacter player)=>NativeSoloDungeon.CheckEntry(archive,
            store.LoadCharacter(player.Character.AccountId,player.Character.Id,template,archive),dungeon,3,2);
        if(Enter(payer)!=0 || Enter(fallen)!=19) throw new InvalidDataException($"重登异界权限错误 {Enter(payer)}/{Enter(fallen)}");
        (byte Seat,LocalCharacter Character)[] seats=[(0,fallen.Character),(2,payer.Character)];
        var denied=store.TryEnterPartyDungeon(resources,dungeon,3,seats,0,_=>throw new InvalidDataException("未解锁的队长进入了最高难度"));
        if(denied.Error!=19 || denied.Seat!=0) throw new InvalidDataException("异界队长难度限制错误");
        var retry=store.TryEnterPartyDungeon(resources,dungeon,3,seats,2,players=>
        {
            var next=NativeSoloDungeon.Load(resources,players[1],dungeon,3,members:players);
            if(next.Difficulty!=3 || next.DungeonId!=62) throw new InvalidDataException("异界两人重入地图或难度错误");
        });
        if(retry.Error!=0 || Enter(fallen)!=19)
            throw new InvalidDataException($"队长 2 已解锁最高难度，组队重入被拒 {retry.Error} 座位 {retry.Seat} 或队员被错误解锁");
        var counts=NativeDungeonEntryCounts.For(archive);
        int quota=counts.Remaining(fallen.State,dungeon.Id);
        for(int i=1;i<=quota;i++)
        {
            var charge=store.FinishDungeonAdmission(fallen.Character.AccountId,fallen.Character.Id,template,archive,dungeon);
            if(!charge.Accepted || counts.Remaining(charge.Owner.State,dungeon.Id)!=quota-i)
                throw new InvalidDataException($"异界队员入场次数更新失败 {i}/{quota}");
        }
        var exhausted=store.TryEnterPartyDungeon(resources,dungeon,3,seats,2,_=>throw new InvalidDataException("次数耗尽的队员仍进入了异界"));
        if(exhausted.Error!=173 || exhausted.Seat!=0 || Enter(payer)!=0)
            throw new InvalidDataException("队长的难度权限不能替代队员个人入场次数");
        Console.WriteLine($"PASS leader in seat 2 admits seat 0 without personal unlock, exhausted member denied after {quota} entries");
        run.Life.Count(11,false);
        if(Score(payer,11,report,99).UnlockedDifficulty!=0 ||
            run.Life.Rules(dungeon,2,2,resources,store,DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Remaining!=dungeon.CoinByDifficulty[2].Limit-1)
            throw new InvalidDataException("免费复活也应登记目标，但不得消耗共享付费次数");
        Console.WriteLine("PASS Otherverse hard clear: individual revival, rank and hit limits, persisted ultimate entry");
    }

    private static async Task RunCases(NativePvfArchive archive,string directory,bool blood,bool fight,bool hell,bool ranking,bool swampOnly)
    {
        using var resources = new NativePvfResources(archive.Path, 1);
        if(!blood && !ranking && !hell && !swampOnly) VerifyObjectRoomKills(resources);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log = File.CreateText(Path.Combine(directory, "normal-mode.log"));
        log.AutoFlush = true;
        var battleClock = fight ? new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) : null;
        await using var host = new ServerHost(archive, directory, log,battleClock);
        var cases = ranking ? new[]{(3539,(byte)0,"DragonRank")} : hell ? new[]{(36,(byte)0,"SealHunter")} : blood ? new[] { (11006,(byte)4,"BloodTemple"),(11007,(byte)8,"Ultimate") }
            : swampOnly ? new[] { (3500,(byte)0,"ChoiceOne"),(3501,(byte)0,"ChoiceTwo"),(3502,(byte)0,"ChoiceThree") }
            : new[] { (100,(byte)1,"Dale"),(62,(byte)0,"Goblin"),(1,(byte)0,"Practice"),(51,(byte)0,"Hamelin"),(1507,(byte)0,"Cartel"),(206,(byte)0,"RiskCartel"),(3902,(byte)0,"TreeGate"),(3901,(byte)0,"TreeSystem"),
                (3700,(byte)0,"TauKingdom"),(3557,(byte)0,"Treasure"),(89,(byte)0,"GentDefence"),(200,(byte)0,"RiskKing"),(201,(byte)0,"RiskVilmark"),(202,(byte)0,"RiskScream"),
                (203,(byte)0,"RiskNoir"),(204,(byte)0,"RiskGhost"),(205,(byte)0,"RiskLesh"),
                (40,(byte)0,"Ridge"),(50,(byte)0,"Thief"),
                (33,(byte)0,"KingsRuins"),(1500,(byte)0,"Vilmark"),(1501,(byte)0,"Scream"),
                (1502,(byte)0,"Noir"),(1504,(byte)0,"GhostTrain"),(1506,(byte)0,"Leshphon"),
                (104, (byte)0, "Grandine"), (36, (byte)0, "Underfoot"), (44, (byte)11, "IcePalace"), (3536,(byte)0,"DragonTraining"),
                (3537,(byte)0,"DragonCave"), (3538,(byte)0,"DragonNest"), (3540,(byte)0,"DragonQuest") };
        foreach (var (id, job, name) in cases)
        {
            var dungeon = resources.Dungeons.Get(id);
            var gate = (from town in resources.Towns.Towns.Values from area in town.Areas.Values
                        where resources.WorldMaps.AtArea(resources.Towns, town.Id, area.Id)?.HasDungeon(id) == true
                        select (town, area)).First();
            if(id==89)
            {
                var layout=dungeon.Mazes[0];
                var scene=NativeDungeonSceneLoader.Load(archive,job,dungeon,layout,layout.Starts[0],layout.Bosses[0],resources.Maps);
                var run=new TutorialRun(scene,1000,monsterDrops:NativeTutorialMonsterDropGenerator.For(archive));
                // 17036 is a dead end. Return to the junction before taking the upper route to 17043.
                foreach(var (x,y) in new (byte,byte)[]{(4,1),(3,1),(2,1),(3,1),(3,0),(2,0),(1,0),(1,1),(0,1)})
                {
                    run.FinishLoading();run.GmKillCurrentRoom();
                    if(run.Move(new(x,y,0))!=0) throw new InvalidDataException($"Gent defence move {x},{y}");
                }
                var named=run.Current.Monsters.Values.Where(m=>m.SpecialObjectIndex.HasValue && m.IsNamed).Select(m=>m.Id).ToArray();
                if(named.Contains(59015) || !named.Contains(59013) || !named.Contains(59014))
                    throw new InvalidDataException($"Gent defence unexpected named actors {string.Join(',',named)}");
            }
            if(id==51)
            {
                var maze=dungeon.Mazes[0];
                var scene=NativeDungeonSceneLoader.Load(archive,job,dungeon,maze,maze.Starts[0],(0,0),resources.Maps);
                if(scene.DummyPath.Length!=2 || scene.DummyPath[0]==(0,0) || scene.DummyPath[0]==scene.DummyPath[1])
                    throw new InvalidDataException("Hamelin dummy path");
                var run=new TutorialRun(scene with {DummyPath=[(0,1),(0,0)]},1000,
                    monsterDrops:NativeTutorialMonsterDropGenerator.For(archive));
                foreach(var (x,y) in new (byte,byte)[]{(2,3),(1,3),(1,2),(1,1),(2,1),(2,0),(1,0),(0,0),(0,1),(0,0)})
                {
                    run.FinishLoading();run.GmKillCurrentRoom();
                    if(run.TryComplete() || run.Move(new(x,y,0))!=0)
                        throw new InvalidDataException($"Hamelin move {x},{y} from {run.Current.MapId}");
                }
                run.FinishLoading();run.GmKillCurrentRoom();
                if(!run.TryComplete() || !scene.BossMaps[(0,0)].Contains(run.Current.MapId))
                    throw new InvalidDataException("Hamelin true boss on return");
            }
            var account = store.Login(name, 20, 1);
            if (store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), resources.Templates[job]) != 0)
                throw new InvalidDataException("普通地下城夹具建角失败。");
            var role = store.Characters(account.Id).Single();
            store.SetTutorialFlag(account.Id, role.Id, 31);
            var state = store.LoadCharacter(account.Id, role.Id, resources.Templates[job], archive).State;
            if(id==40) state=state with {PendingChampionBuff=3};
            var flags = state.ClearedQuests.ToArray();
            foreach (int quest in (gate.town.JobPermissions.GetValueOrDefault(job) ?? gate.town.Permission).CompletedQuests)
                flags[quest] = 1;
            var world=resources.WorldMaps.AtArea(resources.Towns,gate.town.Id,gate.area.Id)!;
            int[] expectedMaps=id switch
            {
                3536=>[25275,25276,25277,25278,25279],3537=>[25280,25281,25282,25283,25284],
                3538=>[25285,25286,25296],3539=>[25292,25293,25297],3540=>[25290,25291],_=>[]
            };
            if(expectedMaps.Length>0)
            {
                var visibility=world.Dungeons.Single(row=>row.DungeonId==id);
                if(visibility.InProgress)
                {
                    if(visibility.ConditionId!=20727) throw new InvalidDataException("Dragon Nest quest gate changed");
                    flags[20726]=1;
                }
                else flags[visibility.ConditionId]=1;
            }
            if(hell) foreach(int quest in world.HellQuests) flags[quest]=1;
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open();
            using var sql = db.CreateCommand();
            sql.CommandText = "UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
            sql.Parameters.AddWithValue("$level", dungeon.MinimumRequiredLevel);
            sql.Parameters.AddWithValue("$id", role.Id);
            int startingMoney = blood ? 40000 : expectedMaps.Length>0 ? 1000000 : state.Money;
            if(blood) state=state.CreditPaidCoins(2);
            if(id==62) state=state.CreditPaidCoins(10) with {DungeonPermissions=new(){[id]=1}};
            if(expectedMaps.Length>0) state=state with {FatigueDayStartUtc=NativeChannelSchedule.Load(directory).DayStart(DateTimeOffset.UtcNow.AddDays(-1))};
            sql.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state with { Money=startingMoney,Village = gate.town.Id,
                Area = gate.area.Id, ClearedQuests = flags }));
            sql.ExecuteNonQuery();
            bool swamp=id is >=3500 and <=3502;
            bool admissionCase=swamp || id is 62 or 51 or 89 or >=200 and <=206 or 40 or 50 or 33 or 1500 or 1501 or 1502 or 1504 or 1506 or 1507 or 3901 or 3902;
            int PassCount(int item)=>store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive)
                .State.Items.Where(i=>i.Location=="main" && i.ItemId==item).Sum(i=>i.Count);
            if(id==100)
            {
                var ready=store.GmChangeBalance(role,resources,NativeGmOperation.UserWarPoints,10);
                if(NativeSoloDungeon.CheckEntry(archive,ready,dungeon,0)!=17)
                    throw new InvalidDataException("Southern Dale invitation required before entry");
                if(store.EventDungeonOpen(dungeon,resources,new DateTimeOffset(2036,1,1,0,0,0,TimeSpan.Zero)))
                    throw new InvalidDataException("Southern Dale open outside both PVF schedules");
                admissionCase=true;
            }
            if(id is 3700 or 3557)
            {
                var hero=store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive);
                if(NativeSoloDungeon.CheckEntry(archive,hero,dungeon,2)!=17)
                    throw new InvalidDataException($"山麓 {id} 缺票应拒绝 17");
                admissionCase=true;
            }
            if(admissionCase && dungeon.RequiredItem is {Consume:true} entryPass)
            {
                var ticket=NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(entryPass.Id),entryPass.Count,0);
                var pickup=store.PickupMonsterStackable(account.Id,role.Id,resources.Templates[job],archive,ticket with {Location="ground"});
                if(pickup.Error!=0 || PassCount(entryPass.Id)!=entryPass.Count) throw new InvalidDataException($"dungeon {id} ticket setup {pickup.Error}");
            }
            if(hell)
            {
                var pass=world.FreePassItems[0];
                var items=NativeItemCatalog.For(archive);
                var grant=NativeItemFactory.Standalone.CreateDefault(items.Get(pass.Item),pass.Count,0);
                if(store.PickupMonsterStackable(account.Id,role.Id,resources.Templates[job],archive,grant).Error!=0)
                    throw new InvalidDataException("深渊测试入场券未入包。");
            }
            var channel = resources.Channels.First(c => c.ChannelId == 11);
            if(id==62) VerifyRevivalPermission(resources,directory,store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive),channel);
            if(id==104)
            {
                var owner=store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive);
                foreach(int quest in new[]{4589,4590,4591,4592})
                {
                    var bound=owner with {State=owner.State with {ActiveQuests=[new(0,quest,0)]}};
                    var taskScene=NativeSoloDungeon.Load(resources,bound,dungeon,0);
                    var taskRun=new TutorialRun(taskScene,1000,monsterDrops:NativeTutorialMonsterDropGenerator.For(resources.Archive));
                    var info=WorldPackets.StartTutorialDungeon(taskScene,taskRun.Current).Single(p=>p.Id==28).Body;
                    if(!taskScene.QuestMaze || info[9]!=2 || info[10]==info[12] && info[11]==info[13])
                        throw new InvalidDataException($"Grandine quest {quest} did not choose two distinct object rooms");
                    foreach(var obj in taskScene.Ridables)
                    {
                        int mapId=taskScene.Maps[(obj.MapX,obj.MapY)].First();
                        var visit=new TutorialRun(taskScene with { StartX=obj.MapX,StartY=obj.MapY },1000,
                            monsterDrops:NativeTutorialMonsterDropGenerator.For(resources.Archive),startMapForTest:mapId);
                        var objectRoom=visit.Current;
                        byte[] payload=WorldPackets.TutorialMap(visit.Scene,objectRoom);
                        if(payload[^18]!=1 || BitConverter.ToInt32(payload,payload.Length-9)!=obj.Id ||
                            BitConverter.ToInt32(payload,payload.Length-5)!=100 || objectRoom.ChangeRidable(obj.Id,2))
                            throw new InvalidDataException($"Grandine {quest} object spawn {obj.Id}");
                        visit.FinishLoading();
                        if(!objectRoom.ChangeRidable(obj.Id,2) || !objectRoom.ChangeRidable(obj.Id,3) || objectRoom.ChangeRidable(obj.Id,2) ||
                            WorldPackets.RevisitDungeonRoom(visit.Scene,objectRoom,null).Body[^2]!=0)
                            throw new InvalidDataException($"Grandine {quest} object state {obj.Id}");
                    }
                }
                Console.WriteLine("PASS Grandine quests 4589-4592, distinct rooms, object fields, interaction and revisits");
            }
            if(id==50) store.GmPcRoomDay(role,resources);
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
            await client.Login(account.Login);
            await client.Select();
            if(swamp)
            {
                await client.Send(439,[]);await client.ReadUntil(1,439);
                var open=new NativeScheduleKey(0,id).Packet(2,0);
                if(client.Seen.Count(p=>p.Class==0 && p.Id==554 && p.Body.AsSpan().StartsWith(open))!=1)
                    throw new InvalidDataException($"抉择之沼 {id} 选角时缺少唯一开放通知");
            }
            async Task<PacketReader> Rank(byte action,byte partition)
            {
                int first=client.Seen.Count;
                await client.Send(696,[action,partition]);await client.Send(439,[]);await client.ReadUntil(1,439);
                var response=client.Seen.Skip(first).SingleOrDefault(p=>p.Class==1 && p.Id==696);
                if(response==null) throw new InvalidDataException("Dragon time attack CMD696 missing response");
                return new(response.Body);
            }
            if(ranking)
            {
                var empty=await Rank(1,job);
                if(empty.Byte()!=1 || empty.Byte()!=0 || empty.I32()!=0 || empty.I32()!=0) throw new InvalidDataException("empty Dragon ranking");
                foreach(var invalid in new[]{(Action:(byte)0,Job:job),(Action:(byte)1,Job:(byte)12)})
                {
                    var refused=await Rank(invalid.Action,invalid.Job);
                    if(refused.Byte()!=0 || refused.Byte()!=1) throw new InvalidDataException("invalid Dragon ranking query");
                }
            }
            byte[] questId=BitConverter.GetBytes((ushort)20727);
            if(id==3540)
            {
                await client.Send(31,[31,0,..questId]);
                if((await client.ReadUntil(1,31)).Body[0]!=1) throw new InvalidDataException("Quest 20727 could not be accepted");
            }
            byte[] travel = NativeTownDirectionWireSelfTest.Area((byte)gate.area.Id, 5);
            travel[0] = (byte)gate.town.Id;
            await client.Send(36, travel);
            await client.Send(439, []);
            await client.ReadUntil(1, 439);
            await client.Send(15, []);
            await client.ReadUntil(0, 27);
            using var pick = new PacketWriter();
            pick.U16((ushort)id);
            pick.Byte(id==62 ? (byte)1 : (byte)(dungeon.FixedDifficulty ?? 0));
            pick.Byte(hell ? (byte)1 : (byte)0);
            pick.Byte(0);
            if(id==1)
            {
                LoadedCharacter Snapshot()=>store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive);
                var before=Snapshot();
                byte[] practice=pick.ToArray();practice[4]=1;
                int mark=client.Seen.Count;
                async Task Sync(){await client.Send(439,[]);await client.ReadUntil(1,439);}
                await client.Send(16,practice);await Sync();
                var intro=client.Seen.Skip(mark).SingleOrDefault(p=>p.Class==0 && p.Id==28);
                if(intro==null || intro.Body[8]!=1) throw new InvalidDataException("Lorien practice not admitted");
                var firstRoom=client.Seen.Last(p=>p.Class==0 && p.Id==29).Body;
                var layout=dungeon.Mazes[intro.Body[3]];
                var scene=NativeDungeonSceneLoader.Load(archive,job,dungeon,layout,(firstRoom[0],firstRoom[1]),
                    (intro.Body[4],intro.Body[5]),resources.Maps);
                var fallen=new TutorialRun(scene with { OrdinaryDungeon=true,Practice=true },1000,
                    monsterDrops:NativeTutorialMonsterDropGenerator.For(archive));
                fallen.FinishLoading();
                if(!fallen.RecordDeath(1,1000) || fallen.DefeatDue!=null || !fallen.CanRevive(2) ||
                    fallen.ValidateMove(new(0,1,0))!=19 || fallen.RecordDeath(2,12000))
                    throw new InvalidDataException("practice death must block movement but leave revival open without a defeat timer");
                fallen.Life.Revive(2,false,BitConverter.ToUInt16(client.Seen.Single(p=>p.Class==1 && p.Id==4).Body,9));
                if(fallen.CanRevive(3) || fallen.ValidateMove(new(0,1,0))==19)
                    throw new InvalidDataException("practice revival did not clear death state");
                // Lorien has no south exit at (1,0). Use the same connected route as RunLorien.
                var route=new List<(int X,int Y)>{(scene.StartX,scene.StartY)};
                if(scene.StartX!=0) route.Add((0,0));
                for(int y=1;y<=scene.BossY;y++) route.Add((0,y));
                if(scene.BossX!=0) route.Add((scene.BossX,scene.BossY));
                foreach(var cell in route)
                {
                    if(cell!=route[0])
                    {
                        int previous=client.Seen.Count;
                        await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(cell.X,cell.Y));await Sync();
                        if(!client.Seen.Skip(previous).Any(p=>p.Class==0 && p.Id==29))
                            throw new InvalidDataException($"practice cannot reach {cell}");
                    }
                    var current=client.Seen.Last(p=>p.Class==0 && p.Id==29).Body;
                    await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
                    if(cell==route[0])
                    {
                        await client.Send(48,[11]);
                        if(!(await client.ReadUntil(1,48)).Body.AsSpan().StartsWith(new byte[]{0,19}))
                            throw new InvalidDataException("practice durability");
                        ushort self=BitConverter.ToUInt16(client.Seen.Last(p=>p.Class==0 && p.Id==2 && p.Body[0]==0).Body,3);
                        await client.Send(40,new byte[4]);await client.ReadUntil(0,32);
                        await client.Send(41,BitConverter.GetBytes(self));
                        var revival=(await client.ReadUntil(1,41)).Body;
                        if(revival[0]!=1 || revival[3]!=1 || Snapshot().State.Coins!=before.State.Coins)
                            throw new InvalidDataException("practice free revival");
                    }
                    for(int n=0;n<current[16];n++)
                        await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(BitConverter.ToUInt16(current,23+n*16)));
                    await Sync();
                }
                if(!client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==254)) await client.ReadUntil(0,254);
                if(client.Seen.Skip(mark).Count(p=>p.Class==0 && p.Id==254)!=1 ||
                    client.Seen.Skip(mark).Any(p=>p.Class==0 && (p.Id is 31 or 34 or 35 || p.Id==38 && p.Body[2]!=0)))
                    throw new InvalidDataException("practice awarded drops or ordinary settlement");
                int returnMark=client.Seen.Count;
                await client.Send(72,[1,2]);await Sync();
                if(!client.Seen.Skip(returnMark).Any(p=>p.Class==0 && p.Id==24))
                    throw new InvalidDataException("practice menu did not return to town");
                var after=Snapshot();
                if(after.State.Fatigue!=before.State.Fatigue || after.State.Experience!=before.State.Experience ||
                    after.State.Money!=before.State.Money || !after.State.Items.SequenceEqual(before.State.Items) ||
                    store.PendingDungeonRounds(account.Id,role.Id).Any()) throw new InvalidDataException("practice changed persisted rewards");
                Console.WriteLine("PASS practice CMD16 mode, all rooms, no drops, NOTI254, return, no fatigue/EXP/payout");
                continue;
            }
            if(expectedMaps.Length>0)
            {
                int Passes()=>store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive).State.Items
                    .Where(i=>i.Location=="main" && i.ItemId==(ranking ? 10002519 : 10002520)).Sum(i=>i.Count);
                int startPasses=ranking ? 2 : 3;
                if(Passes()!=startPasses) throw new InvalidDataException("Dragon Nest daily passes missing");
                int mark=client.Seen.Count;
                await client.Send(16,pick.ToArray());await client.Send(439,[]);await client.ReadUntil(1,439);
                var entry=client.Seen.Skip(mark).SingleOrDefault(p=>p.Class==0 && p.Id==29);
                if(entry==null) throw new InvalidDataException($"Dungeon {id} entry refused; passes {Passes()}, see {Path.Combine(directory,"normal-mode.log")}");
                if(Passes()!=startPasses) throw new InvalidDataException("Dragon Nest charged before first load");
                int expectedPasses=startPasses-(dungeon.RequiredItem is {Consume:true} pass ? pass.Count : 0);
                var dragonRoom=entry.Body;
                for(byte x=0;x<expectedMaps.Length;x++)
                {
                    int expected=expectedMaps[x];
                    if(BitConverter.ToUInt16(dragonRoom,14)!=expected || dragonRoom[0]!=x || dragonRoom[1]!=0)
                        throw new InvalidDataException($"Dragon Nest room {x}, map {BitConverter.ToUInt16(dragonRoom,14)}, expected {expected}");
                    await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
                    if(Passes()!=expectedPasses) throw new InvalidDataException($"Dungeon {id} pass debit for room {x}");
                    bool last=x==expectedMaps.Length-1;
                    if(last && id!=3540)
                    {
                        int boss=Enumerable.Range(0,dragonRoom[16]).Select(i=>17+i*16)
                            .Single(offset=>NativeDungeonKillStatistics.MonsterRole(dragonRoom[offset+13])==3);
                        using var confirmation=new PacketWriter();confirmation.U16(1);confirmation.U16(BitConverter.ToUInt16(dragonRoom,boss+6));confirmation.U32(0);
                        await client.Send(117,confirmation.ToArray());await client.ReadUntil(0,31);
                        break;
                    }
                    for(int i=0;i<dragonRoom[16];i++)
                    {
                        await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(BitConverter.ToUInt16(dragonRoom,23+i*16),suppressDrops:true));
                        await client.ReadUntil(0,38);
                    }
                    if(last) {await client.ReadUntil(0,31);break;}
                    await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(x+1,0));dragonRoom=(await client.ReadUntil(0,29)).Body;
                }
                var beforeResult=store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive);
                ushort uid=BitConverter.ToUInt16(client.Seen.Last(p=>p.Class==0 && p.Id==2 && p.Body[0]==0).Body,3);
                using var result=new PacketWriter();result.Byte(0);result.U16(37);result.Byte(1);result.U16(uid);
                result.U32(0);result.Byte(95);result.Byte(95);result.I32(1);result.I32(0);result.Zeros(20);result.Byte(0);
                await client.Send(46,result.ToArray());await client.ReadUntil(0,34);await client.ReadUntil(0,35);
                var pending=store.PendingDungeonRounds(account.Id,role.Id).Single();
                await client.Send(69,[]);await client.ReadUntil(1,69);await client.Send(70,[]);await client.ReadUntil(1,70);
                await client.Send(71,[0,1]);await client.ReadUntil(1,71);await client.Send(71,[1,2]);await client.ReadUntil(1,71);
                await client.Send(439,[]);await client.ReadUntil(1,439);
                var round=store.LoadDungeonRound(pending.RunId,archive);
                var credit=round.Document.Members[0]!;
                var paid=store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive);
                if(!round.Settled || round.Document.Cards.Owners[0][1]!=0 || round.Document.Cards.Owners[1][2]!=0 ||
                    paid.State.Experience!=beforeResult.State.Experience+credit.Experience.Total ||
                    paid.State.Money!=beforeResult.State.Money+credit.Normal.Gold+credit.Paid.Gold-credit.PaidCost)
                    throw new InvalidDataException("Dragon Nest persisted clear reward or card selection");
                await client.Send(71,[1,2]);await client.Send(439,[]);await client.ReadUntil(1,439);
                var replay=store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive);
                if(JsonSerializer.Serialize(replay.State)!=JsonSerializer.Serialize(paid.State) || Passes()!=expectedPasses)
                    throw new InvalidDataException("Dragon Nest repeated card altered inventory");
                if(ranking)
                {
                    var board=await Rank(1,job);
                    int ms=round.Document.Result.ClearMilliseconds;
                    if(ms<=0 || board.Byte()!=1 || board.Byte()!=1 || !board.Dstr(29).SequenceEqual(role.Name) ||
                        board.Byte()!=job || board.Byte()!=beforeResult.Character.FirstGrowType || board.Byte()!=beforeResult.Character.SecondGrowType ||
                        board.Byte()!=beforeResult.Character.Level || board.I32()!=ms || board.I32()!=ms || board.I32()!=1)
                        throw new InvalidDataException("Dragon ranking and stored clear disagree");
                    var other=await Rank(1,1);
                    if(other.Byte()!=1 || other.Byte()!=0 || other.I32()!=0 || other.I32()!=0) throw new InvalidDataException("Dragon ranking partition");
                }
                if(id==3540)
                {
                    await client.Send(33,[33,0,..questId,0]);
                    if((await client.ReadUntil(1,33)).Body[0]!=1) throw new InvalidDataException("Quest 20727 clear report failed");
                    await client.Send(72,[1,2]);await client.ReadUntil(0,24);
                    await client.Send(34,[34,0,..questId,255,255,1,0]);
                    var receipt=(await client.ReadUntil(1,34)).Body;
                    var submitted=store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive).State;
                    int Quantity(WorldState owner,int item)=>owner.Items.Where(i=>i.Location=="main" && i.ItemId==item).Sum(i=>i.Count);
                    if(receipt[0]!=1 || submitted.ClearedQuests[20727]!=1 ||
                        Quantity(submitted,3326)!=Quantity(paid.State,3326)+5 || Quantity(submitted,10002515)!=Quantity(paid.State,10002515)+3)
                        throw new InvalidDataException($"Quest 20727 turn-in: {Convert.ToHexString(receipt)}");
                    byte[] followup=BitConverter.GetBytes((ushort)20728);
                    await client.Send(31,[31,0,..followup]);
                    if((await client.ReadUntil(1,31)).Body[0]!=1 ||
                        !store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive).State.ActiveQuests.Any(q=>q.QuestId==20728))
                        throw new InvalidDataException("Quest 20728 was not persisted after the story dungeon");
                }
                Console.WriteLine($"PASS solo dungeon {id}, maps {string.Join(',',expectedMaps)}, last room {(id==3540 ? "CMD39" : "CMD117")}, passes {expectedPasses}, score 95, EXP {credit.Experience.Total}, normal/paid gold {credit.Normal.Gold}/{credit.Paid.Gold}, fee {credit.PaidCost}");
                continue;
            }
            await client.Send(16, pick.ToArray());
            if(admissionCase)
            {
                await client.Send(439,[]);await client.ReadUntil(1,439);
                if(!client.Seen.Any(p=>p.Class==0 && p.Id==29))
                    throw new InvalidDataException($"dungeon {id} CMD16 rejected; inspect normal-mode.log");
                if(dungeon.RequiredItem is {Consume:true} ticket && PassCount(ticket.Id)!=ticket.Count)
                    throw new InvalidDataException($"dungeon {id} premature ticket debit");
            }
            if (id==104)
            {
                await client.Send(439,[]); await client.ReadUntil(1,439);
                if (!client.Seen.Any(p=>p.Class==0 && p.Id==28 && p.Body[3]==0))
                    throw new InvalidDataException("Grandine ordinary maze admission failed");
            }
            if(hell)
            {
                var entry=(await client.ReadUntil(0,28)).Body;
                var layout=dungeon.Mazes[entry[3]];
                if(entry[6]!=layout.SealX || entry[7]!=layout.SealY) throw new InvalidDataException("选图未给出封印坐标。");
                var startRoom=(await client.ReadUntil(0,29)).Body;
                if(startRoom[7]==0) throw new InvalidDataException("首房未设置深渊难度。");
                var loaded=store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive);
                if(loaded.State.Items.Any(i=>i.ItemId==world.FreePassItems[0].Item)) throw new InvalidDataException("深渊入场券未扣。");
                var scene=NativeSoloDungeon.Load(resources,loaded,dungeon,0,hell:true);
                var seal=scene.Monsters[layout.SealMap].Where(m=>m.HellGroupOrder!=0).ToArray();
                if(seal.Length==0 || seal.Any(m=>m.HellDifficulty!=scene.HellDifficulty))
                    throw new InvalidDataException("封印房怪物未按难度生成。");
                VerifySealExit(scene);
                var gmRun=new TutorialRun(scene,1000);
                if(gmRun.GmSelectHellGroup(resources,-1) || !gmRun.GmSelectHellGroup(resources,seal[0].HellGroupIndex))
                    throw new InvalidDataException("GM 深渊命令未按当前 PVF 组合表选择。");
                var configured=gmRun.Scene.Monsters[layout.SealMap].Where(m=>m.HellGroupOrder!=0).ToArray();
                if(configured.Length==0 || configured.Any(m=>m.HellGroupIndex!=seal[0].HellGroupIndex))
                    throw new InvalidDataException("GM 指定组合后封印房的实际怪物组不符。");
                VerifySealExit(gmRun.Scene);
                var visited=new TutorialRun(gmRun.Scene with {StartX=layout.SealX,StartY=layout.SealY},1000,startMapForTest:layout.SealMap);
                if(visited.GmSelectHellGroup(resources,seal[0].HellGroupIndex)) throw new InvalidDataException("已生成封印房仍允许替换。");
                await VerifySealDrops(archive, directory, scene);
                Console.WriteLine($"PASS active Hell Party: actual CMD16, consumed pass, seal coordinates {layout.SealX},{layout.SealY}, map {layout.SealMap}, {seal.Length} group members");
                continue;
            }
            if (blood)
            {
                var info = new PacketReader((await client.ReadUntil(0,212)).Body);
                if (info.U16()!=id || info.Byte()!=0) throw new InvalidDataException("祭坛选择信息错误。");
                var first = new PacketReader((await client.ReadUntil(0,211)).Body);
                first.Byte(); first.Byte(); first.I32();
                if (first.Byte()!=0 || first.Byte()!=1)
                    throw new InvalidDataException("祭坛房间未初始化。");
                int mapId=first.U16();
                if (!resources.Maps.BelongsToDungeon(mapId,id))
                    throw new InvalidDataException("祭坛入房数据错误。");
                WorldState Reload() => store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive).State;
                if (Reload().UsedDungeonEntries.GetValueOrDefault(id)!=0 || Reload().Money!=startingMoney)
                    throw new InvalidDataException("首房载入前提前扣费。");
                await client.Send(37,new byte[8]); await client.ReadUntil(0,30);
                await client.Send(37,new byte[8]); await client.Send(439,[]); await client.ReadUntil(1,439);
                int fee = id==11006 ? NativeBloodAdmission.For(archive).Fee(dungeon.MinimumRequiredLevel,0) : 0;
                if (id==11006)
                {
                    var chat = new PacketReader(client.Seen.Last(p=>p.Class==0 && p.Id==12).Body);
                    _=chat.Byte(); _=chat.U16(); _=chat.Byte();
                    var format = NativeScriptStrings.For(archive).Lookup(4,"game_server_msg_110"u8,true);
                    string expected = System.Text.Encoding.GetEncoding(950).GetString(format.Span)
                        .Replace("%d",fee.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    if (!chat.Dstr(1024).AsSpan().SequenceEqual(System.Text.Encoding.UTF8.GetBytes(expected)))
                        throw new InvalidDataException("无尽祭坛扣费聊天须用客户端 UTF-8 显示绑定 PVF 的文本与实际金额");
                }
                var loaded=Reload();
                if (loaded.UsedDungeonEntries.GetValueOrDefault(id)!=1 || loaded.Money!=startingMoney-fee ||
                    id==11006 && loaded.BloodWeek?.Entries!=1 || loaded.Fatigue!=state.Fatigue)
                    throw new InvalidDataException("祭坛载入扣次、费用或疲劳错误。");
                if(fight)
                {
                    Task UseAltarItem(int item,byte error) =>
                        NativeRevivalPotionSelfTest.GrantAndUse(client,store,role,resources.Templates[job],archive,item,error);
                    await UseAltarItem(2600020,0);
                    await UseAltarItem(2600029,0);
                    int beforeDeath=client.Seen.Count;
                    await client.Send(40,[1,0,2,0]);await client.Send(439,[]);await client.ReadUntil(1,439);
                    var death=client.Seen.Skip(beforeDeath).SingleOrDefault(p=>p.Class==0 && p.Id==32 && p.Body[2]==0);
                    if(death==null) throw new InvalidDataException($"altar {id} no player death notification");
                    if(client.Seen.Skip(beforeDeath).Count(p=>p.Class==0 && p.Id==32)!=1)
                        throw new InvalidDataException($"祭坛 {id} 错误触发普通副本祝福复活");
                    var revive=client.Encode(41,death.Body[..2]);
                    await client.Write(revive);
                    if((await client.ReadUntil(1,41)).Body[0]!=1 || Reload().Coins!=loaded.Coins-1)
                        throw new InvalidDataException($"altar {id} revival didn't spend one coin");
                    await client.Write(revive);
                    if((await client.ReadUntil(1,41)).Body[0]!=0 || Reload().Coins!=loaded.Coins-1)
                        throw new InvalidDataException($"altar {id} stale revival");
                    await UseAltarItem(2600030,7);
                    Console.WriteLine($"PASS altar {id}: blessing does not auto-revive, paid revival keeps APC occupied");
                    var waves=resources.Maps.BloodWaves(mapId);
                    await client.Send(258,[]); await client.Send(258,[]);
                    var countdown=new PacketReader((await client.ReadUntil(0,215)).Body);
                    if(countdown.Byte()!=1 || countdown.I32()!=waves.Phases[0].Delay)
                        throw new InvalidDataException("首轮倒计时与地图不符。");
                    battleClock!.Advance(waves.Phases[0].Delay);
                    var spawn=new PacketReader((await client.ReadUntil(0,210)).Body);
                    int count=spawn.U16();
                    var ids=new List<ushort>();
                    var rows=waves.Phases.Take(Math.Max(1,waves.Phases[0].TimerCount)).ToArray();
                    for(int i=0;i<count;i++)
                    {
                        spawn.Byte(); ids.Add(spawn.U16()); int monster=spawn.I32();
                        spawn.Byte(); byte level=spawn.Byte(); ushort rate=spawn.U16(), x=spawn.U16(), y=spawn.U16(), range=spawn.U16();
                        if (level!=(waves.Ultimate ? 70 : 60) || !rows.Any(p=>p.Monster.Id==monster &&
                            p.Monster.X==x && p.Monster.Y==y && p.Monster.Range==range && (ushort)(p.Rate*1000)==rate))
                            throw new InvalidDataException("实际刷怪与本图配置不符。");
                    }
                    if (ids.Count==0 || ids.Distinct().Count()!=ids.Count) throw new InvalidDataException("祭坛怪物标识无效。");
                    if(!waves.Ultimate)
                    {
                        int begin=client.Seen.Count;
                        var single=client.Encode(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(ids[0],suppressDrops:true));
                        await client.Write(single); await client.Write(single);
                        await client.Send(439,[]); await client.ReadUntil(1,439);
                        if(client.Seen.Skip(begin).Count(p=>p.Class==0 && p.Id==38 && BitConverter.ToUInt16(p.Body)==ids[0])!=1)
                            throw new InvalidDataException("missing or repeated blood dungeon individual kill notice");
                    }
                    using var kills=new PacketWriter(); kills.Byte((byte)ids.Count); foreach(var uid in ids) kills.U16(uid);
                    await client.Send(255,kills.ToArray());
                    if (waves.Ultimate)
                    {
                        var choice=new PacketReader((await client.ReadUntil(0,294)).Body);
                        if(choice.Byte()!=0 || choice.Byte()!=1 || choice.U16()!=10) throw new InvalidDataException("未收到第二轮难度选择。");
                        await client.Send(314,[2]);
                        if(!(await client.ReadUntil(1,314)).Body.AsSpan().StartsWith(new byte[]{1,2}))
                            throw new InvalidDataException("选择极限祭坛困难档失败。");
                        await client.ReadUntil(0,215);
                        battleClock.Advance(waves.Phases.First(p=>p.Round==1 && p.Difficulty==2).Delay);
                        var next=new PacketReader((await client.ReadUntil(0,210)).Body);
                        if(next.U16()==0) throw new InvalidDataException("困难档未刷怪。");
                        next.Byte();next.U16();int monster=next.I32();
                        if(!waves.Phases.Any(p=>p.Round==1 && p.Difficulty==2 && p.Monster.Id==monster))
                            throw new InvalidDataException("刷怪未用所选难度。");
                        async Task Flush()
                        {
                            await client.Send(439,[]); await client.ReadUntil(1,439);
                        }
                        int cursor=client.Seen.FindLastIndex(p=>p.Class==0 && p.Id==215);
                        bool terminalDeath=false;
                        for (int step=0;step<100 && Reload().PendingBlood==null;step++)
                        {
                            await Flush();
                            var fresh=client.Seen.Skip(cursor).ToArray();
                            cursor=client.Seen.Count;
                            foreach (var packet in fresh.Where(p=>p.Class==0 && p.Id is 210 or 294))
                            {
                                if(packet.Id==294)
                                {
                                    if(packet.Body[0]==0) await client.Send(314,[2]);
                                    continue;
                                }
                                var batch=new PacketReader(packet.Body);
                                int amount=batch.U16();
                                using var defeated=new PacketWriter(); defeated.Byte(checked((byte)amount));
                                for (int i=0;i<amount;i++)
                                { batch.Byte(); defeated.U16(batch.U16()); batch.Bytes(14); }
                                if(!terminalDeath && client.Seen.Last(p=>p.Class==0 && p.Id==215).Body[0]==dungeon.BloodMaxRound)
                                {
                                    await client.Send(40,[1,0,2,0]);
                                    var down=(await client.ReadUntil(0,32)).Body;
                                    if(!down.AsSpan().StartsWith(death.Body.AsSpan(0,3)))
                                        throw new InvalidDataException("极限祭坛最后一轮阵亡状态未生效");
                                    terminalDeath=true;
                                }
                                await client.Send(255,defeated.ToArray());
                            }
                            await Flush();
                            battleClock.Advance(1000);
                        }
                        var pending=Reload().PendingBlood ?? throw new InvalidDataException("极限祭坛七轮后无奖励凭据");
                        if(!terminalDeath) throw new InvalidDataException("极限祭坛未覆盖先阵亡后完成末轮");
                        int beforeLate=client.Seen.Count;
                        await client.Send(41,death.Body[..2]);
                        var late=(await client.ReadUntil(1,41)).Body;
                        if(!late.AsSpan().StartsWith(new byte[]{0,19}) || Reload().Coins!=loaded.Coins-1 ||
                            client.Seen.Skip(beforeLate).Any(p=>p.Class==0 && p.Id==32))
                            throw new InvalidDataException($"极限祭坛结算开始后复活应拒绝 19 且不扣币，实际 {Convert.ToHexString(late)} 余额 {Reload().Coins}");
                        Console.WriteLine("PASS ultimate altar: late coin request after final hit refused without debit or revival");
                        foreach(int delay in new[]{5000,8000,8000}) { battleClock.Advance(delay); await Flush(); }
                        var paidState=Reload();
                        if(paidState.LastBloodPayout!=pending.Run || paidState.BloodRecords[id].Round!=7 ||
                            !client.Seen.Any(p=>p.Class==0 && p.Id==260))
                            throw new InvalidDataException("极限祭坛七轮结算缺少入账或再战通知");
                        await client.Send(72,[1,2]); await Flush();
                        battleClock.Advance(1000); await Flush();
                        if(!client.Seen.Any(p=>p.Class==1 && p.Id==72 && p.Body[0]==1) ||
                            !client.Seen.Skip(cursor).Any(p=>p.Class==0 && p.Id==24))
                            throw new InvalidDataException("极限祭坛通关回城失败");
                        Console.WriteLine("PASS Ultimate altar seven rounds, committed rewards, eligibility and CMD72 town return");
                    }
                    Console.WriteLine($"PASS altar battle: dungeon {id}, native room {mapId}, first spawn {count}, deaths and round choice");
                    if(id==11006)
                    {
                        await client.Send(40,[1,0,2,0]);await client.ReadUntil(0,32);
                        battleClock.Advance(10000);await client.Send(439,[]);await client.ReadUntil(0,23);
                        if(Reload().PendingBlood!=null) throw new InvalidDataException("altar defeat gave a victory");
                    }
                }
                Console.WriteLine($"PASS altar {id}: selection, actual start map, first load, single debit {fee}, duplicate load");
                continue;
            }
            var header = id==104 || admissionCase ? client.Seen.Last(p=>p.Class==0 && p.Id==28) : await client.ReadUntil(0, 28);
            var room = id==104 || admissionCase ? client.Seen.Last(p=>p.Class==0 && p.Id==29) : await client.ReadUntil(0, 29);
            int map = BitConverter.ToUInt16(room.Body, 14);
            if(id==100 && map!=12000) throw new InvalidDataException($"Southern Dale start map {map}");
            if(id==40 && header.Body[13]!=1)
                throw new InvalidDataException("Champion Break disabled on eligible Ridge");
            if(id==40 && (!client.Seen.Any(p=>p.Class==0 && p.Id==484 && p.Body.AsSpan().StartsWith(resources.ChampionBreak.Buff(3).Notice().Body)) ||
                store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive).State.PendingChampionBuff!=0))
                throw new InvalidDataException("Champion Break pending buff not consumed once on Ridge");
            if (BitConverter.ToUInt16(header.Body) != id || !resources.Maps.BelongsToDungeon(map, id)
                || dungeon.Mazes.Any(maze => maze.SealMap == map))
                throw new InvalidDataException($"普通模式首房错误，地下城 {id} 地图 {map}。");
            await client.Send(37, new byte[8]);
            await client.ReadUntil(0, 30);
            if(admissionCase && dungeon.RequiredItem is {Consume:true} paidPass && PassCount(paidPass.Id)!=0)
                throw new InvalidDataException($"dungeon {id} missing ticket debit");
            if(id is 3700 or 3557)
            {
                if(header.Body[2]!=2 || map!=(id==3700 ? 26000 : 25313) ||
                    store.EventDungeonOpen(dungeon,resources,new DateTimeOffset(2031,1,1,0,0,0,TimeSpan.Zero)))
                    throw new InvalidDataException($"山麓 {id} 日程、难度或首图错误 {map}");
                var boss=((int)header.Body[4],(int)header.Body[5]);
                var route=NativeRecruitmentSelfTest.RouteToBoss(dungeon.Mazes.Single(m=>m.Index==header.Body[3]),boss);
                var current=room.Body;
                while(true)
                {
                    var here=((int)current[0],(int)current[1]);
                    int mark=client.Seen.Count;
                    foreach(int i in Enumerable.Range(0,current[16]).OrderBy(i=>current[30+16*i]==3))
                    {
                        ushort mob=BitConverter.ToUInt16(current,23+16*i);
                        await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(mob,suppressDrops:true));
                        if(BitConverter.ToUInt16((await client.ReadUntil(0,38)).Body)!=mob)
                            throw new InvalidDataException($"山麓 {id} 击杀不同步 {here} UID {mob}");
                    }
                    await client.Send(439,[]);await client.ReadUntil(1,439);
                    if(here==boss)
                    {
                        if(!client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==31))
                            throw new InvalidDataException($"山麓 {id} 首领房未通关 {here}");
                        break;
                    }
                    var next=route[here];
                    await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(next.X,next.Y));
                    await client.Send(439,[]);await client.ReadUntil(1,439);
                    var moved=client.Seen.Skip(mark).SingleOrDefault(p=>p.Class==0 && p.Id==29);
                    if(moved==null || (moved.Body[0],moved.Body[1])!=next)
                        throw new InvalidDataException($"山麓 {id} 换房失败 {here}→{next}");
                    current=moved.Body;
                    await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
                }
                if(PassCount(dungeon.RequiredItem!.Value.Id)!=0 ||
                    store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive).State.Fatigue!=state.Fatigue)
                    throw new InvalidDataException($"山麓 {id} 门票或免疲劳结算错误");
                Console.WriteLine($"PASS hillside {id}: schedule, ticket, fixed difficulty, path, boss and no fatigue");
            }
            if(swamp)
            {
                if(!store.EventDungeonOpen(dungeon,resources,new DateTimeOffset(2031,1,1,0,0,0,TimeSpan.Zero)))
                    throw new InvalidDataException($"restored event dungeon {id} must remain enterable after its stored activity window");
                var choice=dungeon.Mazes[0].Bosses[id-3500];
                int mark=client.Seen.Count;
                await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(choice.X,choice.Y));
                await client.Send(439,[]);await client.ReadUntil(1,439);
                var chosen=client.Seen.Skip(mark).SingleOrDefault(p=>p.Class==0 && p.Id==29);
                if(chosen==null || chosen.Body[0]!=choice.X || chosen.Body[1]!=choice.Y || chosen.Body[16]==0)
                    throw new InvalidDataException($"swamp {id} missing selected boss {choice}");
                await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
                for(int n=0;n<chosen.Body[16];n++)
                    await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(BitConverter.ToUInt16(chosen.Body,23+n*16),suppressDrops:true));
                await client.Send(439,[]);await client.ReadUntil(1,439);
                if(!client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==31)) throw new InvalidDataException($"swamp {id} failed to clear");
                ushort uid=BitConverter.ToUInt16(client.Seen.Last(p=>p.Class==0 && p.Id==2 && p.Body[0]==0).Body,3);
                using var score=new PacketWriter();score.Byte(0);score.U16(37);score.Byte(1);score.U16(uid);
                score.U32(0);score.Byte(95);score.Byte(95);score.I32(1);score.I32(0);score.Zeros(20);score.Byte(0);
                var frame=client.Encode(46,score.ToArray());
                await client.Write(frame);await client.Write(frame);await client.Send(439,[]);await client.ReadUntil(1,439);
                if(PassCount(690001148)!=1 || !client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==35))
                    throw new InvalidDataException($"swamp {id} clear key payout");
            }
            if(id is 1507 or 206 or 3902)
            {
                ushort Fatigue()=>store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive).State.Fatigue;
                var used=Fatigue();
                var layers=dungeon.Mazes[header.Body[3]].LayeredMaps[(0,0)];
                var layeredMove=NativeNetworkGlobalTutorialSelfTest.Move(0,0);layeredMove[10]=1;
                foreach(int layer in layers)
                {
                    int seen=client.Seen.Count;
                    await client.Send(45,layeredMove);await client.Send(439,[]);await client.ReadUntil(1,439);
                    var switched=client.Seen.Skip(seen).SingleOrDefault(p=>p.Class==0 && p.Id==29);
                    if(switched==null || switched.Body[2]!=1 || BitConverter.ToUInt16(switched.Body,14)!=layer)
                        throw new InvalidDataException($"dungeon {id} expected layer {layer}, initial {map}");
                    await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
                }
                if(Fatigue()!=used || dungeon.RequiredItem is {} fee && PassCount(fee.Id)!=0)
                    throw new InvalidDataException($"dungeon {id} layer admission debited twice");
            }
            if(id is >=200 and <=206)
            {
                var mob=new TutorialMonster(1,(byte)dungeon.BasisLevel,0,100,0);
                var low=resources.Economy.SoloMonsterExperience(dungeon,2,mob,dungeon.MinimumRequiredLevel,store.MonsterRewards,false);
                var same=resources.Economy.SoloMonsterExperience(dungeon,2,mob,dungeon.BasisLevel,store.MonsterRewards,false);
                if(low!=same) throw new InvalidDataException($"risk dungeon {id} level penalty");
            }
            if(id==62)
            {
                int Coins()=>store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive).State.Coins;
                int before=Coins();
                async Task<byte[]> Revive(byte[] uid)
                {
                    await client.Send(41,uid);
                    return (await client.ReadUntil(1,41)).Body;
                }
                int limit=dungeon.CoinByDifficulty[1].Limit;
                for(int n=0;n<limit;n++)
                {
                    await client.Send(40,[1,0,2,0]);
                    var uid=(await client.ReadUntil(0,32)).Body[..2];
                    if(!(await Revive(uid)).AsSpan().StartsWith(new byte[]{1,uid[0],uid[1],0}) || Coins()!=before-n-1)
                        throw new InvalidDataException($"Otherverse coin debit {n+1}");
                }
                await client.Send(40,[1,0,2,0]);
                var target=(await client.ReadUntil(0,32)).Body[..2];
                if(!(await Revive(target)).AsSpan().StartsWith(new byte[]{0,22}) || Coins()!=before-limit)
                    throw new InvalidDataException("Otherverse normal limit");
                store.GmSetEvent(94,true,0,0);
                if(!(await Revive(target)).AsSpan().StartsWith(new byte[]{1,target[0],target[1],0}) || Coins()!=before-limit-1)
                    throw new InvalidDataException("Otherverse event 94 must allow a paid revival above limit");
                store.GmSetEvent(94,false,0,0);
                await client.Send(40,[1,0,2,0]);await client.ReadUntil(0,32);
                if(!(await Revive(target)).AsSpan().StartsWith(new byte[]{0,22}) || Coins()!=before-limit-1)
                    throw new InvalidDataException("Otherverse event 94 ended but limit not restored");
                Console.WriteLine("PASS Otherverse 62: paid limit, event 94 lift, deactivation restores limit");
            }
            if(id is 50 or 51 or 62 or 1500 or 200)
            {
                int mark=client.Seen.Count;
                await client.Send(42,[]);await client.ReadUntil(0,24);
                await client.Send(439,[]);await client.ReadUntil(1,439);
                var saved=store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive);
                bool penalty=id==51;
                if(saved.State.Stamina!=(penalty ? 10 : 100) ||
                    client.Seen.Skip(mark).Count(p=>p.Class==0 && p.Id==33 && p.Body[0]==10)!=(penalty ? 1 : 0))
                    throw new InvalidDataException($"giveup dungeon {id}, expected penalty {penalty}, stamina {saved.State.Stamina}");
                Console.WriteLine($"PASS giveup dungeon {id} stamina {saved.State.Stamina}");
            }
            Console.WriteLine($"PASS normal-mode selection, admission and room load: dungeon {id}, map {map}, job {job}");
        }
    }
}
