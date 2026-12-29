using Native85Server.Data;

namespace Native85Server.Runtime;

internal sealed class NativeBossTowerRun
{
    private readonly NativeDeathTowerStages _stages;
    private Dictionary<ushort,TutorialMonster> _alive=[];
    private long _lastSequence;
    private readonly Guid _run=Guid.NewGuid();
    internal NativeDungeonDefinition Dungeon {get;}
    internal byte Difficulty {get;}
    internal NativeDeathTowerFloor Floor {get;private set;}
    internal NativeGroundItemRegistry Ground {get;private set;}
    internal long? LoadingDue {get;private set;}
    internal long? ResultDue {get;private set;}
    internal bool Paid {get;private set;}
    internal DeathTowerFinish? FinalKill => _alive.Count==1 && Floor.Stage==Dungeon.BossTowerStages.Count
        ? new(Dungeon.Id,Floor.Stage,0,true,_run) : null;
    internal DeathTowerFinish? Defeat(long sequence) => sequence>_lastSequence && LoadingDue==null && ResultDue==null && !Paid
        ? new(Dungeon.Id,Floor.Stage,0,false,_run) : null;
    internal void CommitBlessedRevival(long sequence) => _lastSequence=sequence;
    internal void Finish(long now) => ResultDue=now+5000;
    internal void MarkPaid() { Paid=true;ResultDue=null; }

    internal NativeBossTowerRun(NativeDeathTowerStages stages,NativeDungeonDefinition dungeon,byte difficulty,long sequence,long now)
    {
        _stages=stages;Dungeon=dungeon;Difficulty=difficulty;
        Floor=stages.Prepare(dungeon.Id,1,NativeLibcRandom.Shared);
        Ground=new(Floor.FirstDrop);
        BeginFloor(sequence,now);
    }

    private void BeginFloor(long sequence,long now)
    {
        _alive=Floor.Monsters.Select((monster,index)=>(Uid:checked((ushort)(Floor.FirstMonster+index)),Monster:monster))
            .ToDictionary(row=>row.Uid,row=>row.Monster);
        LoadingDue=now+90000;
        _lastSequence=sequence;
    }

    internal bool Load(long sequence)
    {
        if(LoadingDue==null || sequence<=_lastSequence) return false;
        LoadingDue=null;_lastSequence=sequence;return true;
    }

    internal TutorialMonster? KillTarget(ushort uid,long sequence) =>
        LoadingDue==null && ResultDue==null && !Paid && sequence>_lastSequence ? _alive.GetValueOrDefault(uid) : null;

    internal void CommitKill(ushort uid,long sequence)
    {
        _alive.Remove(uid);
        _lastSequence=sequence;
    }

    internal bool Advance(long sequence,long now)
    {
        if(LoadingDue!=null || ResultDue!=null || Paid || sequence<=_lastSequence || _alive.Count!=0 || Floor.Stage>=Dungeon.BossTowerStages.Count) return false;
        Floor=_stages.Prepare(Dungeon.Id,Floor.Stage+1,NativeLibcRandom.Shared);
        Ground=new(Floor.FirstDrop);
        BeginFloor(sequence,now);
        return true;
    }
}
