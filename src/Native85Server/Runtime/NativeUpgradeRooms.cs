using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record UpgradeRoomReply(Guid Selection,CommandType Command,byte[] Body) : NativeDungeonPublication;

internal sealed partial class NativeWorldSessions
{
    private sealed class UpgradeRoom(ushort id, Binding master, ushort x, ushort y)
    {
        internal readonly ushort Id = id, X = x, Y = y;
        internal readonly Binding Master = master;
        internal readonly SortedDictionary<ushort, Binding> Spectators = [];
        internal byte[] Message = [];
        internal WorldItem? Target;
        internal byte State { get; set; }

        internal bool InArea(Binding peer) => !peer.InDungeon && peer.ServerGroup == Master.ServerGroup &&
            peer.ChannelId == Master.ChannelId && peer.Village == Master.Village && peer.Area == Master.Area;

        internal void Location(PacketWriter packet)
        {
            packet.U16(Id); packet.U16(Master.WorldUid); packet.Byte((byte)Master.Village); packet.Byte((byte)Master.Area);
            packet.U16(X); packet.U16(Y);
        }

        internal void Info(Binding recipient)
        {
            using var w = new PacketWriter();
            w.U16(Id); w.Byte(0); w.U16(Master.WorldUid); w.Dstr(Message);
            w.U16((ushort)Spectators.Count);
            foreach (ushort uid in Spectators.Keys) w.U16(uid);
            Notify(recipient, NotificationType.ENUM_NOTIPACKET_UPGRADE_ROOM_INFO, w.ToArray());
        }

        internal void Broadcast(NotificationType type, byte[] bytes, Binding? except = null)
        {
            if (Master.SelectionId != except?.SelectionId) Notify(Master,type,bytes);
            foreach (var peer in Spectators.Values)
                if (peer.SelectionId != except?.SelectionId) Notify(peer,type,bytes);
        }
    }

    private readonly Dictionary<ushort,UpgradeRoom> _upgradeRooms = [];
    private readonly Dictionary<Guid,UpgradeRoom> _upgradeMembership = [];
    private ushort _nextUpgradeRoom = 1;

    private void PublishUpgradeRoomList(Binding peer)
    {
        if (peer.InDungeon || peer.IsPvp) return;
        var rooms = _upgradeRooms.Values.Where(r=>r.InArea(peer)).OrderBy(r=>r.Id).ToArray();
        using var w = new PacketWriter();
        w.U16(checked((ushort)rooms.Length));
        foreach (var room in rooms)
        {
            room.Location(w); w.Byte(room.State); w.I32(room.Target?.ItemId ?? -1);
            w.Byte((byte)((room.Target?.Attributes ?? 0) & 31));
        }
        Notify(peer,NotificationType.ENUM_NOTIPACKET_UPGRADE_ROOM_LIST_INFO,w.ToArray());
    }

    private void ExitUpgradeRoom(Binding peer)
    {
        if (!_upgradeMembership.Remove(peer.SelectionId,out var room)) return;
        if (room.Master.SelectionId != peer.SelectionId)
        {
            room.Spectators.Remove(peer.WorldUid);
            room.Broadcast(NotificationType.ENUM_NOTIPACKET_LEAVE_SPECTATOR_USER_INFO,BitConverter.GetBytes(peer.WorldUid));
            return;
        }
        _upgradeRooms.Remove(room.Id);
        foreach (var spectator in room.Spectators.Values) _upgradeMembership.Remove(spectator.SelectionId);
        using var w = new PacketWriter();
        w.U16(room.Id); w.U16(peer.WorldUid);
        var body = w.ToArray();
        foreach (var view in _inWorld.Values.Where(v=>room.InArea(v.Member)))
            Notify(view.Member,NotificationType.ENUM_NOTIPACKET_DESTROY_UPGRADE_ROOM_INFO,body);
    }

