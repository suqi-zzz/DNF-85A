using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal readonly record struct TutorialBossCheckResult(bool Accepted, bool Depleted);

internal sealed class TutorialRoom(int x, int y, int mapId, int seed,
    int initialDropUniqueId,
    Dictionary<ushort, TutorialMonster> monsters)
{
    internal int X { get; } = x;
    internal int Y { get; } = y;
    internal int MapId { get; } = mapId;
    internal int Seed { get; } = seed;
    internal bool Loaded { get; set; }
    internal Dictionary<ushort, TutorialMonster> Monsters { get; } = monsters;
    internal NativeGroundItemRegistry GroundItems { get; } = new(initialDropUniqueId);
    // Native CBattle_Field::check_grid_clear checks assigned_team == 100.
    // The tutorial's protected Seria actor belongs to team 0.
    internal int EnemiesRemaining => Monsters.Values.Count(monster => monster.Team == 100);
    internal bool Cleared => EnemiesRemaining == 0;
}

/// <summary>Per-session authority for the PVF tutorial's live map objects.</summary>
internal sealed class TutorialRun : INativeDungeonRun
{
    private readonly TutorialScene _scene;
    internal TutorialScene Scene => _scene;
    internal Guid InstanceId { get; } = Guid.NewGuid();
    private readonly Dictionary<(int X, int Y), TutorialRoom> _rooms = [];
    private int _nextUid;
    private readonly Dictionary<ushort, TutorialMonster> _deadBosses = [];
    // CBattle_Field::map_order_ contains the boss UIDs assigned while rooms
    // are assembled. A successful CMD117 consumes its actual UID once.
    private readonly HashSet<ushort> _pendingBossChecks = [];
    private readonly int _startMap;
    private readonly NativeTutorialMonsterDropGenerator? _monsterDrops;
    internal bool ClearNotificationSent { get; private set; }
    internal int SkillsUsed { get; private set; }
    internal TutorialRoom Current { get; private set; }
    internal NativeDungeonClock Clock { get; }
    Guid INativeDungeonRun.InstanceId => InstanceId;
    TutorialScene INativeDungeonRun.Scene => Scene;
    NativeDungeonClock INativeDungeonRun.Clock => Clock;
    bool INativeDungeonRun.ClearNotificationSent => ClearNotificationSent;
    internal int MapMoves { get; private set; }
    internal bool EntryTicketConsumed { get; set; }
    internal Lazy<NativeSoloClearPlan>? SoloClear { get; set; }
    internal NativeDungeonKillStatistics Kills { get; } = new();

    internal TutorialRun(TutorialScene scene, ushort firstMonsterUid, TimeProvider? time = null,
        NativeTutorialMonsterDropGenerator? monsterDrops = null, int? startMapForTest = null)
    {
        Clock = new(time);
        _scene = scene;
        _monsterDrops = monsterDrops;
        if (scene.StartMaps.Count == 0) throw new InvalidDataException("教程没有 PVF 起始地图候选项。");
        _startMap = startMapForTest ?? scene.StartMaps[Random.Shared.Next(scene.StartMaps.Count)];
        if (!scene.Monsters.ContainsKey(_startMap))
            throw new InvalidDataException("Tutorial start-map override has no native PVF monster script.");
        _nextUid = firstMonsterUid;
        Current = GetRoom(scene.StartX, scene.StartY);
    }

