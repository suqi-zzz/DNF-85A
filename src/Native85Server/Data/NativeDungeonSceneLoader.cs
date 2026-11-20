namespace Native85Server.Data;

/// <summary>Build one native coordinate maze without borrowing tutorial layout constants.</summary>
internal static class NativeDungeonSceneLoader
{
    internal static TutorialScene Load(NativePvfArchive archive, byte job, NativeDungeonDefinition definition,
        NativeDungeonMaze maze, (int X, int Y) start, (int X, int Y) boss, NativeMapCatalog? mapCatalog = null)
    {
        maze.RequireCoordinateLayout();
        if (!definition.Mazes.Contains(maze) || !maze.Starts.Contains(start) || !maze.Bosses.Contains(boss))
            throw new InvalidDataException("迷宫与起点/Boss坐标不属于所选地下城。");
        int dungeonId = definition.Id, width = maze.Width, height = maze.Height;
        int startX = start.X, startY = start.Y, bossX = boss.X, bossY = boss.Y;
        int minimumRequiredLevel = definition.MinimumRequiredLevel, basisLevel = definition.BasisLevel, standardLevel = basisLevel;
        float experienceIncreasingPoint = definition.ExperienceWeight; bool noFatigue = definition.NoFatigue;
        var championValues = definition.Champions; var pathGateObjectIds = definition.PathGateObjects;
        var grids = maze.Grids;
        var maps = maze.Maps.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
        var bossMaps = maze.BossMaps.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
        if (pathGateObjectIds.Count != 10 || pathGateObjectIds.Any(id => id <= 0))
            throw new InvalidDataException("原生门对象结构须包含十个有效对象索引。");
        mapCatalog ??= NativeMapCatalog.Load(archive);
        int startLayer = grids[start];
        var startMaps = mapCatalog.StartMaps(dungeonId, startLayer);
        if (startMaps.Count == 0) throw new InvalidDataException("原生地图目录中没有属于该地下城与入口方向的起始地图。");
        var randomMapCells = new HashSet<(int, int)>();
        foreach (var cell in grids.Keys.Where(cell => cell != (startX, startY) && grids[cell] != 0))
        {
            if (cell == (bossX, bossY) && !bossMaps.ContainsKey(cell))
            {
                bossMaps.Add(cell, mapCatalog.DungeonMapsOfType(dungeonId, 1, grids[cell]).ToList());
                randomMapCells.Add(cell);
            }
            else if (cell != (bossX, bossY) && !maps.ContainsKey(cell))
            {
                maps.Add(cell, mapCatalog.DungeonMapsOfType(dungeonId, 0, grids[cell]).ToList());
                randomMapCells.Add(cell);
            }
        }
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
        foreach (int gate in pathGateObjectIds)
            RequireResource(passiveObjectResources, passiveObjects, "passiveobject", gate);

        var mapIndex = NativeCharacterInitialData.Index(archive, "map/map.lst");
        var monsters = new Dictionary<int, TutorialMonster[]>();
        var geometry = new Dictionary<int, TutorialMapGeometry>();
        var specialPassiveItemDrops = new Dictionary<int, NativeSpecialPassiveItemDrop[]>();
        var selectedMaps = maps.Values.SelectMany(value => value).Concat(bossMaps.Values.SelectMany(value => value))
            .Concat(startMaps).Distinct().ToArray();
        foreach (int mapId in selectedMaps)
        {
            if (!mapIndex.TryGetValue(mapId, out var mapResource)) throw new InvalidDataException($"PVF lacks tutorial map {mapId}.");
            var map = archive.Tokens("map/" + mapResource);
            var pathGatePositions = new int[8];
            var pathGateRanges = new int[8];
            bool belongsToDungeon = false;
            var entries = new List<TutorialMonster>();
            var itemActions = new List<NativeSpecialPassiveItemDrop>();
            int itemActionIndex = 0;
            // Every room in the tutorial maze is gameplay data.  Keeping only
            // the start-room table makes later NOTI29 rooms empty and leaves
            // their room gates permanently closed after the transition.
            bool teamsRead = false, aiRead = false;
            for (int i = 0; i < map.Count; i++)
            {
                if (map[i].Type != 5) continue;
                if (map[i].Text == "[pathgate pos]" || map[i].Text == "[pathgate recognize range]")
                {
                    bool positions = map[i].Text == "[pathgate pos]";
                    var values = ReadPathGateGeometry(map, ref i);
                    if (positions) pathGatePositions = values;
                    else pathGateRanges = values;
                    continue;
                }
                if (map[i].Text == "[dungeon]")
                {
                    int at = i + 1;
                    while (at < map.Count && map[at].Type == 2)
                        belongsToDungeon |= map[at++].Integer == dungeonId;
                }
                if (map[i].Text == "[passive object]")
                {
                    int at = i + 1;
                    while (at < map.Count && map[at].Type == 2)
                    {
                        if (at + 3 >= map.Count || Enumerable.Range(at, 4).Any(j => map[j].Type != 2))
                            throw new InvalidDataException($"PVF tutorial map {mapId} passive-object row is truncated.");
                        RequireResource(passiveObjectResources, passiveObjects, "passiveobject", map[at].Integer);
                        at += 4; // object ID and native X/Y/Z placement
                    }
                    if (at >= map.Count || map[at].Text != "[/passive object]")
                        throw new InvalidDataException($"PVF tutorial map {mapId} passive-object table is not closed.");
                }
                if (map[i].Text == "[special passive object]")
                {
                    int at = i + 1;
                    while (at < map.Count && map[at].Type == 2)
                    {
                        int objectId = map[at++].Integer;
                        if (at + 3 >= map.Count || Enumerable.Range(at, 4).Any(index => map[index].Type != 2))
                            throw new InvalidDataException($"PVF tutorial map {mapId} special passive-object row is truncated.");
                        at += 3; // Native X/Y/Z placement.
                        int actionCount = map[at++].Integer;
                        if (actionCount < 0 || actionCount > (map.Count - at) / 6)
                            throw new InvalidDataException($"PVF tutorial map {mapId} special passive-object action count is invalid.");
                        RequireResource(passiveObjectResources, passiveObjects, "passiveobject", objectId);
                        var objectItemActions = new List<(int Assignment, int AssignedCount, int RandomCount)>();
                        for (int action = 0; action < actionCount; action++)
                        {
                            if (at >= map.Count || map[at].Type is not (6 or 7) || map[at].Text == null)
                                throw new InvalidDataException($"PVF tutorial map {mapId} special passive-object action is missing its type.");
                            string actionType = map[at++].Text!;
                            var fields = new int[5];
                            for (int field = 0; field < fields.Length; field++)
                            {
                                if (at >= map.Count || map[at].Type is not (2 or 3 or 4))
                                    throw new InvalidDataException($"PVF tutorial map {mapId} special passive-object action is truncated.");
                                float value = map[at].Type == 2 ? map[at].Integer : map[at].Float;
                                if (!float.IsFinite(value) || value < int.MinValue || value > int.MaxValue)
                                    throw new InvalidDataException($"PVF tutorial map {mapId} special passive-object value is invalid.");
                                fields[field] = (int)value;
                                at++;
                            }
                            if (actionType == "[item]")
                                objectItemActions.Add((fields[0], fields[1], fields[2]));
                            else if (actionType == "[hellparty]")
                            {
                                while (at < map.Count && map[at].Type == 2) at++;
                                if (at >= map.Count || map[at].Text != "[/hellparty]")
                                    throw new InvalidDataException($"PVF tutorial map {mapId} hell-party object action is not closed.");
                                at++;
                            }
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
                if (map[i].Text == "[monster]")
                {
                    i++;
                    while (i < map.Count && map[i].Type == 2)
                    {
                        int id = map[i++].Integer;
                        if (i + 7 >= map.Count || Enumerable.Range(i, 7).Any(j => map[j].Type != 2))
                            throw new InvalidDataException($"PVF tutorial monster record is truncated on map {mapId}.");
                        bool relativeLevel = map[i++].Integer != 0;
                        int levelOffset = map[i++].Integer; // native raw_08, added to dungeon standard level
                        _ = map[i++].Integer; // raw_0c position y
                        _ = map[i++].Integer; // raw_10 position z
                        _ = map[i++].Integer; // raw_14 direction
                        int randomDrops = map[i++].Integer; // CMap::insert_monster -> _mapMonster.raw_14
                        int specificDrops = map[i++].Integer; // _mapMonster.raw_10
                        if (i + 1 >= map.Count || map[i].Type != 7 || map[i + 1].Type != 7)
                            throw new InvalidDataException($"PVF tutorial monster classification is missing on map {mapId}.");
                        string spawn = map[i++].Text!, rank = map[i++].Text!;
                        if (spawn is not ("[fixed]" or "[half]" or "[ratio]")
                            || rank is not ("[normal]" or "[boss]") || randomDrops is < 0 or > 255 || specificDrops is < 0 or > 255)
                            throw new InvalidDataException($"Tutorial map {mapId} uses an unsupported monster rule.");
                        byte kind = rank == "[boss]" ? (byte)3 : (byte)0;
                        byte level = relativeLevel ? (byte)Math.Clamp((long)levelOffset + standardLevel, 1, 200) : unchecked((byte)levelOffset);
                        // Fixed/half/ratio all produce one monster for the
                        // current single-member party, per add_monsters_current_map.
                        // STAssignMonster::Clear defaults team to 100. An
                        // optional [monster team] table replaces it below.
                        if (entries.Count >= byte.MaxValue)
                            throw new InvalidDataException($"PVF map/{mapResource} (map {mapId}) exceeds the START_MAP monster count limit of {byte.MaxValue}.");
                        entries.Add(new TutorialMonster(id, level, kind, 100, (byte)entries.Count, (byte)specificDrops, (byte)randomDrops));
                    }
                }
                if (map[i].Text == "[monster team]")
                {
                    if (teamsRead)
                        throw new InvalidDataException($"PVF tutorial map {mapId} has a duplicate or misplaced monster-team table.");
                    int teamCursor = 0;
                    int at = i + 1;
                    while (at < map.Count && map[at].Type == 2)
                    {
                        if (teamCursor >= entries.Count || map[at].Integer is < 0 or > 255)
                            throw new InvalidDataException($"PVF tutorial monster-team table is invalid on map {mapId}.");
                        entries[teamCursor] = entries[teamCursor] with { Team = checked((byte)map[at].Integer) };
                        teamCursor++; at++;
                    }
                    if (teamCursor != entries.Count)
                        throw new InvalidDataException($"PVF tutorial monster-team count differs from the monster count on map {mapId}.");
                    teamsRead = true;
                }
                if (map[i].Text == "[monster specific AI]")
                {
                    if (aiRead)
                        throw new InvalidDataException($"PVF tutorial map {mapId} has a duplicate or misplaced AI table.");
                    int at = i + 1, count = 0;
                    while (at < map.Count && map[at].Type == 7)
                    {
                        if (map[at].Text != "[normal]")
                            throw new InvalidDataException($"Tutorial map {mapId} uses an unsupported specific AI.");
                        count++; at++;
                    }
                    if (count != entries.Count || at >= map.Count || map[at].Text != "[/monster specific AI]")
                        throw new InvalidDataException($"PVF tutorial map {mapId} AI table differs from its monster table.");
                    aiRead = true;
                }
            }
            if (!belongsToDungeon) throw new InvalidDataException($"Tutorial map {mapId} does not belong to dungeon {dungeonId}.");
            foreach (var monster in entries)
                RequireResource(monsterResources, monsterIndex, "monster", monster.Id);
            if (!monsters.TryAdd(mapId, entries.ToArray())) throw new InvalidDataException("Tutorial map list contains duplicate map IDs.");
            geometry.Add(mapId, new TutorialMapGeometry(pathGatePositions, pathGateRanges));
            specialPassiveItemDrops.Add(mapId, itemActions.ToArray());
        }
        foreach (var cell in grids.Keys.Where(cell => cell != (startX, startY) && grids[cell] != 0))
            if (!maps.ContainsKey(cell) && !bossMaps.ContainsKey(cell)) throw new InvalidDataException($"教程迷宫格 {cell} 缺少原生地图选择记录。");
        var candidateMaps = maps.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        var candidateBossMaps = bossMaps.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        return new TutorialScene(job, dungeonId, checked((ushort)maze.Index), width, height, startX, startY, bossX, bossY,
            candidateMaps, grids, mapCatalog.Entrances, monsters, geometry, pathGateObjectIds, minimumRequiredLevel,
            basisLevel, experienceIncreasingPoint, noFatigue, championValues,
            monsterResources, passiveObjectResources) { StartMaps = startMaps, BossMaps = candidateBossMaps,
                RandomMapCells = randomMapCells, QuestMaze = maze.QuestType != -1,
                SpecialPassiveItemDrops = specialPassiveItemDrops,
                KillRules = NativeDungeonKillRules.Load(archive, mapCatalog), ArchiveHash = archive.ContentHash };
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
