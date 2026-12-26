namespace Native85Server.Data;

/// <summary>Build one native coordinate maze without borrowing tutorial layout constants.</summary>
internal static class NativeDungeonSceneLoader
{
    internal static TutorialScene Load(NativePvfArchive archive, byte job, NativeDungeonDefinition definition,
        NativeDungeonMaze maze, (int X, int Y) start, (int X, int Y) boss, NativeMapCatalog? mapCatalog = null,
        bool eventMonstersEnabled = false,int? dimensionLevel=null,int members=1,NativeHellParty? hell=null,bool randomHell=false,
        (int A, int B)? quickWeights=null,NativeTimeSpiral? timeSpiral=null)
    {
        if(members is <1 or >4) throw new ArgumentOutOfRangeException(nameof(members));
        bool invasion=maze.Width==1 && maze.Height==1 && boss==(-1,-1) && definition.Resource.StartsWith("dungeon/VillageAttack/",StringComparison.OrdinalIgnoreCase);
        if(!invasion) maze.RequireCoordinateLayout();
        if (!definition.Mazes.Contains(maze) || !maze.Starts.Contains(start) || !maze.Bosses.Contains(boss))
            throw new InvalidDataException("迷宫与起点/Boss坐标不属于所选地下城。");
        int dungeonId = definition.Id, width = maze.Width, height = maze.Height;
        int startX = start.X, startY = start.Y, bossX = invasion ? byte.MaxValue : boss.X, bossY = invasion ? byte.MaxValue : boss.Y;
        int minimumRequiredLevel = definition.MinimumRequiredLevel, basisLevel = definition.BasisLevel, standardLevel = basisLevel;
        float experienceIncreasingPoint = definition.ExperienceWeight; bool noFatigue = definition.NoFatigue;
        var championValues = definition.Champions; var pathGateObjectIds = definition.PathGateObjects;
        var grids = maze.Grids;
        if(randomHell && (maze.Width+maze.Height<=3 || maze.SealMap<=0)) hell=null;
        if(hell!=null && (maze.Width+maze.Height<=3 || !grids.TryGetValue((maze.SealX,maze.SealY),out int sealGrid) ||
            sealGrid==0 || maze.SealMap<=0)) throw new InvalidDataException($"深渊迷宫 {dungeonId} 缺少有效封印房。");
        byte hellDifficulty=hell?.ActiveDifficulty(randomHell,quickWeights)??0;
        var maps = maze.Maps.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
        var bossMaps = maze.BossMaps.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
        if (pathGateObjectIds.Count != 10 || pathGateObjectIds.Any(id => id < -1 || id == 0))
            throw new InvalidDataException($"地下城 {dungeonId} 的十个门位须为对象索引或 -1，实际 [{string.Join(',',pathGateObjectIds)}]。");
        mapCatalog ??= NativeMapCatalog.For(archive);
        int startLayer = grids[start];
        IReadOnlyList<int> startMaps = timeSpiral==null ? mapCatalog.StartMaps(dungeonId,startLayer) : [timeSpiral.MapAt(start.X,start.Y)];
        if (startMaps.Count == 0) throw new InvalidDataException("原生地图目录中没有属于该地下城与入口方向的起始地图。");
        var randomMapCells = new HashSet<(int, int)>();
        var dummyMaps=new Dictionary<(int,int),int[]>();
        var dummyPath=new List<(int,int)>();
        if(definition.DummyCount>0 && maze.Bosses.Count>1)
        {
            // CBattle_Field::SetGridPath excludes only the immediately preceding position.
            int previous=maze.Bosses.ToList().IndexOf(boss);
            for(int n=0;n<definition.DummyCount;n++)
            {
                int next=Runtime.NativeLibcRandom.Shared.NextInt31()%(maze.Bosses.Count-1);
                if(next>=previous) next++;
                dummyPath.Add(maze.Bosses[next]);previous=next;
            }
            foreach(var cell in maze.Bosses)
            {
                dummyMaps[cell]=mapCatalog.DungeonMapsOfType(dungeonId,2,grids[cell]).ToArray();
                bossMaps.TryAdd(cell,mapCatalog.DungeonMapsOfType(dungeonId,1,grids[cell]).ToList());
                randomMapCells.Add(cell);
            }
        }
        foreach (var cell in grids.Keys.Where(cell => cell != (startX, startY) && grids[cell] != 0))
        {
            bool bossCell=cell==(bossX,bossY) || definition.EventDungeon && maze.Bosses.Contains(cell);
            if (bossCell && !bossMaps.ContainsKey(cell))
            {
                bossMaps.Add(cell, mapCatalog.DungeonMapsOfType(dungeonId, 1, grids[cell]).ToList());
                randomMapCells.Add(cell);
            }
            else if (!bossCell && !maps.ContainsKey(cell))
            {
                maps.Add(cell, mapCatalog.DungeonMapsOfType(dungeonId, 0, grids[cell]).ToList());
                randomMapCells.Add(cell);
            }
        }
        if(hell!=null) maps[(maze.SealX,maze.SealY)]=[maze.SealMap];
        var passiveObjects = NativeCharacterInitialData.Index(archive, "passiveobject/passiveobject.lst");
        var monsterIndex = NativeCharacterInitialData.Index(archive, "monster/monster.lst");
        var monsterResources = new Dictionary<int, string>();
        var passiveObjectResources = new Dictionary<int, string>();
        void RequireResource(Dictionary<int, string> resources, IReadOnlyDictionary<int, string> index,
            string directory, int id)
        {
            if (resources.ContainsKey(id)) return;
            if (!index.TryGetValue(id, out string? relative))
                throw new InvalidDataException($"PVF 教程依赖缺少 {directory} 索引 {id}。");
            string path = directory + "/" + relative;
            // Reading only the index leaves a missing/corrupt .mob or .obj
            // undetected until the client loads a later room. Tokens reads
            // the native script header and verifies this entry's real CRC.
            _ = archive.Tokens(path);
            resources.Add(id, path);
        }
        foreach (int gate in pathGateObjectIds.Where(id=>id!=-1))
        {
            // The event DGN stores gate art IDs only. Choice Swamp's 12010/12011 have no server OBJ.
            if(definition.EventDungeon && !passiveObjects.ContainsKey(gate))
            {
                Console.Error.WriteLine($"EVENT_DUNGEON gate art missing dungeon={dungeonId} object={gate}");
                continue;
            }
            RequireResource(passiveObjectResources, passiveObjects, "passiveobject", gate);
        }
        if (definition.EscortCart is { } cart)
            RequireResource(monsterResources,monsterIndex,"monster",cart.Monster);
        var encounters = eventMonstersEnabled ? NativeSoloDungeon.AssignEventMonsters(definition, maze, Runtime.NativeLibcRandom.Shared)
            : new Dictionary<(int, int), NativeDungeonEventMonster>();
        foreach (var encounter in encounters.Values)
            RequireResource(monsterResources, monsterIndex, "monster", encounter.MonsterId);

        var mapIndex = NativeCharacterInitialData.Index(archive, "map/map.lst");
        var monsters = new Dictionary<int, TutorialMonster[]>();
        var conditionalMonsters = new Dictionary<int, TutorialMonster[]>();
        var geometry = new Dictionary<int, TutorialMapGeometry>();
        var specialPassiveItemDrops = new Dictionary<int, NativeSpecialPassiveItemDrop[]>();
        var mapChampions = new Dictionary<int, NativeMapChampionCount>();
        var eventPositions = new Dictionary<int, int>();
        var mapPassiveObjectIds = new Dictionary<int, HashSet<int>>();
        var selectedMaps = maps.Values.SelectMany(value => value).Concat(bossMaps.Values.SelectMany(value => value))
            .Concat(dummyMaps.Values.SelectMany(value=>value))
            .Concat(maze.LayeredMaps.Values.SelectMany(value=>value))
            .Concat(startMaps).Distinct().ToArray();
        var validatedTraps=new HashSet<int>();
        foreach (int mapId in selectedMaps)
        {
            if (!mapIndex.TryGetValue(mapId, out var mapResource)) throw new InvalidDataException($"PVF lacks tutorial map {mapId}.");
            var map = archive.Tokens("map/" + mapResource);
            var pathGatePositions = new int[8];
            var pathGateRanges = new int[8];
            bool sealRoom=hell!=null && mapId==maze.SealMap;
            if (!sealRoom && !mapCatalog.BelongsToDungeon(mapId, dungeonId))
                throw new InvalidDataException($"Tutorial map {mapId} does not belong to dungeon {dungeonId}.");
            var entries = new List<TutorialMonster>();
            var actors = new List<TutorialMonster>();
            var conditional = new List<TutorialMonster>();
            var passiveIds = new HashSet<int>();
            var mapGateIds = new HashSet<int>();
            var itemActions = new List<NativeSpecialPassiveItemDrop>();
            var monsterActions = new List<NativeMapMonsterAction>();
            var hellActors=new List<TutorialMonster>();
            int baseChampions = 0;
            bool fixedChampions = false;
            int itemActionIndex = 0;
            // Every room in the tutorial maze is gameplay data.  Keeping only
            // the start-room table makes later NOTI29 rooms empty and leaves
            // their room gates permanently closed after the transition.
            for (int i = 0; i < map.Count; i++)
            {
                if (map[i].Type != 5) continue;
                if (map[i].Text == "[ai character]")
                {
                    actors = NativeMapAiCharacters.For(archive).Read(map,i+1,mapResource,out i);
                    continue;
                }
                if (map[i].Text == "[event monster position]")
                {
                    int values = 0;
                    while (i + 1 < map.Count && map[i + 1].Type is 2 or 3 or 4)
                    {
                        _ = map[++i].ScanInt(mapResource);
                        values++;
                    }
                    if (values % 3 != 0) throw new InvalidDataException($"地图活动怪物位置截断：{mapResource}");
                    eventPositions[mapId] = values / 3;
                    continue;
                }
                if (map[i].Text == "[champion]")
                {
                    if (++i >= map.Count || (baseChampions = map[i].ScanInt("map/" + mapResource)) < 0)
                        throw new InvalidDataException($"地图 {mapResource} 的精英怪数量无效。");
                    continue;
                }
                if (map[i].Text == "[fix champion]") { fixedChampions = true; continue; }
                if (map[i].Text == "[pathgate pos]" || map[i].Text == "[pathgate recognize range]")
                {
                    bool positions = map[i].Text == "[pathgate pos]";
                    var values = ReadPathGateGeometry(map, ref i);
                    if (positions) pathGatePositions = values;
                    else pathGateRanges = values;
                    continue;
                }
                if (map[i].Text == "[pathgate object]")
                {
                    mapGateIds.Clear();
                    while (i + 1 < map.Count && map[i + 1].Type is 2 or 3)
                        mapGateIds.Add(map[++i].ScanInt(mapResource));
                    continue;
                }
                if (map[i].Text == "[passive object]")
                {
                    passiveIds.Clear();
                    int at = i + 1;
                    while (at < map.Count && map[at].Type is 2 or 3 or 4)
                    {
                        if (at + 3 >= map.Count)
                            throw new InvalidDataException($"PVF tutorial map {mapId} passive-object row is truncated.");
                        passiveIds.Add(map[at++].ScanInt(mapResource));
                        for (int axis = 0; axis < 3; axis++) _ = map[at++].ScanInt(mapResource);
                    }
                    if (at >= map.Count || map[at].Text != "[/passive object]")
                        throw new InvalidDataException($"PVF tutorial map {mapId} passive-object table is not closed.");
                }
                if (map[i].Text == "[special passive object]")
                {
                    validatedTraps.Remove(mapId);
                    itemActions.Clear();
                    monsterActions.Clear();
                    itemActionIndex = 0;
                    int objectIndex = -1;
                    int at = i + 1;
                    while (at < map.Count && map[at].Type == 2)
                    {
                        int objectId = map[at++].Integer;
                        objectIndex++;
                        if (at + 3 >= map.Count || Enumerable.Range(at, 4).Any(index => map[index].Type != 2))
                            throw new InvalidDataException($"PVF tutorial map {mapId} special passive-object row is truncated.");
                        at += 3; // Native X/Y/Z placement.
                        int actionCount = map[at++].Integer;
                        if (actionCount < 0 || actionCount > (map.Count - at) / 6)
                            throw new InvalidDataException($"PVF tutorial map {mapId} special passive-object action count is invalid.");
                        // Map 25278 has zero-ID rows with no actions. CMap::set_map counts their position without resolving a prototype.
                        if(objectId==0 && actionCount==0) continue;
                        RequireResource(passiveObjectResources, passiveObjects, "passiveobject", objectId);
                        var objectItemActions = new List<(int Assignment, int AssignedCount, int RandomCount)>();
                        for (int action = 0; action < actionCount; action++)
                        {
                            // procSpecialPassiveObject leaves an action at -1 when the final row ends at the section marker.
                            if (action == actionCount - 1 && at < map.Count && map[at] is { Type:5, Text:"[/special passive object]" })
                                break;
                            if (at >= map.Count || map[at].Type is not (6 or 7) || map[at].Text == null)
                                throw new InvalidDataException($"PVF tutorial map {mapId} special passive-object action is missing its type.");
                            string actionType = map[at++].Text!;
                            if(actionType=="[hellparty]")
                            {
                                if(sealRoom)
                                    hellActors.AddRange(hell!.LoadGroups(map,ref at,mapResource,hellDifficulty,basisLevel,entries.Count+actors.Count+hellActors.Count));
                                else
                                {
                                    while(at<map.Count && map[at].Type is 2 or 3 or 4) at++;
                                    if(at>=map.Count || map[at++].Text!="[/hellparty]") throw new InvalidDataException(mapResource);
                                }
                                continue;
                            }
                            var fields = new int[5];
                            for (int field = 0; field < fields.Length; field++)
                            {
                                if (at >= map.Count || map[at].Type is not (2 or 3 or 4))
                                    throw new InvalidDataException($"PVF tutorial map {mapId} special passive-object action is truncated.");
                                fields[field] = map[at++].ScanInt(mapResource);
                            }
                            if (actionType == "[item]")
                            {
                                objectItemActions.Add((fields[0], fields[1], fields[2]));
                                if(timeSpiral!=null && objectId==NativeTimeSpiral.TrapObject && actionCount==1 && itemActionIndex==1 &&
                                    fields is [1,1,-1,-1,-1])
                                {
                                    string path=passiveObjectResources[objectId];
                                    var prototype=archive.Tokens(path);
                                    int flag=NativePvfSections.FindUnique(prototype,path,"[trap]")+1;
                                    if(flag<prototype.Count && prototype[flag].ScanInt(path)==1) validatedTraps.Add(mapId);
                                }
                            }
                            else if (actionType == "[monster]")
                                monsterActions.Add(new(fields[0], fields[1], fields[2], fields[3], unchecked((byte)objectIndex)));
                        }
                        if (objectItemActions.Count == 0) continue;
                        foreach (var itemAction in objectItemActions)
                        {
                            if (itemAction.Assignment < 0 || itemAction.Assignment >= definition.SpecialPassiveObjectItems.Count)
                                throw new InvalidDataException($"PVF tutorial map {mapId} references missing dungeon object-item row {itemAction.Assignment}.");
                            itemActions.Add(new NativeSpecialPassiveItemDrop(itemAction.Assignment,
                                unchecked((sbyte)itemAction.AssignedCount), unchecked((sbyte)itemAction.RandomCount),
                                unchecked((sbyte)itemActionIndex)));
                        }
                        itemActionIndex++;
                    }
                    if (at >= map.Count || map[at].Text != "[/special passive object]")
                        throw new InvalidDataException($"PVF tutorial map {mapId} special passive-object table is not closed.");
                    i = at;
                }
                if (map[i].Text is "[monster]" or "[monster condition]")
                {
                    var destination = map[i].Text == "[monster]" ? entries : conditional;
                    destination.Clear();
                    i++;
                    while (i < map.Count && map[i].Type is 2 or 3 or 4)
                    {
                        var monster = ReadMapMonster(map, ref i, mapResource, mapId, standardLevel, entries.Count + conditional.Count);
                        // Team and AI records address source rows. Expand the
                        // member-dependent copies after applying both tables.
                        if (destination == entries && entries.Count >= byte.MaxValue)
                            throw new InvalidDataException($"PVF map/{mapResource} (map {mapId}) exceeds the START_MAP monster count limit of {byte.MaxValue}.");
                        destination.Add(monster);
                    }
                    // Let the outer loop consume the following section, even without a closing tag.
                    i--;
                    continue;
                }
                if (map[i].Text == "[monster team]")
                {
                    int teamCursor = 0;
                    int at = i + 1;
                    while (at < map.Count && map[at].Type is 2 or 3 or 4)
                    {
                        int team = map[at++].ScanInt(mapResource);
                        if (teamCursor >= entries.Count || team is < 0 or > 255)
                            throw new InvalidDataException($"PVF tutorial monster-team table is invalid on map {mapId}.");
                        entries[teamCursor] = entries[teamCursor] with { Team = (byte)team };
                        teamCursor++;
                    }
                    if (teamCursor != entries.Count)
                        throw new InvalidDataException($"PVF tutorial monster-team count differs from the monster count on map {mapId}.");
                }
                if (map[i].Text == "[monster specific AI]")
                {
                    // AI paths belong to the shared map, not extra monster rows in NOTI29.
                    int at = i + 1;
                    int Coordinate()=>at<map.Count ? map[at++].ScanInt(mapResource) :
                        throw new InvalidDataException($"PVF map {mapId} truncated monster AI at {at}");
                    while (at < map.Count && map[at].Type == 7)
                    {
                        string? behavior=map[at++].Text;
                        int points=behavior switch
                        {
                            "[normal]"=>0, "[zone defence]"=>1, "[roaming]"=>Coordinate(),
                            _=>throw new InvalidDataException($"Map {mapId} unsupported monster AI {behavior}")
                        };
                        if(points<0 || points>(map.Count-at)/2)
                            throw new InvalidDataException($"Map {mapId} invalid monster AI point count {points}");
                        for(int n=0;n<points;n++) { Coordinate(); Coordinate(); }
                    }
                    if (at >= map.Count || map[at].Text != "[/monster specific AI]")
                        throw new InvalidDataException($"PVF map {mapId} has an unterminated monster AI table.");
                }
            }
            if(members>1)
            {
                entries=entries.SelectMany(m=>Enumerable.Repeat(m,m.Copies(members))).ToList();
                conditional=conditional.SelectMany(m=>Enumerable.Repeat(m,m.Copies(members))).ToList();
            }
            if (monsterActions.Count != 0) entries.AddRange(mapCatalog.ObjectMonsters(mapId, monsterActions));
            if (conditional.Count != 0) conditionalMonsters.Add(mapId, conditional.ToArray());
            if (entries.Count + actors.Count > byte.MaxValue)
                throw new InvalidDataException($"PVF map/{mapResource} exceeds the START_MAP monster count limit of {byte.MaxValue}.");
            mapChampions[mapId] = new(baseChampions, fixedChampions);
            // Ordinary scenery is placed directly by the MAP. Only a scripted clear condition needs its missing prototype.
            foreach (int id in passiveIds)
                if (passiveObjects.ContainsKey(id) || maze.ClearConditions.Any(c => c.Target == id))
                    RequireResource(passiveObjectResources, passiveObjects, "passiveobject", id);
            passiveIds.UnionWith(mapGateIds);
            if(validatedTraps.Contains(mapId)) passiveIds.Add(NativeTimeSpiral.TrapObject);
            mapPassiveObjectIds.Add(mapId, passiveIds);
            foreach (var monster in entries.Concat(conditional))
                RequireResource(monsterResources, monsterIndex, "monster", monster.Id);
            if (definition.EscortCart is { } escort && entries.Concat(conditional).Any(m => m.Id == escort.Monster))
                throw new InvalidDataException($"地图 {mapId} 重复配置护送车 {escort.Monster}。");
            entries.AddRange(actors);
            foreach(var mob in hellActors)
            {
                if(mob.Kind==5) _=NativeMapAiCharacters.For(archive).Level(mob.Id);
                else RequireResource(monsterResources,monsterIndex,"monster",mob.Id);
                entries.Add(mob with {SpawnOrder=entries.Count});
            }
            if(dimensionLevel.HasValue)
            {
                byte level=checked((byte)dimensionLevel.Value);
                for(int i=0;i<entries.Count;i++) entries[i]=entries[i] with {Level=level};
                if(conditional.Count>0) conditionalMonsters[mapId]=conditional.Select(m=>m with {Level=level}).ToArray();
            }
            if (!monsters.TryAdd(mapId, entries.ToArray())) throw new InvalidDataException("Tutorial map list contains duplicate map IDs.");
            geometry.Add(mapId, new TutorialMapGeometry(pathGatePositions, pathGateRanges));
            specialPassiveItemDrops.Add(mapId, itemActions.ToArray());
        }
        foreach (var cell in grids.Keys.Where(cell => cell != (startX, startY) && grids[cell] != 0))
            if (!maps.ContainsKey(cell) && !bossMaps.ContainsKey(cell)) throw new InvalidDataException($"教程迷宫格 {cell} 缺少原生地图选择记录。");
        timeSpiral?.CheckTrapMaps(validatedTraps);
        var candidateMaps = maps.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        var candidateBossMaps = bossMaps.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        return new TutorialScene(job, dungeonId, checked((ushort)maze.Index), width, height, startX, startY, bossX, bossY,
            candidateMaps, grids, mapCatalog.Entrances, monsters, geometry, pathGateObjectIds, minimumRequiredLevel,
            basisLevel, experienceIncreasingPoint, noFatigue, championValues,
            monsterResources, passiveObjectResources) { TimeSpiral=timeSpiral,StartMaps = startMaps, BossMaps = candidateBossMaps,
                RandomMapCells = randomMapCells, QuestMaze = maze.QuestType != -1,
                NamedMonsterPositions=definition.NamedMonsterPositions,
                DummyPath=dummyPath.ToArray(),DummyMaps=dummyMaps,
                EventDungeon=definition.EventDungeon,
                LayeredMaps=maze.LayeredMaps,
                Ridables=maze.Ridables?.Select() ?? [], RegenerateRidables=maze.Ridables?.Regenerate==true,
                HellDifficulty=hellDifficulty,HellEvent=hell?.Event(hellDifficulty)??0,
                SealCell=hell==null ? null : (maze.SealX,maze.SealY),
                ClearConditions = maze.ClearConditions, MapPassiveObjectIds = mapPassiveObjectIds,
                BossRoomHunts = definition.BossRoomHunts, ConditionalMonsters = conditionalMonsters,
                BossHuntPlacements = AssignBossHunts(definition, maze, start, boss, conditionalMonsters),
                MoveMapEvenEnemy = definition.MoveMapEvenEnemy || definition.IndividualMapMovement, EscortCart = definition.EscortCart,
                SpecialPassiveItemDrops = specialPassiveItemDrops, MapChampions = mapChampions,
                EventMonsters = encounters, EventMonsterPositions = eventPositions,
                KillRules = NativeDungeonKillRules.Load(archive, mapCatalog), ArchiveHash = archive.ContentHash };
    }