    private TutorialRoom GetRoom(int x, int y, Action<TutorialRoom>? beforeNewRoom = null)
    {
        if (_rooms.TryGetValue((x, y), out var existing)) return existing;
        int mapId = (x, y) == (_scene.StartX, _scene.StartY) ? _startMap : SelectMap(x, y);
        if (!_scene.Monsters.TryGetValue(mapId, out var templates))
            throw new InvalidDataException($"Native tutorial map {mapId} lacks its monster table.");
        if (_nextUid <= 0 || _nextUid + templates.Length > ushort.MaxValue)
            throw new InvalidDataException("Tutorial monster UIDs exceed the native 16-bit range.");
        var monsters = new Dictionary<ushort, TutorialMonster>();
        int nextUid = _nextUid;
        foreach (var template in templates)
        {
            ushort uid = checked((ushort)nextUid++);
            monsters.Add(uid, template);
        }
        var room = new TutorialRoom(x, y, mapId, Random.Shared.Next(1, int.MaxValue),
            NativeLibcRandom.Shared.GetRandInt(60000), monsters);
        bool hasObjectItemActions = _scene.SpecialPassiveItemDrops.TryGetValue(mapId, out var actions)
            && actions.Length != 0;
        if (hasObjectItemActions && _monsterDrops == null)
            throw new InvalidDataException($"Native map {mapId} has object item actions but no PVF object-drop owner.");
        if (_monsterDrops != null)
        {
            foreach (var item in _monsterDrops.GenerateObjectDrops(_scene, mapId))
                room.GroundItems.Register(item.Item, 0, amplifierResolved: true,
                    amplifyType: item.Item.DisplayAmplifyType, amplifyValue: item.Item.DisplayAmplifyValue,
                    packetValue01: item.PacketValue01);
        }
        beforeNewRoom?.Invoke(room);
        _nextUid = nextUid;
        foreach (var (uid, monster) in monsters)
            if (NativeDungeonKillStatistics.MonsterRole(monster.Kind) == 3) _pendingBossChecks.Add(uid);
        _rooms.Add((x, y), room);
        return room;
    }

    internal NativeGroundDrop RegisterGroundItem(WorldItem item, ushort monsterType,
        bool amplifierResolved, byte amplifyType = 0, ushort amplifyValue = 0)
        => Current.GroundItems.Register(item, monsterType, amplifierResolved, amplifyType, amplifyValue);

    internal bool TryGetGroundItem(ushort uniqueId, out NativeGroundDrop? drop)
        => Current.GroundItems.TryGet(uniqueId, out drop);

    internal bool RemoveGroundItemAfterCommit(ushort uniqueId, NativeGroundDrop expected)
        => Current.GroundItems.RemoveAfterCommit(uniqueId, expected);

    internal NativeGroundDrop[] PrepareGroundItems(IReadOnlyList<WorldItem> items, ushort monsterType,
        bool amplifierResolved = true, byte amplifyType = 0, ushort amplifyValue = 0)
        => Current.GroundItems.Prepare(items, monsterType, amplifierResolved, amplifyType, amplifyValue);

    internal bool CommitGroundItems(IReadOnlyList<NativeGroundDrop> drops)
        => Current.GroundItems.CommitPrepared(drops);

    internal IReadOnlyList<WorldItem> GenerateMonsterDrops(TutorialDieMonsterRequest request,
        TutorialMonster monster, int characterLevel, int characterMoney, int? characterLuckPoint,
        Action<string>? onUnsupportedEquipment = null)
    {
        if (_monsterDrops == null) return [];
        return _monsterDrops.Generate(_scene, Current.MapId, monster, request.SuppressRewards,
            characterLevel, characterMoney, characterLuckPoint, onUnsupportedEquipment);
    }

    internal bool CanKill(TutorialDieMonsterRequest request, out TutorialMonster? monster)
    {
        monster = null;
        if (!Current.Loaded || request.PassiveObject != 0
            || !Current.Monsters.TryGetValue(request.MonsterUniqueId, out var current)
            || current.Team != 100) return false;
        monster = current;
        return true;
    }

    private int SelectMap(int x, int y)
    {
        int[] accepted = AcceptedMaps(x, y);
        if (accepted.Length == 0)
            throw new InvalidDataException($"PVF tutorial has no map at ({x},{y}) accepting its native entrance direction.");
        return accepted[Random.Shared.Next(accepted.Length)];
    }

    private int[] AcceptedMaps(int x, int y)
    {
        bool boss = (x, y) == (_scene.BossX, _scene.BossY);
        IReadOnlyList<int> candidates = boss && _scene.BossMaps.TryGetValue((x, y), out var bossCandidates)
            ? bossCandidates
            : !boss && _scene.Maps.TryGetValue((x, y), out var mapCandidates) ? mapCandidates : [];
        int direction = x > Current.X ? 4 : x < Current.X ? 1 : y > Current.Y ? 2 : 8;
        bool randomMap = _scene.RandomMapCells.Contains((x, y));
        return candidates.Where(id => _scene.MapEntrances.TryGetValue(id, out var entrances)
            && (randomMap && entrances.Length == 0 ? _scene.GridTypes[(x, y)] == 15
                : entrances.Any(entrance => (!randomMap || entrance.Area == _scene.GridTypes[(x, y)])
                    && (entrance.Direction & direction) != 0))).ToArray();
    }

