using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeDungeonMetadataSelfTest
{
    internal static void PartyHell(NativePvfArchive archive,string directory)
    {
        using var resources=new NativePvfResources(archive.Path,1);
        var dungeon=resources.Dungeons.Get(36);
        var gate=(from town in resources.Towns.Towns.Values from area in town.Areas.Values
            let world=resources.WorldMaps.AtArea(resources.Towns,town.Id,area.Id)
            where world?.HellEnabled==true && world.HasDungeon(dungeon.Id) select(town,area,world)).First();
        var roles=new List<(byte Seat,LocalCharacter Character)>();
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        foreach(var (slot,job) in new[]{((byte)0,(byte)0),((byte)2,(byte)7),((byte)3,(byte)11)})
        {
            var account=store.Login("hellparty"+slot,20,1);
            var template=resources.Templates[job];
            Check(store.Create(account,System.Text.Encoding.ASCII.GetBytes("Seal"+(char)('A'+job)+"Hero"),template)==0);
            var role=store.Characters(account.Id).Single();store.SetTutorialFlag(account.Id,role.Id,31);
            var state=store.LoadCharacter(account.Id,role.Id,template,archive).State;
            byte[] flags=state.ClearedQuests.ToArray(); foreach(int q in gate.world!.HellQuests) flags[q]=1;
            using var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=database}.ToString());
            db.Open();using var sql=db.CreateCommand();
            sql.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
            sql.Parameters.AddWithValue("$level",dungeon.MinimumRequiredLevel);sql.Parameters.AddWithValue("$id",role.Id);
            sql.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(state with {ClearedQuests=flags,Village=gate.town.Id,Area=gate.area.Id}));
            sql.ExecuteNonQuery();roles.Add((slot,store.Characters(account.Id).Single()));
        }
        var pass=gate.world!.FreePassItems.First();
        void Grant(LocalCharacter c,int id,int count)
        {
            var item=NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(id),count,0);
            Check(store.PickupMonsterStackable(c.AccountId,c.Id,resources.Templates[c.Job],archive,item).Error==0);
        }
        int Count(LocalCharacter c,int id)=>store.LoadCharacter(c.AccountId,c.Id,resources.Templates[c.Job],archive).State.Items
            .Where(i=>i.ItemId==id).Sum(i=>i.Count);
        Grant(roles[0].Character,pass.Item,pass.Count);
        var missing=new List<byte>();
        var denied=store.TryEnterPartyDungeon(resources,dungeon,0,roles,0,_=>throw new InvalidOperationException(),missing);
        Check(denied.Error==27 && missing.SequenceEqual(new byte[]{2,3}) && Count(roles[0].Character,pass.Item)==pass.Count);
        Grant(roles[1].Character,pass.Item,pass.Count);
        foreach(var item in gate.world.ItemConditions) Grant(roles[2].Character,item,(40*dungeon.MinimumRequiredLevel-1800)/100+10);
        missing.Clear();
        var admitted=store.TryEnterPartyDungeon(resources,dungeon,0,roles,0,loaded=>{
            var scene=NativeSoloDungeon.Load(resources,loaded[0],dungeon,0,members:loaded,hell:true);
            Check(scene.SealCell.HasValue && scene.HellDifficulty>0);
        },missing);
        Check(admitted.Error==0 && missing.Count==0 && Count(roles[0].Character,pass.Item)==0 && Count(roles[1].Character,pass.Item)==0 &&
            gate.world.ItemConditions.All(id=>Count(roles[2].Character,id)==0));
        Console.WriteLine("PASS party Hell entry: actual sparse missing seats, atomic refusal, mixed passes and invitation stacks and shared seal map");
    }

    internal static void HellQuestPicker(NativePvfArchive source,string directory)
    {
        var sourceWorlds=NativeWorldMapCatalog.For(source);
        var world=sourceWorlds.Maps.Values.First(w=>w.HellEnabled && w.HellQuests.Count==1);
        int oldQuest=world.HellQuests[0];
        const int newQuest=201;
        var changes=new Dictionary<string,byte[]>{[world.Resource]=NativePvfFixture.ChangeAfter(source,world.Resource,"[hell quest]",1,newQuest)};
        string path=Path.Combine(directory,"hell-picker.pvf");NativePvfFixture.Write(source,path,changes);
        using var resources=new NativePvfResources(path,1);
        var gate=(from town in resources.Towns.Towns.Values from area in town.Areas.Values
            where resources.WorldMaps.AtArea(resources.Towns,town.Id,area.Id)?.Id==world.Id select(town,area)).First();
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("hell-picker",20,1);
        Check(store.Create(account,"HellPicker"u8.ToArray(),resources.Templates[0])==0);
        var role=store.Characters(account.Id).Single();
        var owner=store.LoadCharacter(account.Id,role.Id,resources.Templates[0],resources.Archive);
        Native85Server.Protocol.WorldPackets.DungeonMember Member(byte seat,int cleared)
        {
            byte[] flags=owner.State.ClearedQuests.ToArray(); flags[cleared]=1;
            var member=owner with { State=owner.State with {Village=gate.town.Id,Area=gate.area.Id,ClearedQuests=flags} };
            return new(member,(ushort)(30+seat),0,0,seat);
        }
        var first=Member(0,oldQuest);var last=Member(3,newQuest);
        byte FailingSeat(NativePvfArchive archive)
        {
            var notice=Native85Server.Protocol.WorldPackets.EnterDungeonSelection([first,last],0,default,archive,manager:first.Character).Single(p=>p.Id==27);
            var r=new Native85Server.Protocol.PacketReader(notice.Body);r.I32();
            Check(r.Byte()==1);return checked((byte)r.U16());
        }
        Check(FailingSeat(source)==3 && FailingSeat(resources.Archive)==0);
        Console.WriteLine("PASS hell selector: both members' completed quests, sparse seats, new PVF changes the failing seat");
    }

    internal static void PartySpawns(NativePvfArchive source,string directory)
    {
        const string path="map/lorien/s2.map";
        var changes=new Dictionary<string,byte[]>();
        var tokens=source.Tokens(path);
        int start=NativePvfSections.FindUnique(tokens,path,"[monster]")+1;
        var spawn=tokens.Skip(start).TakeWhile(t=>t.Type!=5).Where(t=>t.Text=="[fixed]").ToArray();
        Check(spawn.Length==4);
        var data=NativePvfFixture.ChangeToken(source,path,spawn[1],NativePvfFixture.EnsureString(source,changes,"[half]"));
        NativePvfFixture.ChangeToken(source,path,spawn[2],NativePvfFixture.EnsureString(source,changes,"[ratio]"),data);
        changes[path]=data;
        string fixture=Path.Combine(directory,"party-spawns.pvf");NativePvfFixture.Write(source,fixture,changes);
        using var resources=new NativePvfResources(fixture,1);
        var dungeon=resources.Dungeons.Get(1);var layout=dungeon.Mazes[0];
        int map=NativeCharacterInitialData.Index(resources.Archive,"map/map.lst").Single(p=>
            string.Equals("map/"+p.Value,path,StringComparison.OrdinalIgnoreCase)).Key;
        var entrance=layout.Starts.First(s=>resources.Maps.StartMaps(dungeon.Id,layout.Grids[s]).Contains(map));
        foreach(int members in new[]{1,2,3,4})
        {
            var scene=NativeDungeonSceneLoader.Load(resources.Archive,0,dungeon,layout,entrance,layout.Bosses[0],resources.Maps,members:members);
            var row=scene.Monsters[map].GroupBy(m=>m.SpawnOrder).OrderBy(g=>g.Key).Select(g=>g.Count());
            Check(row.SequenceEqual(new[]{1,members<=2 ? 1 : 2,members,1}));
            var run=new Native85Server.Runtime.TutorialRun(scene,1000,startMapForTest:map);
            byte[] packet=Native85Server.Protocol.WorldPackets.TutorialMap(scene,run.Current);
            Check(packet[16]==run.Current.Monsters.Count && run.Current.Monsters.Count==2+(members<=2 ? 1 : 2)+members);
        }
        Console.WriteLine("PASS 1-4 members: source formation indices retained, fixed/half/ratio from revised map, actual START_MAP with unique entities");
    }

    internal static void Dimensions(NativePvfArchive source,string directory)
    {
        const string counts="etc/dungeonetc/dungeonincountinfo.etc";
        string pvf=Path.Combine(directory,"dimension.pvf");
        var tokens=source.Tokens(counts);
        int first=NativePvfSections.FindUnique(tokens,counts,"[dungeon incount info]")+1;
        int id=tokens[first+1].ScanInt(counts);
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> {
            [counts]=NativePvfFixture.ChangeToken(source,counts,tokens[first+2],1)
        });
        using var resources=new NativePvfResources(pvf,1);
        var archive=resources.Archive;
        var dungeon=resources.Dungeons.Get(id);
        var gate=(from town in resources.Towns.Towns.Values from area in town.Areas.Values
            where resources.WorldMaps.AtArea(resources.Towns,town.Id,area.Id)?.HasDungeon(id)==true select (town,area)).First();
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var roles=new List<(byte Seat,LocalCharacter Character)>();
        foreach(byte job in new byte[]{1,3,11})
        {
            var account=store.Login("dimension"+job,20,1);
            var template=resources.Templates[job];
            Check(store.Create(account,System.Text.Encoding.ASCII.GetBytes("Dim"+(char)('A'+job)+"Hero"),template)==0);
            var role=store.Characters(account.Id).Single();store.SetTutorialFlag(account.Id,role.Id,31);
            var state=store.LoadCharacter(account.Id,role.Id,template,archive).State;
            using var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=database}.ToString());
            db.Open();using var sql=db.CreateCommand();
            sql.CommandText="UPDATE characters SET level=$level WHERE id=$role; UPDATE character_world_state SET document=$state WHERE character_id=$role";
            sql.Parameters.AddWithValue("$level",dungeon.MinimumRequiredLevel+roles.Count);
            sql.Parameters.AddWithValue("$role",role.Id);sql.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(
                state with {Village=gate.town.Id,Area=gate.area.Id}));sql.ExecuteNonQuery();
            roles.Add(((byte)roles.Count,store.Characters(account.Id).Single()));
        }
        var small=store.TryEnterPartyDungeon(resources,dungeon,0,roles.Take(2).ToArray(),0,_=>throw new InvalidOperationException());
        Check(small.Error==171);
        var admitted=store.TryEnterPartyDungeon(resources,dungeon,0,roles,0,loaded=>{
            var scene=NativeSoloDungeon.Load(resources,loaded[0],dungeon,0,false,loaded);
            int level=loaded.Sum(c=>(int)c.Character.Level)/loaded.Length;
            var enemies=scene.Monsters.Values.SelectMany(m=>m).ToArray();
            Check(enemies.Length>0 && enemies.All(m=>m.Level==level));
            var run=new Native85Server.Runtime.TutorialRun(scene,1000);
            Check(Native85Server.Protocol.WorldPackets.StartTutorialDungeon(scene,run.Current).Any(p=>p.Id==29));
        });
        Check(admitted.Error==0);
        foreach(var (_,role) in roles)
        {
            var charged=store.FinishDungeonAdmission(role.AccountId,role.Id,resources.Templates[role.Job],archive,dungeon);
            Check(charged.Accepted && NativeDungeonEntryCounts.For(archive).Remaining(charged.Owner.State,id)==0);
        }
        var denied=store.TryEnterPartyDungeon(resources,dungeon,0,roles,0,_=>throw new InvalidOperationException());
        Check(denied.Error==173 && denied.Seat==0);
        Console.WriteLine($"PASS Otherverse {id}: ordered PVF entry limit, minimum party, actual three-member scene, level scaling and exhausted seat");
    }

    internal static void BloodRooms(NativePvfArchive archive,string directory,bool settlement=false)
    {
        using var resources=new NativePvfResources(archive.Path,1);
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("blood-route",20,1);
        var template=resources.Templates[0];
        Check(store.Create(account,"BloodRoute"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        var owner=store.LoadCharacter(account.Id,role.Id,template,archive);
        var dungeon=resources.Dungeons.Get(11006);
        long now=1;
        var run=new Native85Server.Runtime.NativeBloodRun(resources,dungeon,owner,0,now);
        var visits=new List<int>();
        int rounds=0;
        for(int x=0;x<3;x++)
        {
            var start=new Native85Server.Protocol.PacketReader(run.StartMap());
            Check(start.Byte()==x && start.Byte()==0);
            start.I32();start.Byte();Check(start.Byte()==1);
            visits.Add(start.U16());
            run.Loaded();
            Check(run.Move(new((byte)(x+1),0,0),now)==20);
            var packets=run.Ready(now).ToList();
            int ticks=0;
            while(packets.Count!=0 || run.TickDue!=null)
            {
                if(++ticks>2000) throw new InvalidDataException("祭坛阶段未结束。");
                var results=new List<Native85Server.Protocol.NativePacket>();
                foreach(var packet in packets)
                {
                    var reader=new Native85Server.Protocol.PacketReader(packet.Body);
                    if(packet.Id==215) { Check(reader.Byte()==++rounds); continue; }
                    if(packet.Id!=210) continue;
                    var ids=new ushort[reader.U16()];
                    for(int i=0;i<ids.Length;i++)
                    {
                        reader.Byte();ids[i]=reader.U16();reader.Bytes(14);
                    }
                    results.AddRange(run.Killed(ids,now));
                }
                packets=results;
                if (run.TickDue is long due)
                {
                    now=Math.Max(now,due);
                    packets.AddRange(run.Tick(now));
                }
            }
            if(x==1)
            {
                Check(run.Move(new(0,0,0),now)==0);
                var back=new Native85Server.Protocol.PacketReader(run.StartMap());
                Check(back.Byte()==0 && back.Byte()==0); back.I32();back.Byte();Check(back.Byte()==0);
                run.Loaded();Check(run.Ready(now).Count==0 && run.TickDue==null && run.EntryCommitted);
                Check(run.Move(new(1,0,0),now)==0);run.Loaded();
            }
            if(x<2) Check(run.Move(new((byte)(x+1),0,0),now)==0);
        }
        Check(rounds==dungeon.BloodMaxRound && visits.Distinct().Count()==3);
        Check(run.Victory && run.Move(new(1,0,0),now)==19);
        if(settlement)
        {
            var channel=resources.Channels.First(c=>c.ChannelId==11);
            var manage=store.CharacterManage(account.Id,resources.CharacterManage);
            var prepared=store.PrepareBloodResult(role,resources,channel,manage,run);
            var receipt=prepared.State.PendingBlood!;
            Check(receipt.Run==run.Id && receipt.Reward.Prizes.Length==10 && receipt.Reward.Experience>0 &&
                prepared.State.BloodRecords[dungeon.Id].Round==15 && prepared.State.Money==owner.State.Money);
            var replay=store.PrepareBloodResult(role,resources,channel,manage,run);
            Check(replay.State.PendingBlood!.Items.SequenceEqual(receipt.Items));
            var paid=new LocalStore(Path.Combine(directory,"native85.db")).PayBloodResult(role,resources)!;
            Check(paid.State.LastBloodPayout==run.Id && paid.State.PendingBlood==null && store.PayBloodResult(role,resources)==null);
            Console.WriteLine($"PASS blood settlement: persistent roll, ten prizes, experience {receipt.Reward.Experience}, reopening and single payment");
        }
        Console.WriteLine($"PASS original blood altar route, {rounds} rounds, maps {string.Join(",",visits)}, cleared revisit without respawn");
    }

    internal static void BloodWaves(NativePvfArchive source,string directory)
    {
        const string path="map/towerofultimate/start.map";
        string fixture=Path.Combine(directory,"blood-waves.pvf");
        NativePvfFixture.Write(source,fixture,new Dictionary<string,byte[]> {
            [path]=NativePvfFixture.ChangeAfter(source,path,"[ultimate monster]",8,3)
        });
        var original=NativeMapCatalog.For(source);
        using var resources=new NativePvfResources(fixture,1);
        var blood=resources.Maps.BloodWaves(16350);
        var ultimate=resources.Maps.BloodWaves(17030);
        Check(!blood.Ultimate && blood.Phases.Length==106 && blood.Phases[0].Monster.Id==62008 &&
            blood.Phases[0].Delay==3000 && blood.Phases[0].Difficulty==0);
        Check(ultimate.Ultimate && ultimate.Phases.Length==20 && ultimate.Phases[0].Difficulty==1 &&
            ultimate.Phases[0].Rate==1.5f && ultimate.Phases[0].Monster.Id==56017 &&
            ultimate.Phases[0].Monster.CountAt(0)==3 && original.BloodWaves(17030).Phases[0].Monster.CountAt(0)==1);
        Console.WriteLine("PASS blood and ultimate map phases: two native formats, generation-specific spawn counts and difficulty groups");
    }

    internal static void TowerPicker(NativePvfArchive source,string directory)
    {
        const string path="etc/serverparameter.etc";
        byte[] raw=NativePvfFixture.ChangeAfter(source,path,"[lotto cost]",1,4567);
        string fixture=Path.Combine(directory,"blood-prices.pvf");
        NativePvfFixture.Write(source,fixture,new Dictionary<string,byte[]> { [path]=raw });
        using var settings=new NativePvfResources(fixture,1);
        var d=settings.Dungeons.Get(11006);
        var gate=(from town in settings.Towns.Towns.Values from area in town.Areas.Values
            where settings.WorldMaps.AtArea(settings.Towns,town.Id,area.Id)?.HasDungeon(d.Id)==true
            select (Town:town.Id,Area:area.Id)).First();
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("tower-picker",20,1);
        var template=settings.Templates[10];Check(store.Create(account,"TowerPicker"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        var owner=store.LoadCharacter(account.Id,role.Id,template,settings.Archive);
        owner=owner with {Character=role with {Level=45},State=owner.State with {Village=gate.Town,Area=gate.Area,
            UsedDungeonEntries=new(){[d.Id]=1},Despair=new(LastFloor:4)}};
        byte[] info=Native85Server.Protocol.WorldPackets.EnterDungeonSelection(owner,17,archive:settings.Archive,bloodJackpot:9400)
            .Single(p=>p.Id==27).Body;
        var r=new Native85Server.Protocol.PacketReader(info);r.Bytes(6);
        Check(r.Byte()==1 && r.U16()==17 && r.Byte()==1 && r.U16()==d.Id);
        Check(r.I32()==8000+4800+4567 && r.I32()==1 && r.I32()==9400 && r.U16()==5);
        Console.WriteLine("PASS tower selector: native world map, fee by character level and entry count, updated PVF lottery cost, jackpot and next floor");
    }

    internal static void Run(NativePvfArchive archive, string directory)
    {
        var catalog = NativeDungeonCatalog.For(archive);
        var dale=catalog.Get(100);
        using(var daleResources=new NativePvfResources(archive.Path,1))
        {
            var store=new LocalStore(Path.Combine(directory,"dale.db"));
            var account=store.Login("southern-dale",20,1);
            Check(store.Create(account,"DaleGate"u8.ToArray(),daleResources.Templates[0])==0);
            var role=store.Characters(account.Id).Single();
            var owner=store.LoadCharacter(account.Id,role.Id,daleResources.Templates[0],archive);
            Check(daleResources.WorldMaps.Maps[14].HasDungeon(100));
            owner=owner with {State=owner.State with {Village=2,Area=7,UserWarPoints=9}};
            Check(NativeSoloDungeon.CheckEntry(archive,owner,dale,0)!=0 && dale.GoldCardDisabled);
            owner=owner with {State=owner.State with {UserWarPoints=10}};
            Check(NativeSoloDungeon.CheckEntry(archive,owner,dale,0)==0);
            var run=new Runtime.TutorialRun(NativeSoloDungeon.Load(daleResources,owner,dale,0),100);
            Check(run.Current.MapId>0 && run.Scene.DungeonId==100);
            Console.WriteLine($"PASS Southern Dale map 14, real gate 2/7 respects 9/10 points, actual starting map {run.Current.MapId}, paid card disabled");
            Check(daleResources.GameMasterCommands.TrySuper("super 60 鬼泣",0,archive,out int target,out int branch,out int stage) &&
                target==60 && branch==2 && stage==0);
            owner=store.GmSetLevel(role,target,daleResources,(branch,stage));
            Check(owner.Character.FirstGrowType==2 && store.LoadCharacter(account.Id,role.Id,daleResources.Templates[0],archive).Character.Level==60);
            var reagent=store.GmAddItem(owner.Character,daleResources,1254,false);
            var item=store.GmAddItem(owner.Character,daleResources,105000,false);
            var request=new ChronicleRequest((ushort)reagent.Slots.Single(),1254,(ushort)item.Slots.Single(),105000,0);
            var success=store.EnchantChronicle(owner.Character,request,daleResources,true);
            Check(success.Error==0 && success.Owner.State.Items.Single(i=>i.Location=="main" && i.Slot==request.TargetSlot).ChronicleSkills==1);
            Check(store.EnchantChronicle(owner.Character,request,daleResources,true).Error==19);
            item=store.GmAddItem(owner.Character,daleResources,105000,false);
            var failure=store.EnchantChronicle(owner.Character,request with {TargetSlot=(ushort)item.Slots.Single()},daleResources,false);
            Check(failure.Error==0 && !failure.Owner.State.Items.Any(i=>i.Location=="main" && i.Slot==item.Slots.Single() && i.ItemId==105000));
            var pc=store.GmPcRoomDay(owner.Character,daleResources);
            Check(pc.Character.PcRoomUntil>DateTimeOffset.UtcNow.ToUnixTimeSeconds() && store.ActiveContracts(account.Id,DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Any(p=>p.Type==12));
            Console.WriteLine("PASS named GM profession + level, real third Chronicle success and destruction, duplicate rejection, one-day PC room entitlement");
        }
        var deathTower = catalog.Get(11000);
        var illusionTower = catalog.Get(11001);
        var maps = NativeMapCatalog.For(archive);
        Check(deathTower.DeathTowerMaps.Count == 45 && deathTower.DeathTowerMaps[0] == 30001 &&
            deathTower.DeathTowerMaps[^1] == 30045);
        Check(illusionTower.DeathTowerMaps.Count == 15 && illusionTower.DeathTowerMaps[0] == 31001 &&
            illusionTower.DeathTowerMaps[^1] == 31025);
        Check(deathTower.DeathTowerMaps.All(map => maps.BelongsToDungeon(map, deathTower.Id)) &&
            illusionTower.DeathTowerMaps.All(map => maps.BelongsToDungeon(map, illusionTower.Id)));
        Check(deathTower.LimitsTowerConsumables && deathTower.TowerItemDrop && deathTower.TowerMaxRewardCards==10
            && !illusionTower.LimitsTowerConsumables && !illusionTower.TowerItemDrop && illusionTower.TowerMaxRewardCards==4);
        var townAttack = catalog.Get(20000);
        Check(townAttack.WorldMapInfo is { Coordinates.Length: 4, Image: "WorldMap/Act1/Lorien.img" });
        var training = catalog.Get(18);
        Check(training.ProhibitPractice);

        string path = "dungeon/towers/towerofdeath.dgn";
        string fixture = Path.Combine(directory, "dungeon-metadata.pvf");
        NativePvfFixture.Write(archive, fixture, new Dictionary<string, byte[]>
        {
            [path] = NativePvfFixture.ChangeAfter(archive, path, "[death tower map indexes]", 3, 30002)
        });
        using var changed = new NativePvfArchive(fixture);
        var current = NativeDungeonCatalog.For(changed).Get(11000);
        Check(current.DeathTowerMaps[0] == 30002 && current.DeathTowerMaps.Count == deathTower.DeathTowerMaps.Count);
        Check(deathTower.DeathTowerMaps[0] == 30001);
        using var resources = new NativePvfResources(archive.Path, 1);
        var stages = resources.DeathTowerStages;
        var towerRules = resources.DeathTowerRules;
        Check(towerRules.ItemProbability.SequenceEqual([50, 99, 199]) && towerRules.GoldWeight == 11);
        Check(towerRules.RewardCards.Length == 99 && towerRules.RewardCards[0] == 1);
        Check(towerRules.IllusionCards.Length == 15 && towerRules.IllusionCards[0] == 1);
        Check(towerRules.ApcExperienceWeight == 3 && towerRules.MonsterExperienceWeight == 1);
        Check(towerRules.CardCount(deathTower,1,0)==1 && towerRules.CardCount(illusionTower,1,0)==1);
        Check(Math.Abs(towerRules.ExperienceWeight(deathTower,1)-1.987f)<0.001f);
        Check(towerRules.ProbabilityThresholds(10)==(500,990)
            && towerRules.ProbabilityThresholds(11)==(500,990));
        var random = new Native85Server.Runtime.NativeLibcRandom(85);
        int randomFloors = 0;
        foreach (var dungeon in new[] { deathTower, illusionTower })
            for (int index = 0; index < dungeon.DeathTowerMaps.Count; index++)
            {
                var floor = stages.Prepare(dungeon.Id, index + 1, random);
                Check(floor.Map == dungeon.DeathTowerMaps[index] && floor.Monsters.Count > 0);
                var packet = new Native85Server.Protocol.PacketReader(floor.Packet());
                Check(packet.U16() == index + 1 && packet.I32() == floor.Seed && packet.U16() == floor.Map);
                Check(packet.Byte() == floor.Monsters.Count);
                for (int row = 0; row < floor.Monsters.Count; row++)
                {
                    var monster = floor.Monsters[row];
                    Check(packet.I32() == monster.SpawnOrder && packet.U16() == floor.FirstMonster + row &&
                        packet.I32() == monster.Id && packet.Byte() == monster.Level && packet.Byte() == monster.Kind);
                    Check(packet.Byte() == 0 && packet.Byte() == 0);
                }
                Check(packet.Byte() == 0);
                if (floor.Monsters.Any(m => m.Kind == 5 && m.SpawnOrder >= 64)) randomFloors++;
                if (dungeon == deathTower && index == 0)
                    Check(floor.Monsters.Count == 3 && floor.Monsters.All(m => m.Id == 55001 && m.Level == 50));
            }
        Check(randomFloors == 15);
        string rulesPath = Path.Combine(directory,"tower-rules.pvf");
        var changedRules = NativePvfFixture.ChangeAfter(archive,"etc/deathtower.etc","[apc exp weight]",1,5);
        NativePvfFixture.Write(archive,rulesPath,new Dictionary<string,byte[]> { ["etc/deathtower.etc"] = changedRules });
        using var refreshed = new NativePvfResources(rulesPath,2);
        Check(refreshed.DeathTowerRules.ApcExperienceWeight == 5 && resources.DeathTowerRules.ApcExperienceWeight == 3);
        Console.WriteLine("PASS native DGN death-tower floor indexes, world-map metadata and per-archive refresh");
    }

    private static void Check(bool condition,
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidDataException("Dungeon metadata self-test failed: " + expression);
    }
}
