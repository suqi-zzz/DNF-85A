using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeTimeSpiralSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string config="etc/global_timespiral.etc";
        const int dungeon=3900,ticket=10093393;
        var tokens=source.Tokens(config);
        int begin=tokens.ToList().FindIndex(t=>t.Text=="[move list]")+1;
        int end=tokens.ToList().FindIndex(begin,t=>t.Text=="[/move list]");
        void WriteRoute(string target,int x,int y)
        {
            var bytes=source.Read(config);
            NativePvfFixture.ChangeToken(source,config,tokens[begin],(uint)x,bytes);
            NativePvfFixture.ChangeToken(source,config,tokens[begin+1],(uint)y,bytes);
            NativePvfFixture.ChangeToken(source,config,tokens[begin+2],1000000,bytes);
            byte[] rule=[..bytes[..tokens[begin+4].SourceOffset],..bytes[tokens[end].SourceOffset..]];
            NativePvfFixture.Write(source,target,new Dictionary<string,byte[]>{[config]=rule});
        }
        string live=Path.Combine(directory,"spiral.pvf");WriteRoute(live,0,4);
        using var settings=new NativePvfResources(source.Path,1);
        var definition=settings.Dungeons.Get(dungeon);var template=settings.Templates[0];
        VerifyPortalRetry(settings,definition);
        var gate=(from town in settings.Towns.Towns.Values from area in town.Areas.Values
            where settings.WorldMaps.AtArea(settings.Towns,town.Id,area.Id)?.HasDungeon(dungeon)==true select (town,area)).Single();
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);var account=store.Login("spiral",20,1);
        Check(store.Create(account,"HelixRun"u8.ToArray(),template)==0,"create");
        var role=store.Characters(account.Id).Single();store.SetTutorialFlag(account.Id,role.Id,31);
        WorldState Read()=>store.LoadCharacter(account.Id,role.Id,template,source).State;
        int Tickets()=>Read().Items.Where(i=>i.ItemId==ticket).Sum(i=>i.Count);
        var seed=Read();var flags=seed.ClearedQuests.ToArray();
        foreach(int quest in (gate.town.JobPermissions.GetValueOrDefault(role.Job)??gate.town.Permission).CompletedQuests) flags[quest]=1;
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());db.Open();
        using var cmd=db.CreateCommand();cmd.Parameters.AddWithValue("$id",role.Id);
        cmd.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$level",definition.MinimumRequiredLevel);
        cmd.Parameters.AddWithValue("$state",JsonSerializer.Serialize(seed with { Village=gate.town.Id,Area=gate.area.Id,Money=1000000,ClearedQuests=flags,
            FatigueDayStartUtc=NativeChannelSchedule.Load(directory).DayStart(DateTimeOffset.UtcNow.AddDays(-1))}));
        Check(cmd.ExecuteNonQuery()==2,"stage");
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log=File.CreateText(Path.Combine(directory,"spiral.log"));log.AutoFlush=true;
        using var startup=new NativePvfArchive(live);
        await using var host=new ServerHost(startup,directory,log);startup.Dispose();
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,settings.Channels.Single(c=>c.ChannelId==11),deadline.Token);
        await client.Login(account.Login);await client.Select();
        async Task Barrier(){await client.Send(439,[]);await client.ReadUntil(1,439);}
        async Task<byte[]> Enter()
        {
            var move=NativeTownDirectionWireSelfTest.Area((byte)gate.area.Id,5);move[0]=(byte)gate.town.Id;
            await client.Send(36,move);await Barrier();await client.Send(15,[]);await client.ReadUntil(0,27);
            int mark=client.Seen.Count;using var pick=new PacketWriter();pick.U16(dungeon);pick.Byte(2);pick.U16(0);
            await client.Send(16,pick.ToArray());await Barrier();
            var room=client.Seen.Skip(mark).SingleOrDefault(p=>p.Class==0 && p.Id==29);
            if(room==null) throw new InvalidDataException($"Time Spiral CMD16 rejected; tickets {Tickets()}, log {Path.Combine(directory,"spiral.log")}");
            return room.Body;
        }
        async Task LoadRoom(){await client.Send(37,new byte[8]);await client.ReadUntil(0,30);}
        async Task Clear(byte[] room)
        {
            for(int i=0;i<room[16];i++)
            {
                await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(BitConverter.ToUInt16(room,23+i*16),suppressDrops:true));
                await client.ReadUntil(0,38);
            }
        }
        async Task<byte[]> Move(int x,int y)
        {
            int mark=client.Seen.Count;await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(x,y));await Barrier();
            return client.Seen.Skip(mark).Single(p=>p.Class==0 && p.Id==29).Body;
        }
        byte[]? previousTrap=null;
        for(int lap=0;lap<3;lap++)
        {
            if(lap==2)
            {
                string original=Path.Combine(directory,"original.pvf");File.Copy(source.Path,original);File.Move(original,live,true);
            }
            var room=await Enter();Check(Tickets()==3-lap,"no early ticket charge");
            for(int y=0;y<3;y++)
            {
                await LoadRoom();Check(Tickets()==2-lap && BitConverter.ToUInt16(room,14)==27100+y,"native approach rooms and one ticket");
                await client.Send(736,[]);Check((await client.ReadUntil(1,736)).Body.AsSpan().StartsWith(new byte[]{0,19}),"non-trap room");
                await Clear(room);room=await Move(0,y+1);
            }
            Check(BitConverter.ToUInt16(room,14)==27103,"first trap");await LoadRoom();await Clear(room);
            if(previousTrap!=null)
            {
                await client.Write(previousTrap);
                Check((await client.ReadUntil(1,736)).Body.AsSpan().StartsWith(new byte[]{0,19}),"previous visit selected this run's trap");
            }
            if(lap==0){string next=Path.Combine(directory,"changed.pvf");WriteRoute(next,1,3);File.Move(next,live,true);}
            if(lap==0)
            {
                int malformed=client.Seen.Count;await client.Send(736,[1]);await Barrier();
                Check(!client.Seen.Skip(malformed).Any(p=>p.Class==1 && p.Id==736),"malformed trap frame selected a route");
                await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(NativeTimeSpiral.TrapObject,passiveObject:true));
                int armed=client.Seen.Count;await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(0,4));await Barrier();
                Check(!client.Seen.Skip(armed).Any(p=>p.Class==0 && p.Id==29) && client.Seen.Skip(armed).Any(p=>p.Class==1 &&
                    p.Id==45 && p.Body.AsSpan().StartsWith(new byte[]{0,19})),"armed trap moved before selection");
            }
            var trap=client.Encode(736,[]);
            previousTrap=trap;
            await client.Write(trap);var selected=(await client.ReadUntil(1,736)).Body;
            byte[] expected=lap==0 ? [1,0,4,0] : lap==1 ? [1,1,3,0] : selected[..4];
            if(lap==2) Check(selected[0]==1 && settings.TimeSpiral!.At(27103)!.Routes.Any(r=>
                r.X==selected[1] && r.Y==selected[2] && r.Result==selected[3]),"original weighted route");
            Check(selected.AsSpan().StartsWith(expected),"pinned trap selection "+Convert.ToHexString(selected));
            await client.Write(trap);Check((await client.ReadUntil(1,736)).Body.AsSpan().StartsWith(expected),"trap replay");
            int beforeMove=client.Seen.Count;await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(0,2));await Barrier();
            Check(!client.Seen.Skip(beforeMove).Any(p=>p.Class==0 && p.Id==29) && client.Seen.Skip(beforeMove).Any(p=>p.Class==1 &&
                p.Id==45 && p.Body.AsSpan().StartsWith(new byte[]{0,19})),"unexpected exit moved the party or returned a different error");
            room=lap==2 ? await Move(0,4) : await Move(expected[1],expected[2]);await LoadRoom();
            Check(BitConverter.ToUInt16(room,14)==settings.TimeSpiral!.MapAt(expected[1],expected[2]),"selected map");
            await Clear(room);
            if(lap==2 && !settings.TimeSpiral.IsTerminal(room[0],room[1]))
            {
                var maze=definition.Mazes.Single();
                var from=(X:(int)room[0],Y:(int)room[1]);
                var paths=new List<List<(int X,int Y)>>();
                foreach(var target in maze.Grids.Keys.Where(c=>settings.TimeSpiral.IsTerminal(c.X,c.Y)))
                {
                    var path=NativeRecruitmentSelfTest.RouteToBoss(maze,target);
                    if(!path.ContainsKey(from)) continue;
                    var steps=new List<(int X,int Y)>();
                    for(var cell=from;cell!=target;) {cell=path[cell];steps.Add(cell);}
                    paths.Add(steps);
                }
                foreach(var cell in paths.OrderBy(s=>s.Count).First())
                {
                    room=await Move(cell.X,cell.Y);await LoadRoom();await Clear(room);
                    if(settings.TimeSpiral.IsTerminal(cell.X,cell.Y)) break;
                }
            }
            await client.ReadUntil(0,31);
            ushort uid=BitConverter.ToUInt16(client.Seen.Last(p=>p.Class==0 && p.Id==2 && p.Body[0]==0).Body,3);
            using var score=new PacketWriter();score.Byte(0);score.U16(37);score.Byte(1);score.U16(uid);score.U32(0);score.Byte(95);
            score.Byte(95);score.I32(1);score.I32(0);score.Zeros(20);score.Byte(0);
            await client.Send(46,score.ToArray());await client.ReadUntil(0,35);
            var round=store.PendingDungeonRounds(account.Id,role.Id).Single();
            await client.Send(69,[]);await client.ReadUntil(1,69);await client.Send(70,[]);await client.ReadUntil(1,70);
            await client.Send(71,[0,1]);await client.ReadUntil(1,71);await client.Send(71,[1,2]);await client.ReadUntil(1,71);await Barrier();
            using var historical=store.OpenDungeonArchive(round.ArchiveHash);
            var settled=store.LoadDungeonRound(round.RunId,historical);
            if(lap==2) Check(historical.ContentHash==source.ContentHash,"original round retained original PVF");
            Check(settled.Settled && settled.Document.Cards.Owners[0][1]==0 && settled.Document.Cards.Owners[1][2]==0,"Helix cards not settled");
            var paid=Read();await client.Send(71,[1,2]);await Barrier();
            Check(JsonSerializer.Serialize(Read())==JsonSerializer.Serialize(paid),"replayed Helix cards");
            Console.WriteLine($"PASS Helix round {lap+1}, terminal {BitConverter.ToUInt16(room,14)}, remaining passes {Tickets()}, EXP {settled.Document.ExperienceCredits.Single().Requested}, PVF {round.ArchiveHash}");
            await client.Send(72,[1,2]);await client.ReadUntil(0,24);
        }
        Check(Tickets()==0,"three uses exactly exhausted daily tickets");
        await client.DisposeAsync();
        using var runtime=new NativePvfRuntime(live);using var pinned=runtime.Acquire();
        string bad=Path.Combine(directory,"invalid.pvf");
        string trapPath="passiveobject/"+NativeCharacterInitialData.Index(source,"passiveobject/passiveobject.lst")[NativeTimeSpiral.TrapObject];
        foreach(var change in new[]{
            (Path:config,Bytes:NativePvfFixture.ChangeToken(source,config,tokens[begin+2],669001)),
            (Path:trapPath,Bytes:NativePvfFixture.ChangeAfter(source,trapPath,"[trap]",1,0))})
        {
            NativePvfFixture.Write(source,bad,new Dictionary<string,byte[]>{[change.Path]=change.Bytes});File.Move(bad,live,true);
            try {using var invalid=runtime.Acquire();throw new InvalidOperationException("Invalid trap PVF was published");}
            catch(InvalidDataException ex) when(ex.Message.Contains(config,StringComparison.OrdinalIgnoreCase)) { }
            Check(pinned.Resources.TimeSpiral!.At(27103)!.Select(669000).Result==1,"bad PVF changed the pinned selection table");
        }
        File.Copy(source.Path,bad);File.Move(bad,live,true);
        using var recovered=runtime.Acquire();Check(recovered.Resources.Archive.ContentHash==source.ContentHash,"corrected candidate");
        Console.WriteLine("PASS Helix: daily tickets, trap replay, invalid exit, pinned/replaced/original routes, settled cards and three town returns");
    }
    private static void VerifyPortalRetry(NativePvfResources settings,NativeDungeonDefinition dungeon)
    {
        var rules=settings.TimeSpiral!;var maze=dungeon.Mazes.Single();var trap=rules.At(27103)!;
        Check(trap.Select(668999).Result==0 && trap.Select(669000) is {X:1,Y:4,Result:1},"original route weight boundary");
        var scene=NativeDungeonSceneLoader.Load(settings.Archive,0,dungeon,maze,maze.Starts.Single(),maze.Bosses.Single(),
            settings.Maps,timeSpiral:rules);
        var run=new TutorialRun(scene,1000,monsterDrops:NativeTutorialMonsterDropGenerator.For(settings.Archive));
        for(int y=0;y<=3;y++)
        {
            run.FinishLoading();run.GmKillCurrentRoom();
            if(y<3) Check(run.Move(new(0,(byte)(y+1),0))==0,"original route to trap");
        }
        const uint seed=31; // First native MT draw in [0,999999] is 709330.
        var random=new NativeMt19937(seed);
        var reply=run.SelectTrap(10,random);
        Check(reply.AsSpan().SequenceEqual(new byte[]{1,1,4,1}),"nonadjacent native destination");
        var origin=run.Current;int moves=run.MapMoves;
        var ordinary=new TutorialMoveMapRequest(trap.OrdinaryExit.X,trap.OrdinaryExit.Y,0);
        try {run.Move(ordinary,_=>throw new IOException("isolated room commit failure"));throw new InvalidDataException("move escaped fault");}
        catch(IOException ex) when(ex.Message=="isolated room commit failure") { }
        Check(run.Current==origin && run.MapMoves==moves && run.SelectTrap(10,random).SequenceEqual(reply),"failed move lost selected tuple");
        Check(run.Move(ordinary)==0 && (run.Current.X,run.Current.Y)==(reply[1],reply[2]) &&
            run.Current.MapId==rules.MapAt(reply[1],reply[2]),"ordinary exit did not resolve to the selected fixed map");
        run.FinishLoading();
        Check(run.SelectTrap(10,random).AsSpan().StartsWith(new byte[]{0,19}),"stale trap frame selected another destination");
        Console.WriteLine($"PASS native trap 27103: boundary 668999/669000, MT seed {seed}, portal to {run.Current.MapId}, failed move and same selection retry");
    }
    private static void Check(bool condition,string reason){if(!condition)throw new InvalidDataException("Time Spiral: "+reason);}
}
