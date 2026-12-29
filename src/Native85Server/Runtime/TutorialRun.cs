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
    internal int Layer {get;init;}
    internal int Seed { get; } = seed;
    internal bool Loaded { get; set; }
    internal bool HasDelilah { get; set; }
    internal NativeRidable[] Ridables { get; init; }=[];
    private readonly Dictionary<int,byte> _ridableStates=[];
    internal bool Visible(NativeRidable item,bool regenerate)=>
        !_ridableStates.TryGetValue(item.Id,out byte state) || state==3 && regenerate;
    internal void Reveal(bool regenerate)
    {
        foreach(var item in Ridables)
            if(Visible(item,regenerate)) _ridableStates[item.Id]=1;
    }
    internal bool ChangeRidable(int id,byte state)
    {
        if(!_ridableStates.TryGetValue(id,out var previous) || previous is not (1 or 2)) return false;
        _ridableStates[id]=state;
        return true;
    }
    internal Dictionary<ushort, TutorialMonster> Monsters { get; } = monsters;
    internal TutorialMonster? GmSummon {get;init;}
    private readonly Dictionary<ushort, int> _hellGroups = CountHellGroups(monsters.Values);
    private static Dictionary<ushort, int> CountHellGroups(IEnumerable<TutorialMonster> actors)
    {
        var counts = new Dictionary<ushort, int>();
        foreach (var group in actors.Where(m => m.HellGroupOrder != 0).GroupBy(m => (m.HellGroupOrder, m.HellGroupIndex)))
            counts.TryAdd(group.Key.HellGroupIndex, group.Count());
        return counts;
    }
    internal int RemainingInHellGroup(TutorialMonster monster) =>
        monster.HellGroupOrder == 0 ? 0 : _hellGroups.GetValueOrDefault(monster.HellGroupIndex);
    internal void RecordHellKill(TutorialMonster monster)
    {
        int count = RemainingInHellGroup(monster);
        if (count == 1) _hellGroups.Remove(monster.HellGroupIndex);
        else if (count > 1) _hellGroups[monster.HellGroupIndex] = count - 1;
    }
    internal HashSet<ushort> DropLimitExcluded { get; } = [];
    internal NativeGroundItemRegistry GroundItems { get; } = new(initialDropUniqueId);
    // Native CBattle_Field::check_grid_clear checks assigned_team == 100.
    // The tutorial's protected Seria actor belongs to team 0.
    internal int EnemiesRemaining => Monsters.Values.Count(monster => monster.Team == 100 && !monster.IsSpecialMapActor);
    internal bool Cleared => EnemiesRemaining == 0;
}

internal sealed class NativeRevivalState
{
    internal long? Deadline {get;private set;}
    private readonly HashSet<ushort> _revived=[];
    internal bool WasRevived(ushort uid)=>_revived.Contains(uid);
    private int _charged;
    private long? _sequence;
    internal bool Die(long sequence,long now,bool blessed,int delay=10000)
    {
        if(Deadline.HasValue || sequence<=_sequence) return false;
        _sequence=sequence;
        Deadline=blessed ? null : checked(now+delay);
        return true;
    }
    internal bool CanRevive(long sequence)=>Deadline.HasValue && sequence>_sequence;
    internal void Revive(long sequence,bool charged,ushort target)
    {
        _sequence=sequence;
        Deadline=null;
        Count(target,charged);
    }
    internal void Count(ushort target,bool charged)
    {
        _revived.Add(target);
        if(charged) _charged++;
    }
    internal (bool Free,int? Remaining) Rules(NativeDungeonDefinition dungeon,byte difficulty,int members,
        NativePvfResources resources,LocalStore store,long now)
    {
        bool configured=dungeon.CoinByDifficulty.TryGetValue(difficulty,out var rule);
        if(configured && !rule.Charged) return (true,null);
        // Event 94 lifts the party cap even on difficulties that still charge a coin.
        if(dungeon.DeclaredTags.Contains("[dimension dungeon]") && store.IsScheduleEventActive(94,now))
            return (resources.DimensionRental.CoinByDifficulty.TryGetValue(difficulty,out var item) && !item.Charged,null);
        int? limit=dungeon.CoinLimit==-1 ? null : dungeon.CoinLimit;
        if(configured && rule.Limit!=-1) limit=Math.Min(limit ?? rule.Limit,rule.Limit);
        if(dungeon.PartyMemberCoinLimit!=0)
        {
            int shared=checked(dungeon.PartyMemberCoinLimit*members);
            limit=Math.Min(limit ?? shared,shared);
        }
        return (false,limit.HasValue ? Math.Max(0,limit.Value-_charged) : null);
    }
}