    internal static TutorialMonster ReadMapMonster(IReadOnlyList<ScriptToken> map, ref int i, string mapResource,
        int mapId, int standardLevel, int spawnOrder)
    {
        int id = map[i++].ScanInt(mapResource);
        if (i + 7 >= map.Count)
            throw new InvalidDataException($"PVF tutorial monster record is truncated on map {mapId}.");
        bool relativeLevel = map[i++].ScanInt(mapResource) != 0;
        int levelOffset = map[i++].ScanInt(mapResource);
        _ = map[i++].ScanInt(mapResource); // Y position
        _ = map[i++].ScanInt(mapResource); // Z position
        _ = map[i++].ScanInt(mapResource); // direction
        int randomDrops = map[i++].ScanInt(mapResource);
        int specificDrops = map[i++].ScanInt(mapResource);
        if (i + 1 >= map.Count || map[i].Type != 7 || map[i + 1].Type != 7)
            throw new InvalidDataException($"PVF tutorial monster classification is missing on map {mapId}.");
        string spawn = map[i++].Text!, rank = map[i++].Text!;
        if (rank == "[NPC]")
        {
            if (i + 1 >= map.Count || map[i + 1].Type != 7)
                throw new InvalidDataException($"地图 {mapResource} 的 NPC 怪物缺少编号或类型。");
            _ = map[i++].ScanInt(mapResource);
            rank = map[i++].Text!;
        }
        if (spawn is not ("[fixed]" or "[half]" or "[ratio]"))
            throw new InvalidDataException($"Tutorial map {mapId} uses an unsupported monster rule.");
        byte kind = rank switch { "[normal]" => 0, "[champion]" => 1, "[super champion]" => 2,
            "[boss]" => 3, _ => throw new InvalidDataException($"地图 {mapResource} 的怪物类型 {rank} 未知。") };
        if (kind is 1 or 2)
        {
            if (i >= map.Count) throw new InvalidDataException($"地图 {mapResource} 的精英怪特性记录截断。");
            int featureCount = map[i++].ScanInt(mapResource);
            for (int feature = 0; feature < featureCount; feature++)
                if (i >= map.Count || map[i++].Type != 7) throw new InvalidDataException($"地图 {mapResource} 缺少精英怪特性。");
        }
        byte level = relativeLevel ? (byte)Math.Clamp((long)levelOffset + standardLevel, 1, 200) : unchecked((byte)levelOffset);
        return new(id, level, kind, 100, spawnOrder, unchecked((byte)specificDrops), unchecked((byte)randomDrops)) {SpawnRule=spawn};
    }

