using Native85Server.Runtime;

namespace Native85Server.Data;

internal enum MissionKind : byte { HiddenMonster, TreasureBox, SecretPath, TimeAttack, BossAttack }
internal sealed partial class LocalStore
{
    private readonly Dictionary<int,int> _missionMisses = [];
    internal DungeonMission? PrepareMission(NativePvfResources resources, TutorialScene scene, int leader) =>
        resources.DungeonMissions.Offer(scene,_missionMisses,leader);

    internal (LoadedCharacter? Loaded, int Slot) GrantMissionItem(LocalCharacter role, NativePvfResources resources, int item)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var catalog = NativeItemCatalog.For(resources.Archive);
            if (!catalog.Get(item).Stackable || !TryInsertNativeItems(owner.State,[(item,1)],catalog,out var grant))
                return (null,-1);
            ValidateWorldState(role,grant.State);
            SaveWorldAndItems(db,tx,role.Id,grant.State);
            tx.Commit();
            return (owner with { State=grant.State },grant.Changed.Single().Slot);
        }
    }
}
internal sealed class DungeonMissionDefinition
{
    internal MissionKind Kind;
    internal int Npc, Weight, Seconds, Dummies, Timer, Monster = -1, Dummy = -1, Object = -1;
    internal List<int> Apcs { get; } = [];
}
internal sealed class DungeonMissionGroup
{
    internal List<DungeonMissionDefinition> Missions { get; } = [];
    internal List<(int Item, int Weight)> Rewards { get; } = [];
}

internal sealed class NativeDungeonMissionRules
{
    private readonly Dictionary<int,DungeonMissionGroup> _dungeons = [];
    private readonly int _rate, _extra, _force;
    internal NativeDungeonMissionRules(NativePvfArchive archive)
    {
        const string path = "etc/dungeonetc/dungeonmission.etc";
        var tokens = archive.Tokens(path);
        var npcIds = NativeCharacterInitialData.Index(archive, "npc/npc.lst");
        var monsters = NativeCharacterInitialData.Index(archive, "monster/monster.lst");
        var dungeons = NativeDungeonCatalog.For(archive).Index;
        var items = NativeItemCatalog.For(archive);
        DungeonMissionGroup? group = null;
        DungeonMissionDefinition? mission = null;
        int at = 0;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        bool More() => at < tokens.Count && tokens[at].Type != 5;
        while (at < tokens.Count)
        {
            var tag = tokens[at++];
            if (tag.Type != 5) throw new InvalidDataException(path);
            switch (tag.Text)
            {
                case "[mission rate]": _rate = Number(); break;
                case "[mission additional rate]": _extra = Number(); break;
                case "[mission force start count]": _force = Number(); break;
                case "[mission info]" when group == null: _ = Number(); group = new(); break;
                case "[mission]" when group != null && mission == null:
                    mission = new(); group.Missions.Add(mission); break;
                case "[npc index]" when mission != null: mission.Npc = Number(); break;
                case "[mission type]" when mission != null:
                    mission.Kind = tokens[at++].Text switch {
                        "hidden monster" => MissionKind.HiddenMonster, "treasure box" => MissionKind.TreasureBox,
                        "secret path" => MissionKind.SecretPath, "time attack" => MissionKind.TimeAttack,
                        "boss attack" => MissionKind.BossAttack, _ => throw new InvalidDataException(path) };
                    break;
                case "[rate]" when mission != null: mission.Weight = Number(); break;
                case "[time limit]" when mission != null: mission.Seconds = Number(); break;
                case "[timer time]" when mission != null: mission.Timer = Number(); break;
                case "[dummy count]" when mission != null: mission.Dummies = Number(); break;
                case "[summon monster index]" when mission != null: mission.Monster = Number(); break;
                case "[dummy index]" when mission != null: mission.Dummy = Number(); break;
                case "[summon object index]" when mission != null: mission.Object = Number(); break;
                case "[summon apc index]" when mission != null:
                    while (More()) mission.Apcs.Add(Number());
                    break;
                case "[/mission]" when mission != null:
                    if (!npcIds.ContainsKey(mission.Npc) || mission.Weight <= 0 || mission.Seconds is < 1 or > ushort.MaxValue ||
                        mission.Dummies is < 0 or > 255 || mission.Kind == MissionKind.HiddenMonster &&
                        (mission.Dummies == 0 || mission.Timer <= 0 || !monsters.ContainsKey(mission.Dummy)) ||
                        mission.Kind is MissionKind.HiddenMonster or MissionKind.TimeAttack && !monsters.ContainsKey(mission.Monster) ||
                        mission.Kind is MissionKind.TreasureBox or MissionKind.SecretPath or MissionKind.BossAttack && mission.Apcs.Count == 0 ||
                        mission.Kind is MissionKind.TreasureBox or MissionKind.SecretPath && mission.Object <= 0)
                        throw new InvalidDataException("地下城随机任务引用或参数无效。");
                    mission = null; break;
                case "[dungeon index]" when group != null:
                    while (More())
                    {
                        int id = Number();
                        if (!dungeons.ContainsKey(id) || !_dungeons.TryAdd(id, group)) throw new InvalidDataException($"随机任务地下城错误：{id}");
                    }
                    break;
                case "[reward info]" when group != null:
                    while (More())
                    {
                        int item = Number(), weight = Number();
                        if (weight <= 0 || !items.Contains(item) || !items.Get(item).Stackable) throw new InvalidDataException($"随机任务奖励无效：{item}");
                        group.Rewards.Add((item, weight));
                    }
                    break;
                case "[/mission info]" when group != null:
                    if (mission != null || group.Missions.Count == 0 || group.Rewards.Count == 0) throw new InvalidDataException(path);
                    group = null; break;
                case "[/dungeon index]" or "[/reward info]" or "[/summon apc index]": break;
                default: throw new InvalidDataException($"随机任务未知字段：{tag.Text}");
            }
        }
        if (group != null || _rate is < 0 or > 100 || _extra is < 0 or > 100 || _force < 1) throw new InvalidDataException(path);
    }

