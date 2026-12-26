using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed class NativeBloodRun
{
    internal NativeDungeonDefinition Dungeon { get; }
    internal byte Difficulty { get; }
    internal NativeBloodWaves Waves { get; private set; } = null!;
    private readonly NativeMapCatalog _maps;
    private readonly NativeDungeonMaze _maze;
    private readonly (int X,int Y) _start, _boss;
    private (int X,int Y) _position;
    private readonly Dictionary<(int,int),(ushort Map,int Seed,int LastRound)> _visited=[];
    private ushort _map;
    private int _seed;
    private bool _bossMap, _revisit;
    internal bool EntryCommitted { get; private set; }
    internal NativeRevivalState Life {get;}=new();
    internal long? DefeatDue=>Victory ? null : Life.Deadline;
    private readonly HashSet<ushort> _alive = [];
    internal bool CanKill(ushort uid)=>_alive.Contains(uid);
    private int[] _firstUid=[];
    private byte[] _variants=[];
    private int _roundOffset;
    private readonly PriorityQueue<(int Row,int Spawn), (long Due,int Row)> _timers = new();
    private int _next;
    private int _round;
    private byte _group;
    private bool _started;
    private long? _registerDue, _choiceDue;
    private bool _roomFinished;
    private long _roundStart;
    private readonly NativeBloodRewardRules _rewards;
    internal Guid Id { get; }=Guid.NewGuid();
    internal int FinishedRounds { get; private set; }
    internal int PlayTime { get; private set; }
    internal int Score { get; private set; }
    internal bool Victory => _position==_boss && _roomFinished && FinishedRounds==Dungeon.BloodMaxRound;
    internal long? ResultDue { get; set; }
    internal int ResultStep { get; set; }
    internal long? TickDue
    {
        get
        {
            if (_timers.TryPeek(out _,out var first)) return first.Due;
            return _registerDue ?? _choiceDue;
        }
    }
    internal long? LoadingDue { get; private set; }
    internal void Loaded() { EntryCommitted=true; LoadingDue=null; }

    internal NativeBloodRun(NativePvfResources resources, NativeDungeonDefinition dungeon,
        LoadedCharacter owner, byte difficulty, long now)
    {
        Dungeon=dungeon;
        _rewards=resources.BloodRewards;
        _maps=resources.Maps;
        Difficulty=difficulty;
        var mazes=dungeon.SoloMazeCandidates(owner,difficulty);
        if (mazes.Count==0) throw new InvalidDataException($"祭坛 {dungeon.Id} 缺少可用迷宫。");
        _maze=mazes[Random.Shared.Next(mazes.Count)];
        _maze.RequireCoordinateLayout();
        _start=_maze.Starts[Random.Shared.Next(_maze.Starts.Count)];
        _boss=_maze.Bosses[Random.Shared.Next(_maze.Bosses.Count)];
        var starts=resources.Maps.StartMaps(dungeon.Id,_maze.Grids[_start]);
        if (starts.Count==0) throw new InvalidDataException($"祭坛 {dungeon.Id} 缺少起始地图。");
        EnterMap(_start,checked((ushort)starts[Random.Shared.Next(starts.Count)]),now);
    }

    private void EnterMap((int X,int Y) position,ushort map,long now)
    {
        _position=position; _map=map;
        Waves=_maps.BloodWaves(_map);
        if (Waves.Ultimate!=(Dungeon.BloodDungeonType==2)) throw new InvalidDataException($"祭坛地图 {_map} 模式不符。");
        _started=false; _roomFinished=false; _next=0; _choiceDue=null; _registerDue=null;
        _revisit=_visited.TryGetValue(position,out var saved);
        LoadingDue=checked(now+120000);
        if(_revisit)
        {
            _seed=saved.Seed;_roomFinished=true;_started=true;
            return;
        }
        _roundOffset=_visited.Count==0 ? 0 : _visited.Values.Max(r=>r.LastRound)+1;
        _seed=NativeLibcRandom.Shared.GetRandInt(0);
        _firstUid=new int[Waves.Phases.Length];
        _variants=Enumerable.Repeat((byte)19,Waves.Phases.Length).ToArray();
        int uid=1;
        bool bossMap=_maps.DungeonMapsOfType(Dungeon.Id,1,_maze.Grids[position]).Contains(_map);
        _bossMap=bossMap;
        int variantRound=Waves.Ultimate ? -1 : NativeLibcRandom.Shared.GetRandInt(bossMap ? 4 : 5);
        for(int row=0;row<Waves.Phases.Length;row++)
        {
            var phase=Waves.Phases[row]; var monster=phase.Monster;
            _firstUid[row]=uid;
            long count=(long)monster.Spawns*(monster.InitialCount+(long)monster.CountAt(monster.Spawns-1))/2;
            if (count>ushort.MaxValue+1L-uid) throw new InvalidDataException($"祭坛地图 {_map} 怪物数量超过协议容量。");
            uid+=(int)count;
            if(phase.Round==variantRound && (row==0 || Waves.Phases[row-1].Round!=phase.Round))
            {
                int roll=NativeLibcRandom.Shared.GetRandInt(100);
                _variants[row]=(byte)(roll<=39 ? NativeLibcRandom.Shared.GetRandInt(5) :
                    roll<=69 ? 5+NativeLibcRandom.Shared.GetRandInt(6) : roll<=84 ? 11+NativeLibcRandom.Shared.GetRandInt(4) :
                    roll<=94 ? 15+NativeLibcRandom.Shared.GetRandInt(3) : 18);
            }
        }
        _visited.Add(position,(map,_seed,_roundOffset+Waves.Phases.Max(p=>p.Round)));
    }

    internal byte Move(TutorialMoveMapRequest move,long now)
    {
        if(Victory || DefeatDue.HasValue) return 19;
        if (LoadingDue!=null) return 19;
        if (!_roomFinished) return 20;
        var dest=(X:(int)move.X,Y:(int)move.Y);
        if(move.LayeredMap!=0 || Math.Abs(dest.X-_position.X)+Math.Abs(dest.Y-_position.Y)!=1 ||
            !_maze.Grids.TryGetValue(dest,out int grid) || grid==0) return 21;
        if(_visited.TryGetValue(dest,out var saved)) { EnterMap(dest,saved.Map,now); return 0; }
        bool boss=dest==_boss;
        var given=(boss ? _maze.BossMaps : _maze.Maps).GetValueOrDefault(dest);
        var candidates=given ?? _maps.DungeonMapsOfType(Dungeon.Id,boss ? 1 : 0,grid).ToArray();
        int dir=dest.X>_position.X ? 4 : dest.X<_position.X ? 1 : dest.Y>_position.Y ? 2 : 8;
        var options=candidates.Where(m=>_maps.AcceptsEntrance(m,Dungeon.Id,grid,dir,given==null)).ToArray();
        if(options.Length==0) return 21;
        EnterMap(dest,checked((ushort)options[Random.Shared.Next(options.Length)]),now);
        return 0;
    }

    internal byte[] Information()
    {
        using var w=new PacketWriter();
        w.U16(checked((ushort)Dungeon.Id)); w.Byte(Difficulty); w.Byte(checked((byte)_maze.Index));
        w.Byte((byte)_boss.X); w.Byte((byte)_boss.Y); w.Byte(0); w.Byte(0); w.Byte(0); w.Byte(11);
        return w.ToArray();
    }

    internal byte[] StartMap()
    {
        using var w=new PacketWriter();
        w.Byte((byte)_position.X); w.Byte((byte)_position.Y); w.I32(_seed); w.Byte(0);
        w.Byte(_revisit ? (byte)0 : (byte)1);
        if(!_revisit) {w.U16(_map); w.Byte(0); w.Byte(0); w.Byte(0);}
        return w.ToArray();
    }

    internal IReadOnlyList<NativePacket> Ready(long now)
    {
        if (_started || LoadingDue!=null) return [];
        _started=true;
        _round=Waves.Phases[0].Round;
        _group=Waves.Phases[0].Difficulty;
        var packets=new List<NativePacket>();
        Register(now,true,packets);
        return packets;
    }

    private void Register(long now,bool announce,List<NativePacket> packets)
    {
        _registerDue=null;
        var head=Waves.Phases[_next];
        if(announce)
        {
            _roundStart=now;
            using var w=new PacketWriter(); w.Byte(checked((byte)(_roundOffset+_round+1))); w.I32(head.Delay);
            packets.Add(new(0,215,w.ToArray()));
        }
        int count=Math.Max(1,head.TimerCount);
        for(int i=0;i<count;i++)
        {
            int row=_next++;
            var phase=Waves.Phases[row];
            if (_variants[row]!=19)
            {
                using var w=new PacketWriter(); w.I32(phase.Monster.Id); w.Byte(_variants[row]);
                packets.Add(new(0,213,w.ToArray()));
            }
            _timers.Enqueue((row,0),(checked(now+phase.Delay),row));
        }
    }

    internal IReadOnlyList<NativePacket> Tick(long now)
    {
        var packets=new List<NativePacket>();
        if(_choiceDue<=now)
        {
            bool last=_round==Dungeon.BloodMaxRound-1;
            byte choice=(byte)(last || NativeLibcRandom.Shared.GetRandInt(100)>49 ? 1 : 2);
            if (!last) packets.Add(new(0,294,[choice,(byte)_round]));
            SelectGroup(choice,now,packets);
        }
        if(_registerDue<=now) Register(now,false,packets);
        while(_timers.TryPeek(out var timer,out var priority) && priority.Due<=now)
        {
            _timers.Dequeue();
            var phase=Waves.Phases[timer.Row]; var monster=phase.Monster;
            int count=monster.CountAt(timer.Spawn);
            int interval=timer.Row==Waves.Phases.Length-1 ? (_bossMap ? -1 : 0) : monster.Interval;
            long before=(long)timer.Spawn*(2L*monster.InitialCount+(timer.Spawn-1L)*monster.CountIncrement)/2;
            using var w=new PacketWriter(); w.U16(checked((ushort)count));
            for(int i=0;i<count;i++)
            {
                ushort uid=checked((ushort)(_firstUid[timer.Row]+before+i));
                _alive.Add(uid);
                w.Byte(before+i==0 ? _variants[timer.Row] : (byte)19); w.U16(uid); w.I32(monster.Id);
                w.Byte(interval==-1 ? (byte)3 : (byte)0); w.Byte(Waves.Ultimate ? (byte)70 : (byte)60);
                w.U16(unchecked((ushort)(phase.Rate*1000f))); w.U16(unchecked((ushort)monster.X));
                w.U16(unchecked((ushort)monster.Y)); w.U16(unchecked((ushort)monster.Range));
            }
            w.U16(unchecked((ushort)interval)); packets.Add(new(0,210,w.ToArray()));
            if(timer.Spawn+1<monster.Spawns)
                _timers.Enqueue((timer.Row,timer.Spawn+1),(checked(now+Math.Max(0,interval)),timer.Row));
            else if (_timers.Count==0)
            {
                if (_next<Waves.Phases.Length && Waves.Phases[_next].Round==_round && Waves.Phases[_next].Difficulty==_group)
                    _registerDue=checked(now+monster.Duration-(long)monster.Interval*monster.Spawns);
                else if(_alive.Count==0) FinishRound(now,packets);
            }
        }
        return packets;
    }

    internal IReadOnlyList<NativePacket> Killed(ushort[] ids,long now)
    {
        var packets=new List<NativePacket>();
        bool removed=false;
        foreach(var id in ids) removed|=_alive.Remove(id);
        if (removed && _alive.Count==0 && TickDue==null) FinishRound(now,packets);
        return packets;
    }

    private void FinishRound(long now,List<NativePacket> packets)
    {
        if(_roomFinished) return;
        FinishedRounds=checked(_roundOffset+_round+1);
        PlayTime=checked(PlayTime+(int)(now-_roundStart));
        if(Waves.Ultimate) Score=checked(Score+_rewards.Score(_group));
        int next=Array.FindIndex(Waves.Phases,_next,p=>p.Round!=_round);
        if(next<0)
        {
            _roomFinished=true;
            if(Victory) ResultDue=checked(now+5000);
            return;
        }
        _next=next;
        _round=Waves.Phases[next].Round;
        _group=Waves.Phases[next].Difficulty;
        if (!Waves.Ultimate) { Register(now,true,packets); return; }
        bool last=_round==Dungeon.BloodMaxRound-1;
        _choiceDue=checked(now+(last ? 1000 : 10000));
        if (!last)
        {
            using var w=new PacketWriter(); w.Byte(0); w.Byte((byte)_round); w.U16(10);
            packets.Add(new(0,294,w.ToArray()));
        }
    }

    private bool SelectGroup(byte choice,long now,List<NativePacket> packets)
    {
        if (_choiceDue==null || choice is not (1 or 2)) return false;
        byte group=_round==Dungeon.BloodMaxRound-1 ? (byte)1 : choice;
        int start=Array.FindIndex(Waves.Phases,_next,p=>p.Round==_round && p.Difficulty==group);
        if(start<0) return false;
        _next=start; _group=group; _choiceDue=null;
        Register(now,true,packets);
        return true;
    }

    internal IReadOnlyList<NativePacket> Choose(byte choice,long now)
    {
        var packets=new List<NativePacket>();
        if (SelectGroup(choice,now,packets)) packets.Insert(0,new(1,314,[1,choice]));
        return packets;
    }
}
