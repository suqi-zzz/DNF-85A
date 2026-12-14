using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeDeathTowerStages
{
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int, string> _maps;
    private readonly IReadOnlyDictionary<int, string> _monsters;
    private readonly IReadOnlyDictionary<int, string> _actors;
    private readonly IReadOnlyDictionary<int, string> _towerRules;
    private readonly Lazy<SortedDictionary<int, List<int>>> _appearanceGroups;
    internal NativeDeathTowerRules BossRules(int dungeon)=>new(_archive,"etc/"+_towerRules[dungeon]);

    internal NativeDeathTowerStages(NativePvfArchive archive)
    {
        _archive = archive;
        _maps = NativeCharacterInitialData.Index(archive, "map/map.lst");
        _monsters = NativeCharacterInitialData.Index(archive, "monster/monster.lst");
        _actors = NativeCharacterInitialData.Index(archive, "aicharacter/aicharacter.lst");
        _towerRules = NativeCharacterInitialData.Index(archive, "etc/towerlist.lst");
        _appearanceGroups = new(ReadAppearances);
    }

    private SortedDictionary<int, List<int>> ReadAppearances()
    {
        var groups = new SortedDictionary<int, List<int>>();
        foreach (var (id, relative) in _actors)
        {
            string path = "aicharacter/" + relative;
            var tokens = _archive.Tokens(path);
            int tag = NativePvfSections.FindUnique(tokens, path, "[appearance point]", required: false);
            if (tag < 0) continue;
            if (tag + 1 >= tokens.Count) throw new InvalidDataException(path);
            int points = tokens[tag + 1].ScanInt(path);
            if (points == 0) continue;
            if (points < 0) throw new InvalidDataException(path);
            if (!groups.TryGetValue(points, out var group)) groups.Add(points, group = []);
            group.Add(id);
        }
        return groups;
    }

    internal (int Experience, int WinPoints, List<WorldItem> Items) KillReward(NativeDungeonDefinition dungeon,
        TutorialMonster monster, int baseExperience)
    {
        string rules = "etc/" + (dungeon.IsBossTower ? _towerRules[dungeon.Id] : _towerRules.GetValueOrDefault(dungeon.Id, "deathtower.etc"));
        var weights = _archive.Tokens(rules);
        int Weighted(int value, string tag)
        {
            int at = NativePvfSections.FindUnique(weights,rules,tag);
            if (at + 1 >= weights.Count) throw new InvalidDataException(rules);
            return checked((int)(value * weights[at+1].ScanFloat(rules)));
        }
        bool actor = monster.Kind == 5;
        int exp = Weighted(actor ? Weighted(baseExperience,"[apc exp weight]") : baseExperience,"[monster exp weight]");
        if(dungeon.IsBossTower) return (exp,0,NativeTutorialMonsterDropGenerator.For(_archive).BossTowerDrops(monster));
        string path = actor ? "aicharacter/" + _actors[monster.Id] : "monster/" + _monsters[monster.Id];
        var script = _archive.Tokens(path);
        int points = 0;
        if (actor && monster.Team is 100 or 200)
        {
            int at = NativePvfSections.FindUnique(script,path,"[pvp win point]",false);
            if (at >= 0)
            {
                if (at+2 >= script.Count) throw new InvalidDataException(path);
                int low = script[at+1].ScanInt(path), high = script[at+2].ScanInt(path);
                if (low < 0 || high < low) throw new InvalidDataException(path);
                points = low == high ? low : NativeLibcRandom.Shared.Range(low, high);
            }
            // Death and Illusion tower enemy APCs have a base award even without a positive script value.
            if(points==0 && dungeon.Id is 11000 or 11001) points=1;
        }
        var drops = new List<WorldItem>();
        int table = NativePvfSections.FindUnique(script,path,"[death tower item]",false);
        if (dungeon.TowerItemDrop && table >= 0)
        {
            var catalog = NativeItemCatalog.For(_archive);
            int roll = actor ? 0 : NativeLibcRandom.Shared.GetRandInt(10000);
            for (int i = table + 1; i < script.Count && script[i].Type != 5; i += 2)
            {
                if (i+1 >= script.Count) throw new InvalidDataException(path);
                int item = script[i].ScanInt(path), chance = script[i+1].ScanInt(path);
                if (actor) roll = NativeLibcRandom.Shared.GetRandInt(10000);
                if (roll < chance)
                {
                    if (catalog.Contains(item)) drops.Add(NativeItemFactory.Standalone.CreateDefault(catalog.Get(item),1,0));
                    if (!actor) break;
                }
                else if (!actor) roll -= chance;
            }
        }
        return (exp,points,drops);
    }

    private void AddRandomActors(List<TutorialMonster> actors, int points, NativeLibcRandom random)
    {
        if (points == 0) return;
        var groups = _appearanceGroups.Value;
        var used = actors.Select(actor => actor.Id).ToHashSet();
        int sequence = 64;
        while (groups.Any(g => g.Key <= points && g.Value.Any(id => !used.Contains(id))))
        {
            int roll = random.GetRandInt(points) + 1;
            var chosen = groups.LastOrDefault(g => g.Key <= roll);
            if (chosen.Value == null) chosen = groups.First();
            int index = random.GetRandInt(chosen.Value.Count);
            if (index >= chosen.Value.Count) continue;
            int id = chosen.Value[index];
            if (!used.Add(id)) continue;
            points -= chosen.Key;
            byte level = NativeMapAiCharacters.For(_archive).Level(id);
            actors.Add(new(id, level, 5, 100, sequence++, 0, 0));
        }
    }

    internal NativeDeathTowerFloor Prepare(int dungeonId, int stage, NativeLibcRandom random)
    {
        var dungeon = NativeDungeonCatalog.For(_archive).Get(dungeonId);
        ushort mapId;
        if(dungeon.IsBossTower)
        {
            var choices=dungeon.BossTowerStages[stage];
            int roll=random.GetRandInt(10000);
            mapId=0;
            foreach(var choice in choices)
            {
                if(roll<choice.Weight) { mapId=choice.Map; break; }
                roll-=choice.Weight;
            }
            if(mapId==0) throw new InvalidDataException($"{dungeon.Resource} 第 {stage} 层的权重未选中地图。");
        }
        else
        {
            if (stage <= 0 || stage > dungeon.DeathTowerMaps.Count) throw new InvalidDataException("死亡之塔楼层越界。");
            mapId = dungeon.DeathTowerMaps[stage - 1];
        }
        if (!_maps.TryGetValue(mapId, out var relative)) throw new InvalidDataException($"死亡之塔缺少地图 {mapId}。");
        string path = "map/" + relative;
        var tokens = _archive.Tokens(path);
        int nextId = random.GetRandInt(60000);
        ushort firstDropId = checked((ushort)random.GetRandInt(60000));
        var regular = new List<TutorialMonster>();
        var actors = new List<TutorialMonster>();
        int points = 0;
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at].Type != 5) continue;
            switch (tokens[at].Text)
            {
                case "[ai character]":
                    actors = NativeMapAiCharacters.For(_archive).Read(tokens, at + 1, path, out at)
                        .Select(actor => actor with { Kind = 5, SpecificDropCount = 0, RandomDropCount = 0 }).ToList();
                    break;
                case "[apc random point]":
                    if (++at >= tokens.Count || (points = tokens[at].ScanInt(path)) < 0) throw new InvalidDataException(path);
                    break;
                case "[monster]":
                    regular.Clear();
                    at++;
                    while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4)
                    {
                        var monster = NativeDungeonSceneLoader.ReadMapMonster(tokens, ref at, path, mapId, dungeon.BasisLevel, regular.Count);
                        if (!_monsters.ContainsKey(monster.Id)) throw new InvalidDataException($"死亡之塔楼层需要解析怪物 {monster.Id}：{path}");
                        regular.Add(monster);
                    }
                    at--;
                    break;
                case "[monster team]":
                    for (int row = 0; row < regular.Count; row++)
                    {
                        if (++at >= tokens.Count) throw new InvalidDataException(path);
                        regular[row] = regular[row] with { Team = checked((byte)tokens[at].ScanInt(path)) };
                    }
                    break;
                case "[special passive object]":
                    throw new InvalidDataException($"死亡之塔特殊对象尚未接入：{path}");
            }
        }
        AddRandomActors(actors, points, random);
        var monsters = actors.Concat(regular).ToArray();
        if (monsters.Length > byte.MaxValue) throw new InvalidDataException(path);
        int seed=random.GetRandInt(0);
        return new(checked((ushort)stage), mapId, dungeon.IsBossTower ? seed & ~0x40000 : seed, checked((ushort)nextId), firstDropId, monsters);
    }
}

internal sealed record NativeDeathTowerFloor(ushort Stage, ushort Map, int Seed, ushort FirstMonster,
    ushort FirstDrop, IReadOnlyList<TutorialMonster> Monsters)
{
    internal byte[] Packet(bool bossTower=false)
    {
        using var w = new PacketWriter();
        w.U16(Stage); w.I32(Seed); w.U16(Map);
        w.Byte(checked((byte)Monsters.Count));
        for (int i = 0; i < Monsters.Count; i++)
        {
            var monster = Monsters[i];
            w.I32(monster.SpawnOrder); w.U16(checked((ushort)(FirstMonster + i)));
            if(bossTower) w.U16(checked((ushort)monster.Id)); else w.I32(monster.Id);
            w.Byte(monster.Level); w.Byte(monster.Kind); w.Byte(0); w.Byte(0);
        }
        w.Byte(0);
        return w.ToArray();
    }
}