    internal DungeonMission? Offer(TutorialScene scene, Dictionary<int,int> misses, int leader)
    {
        if (!_dungeons.TryGetValue(scene.DungeonId, out var group)) return null;
        lock (misses)
        {
            int missed = misses.GetValueOrDefault(leader);
            var rng = NativeLibcRandom.Shared;
            if (missed + 1 < _force && rng.GetRandInt(100) >= Math.Min(100L, _rate + (long)_extra * missed))
            { misses[leader] = missed + 1; return null; }
            int roll = rng.GetRandInt(group.Missions.Sum(m => m.Weight));
            foreach (var def in group.Missions)
            {
                if (roll >= def.Weight) { roll -= def.Weight; continue; }
                var pool = scene.GridTypes.Where(c => c.Value != 0 && c.Key != (scene.StartX,scene.StartY) &&
                    c.Key != (scene.BossX,scene.BossY)).OrderBy(c => c.Key.Y).ThenBy(c => c.Key.X).Select(c => c.Key).ToArray();
                for (int n = pool.Length; n > 1; n--)
                {
                    int k = rng.GetRandInt(n) % n;
                    (pool[n-1],pool[k]) = (pool[k],pool[n-1]);
                }
                int required = def.Kind switch { MissionKind.BossAttack => 1, MissionKind.TimeAttack => 1+Math.Max(1,def.Dummies),
                    MissionKind.HiddenMonster or MissionKind.TreasureBox => 2+def.Dummies, _ => 2 };
                if (pool.Length < required) return null;
                var primary = def.Kind == MissionKind.BossAttack ? (scene.BossX,scene.BossY) : pool[1];
                var secondary = def.Kind switch { MissionKind.TimeAttack => pool[1..required],
                    MissionKind.HiddenMonster or MissionKind.TreasureBox => pool[2..required], _ => [] };
                int apc = def.Apcs.Count == 0 ? -1 : def.Apcs[rng.GetRandInt(def.Apcs.Count) % def.Apcs.Count];
                misses.Remove(leader);
                return new(def, group.Rewards, pool[0], primary, secondary, apc);
            }
            return null;
        }
    }
}