/// <summary>Per-session authority for the PVF tutorial's live map objects.</summary>
internal sealed class TutorialRun : INativeDungeonRun
{
    private TutorialScene _scene;
    private (int Id,byte Level,byte Kind)? _nextSummon;
    internal bool QueueGmSummon(NativePvfResources resources,int id,int level,bool apc)
    {
        if(!Current.Loaded || ClearNotificationSent || _nextSummon.HasValue || id is <1 or >ushort.MaxValue) return false;
        if(apc)
        {
            var actors=NativeMapAiCharacters.For(resources.Archive);
            if(!actors.Contains(id)) return false;
            level=actors.Level(id);
        }
        else
        {
            if(level is <1 or >255 || !NativeCharacterInitialData.Index(resources.Archive,"monster/monster.lst").TryGetValue(id,out var resource)) return false;
            _=resources.Archive.Tokens("monster/"+resource);
        }
        _nextSummon=(id,(byte)level,apc?(byte)5:(byte)0);
        return true;
    }
    internal TutorialScene Scene => _scene;
    internal bool GmSelectHellGroup(NativePvfResources resources,int id)
    {
        if(_scene.SealCell is not { } seal || _rooms.ContainsKey(seal) ||
            resources.HellParty.WithGmGroup(_scene,id,resources.Archive) is not { } next) return false;
        _scene=next;
        return true;
    }
    internal DungeonMerchant? Merchant { get; set; }
    private bool _trapArmed;
    private SpiralRoute? _selectedTrap;
    private long _lastTrapSequence=-1;
    internal bool CanSellToNpc => (Current.Loaded && Current.HasDelilah) || (ClearNotificationSent && Merchant != null);
    internal NativeEscortRun? Escort { get; set; }
    internal DungeonMission? Mission { get; set; }
    internal long? TowerRewardDue { get; set; }
    internal long? ClearMenuDeadline { get; set; }
    internal byte[]? TowerRewardPacket { get; set; }
    internal bool TowerRewardSent { get; set; }
    internal Guid InstanceId { get; } = Guid.NewGuid();
    private readonly Dictionary<(int X, int Y), TutorialRoom> _rooms = [];
    private int _nextUid;
    internal ushort EscortUid { get; }
    internal NativePacket[] RoomLoadedPackets()
    {
        var finish = new NativePacket(0,(ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING,WorldPackets.TutorialFinishLoading());
        return _scene.EscortCart is { } cart ? [cart.Spawn(EscortUid),finish] : [finish];
    }
    private readonly TimeProvider _time;
    internal long CurrentUtcSecond => _time.GetUtcNow().ToUnixTimeSeconds();
    // CBattle_Field::map_order_ contains the boss UIDs assigned while rooms
    // are assembled. A successful CMD117 consumes its actual UID once.
    private readonly Dictionary<ushort, TutorialRoom> _pendingBossChecks = [];
    private readonly int _startMap;
    private int _dummyStep;
    private readonly NativeTutorialMonsterDropGenerator? _monsterDrops;
    private readonly int[] _conditionCounts;
    private readonly int _conditionTarget;
    private int _conditionProgress;
    private readonly Dictionary<int, int> _bossHuntKills = [];
    private bool _clearTriggered;
    private long? _lastObjectSequence;
    internal bool ClearNotificationSent { get; private set; }
    internal bool BattleEnded => ClearNotificationSent || Escort?.Complete==true;
    internal long? LoadingDue { get; private set; }
    private long _roomRequestSequence;
    internal long? BossResolutionDue { get; private set; }
    internal byte[]? DeferredBossConfirmation { get; set; }
    // Object triggers reserve UIDs before the client has an actor. A real CMD39 can still report them.
    internal IEnumerable<ushort> BossCleanupTargets => Current.Monsters
        .Where(pair=>pair.Value.Team!=0 && !pair.Value.SpecialObjectIndex.HasValue).Select(pair=>pair.Key);
    internal bool HasBossCleanupTargets => BossCleanupTargets.Any();
    internal bool LastBossInOrdinaryBossRoom(TutorialMonster killed) =>
        _scene.OrdinaryDungeon && _scene.TowerFloor == 0 && (Current.X, Current.Y) == (_scene.BossX, _scene.BossY)
        && NativeDungeonKillStatistics.MonsterRole(killed.Kind) == 3 && HasBossCleanupTargets
        && !Current.Monsters.Values.Any(actor => actor.Team != 0 && NativeDungeonKillStatistics.MonsterRole(actor.Kind) == 3);

    internal bool HasEnteredDungeon { get; private set; }
    internal NativeRevivalState Life {get;}=new();
    // The failure timer checks the party's victory flag again at dispatch.
    // A pending hit can finish the room while its owner is down.
    internal long? DefeatDue => BattleEnded || Scene.Practice ? null : Life.Deadline;
    internal bool RecordDeath(long sequence,long now,bool blessed=false)=>
        Current.Loaded && !BattleEnded && Life.Die(sequence,now,blessed,Scene.VillageFight ? 3000 : 10000);
    internal bool CanRevive(long sequence)=>Life.CanRevive(sequence);
    internal bool CanReportResult => !Scene.Practice && (Scene.TowerFloor == 0 || Scene.Aincrad && TowerRewardSent) && ClearNotificationSent
        && (_conditionCounts.Length == 0 || _conditionProgress >= _conditionTarget);
    internal int SkillsUsed { get; private set; }
    internal TutorialRoom Current { get; private set; }
    internal NativeDungeonClock Clock { get; }
    Guid INativeDungeonRun.InstanceId => InstanceId;
    TutorialScene INativeDungeonRun.Scene => Scene;
    NativeDungeonClock INativeDungeonRun.Clock => Clock;
    bool INativeDungeonRun.CanReportResult => CanReportResult;
    internal int MapMoves { get; private set; }
    internal int ChampionKills {get;private set;}
    internal bool ChampionSuccess=>_scene.ChampionBreak is {} rules && ChampionKills>=rules.Threshold;
    internal NativeSoloClearPlan? SoloClear { get; set; }
    internal NativeDungeonKillStatistics Kills { get; } = new();
    internal int KeyCount { get; private set; }

    internal TutorialRun(TutorialScene scene, ushort firstMonsterUid, TimeProvider? time = null,
        NativeTutorialMonsterDropGenerator? monsterDrops = null, int? startMapForTest = null)
    {
        _time = time ?? TimeProvider.System;
        Clock = new(_time);
        _scene = scene;
        _monsterDrops = monsterDrops;
        _conditionCounts = new int[scene.ClearConditions.Count];
        foreach (var condition in scene.ClearConditions) _conditionTarget += condition.Count;
        if (scene.StartMaps.Count == 0) throw new InvalidDataException("教程没有 PVF 起始地图候选项。");
        _startMap = startMapForTest ?? scene.StartMaps[Random.Shared.Next(scene.StartMaps.Count)];
        if (!scene.Monsters.ContainsKey(_startMap))
            throw new InvalidDataException("Tutorial start-map override has no native PVF monster script.");
        _nextUid = firstMonsterUid;
        if (scene.EscortCart != null)
        {
            if (firstMonsterUid == 0) throw new InvalidDataException("护送车需要有效实体编号。");
            EscortUid = checked((ushort)_nextUid++);
        }
        Current = GetRoom(scene.StartX, scene.StartY);
    }

    private TutorialRoom GetRoom(int x, int y, Action<TutorialRoom>? beforeNewRoom = null, int layer=0)
    {
        if (layer==0 && _rooms.TryGetValue((x, y), out var existing)) return existing;
        int mapId = layer!=0 ? _scene.LayeredMaps[(x,y)][layer-1] :
            (x, y) == (_scene.StartX, _scene.StartY) ? _startMap : SelectMap(x, y);
        var templates = _scene.RoomMonsters(x, y, mapId);
        // CBattle_Field::checkClearedNamedMonsterMap uses the object's index before allocating UIDs.
        if(_scene.NamedMonsterPositions.Length!=0)
            templates=Array.FindAll(templates,m=>!m.IsNamed || m.SpecialObjectIndex is not byte index ||
                index>=_scene.NamedMonsterPositions.Length || !_rooms.ContainsKey(_scene.NamedMonsterPositions[index]));
        var events = _scene.EventActors(x, y, mapId, templates.Length);
        TutorialMonster? gmSummon=null;
        if(_nextSummon is {} requested && templates.Length+events.Length<byte.MaxValue)
        {
            var anchor=Array.Find(templates,t=>t.Team==100 && !t.IsSpecialMapActor && t.Kind==requested.Kind);
            if(anchor!=null)
                gmSummon=new(requested.Id,requested.Level,requested.Kind,100,anchor.SpawnOrder,anchor.SpecificDropCount,anchor.RandomDropCount);
        }
        if (templates.Length + events.Length > byte.MaxValue)
            throw new InvalidDataException($"房间 {mapId} 的怪物数量超过客户端上限。");
        if (_nextUid <= 0 || _nextUid + templates.Length + events.Length + (gmSummon==null?0:1) > ushort.MaxValue
            || templates.Length + events.Length > byte.MaxValue)
            throw new InvalidDataException("Tutorial monster UIDs exceed the native 16-bit range.");
        var monsters = new Dictionary<ushort, TutorialMonster>();
        int nextUid = _nextUid;
        foreach (var template in templates)
        {
            ushort uid = checked((ushort)nextUid++);
            monsters.Add(uid, template);
        }
        PromoteChampions(monsters, _scene.MapChampions.GetValueOrDefault(mapId), _scene.ChampionValues[_scene.Difficulty],
            _scene.Width, _scene.Height, NativeLibcRandom.Shared, _scene.Difficulty);
        int firstEventUid = nextUid;
        foreach (var actor in events)
            monsters.Add(checked((ushort)nextUid++), actor);
        if(gmSummon!=null) monsters.Add(checked((ushort)nextUid++),gmSummon);
        var room = new TutorialRoom(x, y, mapId, Random.Shared.Next(1, int.MaxValue),
            NativeLibcRandom.Shared.GetRandInt(60000), monsters){GmSummon=gmSummon,Layer=layer,
                Ridables=_scene.Ridables.Where(o=>o.MapX==x && o.MapY==y).ToArray()};
        bool hasObjectItemActions = _scene.SpecialPassiveItemDrops.TryGetValue(mapId, out var actions)
            && actions.Length != 0;
        if (hasObjectItemActions && _monsterDrops == null)
            throw new InvalidDataException($"Native map {mapId} has object item actions but no PVF object-drop owner.");
        if (_monsterDrops != null && !_scene.Practice)
        {
            foreach (var item in _monsterDrops.GenerateObjectDrops(_scene, mapId))
                room.GroundItems.Register(item.Item, 0, amplifierResolved: true,
                    amplifyType: item.Item.DisplayAmplifyType, amplifyValue: item.Item.DisplayAmplifyValue,
                    packetValue01: item.PacketValue01);
        }
        SelectMonsterDropLimit(room, _scene.KillRules.DropLimitForMap(mapId), firstEventUid, NativeLibcRandom.Shared);
        beforeNewRoom?.Invoke(room);
        _nextUid = nextUid;
        foreach (var (uid, monster) in monsters)
            if (NativeDungeonKillStatistics.MonsterRole(monster.Kind) == 3) _pendingBossChecks.Add(uid, room);
        _rooms[(x,y)]=room;
        if(gmSummon!=null) _nextSummon=null;
        return room;
    }

    // getAddChampionMobCnt and add_monster_additional_champion.
    internal static void PromoteChampions(Dictionary<ushort, TutorialMonster> monsters, NativeMapChampionCount map,
        int spawnRate, int width, int height, NativeLibcRandom random, byte difficulty = 0)
    {
        long count = map.Count;
        long scaled = (long)spawnRate * (difficulty switch { 1 => 150, 2 => 250, 3 => 500, _ => 100 }) / 100;
        if (!map.Fixed && 100L * scaled / ((long)width * height) > random.GetRandInt(100)) count++;
        if (count == 0) return;
        var candidates = monsters.Where(pair => pair.Value.ChampionCandidate).Select(pair => pair.Key).ToList();
        while (count-- > 0 && candidates.Count > 0)
        {
            int index = random.NextInt31() % candidates.Count;
            ushort uid = candidates[index];
            candidates.RemoveAt(index);
            if (!monsters[uid].SpecialObjectIndex.HasValue)
                monsters[uid] = monsters[uid] with { Kind = 1 };
        }
    }

    internal NativeGroundDrop RegisterGroundItem(WorldItem item, ushort monsterType,
        bool amplifierResolved, byte? amplifyType = null, ushort? amplifyValue = null)
        => Current.GroundItems.Register(item, monsterType, amplifierResolved, amplifyType, amplifyValue);

    // MapInfo::SelectDonsterItemDropLimit shuffles spawn order once. The
    // added event actors have counted_by_map_info_ == 1 and never consume a place.
    private static void SelectMonsterDropLimit(TutorialRoom room, uint limit, int firstEventUid, NativeLibcRandom random)
    {
        if (limit == 0 || room.Monsters.Keys.Count(uid => uid < firstEventUid) <= limit) return;
        var order = room.Monsters.Keys.ToArray();
        for (int i = 1; i < order.Length; i++)
        {
            int other = random.NextInt31() % (i + 1);
            (order[i], order[other]) = (order[other], order[i]);
        }
        room.DropLimitExcluded.UnionWith(order.Where(uid => uid < firstEventUid).Skip((int)limit));
    }

    internal bool TryGetGroundItem(ushort uniqueId, out NativeGroundDrop? drop)
        => Current.GroundItems.TryGet(uniqueId, out drop);

    internal bool RemoveGroundItemAfterCommit(ushort uniqueId, NativeGroundDrop expected)
        => Current.GroundItems.RemoveAfterCommit(uniqueId, expected);

    internal NativeGroundDrop[] PrepareGroundItems(IReadOnlyList<WorldItem> items, ushort monsterType,
        bool amplifierResolved = true, byte? amplifyType = null, ushort? amplifyValue = null)
        => Current.GroundItems.Prepare(items, monsterType, amplifierResolved, amplifyType, amplifyValue);

    internal bool CommitGroundItems(IReadOnlyList<NativeGroundDrop> drops)
        => Current.GroundItems.CommitPrepared(drops);

    internal IReadOnlyList<WorldItem> GenerateMonsterDrops(TutorialDieMonsterRequest request,
        TutorialMonster monster, int characterLevel, int characterMoney, int? characterLuckPoint,
        Action<string>? onUnsupportedEquipment = null, IReadOnlyList<int?>? partyLuck = null, NativeLootLuck? lootLuck=null, int standardDropRate=100,int tableRatio=1,
        int growthMembers=0,(bool First,bool Second) pcDrops=default)
    {
        if (_monsterDrops == null || _scene.Practice) return [];
        return _monsterDrops.Generate(_scene, Current.MapId, monster, request.SuppressRewards,
            characterLevel, characterMoney, characterLuckPoint, onUnsupportedEquipment,
            Current.DropLimitExcluded.Contains(request.MonsterUniqueId), request.MarkCompleted != 0, partyLuck,lootLuck,standardDropRate,tableRatio,
            Current.RemainingInHellGroup(monster) == 1,growthMembers,pcDrops);
    }

    internal bool CanKill(TutorialDieMonsterRequest request, out TutorialMonster? monster, bool bossCleanup = false)
    {
        monster = null;
        if (!Current.Loaded || ClearNotificationSent || request.PassiveObject != 0
            || !Current.Monsters.TryGetValue(request.MonsterUniqueId, out var current)
            || (bossCleanup ? current.Team == 0 : current.Team != 100)) return false;
        monster = Current.RemainingInHellGroup(current) > 0 ? current with { Kind = 0 } : current;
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
        if(_selectedTrap is { } selected && (x,y)==(selected.X,selected.Y))
            return [_scene.TimeSpiral!.MapAt(x,y)];
        if(_scene.SealCell==(x,y)) return _scene.Maps[(x,y)];
        bool boss = (x, y) == (_scene.BossX, _scene.BossY) || _scene.EventDungeon && _scene.BossMaps.ContainsKey((x,y));
        IReadOnlyList<int> candidates = boss && _dummyStep<_scene.DummyPath.Length ? _scene.DummyMaps[(x,y)] :
            boss && _scene.BossMaps.TryGetValue((x, y), out var bossCandidates)
            ? bossCandidates
            : !boss && _scene.Maps.TryGetValue((x, y), out var mapCandidates) ? mapCandidates : [];
        int direction = x > Current.X ? 4 : x < Current.X ? 1 : y > Current.Y ? 2 : 8;
        bool randomMap = _scene.RandomMapCells.Contains((x, y));
        return candidates.Where(id => _scene.MapEntrances.TryGetValue(id, out var entrances)
            && (randomMap && entrances.Length == 0 ? _scene.GridTypes[(x, y)] == 15
                : entrances.Any(entrance => (!randomMap || entrance.Area == _scene.GridTypes[(x, y)])
                    && (entrance.Direction & direction) != 0))).ToArray();
    }

    internal bool TryKill(TutorialDieMonsterRequest request, out TutorialMonster? killed, bool bossCleanup = false)
    {
        killed = null;
        if (!CanKill(request, out var monster, bossCleanup) || monster == null) return false;
        RecordKill(request,monster);
        killed=monster;
        return true;
    }

    private void RecordKill(TutorialDieMonsterRequest request,TutorialMonster monster)
    {
        Current.Monsters.Remove(request.MonsterUniqueId);
        if(_scene.ChampionBreak!=null && monster.Kind is 1 or 2) ChampionKills++;
        Current.RecordHellKill(monster);
        if (_scene.BossRoomHunts.Any(hunt => hunt.Monster == monster.Id))
            _bossHuntKills[monster.Id] = _bossHuntKills.GetValueOrDefault(monster.Id) + 1;
        Kills.Record(monster.Kind, _scene.KillRules.MaximumForMap(Current.MapId));
        if (NativeDungeonKillStatistics.MonsterRole(monster.Kind) == 1 && NativeLibcRandom.Shared.NextInt31() % 100 > 0)
            KeyCount++;
        // CParty::kill_monster processes the cleared grid before the kill condition.
        if (Current.Cleared)
        {
            bool mapCondition = AdvanceCondition("[clear map]", Current.MapId);
            _clearTriggered |= mapCondition || (Current.X, Current.Y) == (_scene.BossX, _scene.BossY) ||
                _scene.TimeSpiral?.IsTerminal(Current.X,Current.Y)==true;
        }
        string kind = monster.Kind switch { 3 => "[hunt boss]", >= 5 and <= 8 => "[hunt apc]", _ => "[hunt monster]" };
        _clearTriggered |= AdvanceCondition(kind, monster.Id);
    }

    private bool AdvanceCondition(string kind, int value)
    {
        if (_conditionCounts.Length == 0) return false;
        for (int i = 0; i < _conditionCounts.Length; i++)
        {
            var condition = _scene.ClearConditions[i];
            if (condition.Kind != kind || condition.Target != value) continue;
            // CClearCondition stops on the first already-full matching row.
            if (_conditionCounts[i] >= condition.Count) return false;
            _conditionCounts[i]++;
            _conditionProgress++;
        }
        return _conditionProgress >= _conditionTarget;
    }

    internal bool TryDestroyObject(ushort objectId, long sequence)
    {
        if (!Current.Loaded || ClearNotificationSent || sequence <= _lastObjectSequence
            || !_scene.MapPassiveObjectIds.TryGetValue(Current.MapId, out var ids) || !ids.Contains(objectId)) return false;
        if(objectId==NativeTimeSpiral.TrapObject && _scene.TimeSpiral!=null && sequence<=_roomRequestSequence) return false;
        _lastObjectSequence = sequence;
        if(objectId==NativeTimeSpiral.TrapObject && _scene.TimeSpiral?.At(Current.MapId)!=null) _trapArmed=true;
        _clearTriggered |= AdvanceCondition("[destroy object]", objectId);
        return true;
    }

    internal NativePacket? GmDropGear(NativePvfResources resources, int id, ushort actor)
    {
        var ground = Current.GroundItems;
        if (!Current.Loaded || ClearNotificationSent || !ground.HasAvailableUid || ground.Count >= byte.MaxValue) return null;
        var items = NativeItemCatalog.For(resources.Archive);
        if (!items.Contains(id) || items.Get(id) is not { Stackable:false, InventoryCategory:1 } gear
            || gear.EquipmentSlot == 12) return null;
        var item = gear.RandomOption ? NativeItemFactory.Standalone.CreateRandomOptionEquipment(gear,0,resources.OptionGive.Generate(gear))
            : NativeItemFactory.Standalone.CreateDefault(gear,1,0);
        var prepared = ground.Prepare([item],0,amplifierResolved:true)[0] with {PlayerDropped=true};
        var packet = new PlayerDropRequest(300,240,0,0,1).Notification(actor,prepared);
        if (!ground.CommitPrepared([prepared])) throw new InvalidOperationException("GM 掉落地面 UID 失效。");
        return new(0,(ushort)NotificationType.ENUM_NOTIPACKET_DROP_ITEM,packet);
    }

    internal IReadOnlyList<(ushort Uid, TutorialMonster Monster, byte KeyCount, byte[]? Confirmation)> GmKillCurrentRoom(NativeGmOperation mode=NativeGmOperation.KillRoom)
    {
        if (!Current.Loaded || ClearNotificationSent) return [];
        var targets = Current.Monsters.Where(pair => !pair.Value.SpecialObjectIndex.HasValue &&
            (mode==NativeGmOperation.KillAllActors || (mode==NativeGmOperation.KillEnemies
                ? pair.Value.Team!=0 : pair.Value.Team==100))).ToArray();
        if (targets.Any(pair => pair.Value.Id is <= 0 or > ushort.MaxValue))
            throw new InvalidDataException("PVF monster index exceeds the native GM death field.");
        var killed = new List<(ushort, TutorialMonster, byte, byte[]?)>(targets.Length);
        foreach (var (uid, monster) in targets)
        {
            if(monster.Team!=100)
            {
                if(monster.Team==0) Current.Monsters.Remove(uid);
                else RecordKill(new(uid,(ushort)monster.Id,0,0,1,1,0,0),monster);
            }
            else if (!TryKill(new(uid, checked((ushort)monster.Id), 0, 0, 1, 1, 0, 0), out _))
                throw new InvalidDataException("GM room kill lost a live monster between selection and commit.");
            byte[]? confirmation=null;
            if (_scene.OrdinaryDungeon && _scene.TowerFloor==0 && NativeDungeonKillStatistics.MonsterRole(monster.Kind)==3)
            {
                var request=new TutorialBossCheckRequest((ushort)monster.Id,uid,0);
                var result=CheckBossDeath(request);
                if(result.Accepted) confirmation=WorldPackets.BossDeathChecked(request,result);
            }
            killed.Add((uid,monster,unchecked((byte)KeyCount),confirmation));
        }
        return killed;
    }

    internal bool TryComplete()
    {
        if (Escort != null) return false;
        if (ClearNotificationSent || !Current.Loaded || !_clearTriggered) return false;
        Clock.Freeze();
        ClearNotificationSent = true;
        BossResolutionDue = null;
        return true;
    }

    internal TutorialBossCheckResult CheckBossDeath(TutorialBossCheckRequest request)
    {
        // Dispatcher_BossDieCheck::process matches only map_order_'s UID.
        // Its first u16 is merely client-reported: 0xffff is a hack-audit
        // signal, not a comparison with the PVF monster template or a reason
        // to deny an otherwise valid UID. The acknowledgement and the actual
        // monster death may arrive in either order on the same connection.
        if (!Current.Loaded || _pendingBossChecks.GetValueOrDefault(request.MonsterUid) != Current)
            return new(false, false);
        _pendingBossChecks.Remove(request.MonsterUid);
        bool depleted = _pendingBossChecks.Count == 0;
        if (depleted && !ClearNotificationSent) ScheduleBossResolution();
        return new(true, depleted);
    }

    internal void ScheduleBossResolution() => BossResolutionDue ??= checked(_time.GetUtcNow().ToUnixTimeMilliseconds() + 1000);
    internal void CompleteBossResolution() => BossResolutionDue = null;

    internal void RecordSkillUse() => SkillsUsed = checked(SkillsUsed + 1);

    internal void AwaitRoomLoad(long now, long requestSequence)
    {
        // CParty::send_loadingcheck_msg uses CONST_SINGLE_MAP_LOADING_WAIT_TIMEOUT (seconds).
        LoadingDue = checked(now + 120_000);
        _roomRequestSequence = requestSequence;
    }

    internal bool AwaitingLoadReport(long requestSequence) =>
        LoadingDue.HasValue && !Current.Loaded && requestSequence > _roomRequestSequence;

    internal bool FinishLoading()
    {
        if (Current.Loaded) return false;
        if (!Clock.FinishLoading()) throw new InvalidOperationException("副本房间与加载计时器状态不一致。");
        Current.Loaded = true;
        Current.Reveal(_scene.RegenerateRidables);
        HasEnteredDungeon = true;
        LoadingDue = null;
        return true;
    }

    internal byte Move(TutorialMoveMapRequest request, Action<TutorialRoom>? beforeNewRoom = null)
    {
        byte error = ValidateMove(request); if (error != 0) return error;
        if(_selectedTrap is { } target) request=request with {X=target.X,Y=target.Y};
        bool newlyEntered = !_rooms.ContainsKey((request.X, request.Y));
        var next = GetRoom(request.X, request.Y, beforeNewRoom,request.LayeredMap==1 ? Current.Layer+1 : 0);
        if(_scene.EventDungeon && _scene.BossMaps.ContainsKey((request.X,request.Y)))
            _scene=_scene with {BossX=request.X,BossY=request.Y};
        if(newlyEntered && (request.X,request.Y)==(_scene.BossX,_scene.BossY) && _dummyStep<_scene.DummyPath.Length)
        {
            var nextBoss=_scene.DummyPath[_dummyStep++];
            _scene=_scene with {BossX=nextBoss.X,BossY=nextBoss.Y};
            _rooms.Remove(nextBoss);
        }
        Current = next;
        _trapArmed=false;_selectedTrap=null;
        BossResolutionDue = null;
        DeferredBossConfirmation = null;
        Kills.BeginRoom();
        if (newlyEntered) MapMoves = checked(MapMoves + 1);
        Current.Loaded = false;
        Clock.BeginLoading();
        return 0;
    }
    internal byte ValidateMove(TutorialMoveMapRequest request)
    {
        if (!Current.Loaded || ClearNotificationSent || Life.Deadline.HasValue) return 19;
        if (Escort is { Started:false } or { Complete:true } || Escort is { AtTerminalStep:true,TerminalRoomLoaded:true }) return 19;
        if(_trapArmed)
        {
            if(_selectedTrap is not { } target) return 19;
            var exit=_scene.TimeSpiral!.At(Current.MapId)!.OrdinaryExit;
            if((request.X,request.Y)!=(target.X,target.Y) && (request.X,request.Y)!=(exit.X,exit.Y)) return 19;
        }
        if (!Current.Cleared && !_scene.MoveMapEvenEnemy) return 20;
        if(_selectedTrap!=null) return request.LayeredMap==0 ? (byte)0 : (byte)21;
        if ((request.X, request.Y) == (_scene.BossX, _scene.BossY)
            && _scene.BossRoomHunts.Any(h => _bossHuntKills.GetValueOrDefault(h.Monster) < h.Required)) return 7;
        int distance = Math.Abs(request.X - Current.X) + Math.Abs(request.Y - Current.Y);
        if(request.LayeredMap==1)
            return distance==0 && _scene.LayeredMaps.TryGetValue((request.X,request.Y),out var layers) &&
                Current.Layer<layers.Length ? (byte)0 : (byte)21;
        if (request.LayeredMap != 0 || distance != 1
            || !_scene.GridTypes.TryGetValue((request.X, request.Y), out int targetGrid) || targetGrid == 0) return 21;
        // The native MoveMap checks visited rooms before selecting candidates.
        // Returning to one reuses its map/seed/live objects, including the start
        // room, which is not part of ordinary map-specification candidates.
        if (!_rooms.ContainsKey((request.X, request.Y)) && AcceptedMaps(request.X, request.Y).Length == 0) return 21;
        return 0;
    }

    internal byte[] SelectTrap(long sequence,NativeMt19937 random)
    {
        if(!Current.Loaded || ClearNotificationSent || Life.Deadline.HasValue || sequence<=_roomRequestSequence ||
            _scene.TimeSpiral?.At(Current.MapId) is not { } trap ||
            sequence<_lastTrapSequence || sequence==_lastTrapSequence && _selectedTrap==null) return [0,19];
        _trapArmed=true;_lastTrapSequence=sequence;
        if(_selectedTrap==null)
            lock(random) _selectedTrap=trap.Select((int)random.NextInclusive(NativeTimeSpiral.WeightTotal-1));
        return [1,_selectedTrap.X,_selectedTrap.Y,_selectedTrap.Result];
    }
}
