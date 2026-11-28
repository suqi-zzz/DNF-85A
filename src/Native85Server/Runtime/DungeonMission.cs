using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed class DungeonMission(DungeonMissionDefinition definition, IReadOnlyList<(int Item,int Weight)> rewards,
    (int X,int Y) contact, (int X,int Y) primary, (int X,int Y)[] secondary, int apc)
{
    private sealed class Progress(long now)
    {
        internal long Start { get; } = now;
        internal HashSet<(int X,int Y)> Confirmed { get; } = [];
        internal int Reward { get; set; }
    }
    private readonly Dictionary<int,Progress> _progress = [];
    internal (byte[] Reply, LoadedCharacter? Loaded, int Slot) Handle(CommandType command, byte[] body,
        LocalStore store, LocalCharacter role, NativePvfResources resources, TutorialRoom room, long now)
    {
        var reader = new PacketReader(body);
        if (command == CommandType.ENUM_CMDPACKET_DUNGEON_MISSION_UPDATE)
            return (Update(role.Id, room, now, reader), null, -1);
        reader.EndWithCipherTail();
        if (command == CommandType.ENUM_CMDPACKET_DUNGEON_MISSION_START)
            return (Start(role.Id, room, now), null, -1);
        return Claim(store, role, resources, room, now);
    }
    private static void Position(PacketWriter w, (int X,int Y) point)
    { w.Byte(checked((byte)point.X)); w.Byte(checked((byte)point.Y)); }

    internal void Describe(PacketWriter w)
    {
        w.I32(definition.Npc); w.Byte((byte)definition.Kind); Position(w,contact);
    }
    internal int Resource(TutorialRoom room)
    {
        var cell = (room.X,room.Y);
        lock (_progress)
        {
            if (_progress.Count == 0) return -1;
            return definition.Kind switch
            {
                MissionKind.HiddenMonster => cell == primary ? definition.Monster : secondary.Contains(cell) ? definition.Dummy : -1,
                MissionKind.TreasureBox when cell == primary => definition.Object,
                MissionKind.SecretPath when cell == primary => definition.Monster,
                MissionKind.TimeAttack when secondary.Contains(cell) => definition.Monster,
                _ => -1
            };
        }
    }
    internal byte[] Start(int character, TutorialRoom room, long now)
    {
        lock (_progress)
        {
            if (!_progress.ContainsKey(character))
            {
                if (!room.Loaded || !room.Cleared || (room.X,room.Y) != contact) return [0,1];
                _progress.Add(character,new(now));
            }
            using var w = new PacketWriter(); w.Byte(1); w.U16(checked((ushort)definition.Seconds)); w.Byte((byte)definition.Kind);
            if (definition.Kind is MissionKind.TreasureBox or MissionKind.BossAttack) w.I32(apc);
            if (definition.Kind is MissionKind.HiddenMonster or MissionKind.TreasureBox or MissionKind.SecretPath) Position(w,primary);
            if (definition.Kind == MissionKind.SecretPath) { w.I32(apc); w.I32(definition.Object); }
            if (definition.Kind is MissionKind.HiddenMonster or MissionKind.TreasureBox or MissionKind.TimeAttack)
            {
                w.Byte(checked((byte)secondary.Length));
                foreach (var cell in secondary) Position(w,cell);
            }
            return w.ToArray();
        }
    }
    internal byte[] Update(int character, TutorialRoom room, long now, PacketReader r)
    {
        lock (_progress)
        {
            if (!_progress.TryGetValue(character,out var p) || now-p.Start >= definition.Seconds || !room.Loaded ||
                r.Byte() != (byte)definition.Kind) return [0,1];
            var target = primary;
            switch (definition.Kind)
            {
                case MissionKind.HiddenMonster:
                    byte completed = r.Byte();
                    target = (r.Byte(),r.Byte());
                    if (target == primary ? completed!=1 : !secondary.Contains(target) || completed!=0) return [0,1];
                    break;
                case MissionKind.SecretPath:
                    if (r.Byte()!=0) return [0,1];
                    break;
                case MissionKind.TimeAttack:
                    target = (r.Byte(),r.Byte());
                    if (!secondary.Contains(target)) return [0,1];
                    break;
                default: return [0,1];
            }
            r.EndWithCipherTail();
            if (target!=(room.X,room.Y)) return [0,1];
            p.Confirmed.Add(target);
            return [1];
        }
    }
    internal (byte[] Reply, LoadedCharacter? Loaded, int Slot) Claim(LocalStore store, LocalCharacter role,
        NativePvfResources resources, TutorialRoom room, long now)
    {
        lock (_progress)
        {
            if (!_progress.TryGetValue(role.Id,out var p)) return ([0,1],null,-1);
            if (!room.Loaded || definition.Kind is MissionKind.TreasureBox or MissionKind.BossAttack && (room.X,room.Y)!=primary ||
                definition.Kind==MissionKind.BossAttack && !room.Cleared) return ([1,0],null,-1);
            LoadedCharacter? loaded = null;
            int slot = -1;
            if (p.Reward == 0)
            {
                bool complete = definition.Kind switch { MissionKind.TimeAttack => secondary.All(p.Confirmed.Contains),
                    MissionKind.BossAttack or MissionKind.TreasureBox => true, _ => p.Confirmed.Contains(primary) };
                if (!complete || now-p.Start >= definition.Seconds) return ([1,0],null,-1);
                int roll = NativeLibcRandom.Shared.GetRandInt(rewards.Sum(r=>r.Weight));
                foreach (var reward in rewards)
                {
                    if (roll >= reward.Weight) { roll -= reward.Weight; continue; }
                    var grant = store.GrantMissionItem(role,resources,reward.Item);
                    if (grant.Loaded == null) return ([1,0],null,-1);
                    p.Reward = reward.Item; loaded = grant.Loaded; slot = grant.Slot;
                    break;
                }
                if (p.Reward == 0) return ([1,0],null,-1);
            }
            using var w = new PacketWriter(); w.Byte(1); w.Byte(1); w.I32(p.Reward);
            return (w.ToArray(),loaded,slot);
        }
    }
}
