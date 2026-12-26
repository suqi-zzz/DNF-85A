using System.Buffers.Binary;
using Native85Server.Data;

namespace Native85Server.Protocol;

internal sealed record NativePvpParticipant(ushort Uid, int Account, NativeUdpReport Network, byte Stamina,
    byte Village, ushort X, ushort Y, byte Direction, byte VisibleValues, byte[] Detail)
{
    internal int CharacterId { get; init; }
    internal byte Grade { get; init; }
}

internal static class NativePvpRoomPackets
{
    internal sealed record RoomSettings(byte TitleMode, byte[] Title, ushort Map, bool Private, byte[] Password, byte BattleMode);

    internal static RoomSettings ReadCreate(byte[] body)
    {
        var r = new PacketReader(body);
        byte mode = r.Byte();
        if (mode >= 128) throw new InvalidDataException("Invalid PvP room title mode.");
        byte[] title = mode == 0 ? r.Dstr(29) : [];
        ushort map = r.U16();
        bool locked = r.Byte() == 1;
        byte[] password = locked ? r.Dstr(8) : [];
        byte battle = r.Byte() == 1 ? (byte)6 : (byte)2;
        r.EndWithCipherTail();
        return new(mode, title, map, locked, password, battle);
    }

    internal static (ushort Index, byte[] Password) ReadJoin(byte[] body)
    {
        var r = new PacketReader(body);
        ushort index = r.U16();
        byte[] password = r.Byte() == 1 ? r.Dstr(8) : [];
        r.EndWithCipherTail();
        return (index, password);
    }
    internal readonly record struct RankedPlayer(byte Seat, ushort Uid, int Score, int Kills, bool Won, NativePvpWalletReceipt Wallet,
        int DeathmatchKills = 0, int DeathmatchDeaths = 0);

    // Paired 85A VM PvP_Room::pvp_reward at 0x84941B0, client reader at 0x593EE0.
    internal static byte[] End(RankedPlayer recipient, IReadOnlyList<RankedPlayer> ranking, NativePvpBattleRules rules,
        ushort sweepUid = ushort.MaxValue, byte relayKills = byte.MaxValue)
    {
        using var w = new PacketWriter();
        byte winner = ranking.Where(p => p.Won).Select(p => p.Seat).DefaultIfEmpty(byte.MaxValue).Min();
        var ace = ranking.OrderByDescending(p => p.Kills).ThenByDescending(p => p.Score).ThenBy(p => p.Seat).First();
        bool fairWithoutSeals=rules.Environment is 14 or 16;
        w.Byte(winner); w.I32(fairWithoutSeals ? 0 : recipient.Wallet.WinPoints); w.Byte(recipient.Wallet.Record.Grade);
        w.I32(recipient.Wallet.RatingDelta); w.Byte(checked((byte)ranking.Count));
        foreach (var player in ranking)
        {
            var record = player.Wallet.Record;
            var range = rules.Grades.Range(record.Grade);
            w.U16(player.Uid); w.I32(player.Score); w.Byte(record.Grade); w.I32(record.Points);
            w.I32(range.Current); w.I32(range.Next);
            w.I32(player.DeathmatchKills); w.I32(player.DeathmatchDeaths);
        }
        w.U16(ace.Uid); w.U16(sweepUid); w.I32(0); w.Byte(winner == byte.MaxValue ? (byte)1 : (byte)0);
        // The client also reads both seal fields on preliminary channels (0x93F330).
        if(fairWithoutSeals) { w.U16(0);w.U16(0); }
        w.Byte(recipient.Wallet.Within != 0 ? (byte)1 : (byte)0); w.Byte(relayKills);
        return w.ToArray();
    }

    internal static ushort ReadUid(byte[] body)
    {
        var reader = new PacketReader(body);
        ushort uid = reader.U16();
        reader.EndWithCipherTail();
        return uid;
    }

    internal static byte ReadChoice(byte[] body)
    {
        var reader = new PacketReader(body);
        byte choice = reader.Byte();
        reader.EndWithCipherTail();
        return choice;
    }

    internal static int[] ReadTimeoutScores(byte[] body)
    {
        var reader = new PacketReader(body);
        var scores = new int[8];
        for (int i = 0; i < scores.Length; i++) scores[i] = reader.I32();
        reader.EndWithCipherTail();
        return scores;
    }

