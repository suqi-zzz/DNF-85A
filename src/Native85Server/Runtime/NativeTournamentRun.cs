using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record TournamentOpponent(int Id,ushort Weight);
internal sealed record TournamentMatch(ushort Uid,int Id,byte Level,byte Role);

internal sealed class NativeTournamentRun
{
    private readonly TournamentOpponent[][] _brackets;
    internal TournamentMatch[] Matches { get; }
    internal NativeDungeonDefinition Dungeon { get; }
    internal byte Difficulty { get; }
    internal ushort Map { get; }
    internal NativeGroundItemRegistry Ground { get; } = new(NativeLibcRandom.Shared.GetRandInt(60000));
    internal TutorialMonster Opponent
    {
        get
        {
            var fight=Matches[Round];
            // ConsistTournament sets both the specific and random drop counts to one.
            return new(fight.Id,fight.Level,fight.Role,100,0);
        }
    }
    internal (int X,int Y) Position { get; }
    private readonly int _seed;
    internal int Round { get; private set; }
    internal Guid Id {get;}=Guid.NewGuid();
    internal NativeRevivalState Life {get;}=new();
    internal long? CardDue {get;set;}
    internal long? Due => SettlementPhase==0 ? Life.Deadline : CardDue;
    internal int SettlementPhase { get; set; }
    internal bool Loaded { get; private set; }
    internal bool Victory => Round==Matches.Length;

    private NativeTournamentRun(NativeDungeonDefinition dungeon,byte difficulty,ushort map,(int,int) position,
        TournamentOpponent[][] brackets,TournamentMatch[] matches,int seed)
    {
        Dungeon=dungeon; Difficulty=difficulty; Map=map; Position=position;
        _brackets=brackets; Matches=matches; _seed=seed;
    }

    internal static NativeTournamentRun Prepare(NativePvfResources resources,NativeDungeonDefinition dungeon,
        LoadedCharacter owner,byte difficulty,NativeLibcRandom random)
    {
        var candidates=dungeon.SoloMazeCandidates(owner,difficulty);
        if(candidates.Count==0) throw new InvalidDataException(dungeon.Resource);
        var maze=candidates[random.NextInt31()%candidates.Count];
        maze.RequireCoordinateLayout();
        var position=maze.Starts[random.NextInt31()%maze.Starts.Count];
        var maps=resources.Maps.DungeonMapsOfType(dungeon.Id,1,maze.Grids[position]);
        if(maps.Count==0) throw new InvalidDataException(dungeon.Resource);
        int map=maps[random.NextInt31()%maps.Count];
        string path="map/"+NativeCharacterInitialData.Index(resources.Archive,"map/map.lst")[map];
        var tokens=resources.Archive.Tokens(path);
        var pool=new List<TournamentOpponent>();
        byte role=0;
        for(int i=0;i<tokens.Count;i++)
        {
            if(tokens[i] is not { Type:5, Text:"[tournament enemies]" or "[tournament monster]" }) continue;
            bool names=tokens[i].Text=="[tournament enemies]";
            int at=i+1;
            int Number() => at<tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
            if(Number()!=1) continue;
            if(pool.Count!=0) throw new InvalidDataException(path);
            if(names) role=at<tokens.Count ? tokens[at++].Text switch {
                "[monster]" => (byte)0, "[apc]" => (byte)5, _ => throw new InvalidDataException(path)
            } : throw new InvalidDataException(path);
            while(at<tokens.Count && tokens[at].Type is 2 or 3 or 4)
            {
                int id=Number();
                ushort weight=checked((ushort)Number());
                if(id<=0 || weight==0) throw new InvalidDataException(path);
                pool.Add(new(id,weight));
                if(names) { _=NativeScriptStrings.ReadText(resources.Archive,tokens,ref at,path); at++; }
            }
        }
        if(pool.Count<15) throw new InvalidDataException($"武斗大会 {path} 缺少 15 组参赛者。");
        void Shuffle<T>(IList<T> list)
        {
            for(int i=1;i<list.Count;i++)
            {
                int j=random.NextInt31()%(i+1);
                (list[i],list[j])=(list[j],list[i]);
            }
        }
        Shuffle(pool);
        var contestants=pool.Take(15).OrderBy(row=>row.Weight).ToList();
        int minimum=contestants[0].Weight;
        var weakest=contestants.TakeWhile(row=>row.Weight==minimum).ToList();
        Shuffle(weakest);
        var current=new TournamentOpponent[16];
        int player=random.NextInt31()%16;
        current[player]=new(0,0);
        current[player^1]=weakest[0];
        var free=Enumerable.Range(0,16).Where(i=>i!=player && i!=(player^1)).ToList();
        Shuffle(free);
        var remaining=weakest.Skip(1).Concat(contestants.Skip(weakest.Count)).ToArray();
        for(int i=0;i<free.Count;i++) current[free[i]]=remaining[i];
        var brackets=new TournamentOpponent[4][];
        var fights=new TournamentMatch[4];
        int uid=random.GetRandInt(60000);
        for(int round=0;round<4;round++)
        {
            brackets[round]=current;
            var opponent=current[player^1];
            byte level=role==5 ? NativeMapAiCharacters.For(resources.Archive).Level(opponent.Id) :
                checked((byte)Math.Clamp(dungeon.BasisLevel,1,255));
            fights[round]=new(checked((ushort)(uid+round)),opponent.Id,level,(byte)(role+(round==3 ? 3 : 0)));
            if(round==3) break;
            var next=new TournamentOpponent[current.Length/2];
            for(int i=0;i<current.Length;i+=2)
            {
                var left=current[i]; var right=current[i+1];
                next[i/2]=left.Id==0 ? left : right.Id==0 ? right :
                    random.GetRandInt(left.Weight)>random.GetRandInt(right.Weight) ? left : right;
            }
            current=next; player/=2;
        }
        return new(dungeon,difficulty,checked((ushort)map),position,brackets,fights,random.GetRandInt(0));
    }

    internal void FinishLoading() => Loaded=true;
    internal bool CanDefeat(ushort uid) => Loaded && !Victory && Matches[Round].Uid==uid;
    internal void Advance() => Round++;

    internal byte[] Information()
    {
        using var w=new PacketWriter();
        w.U16(checked((ushort)Dungeon.Id)); w.Byte(Difficulty); w.Byte(1);
        for(int i=0;i<_brackets.Length;i++)
        {
            var seats=_brackets[i];
            w.Byte((byte)(i+1)); w.Byte((byte)seats.Length);
            for(int slot=0;slot<seats.Length;slot++)
            {
                w.Byte((byte)slot); w.I32(seats[slot].Id); w.U16(seats[slot].Weight);
            }
        }
        for(int i=0;i<Matches.Length;i++)
        {
            var fight=Matches[i];
            w.Byte((byte)(i+1)); w.U16(fight.Uid); w.I32(fight.Id); w.Byte(fight.Level); w.Byte(fight.Role);
        }
        return w.ToArray();
    }

    internal byte[] MapInfo()
    {
        using var w=new PacketWriter();
        w.Byte((byte)Position.X); w.Byte((byte)Position.Y); w.I32(_seed); w.Byte(0); w.Byte(1); w.U16(Map);
        w.Byte(0); w.Byte(0); w.Byte(0);
        return w.ToArray();
    }
}
