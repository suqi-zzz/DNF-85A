using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed partial class NativeMatchingQueue
{
    private uint NextToken()
    {
        uint token;
        do { token = unchecked(++_lastToken); } while (token == 0 || _matched.Values.Any(match => match.Token == token));
        return token;
    }

    internal byte CreateManualRoom(Member manager, NativePvpParticipant player,
        NativePvpRoomPackets.RoomSettings options, NativePvpBattleRules rules,bool quick=false)
    {
        lock (_gate)
        {
            if (_matched.ContainsKey(manager.Selection) || _waiting.Any(row => row.Member.Selection == manager.Selection)) return 19;
            int index = Enumerable.Range(0,600).FirstOrDefault(i => !_rooms.Contains((ushort)i), -1);
            if (index < 0) return 4;
            var room = (ushort)index;
            var match = new Match(NextToken(), 0, new Member?[8], new(8,4), rules)
                { Manual = options, Room = room, BattleMode = options.BattleMode };
            match.Members[0]=manager;
            match.Teams[0] = 1;
            match.Confirmed.Add(manager.Selection, player);
            _matched.Add(manager.Selection, match);
            _rooms.Add(room);
            if(quick) manager.SendRoomPacket?.Invoke(match.Token,new(1,(ushort)CommandType.ENUM_CMDPACKET_QUICK_JOIN_ROOM,[1]));
            manager.Notify(NotificationType.ENUM_NOTIPACKET_USERINFO, player.Detail);
            using var w = new PacketWriter();
            w.U16(1);
            NativePvpRoomPackets.WriteRoom(w, room, options.BattleMode, 1, 0, [(1,player.Uid)], options);
            publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_ROOM_INFO, w.ToArray());
            EnterManualRoom(manager, player);
            return 0;
        }
    }

    internal byte JoinManualRoom(Member joining, NativePvpParticipant player, ushort index, byte[] password,bool quick=false)
    {
        lock (_gate)
        {
            var match = _matched.Values.FirstOrDefault(m => m.Room == index);
            if (match == null) return 22;
            if (_matched.ContainsKey(joining.Selection) || _waiting.Any(row => row.Member.Selection == joining.Selection)) return 19;
            if (match.Manual is not { } options || match.State != 1 || match.Confirmed.Count >= 8) return 4;
            if (match.BattleMode == 6) return 23;
            if (options.Private && !options.Password.SequenceEqual(password)) return 6;
            var occupied = OccupiedSeats(match);
            var previous = occupied.Select(i => match.Confirmed[match.Occupant(i).Selection]).ToArray();
            int seat = Array.FindIndex(match.Teams,team=>team==byte.MaxValue);
            if (seat < 0) return 4;
            match.Members[seat] = joining;
            bool sameTeam = match.BattleRules.Environment is 9 or 14 or 15;
            int left = occupied.Count(i => match.Team(i) == 1);
            match.Teams[seat] = match.BattleMode is 1 or 4 ? (byte)0 :
                sameTeam || left < occupied.Length - left ? (byte)1 : (byte)2;
            match.Confirmed.Add(joining.Selection, player);
            _matched.Add(joining.Selection, match);
            joining.Notify(NotificationType.ENUM_NOTIPACKET_USERINFO, NativePvpRoomPackets.Details(previous));
            joining.Notify(NotificationType.ENUM_NOTIPACKET_USER_UDP_IP_PORT, NativePvpRoomPackets.Peers(previous));
            var peer = NativePvpRoomPackets.Peers([player]);
            foreach (int i in OccupiedSeats(match))
            {
                match.Occupant(i).Notify(NotificationType.ENUM_NOTIPACKET_USERINFO, player.Detail);
                match.Occupant(i).Notify(NotificationType.ENUM_NOTIPACKET_USER_UDP_IP_PORT, peer);
            }
            var ack = new byte[9]; ack[0] = 1;
            foreach (int i in occupied) if (match.Ready.Contains(match.Occupant(i).Selection)) ack[i + 1] = 1;
            joining.SendRoomPacket?.Invoke(match.Token, new(1,(ushort)CommandType.ENUM_CMDPACKET_ENTER_PVP_ROOM,ack));
            if(quick) joining.SendRoomPacket?.Invoke(match.Token,new(1,(ushort)CommandType.ENUM_CMDPACKET_QUICK_JOIN_ROOM,[1]));
            publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_SEAT_STATE,
                NativePvpRoomPackets.Seat(index, match.BattleMode, (byte)seat, match.Team(seat), player.Uid));
            EnterManualRoom(joining, player);
            return 0;
        }
    }

    internal byte QuickJoin(Member joining,NativePvpParticipant player,NativePvpBattleRules rules,IReadOnlySet<int> avoided)
    {
        lock(_gate)
        {
            var room=_matched.Values.Distinct().Where(m=>m.Manual is { Private:false } && m.Room.HasValue &&
                m.BattleMode!=6 && m.State==1 && m.Teams.Contains(byte.MaxValue) &&
                !avoided.Contains(m.Confirmed[m.Occupant(m.ManagerSeat).Selection].CharacterId)).MinBy(m=>m.Room);
            if(room?.Room is ushort index)
                return player.Village==7 ? (byte)19 : JoinManualRoom(joining,player,index,[],true);
            return CreateManualRoom(joining,player,new(1,[],1,false,[],2),rules,true);
        }
    }

    private static void SetRoomMode(Match match,byte mode)
    {
        byte previous=match.BattleMode;
        match.BattleMode=mode;
        if(mode==3 && previous!=1 || mode==2 && previous==3) return;
        byte next=1;
        foreach(int seat in OccupiedSeats(match))
        {
            match.Teams[seat]=mode is 1 or 4 ? (byte)0 : next;
            next=next==1 ? (byte)2 : (byte)1;
        }
    }

    private void PublishTeams(Match match,ushort room)
    {
        int[] occupied=OccupiedSeats(match);
        using var w=new PacketWriter();
        w.U16(room); w.Byte(match.BattleMode); w.Byte(checked((byte)occupied.Length));
        foreach(int seat in occupied)
        {
            w.Byte((byte)seat); w.Byte(match.Teams[seat]); w.U16(match.Occupant(seat).Uid); w.Byte(0);
        }
        publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_SEAT_STATE,w.ToArray());
    }

    internal byte ChangeManualMode(Guid selection,byte mode,NativePvpArenaMaps maps)
    {
        lock(_gate)
        {
            if(!_matched.TryGetValue(selection,out var match) || match.Manual==null ||
                match.Room is not ushort room || match.State!=1) return 19;
            if(match.Occupant(match.ManagerSeat).Selection!=selection) return 8;
            if(mode is <1 or >5 || match.BattleMode==6) return 19;
            if(mode==4 && !maps.Properties(match.Manual.Map).Individual) return 0;
            SetRoomMode(match,mode);
            PublishTeams(match,room);
            return 0;
        }
    }

    internal byte ChangeManualMap(Guid selection,ushort map,NativePvpArenaMaps maps)
    {
        lock(_gate)
        {
            if(!_matched.TryGetValue(selection,out var match) || match.Manual==null ||
                match.Room is not ushort room || match.State!=1) return 19;
            var properties=maps.Properties(map);
            bool manager=match.Occupant(match.ManagerSeat).Selection==selection;
            if(properties.Deathmatch)
            {
                if(match.BattleMode==3) match.BattleMode=4;
                else if(match.BattleMode==1 && manager) SetRoomMode(match,4);
                else if(match.BattleMode==2) match.BattleMode=5;
            }
            else if(match.BattleMode==4 && manager) SetRoomMode(match,1);
            else if(match.BattleMode==5) match.BattleMode=2;
            match.Manual=match.Manual with { Map=map };
            publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_ROOM_STATE,
                NativePvpRoomPackets.State(room,match.State,match.BattleMode,match.ManagerSeat,map));
            if(!properties.Individual && match.BattleMode==4)
            {
                if(!manager) return 19;
                SetRoomMode(match,5);
                PublishTeams(match,room);
            }
            return 0;
        }
    }

    private void PublishSeat(Match match,ushort room,byte seat)
    {
        var member=match.Members[seat];
        publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_SEAT_STATE,
            NativePvpRoomPackets.Seat(room,match.BattleMode,seat,match.Teams[seat],member?.Uid ?? ushort.MaxValue));
    }

    private void RemoveManualSeat(Match match,ushort room,int seat,bool returnToTown,byte walkout)
    {
        var leaving=match.Occupant(seat);
        if(walkout!=0)
            foreach(int i in OccupiedSeats(match))
                match.Occupant(i).Notify(NotificationType.ENUM_NOTIPACKET_WALKOUT,[(byte)seat,walkout]);
        _matched.Remove(leaving.Selection);
        match.Confirmed.Remove(leaving.Selection);
        match.Ready.Remove(leaving.Selection);
        match.Members[seat]=null;
        match.Teams[seat]=byte.MaxValue;
        if(returnToTown) leaving.ReturnFromPvp?.Invoke(false);
        bool managerLeft=seat==match.ManagerSeat;
        if(match.Confirmed.Count==0)
        {
            _rooms.Remove(room);
            CancelDeadline(match);
            match.State=0;
            match.ManagerSeat=0;
        }
        else if(managerLeft) match.ManagerSeat=checked((byte)OccupiedSeats(match)[0]);
        PublishSeat(match,room,(byte)seat);
        if(managerLeft || walkout==2)
            publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_ROOM_STATE,
                NativePvpRoomPackets.State(room,match.State,match.BattleMode,match.ManagerSeat,match.Manual!.Map));
    }

    internal byte SetManualSeat(Guid selection,byte seat,byte state)
    {
        lock(_gate)
        {
            if(!_matched.TryGetValue(selection,out var match) || match.Manual==null || match.Room is not ushort room) return 19;
            if(seat>=8) return 8;
            var occupant=match.Members[seat];
            bool manager=match.Occupant(match.ManagerSeat).Selection==selection;
            if(!manager && occupant?.Selection!=selection) return 8;
            if(match.State!=1) return 19;
            if(state==254 && occupant!=null)
            {
                byte walkout=manager && occupant.Selection!=selection ? (byte)2 : (byte)0;
                if(walkout==2) occupant.ExcludeManager?.Invoke(match.Confirmed[selection].CharacterId);
                RemoveManualSeat(match,room,seat,true,walkout);
                return 0;
            }
            if(state is 254 or 255)
            {
                if(!manager || occupant!=null) return 8;
                if(state==254 && match.Teams[seat]==255 && match.Confirmed.Count==1 && match.Teams.Count(v=>v==255)==1)
                    return 19;
            }
            else if(occupant?.Selection!=selection || state is not (0 or 1 or 2)) return 8;
            match.Teams[seat]=state;
            PublishSeat(match,room,seat);
            return 0;
        }
    }

    private void EnterManualRoom(Member member, NativePvpParticipant player)
    {
        member.Notify(NotificationType.ENUM_NOTIPACKET_USER_AREA, NativePvpRoomPackets.EnterInstance(player));
        byte[] state = [1,(byte)player.Uid,(byte)(player.Uid >> 8),2];
        if ((player.VisibleValues & NativeGameOptionPackets.CharacterBaseVisible) != 0)
            publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_USER_STATE, state);
        else member.Notify(NotificationType.ENUM_NOTIPACKET_USER_STATE, state);
    }
}