    internal static List<(int Recipient, NativePacket Packet)> Start(ushort room, ushort mode, int leftSeats,
        NativePvpParticipant[] players, (byte Map, byte BattleMode) draw)
    {
        byte battle = mode switch { 0 or 3 => 2, 1 => 3, 2 => 1, _ => throw new ArgumentOutOfRangeException(nameof(mode)) };
        var deliveries = new List<(int, NativePacket)>();
        byte Team(int seat) => mode == 2 ? (byte)0 : seat < leftSeats ? (byte)1 : (byte)2;
        void Notify(int seat, NotificationType type, byte[] body) =>
            deliveries.Add((seat, new(0, (ushort)type, body)));
        void Broadcast(int count, NotificationType type, byte[] body)
        {
            for (int i = 0; i < count; i++) Notify(i, type, body);
        }
        Notify(0, NotificationType.ENUM_NOTIPACKET_USERINFO, players[0].Detail);
        Broadcast(players.Length, NotificationType.ENUM_NOTIPACKET_PVP_ROOM_INFO, Room(room, battle, players[0].Uid, Team(0)));
        for (int seat = 1; seat < players.Length; seat++)
        {
            var previous = players[..seat];
            var added = players[seat];
            Notify(seat, NotificationType.ENUM_NOTIPACKET_USERINFO, Details(previous));
            Notify(seat, NotificationType.ENUM_NOTIPACKET_USER_UDP_IP_PORT, Peers(previous));
            Broadcast(seat + 1, NotificationType.ENUM_NOTIPACKET_USERINFO, added.Detail);
            Broadcast(seat + 1, NotificationType.ENUM_NOTIPACKET_USER_UDP_IP_PORT, Peers([added]));
            deliveries.Add((seat, new(1, (ushort)CommandType.ENUM_CMDPACKET_ENTER_PVP_ROOM, [1,0,0,0,0,0,0,0,0])));
            Broadcast(players.Length, NotificationType.ENUM_NOTIPACKET_PVP_SEAT_STATE, Seat(room, battle, (byte)seat, Team(seat), added.Uid));
        }
        for (int seat = 1; seat < players.Length; seat++)
            Broadcast(players.Length, NotificationType.ENUM_NOTIPACKET_PVP_READY_STATE, [(byte)seat, 1]);
        Broadcast(players.Length, NotificationType.ENUM_NOTIPACKET_PVP_READY_STATE, [0, 1]);
        for (int seat = 0; seat < players.Length; seat++)
        {
            var player = players[seat];
            Notify(seat, NotificationType.ENUM_NOTIPACKET_USER_AREA, EnterInstance(player));
            byte[] state = [1, (byte)player.Uid, (byte)(player.Uid >> 8), 2];
            if ((player.VisibleValues & NativeGameOptionPackets.CharacterBaseVisible) != 0)
                Broadcast(players.Length, NotificationType.ENUM_NOTIPACKET_USER_STATE, state);
            else Notify(seat, NotificationType.ENUM_NOTIPACKET_USER_STATE, state);
        }
        Broadcast(players.Length, NotificationType.ENUM_NOTIPACKET_START_PVP, [draw.Map, draw.BattleMode]);
        Broadcast(players.Length, NotificationType.ENUM_NOTIPACKET_PVP_ROOM_STATE, State(room, 2, draw.BattleMode, 0));
        return deliveries;
    }

    internal static byte[] Details(IReadOnlyList<NativePvpParticipant> players)
    {
        using var writer = new PacketWriter();
        writer.Byte(1); writer.U16(checked((ushort)players.Count));
        foreach (var player in players) writer.Bytes(player.Detail[3..]);
        return writer.ToArray();
    }

    internal static byte[] Peers(IReadOnlyList<NativePvpParticipant> players)
    {
        using var writer = new PacketWriter();
        writer.Byte(checked((byte)players.Count));
        foreach (var player in players)
        {
            writer.U16(player.Uid); writer.U32(player.Network.InnerIp);
            writer.U32(BinaryPrimitives.ReverseEndianness(player.Network.ExternalIp));
            writer.U16(player.Network.Port); writer.I32(player.Account);
            writer.Byte(player.Network.NatType); writer.U32(player.Network.Mtu); writer.Byte(player.Stamina);
        }
        return writer.ToArray();
    }

    internal static byte[] Room(ushort index, byte battleMode, ushort creator, byte team)
    {
        using var w = new PacketWriter();
        w.U16(1);
        WriteRoom(w, index, battleMode, 1, 0, [(team, creator)]);
        return w.ToArray();
    }

    internal static void WriteRoom(PacketWriter w, ushort index, byte battleMode, byte state, byte manager,
        IReadOnlyList<(byte Team, ushort Uid)> seats, RoomSettings? settings = null)
    {
        w.U16(index); w.Byte(settings?.TitleMode ?? 1);
        if (settings?.TitleMode == 0) w.Dstr(settings.Title);
        w.Byte(state); w.Byte(manager); w.U16(settings?.Map ?? 0); w.Byte(battleMode);
        for (int i = 0; i < 8; i++)
        {
            var seat = i < seats.Count ? seats[i] : (Team: byte.MaxValue, Uid: ushort.MaxValue);
            w.Byte(seat.Team);
            w.U16(seat.Uid);
            w.Byte(0);
        }
        w.Byte(settings?.Private == true ? (byte)1 : (byte)0); w.I32(0);
    }

    internal static byte[] Seat(ushort index, byte mode, byte seat, byte team, ushort uid)
    {
        using var w = new PacketWriter();
        w.U16(index); w.Byte(mode); w.Byte(1); w.Byte(seat); w.Byte(team); w.U16(uid); w.Byte(0);
        return w.ToArray();
    }

    internal static byte[] EnterInstance(NativePvpParticipant player)
    {
        using var w = new PacketWriter();
        w.U16(player.Uid); w.Byte(player.Village); w.Byte(254); w.U16(player.X); w.U16(player.Y);
        w.Byte(player.Direction); w.Byte(player.VisibleValues);
        return w.ToArray();
    }

    internal static byte[] State(ushort room, byte state, byte mode, byte managerSeat,ushort map=0)
    {
        using var w = new PacketWriter();
        w.U16(room); w.Byte(state); w.Byte(managerSeat); w.U16(map); w.Byte(mode); w.I32(0);
        return w.ToArray();
    }
}