    private static Dictionary<(int, int), List<int>> AssignBossHunts(NativeDungeonDefinition definition, NativeDungeonMaze maze,
        (int, int) start, (int, int) boss, Dictionary<int, TutorialMonster[]> conditionalMonsters)
    {
        var assigned = new Dictionary<(int, int), List<int>>();
        if (!definition.BossRoomHunts.Any(h => h.Placements > 0)) return assigned;
        // BuildBossConditionPositions tests the explicit grid map list before the random-map fallback.
        var candidates = maze.Maps.Where(p => p.Key != start && p.Key != boss && p.Value.Length > 0
            && p.Value.All(conditionalMonsters.ContainsKey)).Select(p => p.Key).OrderBy(p => p.Y).ThenBy(p => p.X).ToArray();
        if (candidates.Length == 0) throw new InvalidDataException($"地下城 {definition.Id} 的首领条件没有可用房间。");
        foreach (var hunt in definition.BossRoomHunts)
            for (int place = 0; place < hunt.Placements; place++)
            {
                var cell = candidates[Runtime.NativeLibcRandom.Shared.GetRandInt(candidates.Length)];
                if (!assigned.TryGetValue(cell, out var list)) assigned[cell] = list = [];
                list.Add(hunt.Monster);
            }
        return assigned;
    }

    internal static int[] ReadPathGateGeometry(IReadOnlyList<ScriptToken> tokens, ref int tagAt)
    {
        // Native map_runtime.cpp calls ScanInt(nullptr) eight times, rather
        // than requiring eight numeric values. ScanInt consumes each token
        // and returns zero for a nonnumeric token or EOF. In particular,
        // maps with four coordinates followed by a four-token sound block
        // consume that block as the remaining zero coordinates.
        var values = new int[8];
        for (int field = 0; field < values.Length; field++)
        {
            if (tagAt + 1 >= tokens.Count) continue;
            var token = tokens[++tagAt];
            values[field] = token.Type switch
            {
                2 or 3 => token.Integer,
                4 => unchecked((int)token.Float),
                _ => 0
            };
        }
        return values;
    }
}