    internal sealed partial class Selection
    {
        internal void ReplyUpgradeRoom(CommandType command, byte error)
        {
            if (_binding is { } peer)
                peer.Queue.TryWrite(new UpgradeRoomReply(peer.SelectionId,command,error==0 ? [1] : [0,error]));
        }
        internal byte UpgradeRoomCommand(CommandType command, byte[] body, LoadedCharacter role, NativePvfResources resources)
        {
            lock (owner._worldGate)
            {
                if (_binding is not { InDungeon:false, IsPvp:false } peer || !owner._inWorld.TryGetValue(peer.SelectionId,out var view))
                    return 4;
                var config = resources.UpgradeRooms;
                var r = new PacketReader(body);
                var room = owner._upgradeMembership.GetValueOrDefault(peer.SelectionId);
                bool master = room?.Master.SelectionId == peer.SelectionId;
                bool TownReady() => !view.IntegratedPvp && !InTrade && !BusyPrivateStore && !owner._machines.ContainsKey(peer.SelectionId) &&
                    resources.Towns.Towns.TryGetValue(peer.Village,out var town) && town.Areas.TryGetValue(peer.Area,out var area) &&
                    area.PrivateStoreEnabled && area.Type is not ("[gate]" or "[dungeon gate]" or "[fishing place]");
                switch (command)
                {
                    case CommandType.ENUM_CMDPACKET_CREATE_UPGRADE_ROOM:
                    {
                        ushort x = r.U16(), y = r.U16(); r.EndWithCipherTail();
                        if (config == null) return 8;
                        if (!TownReady()) return 4;
                        if (room != null) return master ? (byte)7 : (byte)18;
                        if (role.State.X != x || role.State.Y != y || !resources.TownTravel.TryGetArea(peer.Village,peer.Area,out var travel) ||
                            !travel.ServerMap.VirtualAreas.Any(a => x >= a.Rectangle.X && y >= a.Rectangle.Y &&
                                x <= (long)a.Rectangle.X+a.Rectangle.Width && y <= (long)a.Rectangle.Y+a.Rectangle.Height)) return 190;
                        if (travel.ServerMap.NpcPositions.Any(n => Math.Abs((long)x-n.X)<80 && Math.Abs((long)y-n.Y)<150)) return 82;
                        if (owner._upgradeRooms.Count == ushort.MaxValue) return 19;
                        ushort id;
                        do { id=owner._nextUpgradeRoom++; } while (id == 0 || owner._upgradeRooms.ContainsKey(id));
                        room = new(id,peer,x,y);
                        owner._upgradeRooms.Add(id,room); owner._upgradeMembership.Add(peer.SelectionId,room);
                        room.Info(peer);
                        using var w = new PacketWriter(); room.Location(w);
                        var notice = w.ToArray();
                        foreach (var other in owner._inWorld.Values.Where(v=>room.InArea(v.Member)))
                            Notify(other.Member,NotificationType.ENUM_NOTIPACKET_CREATE_UPGRADE_ROOM_INFO,notice);
                        return 0;
                    }
                    case CommandType.ENUM_CMDPACKET_JOIN_SPECTATOR_UPGRADE_ROOM:
                    {
                        ushort id=r.U16(), uid=r.U16(); r.EndWithCipherTail();
                        if (config == null) return 4;
                        if (!TownReady()) return 21;
                        if (room != null) return !master && room.Id==id ? (byte)7 : (byte)18;
                        if (!owner._upgradeRooms.TryGetValue(id,out room) || room.Master.WorldUid != uid ||
                            room.Master.ChannelId != peer.ChannelId || room.Master.ServerGroup != peer.ServerGroup) return 21;
                        if (!room.InArea(peer)) return 190;
                        if (room.Spectators.Count >= config.Spectators) return 4;
                        room.Spectators.Add(peer.WorldUid,peer); owner._upgradeMembership.Add(peer.SelectionId,room);
                        room.Info(peer);
                        room.Broadcast(NotificationType.ENUM_NOTIPACKET_UPGRADE_JOIN_SPECTATOR_USER_INFO,BitConverter.GetBytes(peer.WorldUid),peer);
                        using var w = new PacketWriter();
                        w.U16(id); w.Byte(2); w.I32(0); w.I32(0); w.I32(3037); w.I32(0);
                        room.Broadcast(NotificationType.ENUM_NOTIPACKET_UPGRADE_ROOM_GIVE_ITEM_INFO,w.ToArray());
                        return 0;
                    }
                    case CommandType.ENUM_CMDPACKET_DESTROY_UPGRADE_ROOM:
                    case CommandType.ENUM_CMDPACKET_LEAVE_SPECTATOR_UPGRADE_ROOM:
                        r.EndWithCipherTail();
                        if (room == null || master != (command==CommandType.ENUM_CMDPACKET_DESTROY_UPGRADE_ROOM)) return 3;
                        owner.ExitUpgradeRoom(peer);
                        return 0;
                    default:
                        if (room == null) return 3;
                        if (!master) return 7;
                        if (!TownReady()) return 21;
                        using (var w = new PacketWriter())
                        {
                            if (command == CommandType.ENUM_CMDPACKET_UPGRADE_ROOM_MASTER_MESSAGE)
                            {
                                var message = r.Dstr(518); r.EndWithCipherTail();
                                var utf16 = new System.Text.UnicodeEncoding(false,false,true);
                                if ((message.Length & 1)!=0 || utf16.GetString(message).Contains('\0'))
                                    throw new InvalidDataException("强化房留言编码无效。");
                                room.Message=message; w.Dstr(message);
                                room.Broadcast(NotificationType.ENUM_NOTIPACKET_UPGRADE_ROOM_MASTER_MESSAGE,w.ToArray());
                            }
                            else if (command == CommandType.ENUM_CMDPACKET_UPGRADE_ROOM_PUT_UP_ITEM)
                            {
                                int item=r.I32(); ushort slot=r.U16(); r.EndWithCipherTail();
                                var target=role.State.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==slot);
                                if (room.State!=0 || target?.ItemId!=item || target.UnlockAtUtc!=null || target.AmplifyType!=0 ||
                                    NativeItemCatalog.For(resources.Archive).Get(item) is not {InventoryCategory:1,ImpossibleUpgrade:false}) return 21;
                                room.Target=target;
                                w.U16(room.Id); w.U16(slot); w.I32(item); w.Byte((byte)(target.Attributes&31));
                                room.Broadcast(NotificationType.ENUM_NOTIPACKET_UPGRADE_ROOM_PUT_UP_ITEM,w.ToArray());
                            }
                            else return 21;
                        }
                        return 0;
                }
            }
        }
    }
}
