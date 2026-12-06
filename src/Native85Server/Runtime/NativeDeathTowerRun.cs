using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed class NativeDeathTowerRun
{
    private readonly NativeDeathTowerStages _stages;
    private readonly NativeDungeonDefinition _dungeon;
    private Dictionary<ushort, TutorialMonster> _alive = [];
    private long _lastSequence;
    private byte _phase;
    private long? _stageStart;
    private int _completedTime;
    private bool _timedFloor;
    private readonly Guid _run = Guid.NewGuid();
    internal DeathTowerSettlement? Settlement { get; private set; }
    internal long? ResultDue { get; set; }
    internal int ResultStep { get; set; }
    internal NativeDeathTowerFloor Floor { get; private set; }
    internal long? LoadingDue { get; private set; }
    internal NativeGroundItemRegistry Ground { get; private set; }
    internal int DungeonId => _dungeon.Id;
    internal byte Difficulty { get; }
    internal bool Defeated { get; private set; }
    internal bool Cleared => !_alive.Values.Any(monster => monster.Team == 100);
    private int? _gmNextFloor;
    internal bool LastFloor => _gmNextFloor == null && Floor.Stage == _dungeon.DeathTowerMaps.Count;
    internal void GmNextFloor(int target)
    {
        if (!Defeated && Settlement == null && target >= 1 && target <= _dungeon.DeathTowerMaps.Count)
            _gmNextFloor = target;
    }

    internal NativeDeathTowerRun(NativePvfResources resources, NativeDungeonDefinition dungeon, byte difficulty,
        long sequence, long now)
    {
        _stages = resources.DeathTowerStages;
        _dungeon = dungeon;
        Difficulty = difficulty;
        Floor = _stages.Prepare(dungeon.Id, 1, NativeLibcRandom.Shared);
        Ground = new(Floor.FirstDrop);
        BeginFloor(sequence, now);
    }

    private void BeginFloor(long sequence, long now)
    {
        _phase = 0;
        _stageStart = null;
        _timedFloor = false;
        _lastSequence = sequence;
        LoadingDue = checked(now + 120000);
        _alive = Floor.Monsters.Select((monster, index) => (Id: checked((ushort)(Floor.FirstMonster + index)), monster))
            .ToDictionary(entry => entry.Id, entry => entry.monster);
    }

    internal byte[] Information()
    {
        using var writer = new PacketWriter();
        writer.I32(_dungeon.Id);
        writer.U16(checked((ushort)_dungeon.DeathTowerMaps.Count));
        writer.Byte(0); // Normal instance mode.
        writer.Byte(0); // A solo tower has no quick-party buff.
        return writer.ToArray();
    }

    internal bool Load(long sequence)
    {
        if (LoadingDue == null || sequence <= _lastSequence) return false;
        _lastSequence = sequence;
        LoadingDue = null;
        return true;
    }

    internal void ChangePhase(byte command, long sequence, long now)
    {
        if (Defeated || LoadingDue != null || sequence <= _lastSequence) return;
        if (command == 1 && _phase == 0 || command == 2 && _phase == 1 && Cleared)
        {
            _phase = command;
            _lastSequence = sequence;
            if (command == 1) _stageStart = now;
        }
    }

    internal TutorialMonster? KillTarget(ushort uid, long sequence) =>
        _phase == 1 && !Defeated && sequence > _lastSequence ? _alive.GetValueOrDefault(uid) : null;

    internal DeathTowerFinish? FinalKill(ushort uid, long now)
    {
        if (!LastFloor || _timedFloor || !_alive.TryGetValue(uid,out var monster) || monster.Team != 100 ||
            _alive.Any(pair => pair.Key != uid && pair.Value.Team == 100)) return null;
        return new(DungeonId, Floor.Stage, checked(_completedTime + StageTime(now)), true, _run);
    }

    private int StageTime(long now) => checked((int)Math.Max(0, now - (_stageStart ?? now)));

    internal void CommitKill(ushort uid, long sequence, long now)
    {
        _alive.Remove(uid);
        _lastSequence = sequence;
        if (!_timedFloor && Cleared)
        {
            _completedTime = checked(_completedTime + StageTime(now));
            _timedFloor = true;
        }
    }

    internal byte Advance(long sequence, long now)
    {
        if (Defeated || LastFloor) return 22;
        if (_phase != 2 || sequence <= _lastSequence) return 19;
        if (!Cleared) return 22;
        var next = _stages.Prepare(_dungeon.Id, _gmNextFloor ?? Floor.Stage + 1, NativeLibcRandom.Shared);
        _gmNextFloor = null;
        Floor = next;
        Ground = new(next.FirstDrop);
        BeginFloor(sequence, now);
        return 0;
    }

    internal DeathTowerFinish? Defeat(long sequence)
    {
        if (Settlement != null || LoadingDue != null || sequence <= _lastSequence) return null;
        return new(DungeonId, Math.Max(1,Floor.Stage-1),_completedTime,false,_run);
    }

    internal void Finish(DeathTowerSettlement settlement, bool defeated, long now)
    {
        Settlement = settlement;
        Defeated = defeated;
        ResultDue = checked(now + 5000);
    }
}
