using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record AltarAssignment(AltarAction[] Actions, short First, short Last);
internal sealed record AltarPhase(int Duration, int Type, AltarAssignment[] Assignments);
internal sealed class NativeAltarRun
{
    internal int Stage { get; }
    internal byte Difficulty { get; }
    internal byte[] MapInfo { get; }
    internal bool Loaded { get; private set; }
    private readonly long _selectedAt;
    private readonly NativeAltarShop _shop;
    private readonly Dictionary<byte,(int Item,int Cost)> _units = [];
    private long? _lastGaugeCommand;
    internal int Gauge { get; private set; }
    internal int GaugeLevel { get; private set; }
    private readonly List<AltarPhase> _phases = [];
    private readonly List<(int Time,ushort Uid,AltarSummon Unit)> _pending = [];
    private readonly HashSet<ushort> _alive = [];
    private readonly HashSet<ushort> _towers = [];
    private readonly HashSet<ushort> _centers = [];
    internal long? ResultDue { get; private set; }
    internal int EndType { get; private set; } = -1;
    private int _nextPhase, _phaseStart, _elapsed, _nextUid, _nextSpawn;
    private bool _running, _finishedSpawning;
    internal bool Paused { get; private set; }
    internal long? TickDue { get; private set; }

    internal NativeAltarRun(NativePvfResources settings, AltarRidable character, NativeAltarStage stage,
        byte difficulty, long sequence)
    {
        Stage = stage.Id; Difficulty = difficulty; _selectedAt = sequence;
        _shop = settings.AltarShop;
        var catalog = NativeItemCatalog.For(settings.Archive);
        foreach (var slot in character.Slots.Where(s => s.Type == 1 && s.Item != 0))
        {
            var owned = character.Purchases.FirstOrDefault(p => p.Type == 0 && p.Id == slot.Item);
            var unit = _shop.Items.FirstOrDefault(p => p.Type == 0 && p.Id == slot.Item);
            if (owned == null || unit == null || !unit.Levels.TryGetValue(owned.Level,out var level) || !catalog.Contains(level.Index)) continue;
            int cost = catalog.Get(level.Index).AltarGaugeCost;
            if (cost < 0) throw new InvalidDataException("祭坛召唤消耗不能为负数。");
            _units[slot.Number] = (level.Index,checked(cost * _shop.GaugeMultiplier));
        }
        var map = stage.Maps[difficulty] ?? throw new InvalidDataException("祭坛难度没有地图。");
        var index = NativeCharacterInitialData.Index(settings.Archive,"map/map.lst");
        if (!index.TryGetValue(map.Id,out string? relative)) throw new InvalidDataException("祭坛地图未在 map.lst 注册。");
        string path = "map/" + relative;
        var tokens = settings.Archive.Tokens(path);
        var monsters = new List<TutorialMonster>();
        var phases = _phases;
        var assignments = new List<AltarAssignment>();
        bool timeline = false, phase = false;
        int duration = 0, phaseType = 0, center = -1;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type != 5) continue;
            switch (tokens[i].Text)
            {
                case "[center index]" when i+1 < tokens.Count: center = tokens[++i].ScanInt(path); break;
                case "[time line]": timeline = true; break;
                case "[/time line]": timeline = false; break;
                case "[phase]" when timeline: phase = true; duration = phaseType = 0; assignments.Clear(); break;
                case "[duration]" when phase && i+1 < tokens.Count:
                    duration = tokens[++i].ScanInt(path);
                    if (duration < 0) throw new InvalidDataException(path);
                    break;
                case "[type]" when phase && i+1 < tokens.Count:
                    phaseType = tokens[++i].Text switch { "normal" => 0, "named" => 1, "boss" => 2, _ => throw new InvalidDataException(path) };
                    break;
                case "[action assign]" when phase:
                    while (i+1 < tokens.Count && tokens[i+1].Type != 5)
                    {
                        int action = tokens[++i].ScanInt(path);
                        if (i+2 >= tokens.Count || !settings.AltarSummons.Actions.TryGetValue(action,out var rows)) throw new InvalidDataException(path);
                        assignments.Add(new(rows,checked((short)tokens[++i].ScanInt(path)),checked((short)tokens[++i].ScanInt(path))));
                    }
                    break;
                case "[/phase]" when phase: phases.Add(new(duration,phaseType,assignments.ToArray())); phase = false; break;
                case "[monster]" when !timeline:
                    monsters.Clear(); i++;
                    while (i < tokens.Count && tokens[i].Type is 2 or 3 or 4)
                        monsters.Add(NativeDungeonSceneLoader.ReadMapMonster(tokens,ref i,path,map.Id,map.BasisLevel,monsters.Count));
                    i--;
                    break;
            }
        }
        if (timeline || phase || phases.Count == 0) throw new InvalidDataException(path);
        using var w = new PacketWriter();
        w.I32(0); w.I32(1); w.I32(map.Id); w.I32(phases.Sum(p => p.Duration)); w.I32(map.BasisLevel);
        w.I32(phases.Count);
        int start = 0;
        for (int i = 0; i < phases.Count; i++)
        {
            w.I32(i); w.I32(start); w.I32(phases[i].Type);
            start += phases[i].Duration;
        }
        using var towers = new PacketWriter();
        ushort uid = 0;
        foreach (var monster in monsters)
        {
            var purchased = character.Purchases.FirstOrDefault(p => p.Type == 2 && p.Id == monster.Id && p.Level != 0);
            var item = settings.AltarShop.Items.FirstOrDefault(p => p.Type == 2 && p.Id == monster.Id);
            if (purchased == null || item == null || !item.Levels.TryGetValue(purchased.Level,out var tower)) continue;
            _towers.Add(uid);
            if (unchecked((ushort)tower.Index) == center) _centers.Add(uid);
            towers.I32(monster.SpawnOrder); towers.U16(uid++); towers.U16(unchecked((ushort)tower.Index));
            towers.Byte(checked((byte)purchased.Level)); towers.Byte(monster.Kind); towers.Byte(0); towers.Byte(0); towers.Byte(0);
        }
        w.I32(uid); w.Bytes(towers.ToArray());
        MapInfo = w.ToArray();
        _nextUid = uid;
    }

    internal bool FinishLoading(long sequence)
    {
        if (Loaded || sequence <= _selectedAt) return false;
        Loaded = true;
        return true;
    }

    internal bool Pause(bool requested, long now)
    {
        if (!Loaded || _finishedSpawning || requested && !_running && !Paused) return false;
        if (_running == !requested && Paused == requested) return true;
        Paused = requested;
        _running = !requested;
        TickDue = requested ? null : now + 1000;
        return true;
    }

    internal bool CanKill(ushort uid) => Loaded && EndType < 0 && (_alive.Contains(uid) || _towers.Contains(uid));

    internal void RiderDied(long sequence, long now)
    {
        if (Loaded && EndType < 0 && sequence > _selectedAt) Finish(1,now);
    }

    internal int UpgradeGauge(long sequence)
    {
        if (!Loaded || EndType >= 0 || sequence <= _lastGaugeCommand || sequence <= _selectedAt) return 3;
        if (GaugeLevel == 3) return 2;
        int cost = _shop.GaugeUpgradeCost(GaugeLevel);
        if (_shop.GaugeMultiplier <= 0 || Gauge < cost) return 3;
        Gauge -= cost;
        GaugeLevel++;
        _lastGaugeCommand = sequence;
        return 0;
    }

    internal int Summon(byte slot, int item, int level, long sequence)
    {
        if (!Loaded || EndType >= 0 || GaugeLevel != level || sequence <= _lastGaugeCommand || sequence <= _selectedAt) return 3;
        if (!_units.TryGetValue(slot,out var unit)) return 4;
        if (_shop.GaugeMultiplier <= 0 || unit.Item != item || Gauge < unit.Cost) return 2;
        Gauge -= unit.Cost;
        _lastGaugeCommand = sequence;
        return 0;
    }

    internal int EndAfterKill(ushort uid)
    {
        if (!_running) return -1;
        if (_centers.Count == 0 || _centers.Count == 1 && _centers.Contains(uid)) return 0;
        return _nextPhase == _phases.Count && _nextSpawn == _pending.Count && _alive.Count == (_alive.Contains(uid) ? 1 : 0) ? 3 : -1;
    }

    internal void CommitKill(ushort uid, int end, long now)
    {
        _alive.Remove(uid); _towers.Remove(uid); _centers.Remove(uid);
        if (end >= 0) Finish(end,now);
    }

    internal void Finish(int end, long now)
    {
        EndType = end;
        TickDue = null; _running = false; _finishedSpawning = true;
        ResultDue = now + (end == 3 ? 4000 : 1000);
    }

    internal void ResultSent() => ResultDue = null;

    internal List<byte[]> Tick(long now)
    {
        var packets = new List<byte[]>();
        while (TickDue is long due && due <= now)
        {
            if (_shop.GaugeMultiplier > 0) Gauge = _shop.IncreaseGauge(GaugeLevel,Gauge);
            if (!_finishedSpawning && _nextSpawn >= _pending.Count && !PreparePhase())
            {
                _finishedSpawning = true;
            }
            _elapsed = checked(_elapsed + 1000);
            while (_nextSpawn < _pending.Count && _pending[_nextSpawn].Time <= _elapsed)
            {
                var spawn = _pending[_nextSpawn++];
                _alive.Add(spawn.Uid);
                packets.Add(spawn.Unit.Spawn(spawn.Uid));
            }
            TickDue = due + 1000;
        }
        return packets;
    }

    private bool PreparePhase()
    {
        if (_nextPhase == _phases.Count) return false;
        var phase = _phases[_nextPhase++];
        var selected = phase.Assignments.LastOrDefault(a => a.First != -1 && a.First <= _alive.Count && _alive.Count <= a.Last)
            ?? phase.Assignments.LastOrDefault(a => a.First == -1 && a.Last == -1);
        if (selected == null) return false;
        _pending.Clear(); _nextSpawn = 0;
        var repeats = new Dictionary<int,int>();
        int end = checked(_phaseStart + phase.Duration);
        foreach (var action in selected.Actions)
            for (long at = (long)_phaseStart + action.Delay; at < end; at += action.Interval)
            {
                if (action.Limit != 0)
                {
                    int used = repeats.GetValueOrDefault(action.Summon.Monster);
                    if (used > 0 && used >= action.Limit) break;
                    repeats[action.Summon.Monster] = used + 1;
                }
                _pending.Add(((int)at,checked((ushort)_nextUid++),action.Summon));
            }
        // Native completePushSummonObject leaves the first and final inserted elements in place.
        if (_pending.Count > 2)
            _pending.Sort(1,_pending.Count-2,Comparer<(int Time,ushort Uid,AltarSummon Unit)>.Create((a,b) => a.Time.CompareTo(b.Time)));
        _phaseStart = end;
        return true;
    }
}