    internal bool TryKill(TutorialDieMonsterRequest request, out TutorialMonster? killed)
    {
        killed = null;
        if (!CanKill(request, out var monster) || monster == null) return false;
        Current.Monsters.Remove(request.MonsterUniqueId);
        Kills.Record(monster.Kind, _scene.KillRules.MaximumForMap(Current.MapId));
        if (NativeDungeonKillStatistics.MonsterRole(monster.Kind) == 3) _deadBosses.Add(request.MonsterUniqueId, monster);
        killed = monster;
        return true;
    }

    internal IReadOnlyList<(ushort Uid, TutorialMonster Monster)> GmKillCurrentRoom()
    {
        if (!Current.Loaded || ClearNotificationSent) return [];
        var targets = Current.Monsters.Where(pair => pair.Value.Team == 100).ToArray();
        if (targets.Any(pair => pair.Value.Id is <= 0 or > ushort.MaxValue))
            throw new InvalidDataException("PVF monster index exceeds the native GM death field.");
        var killed = new List<(ushort, TutorialMonster)>(targets.Length);
        foreach (var (uid, monster) in targets)
        {
            if (!TryKill(new(uid, checked((ushort)monster.Id), 0, 0, 1, 1, 0, 0), out var committed)
                || committed == null)
                throw new InvalidDataException("GM room kill lost a live monster between selection and commit.");
            killed.Add((uid, committed));
        }
        return killed;
    }

    internal bool TryComplete()
    {
        if (ClearNotificationSent || !Current.Loaded || !Current.Cleared
            || Current.X != _scene.BossX || Current.Y != _scene.BossY || _deadBosses.Count == 0) return false;
        Clock.Freeze();
        ClearNotificationSent = true;
        return true;
    }

    internal TutorialBossCheckResult CheckBossDeath(TutorialBossCheckRequest request)
    {
        // Dispatcher_BossDieCheck::process matches only map_order_'s UID.
        // Its first u16 is merely client-reported: 0xffff is a hack-audit
        // signal, not a comparison with the PVF monster template or a reason
        // to deny an otherwise valid UID. Retain actual death authority here
        // and consume the pending UID so a replay cannot succeed twice.
        // A boss can die before the room's remaining ordinary enemies; no
        // dungeon-clear notification is required for this acknowledgment.
        if (!_deadBosses.ContainsKey(request.MonsterUid)
            || !_pendingBossChecks.Remove(request.MonsterUid)) return new(false, false);
        return new(true, _pendingBossChecks.Count == 0);
    }

    internal void RecordSkillUse() => SkillsUsed = checked(SkillsUsed + 1);

    internal bool FinishLoading()
    {
        if (Current.Loaded) return false;
        if (!Clock.FinishLoading()) throw new InvalidOperationException("副本房间与加载计时器状态不一致。");
        Current.Loaded = true; return true;
    }

    internal byte Move(TutorialMoveMapRequest request, Action<TutorialRoom>? beforeNewRoom = null)
    {
        byte error = ValidateMove(request); if (error != 0) return error;
        bool newlyEntered = !_rooms.ContainsKey((request.X, request.Y));
        var next = GetRoom(request.X, request.Y, beforeNewRoom);
        Current = next;
        Kills.BeginRoom();
        if (newlyEntered) MapMoves = checked(MapMoves + 1);
        Current.Loaded = false;
        Clock.BeginLoading();
        return 0;
    }
    internal byte ValidateMove(TutorialMoveMapRequest request)
    {
        if (!Current.Loaded || ClearNotificationSent) return 19;
        int distance = Math.Abs(request.X - Current.X) + Math.Abs(request.Y - Current.Y);
        if (request.LayeredMap != 0 || distance != 1
            || !_scene.GridTypes.TryGetValue((request.X, request.Y), out int targetGrid) || targetGrid == 0) return 21;
        // The native MoveMap checks visited rooms before selecting candidates.
        // Returning to one reuses its map/seed/live objects, including the start
        // room, which is not part of ordinary map-specification candidates.
        if (!_rooms.ContainsKey((request.X, request.Y)) && AcceptedMaps(request.X, request.Y).Length == 0) return 21;
        if (!Current.Cleared && !_scene.MoveMapEvenEnemy) return 20;
        return 0;
    }
}
