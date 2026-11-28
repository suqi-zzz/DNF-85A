using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed partial class NativeWorldSessions
{
    private sealed class MarbleSeat(Binding member,int level)
    {
        internal Binding Member { get; }=member;
        internal int Level { get; }=level;
        internal int Position=1, Dungeon, Item, Gold=1, Exp=1, Drop=1;
        internal bool Fighting, Cleared;
    }
    private sealed class MarbleRoom(int index, NativePvfRuntime.Lease lease,uint seed)
    {
        internal int Index { get; }=index;
        internal NativePvfRuntime.Lease Lease { get; }=lease;
        internal NativeMarbleBoard Rules=>Lease.Resources.MarbleBoard;
        internal MarbleSeat?[] Seats { get; }=new MarbleSeat?[lease.Resources.MarbleBoard.Players];
        internal NativeMt19937[] Randoms { get; }=Enumerable.Range(0,4).Select(_=>new NativeMt19937(seed)).ToArray();
        internal int Map;
        internal bool Finished;
        internal HashSet<int> Visited { get; }=[];
        internal IEnumerable<MarbleSeat> Occupied=>Seats.OfType<MarbleSeat>();
        internal void Publish(NotificationType type,byte[] body)
        {
            foreach(var seat in Occupied) Notify(seat.Member,type,body);
        }
        internal void PublishRoster()
        {
            using var w=new PacketWriter(); w.U16((ushort)Index); w.Byte((byte)Occupied.Count());
            for(int i=0;i<Seats.Length;i++)
                if(Seats[i] is { } seat){ w.Byte((byte)i);w.U16(seat.Member.WorldUid); }
            Publish(NotificationType.ENUM_NOTIPACKET_BLUE_MARBLE_ROOM_INFO,w.ToArray());
        }
        internal void Roll(int index)
        {
            var seat=Seats[index]!;
            if(Map==0 || seat.Fighting || Finished) return;
            var board=Rules.Maps[Map];
            if(seat.Position==board.Length) return;
            int dice=Rules.DiceMinimum+(int)(Randoms[0].NextUInt32()%(uint)Rules.DiceRange);
            int pos=Math.Clamp(seat.Position+dice,1,board.Length);
            var path=new HashSet<int>();
            int dungeon=0,item=0;
            while(path.Add(pos))
            {
                var tile=board[pos-1];
                dungeon=tile.Dungeon ? Rules.Dungeon("ordinary",seat.Level,Randoms[2]) : 0;
                switch(tile.Type)
                {
                    case "move": pos=Math.Clamp(pos+tile.Value,1,board.Length); continue;
                    case "jump": pos=Math.Clamp(tile.Value,1,board.Length); continue;
                    case "gold": seat.Gold=tile.Value;break;
                    case "exp": seat.Exp=tile.Value;break;
                    case "drop": seat.Drop=tile.Value;break;
                    case "item": item=Rules.Item(Randoms[3]);break;
                    case "end": case "boss unique": dungeon=tile.Dungeon ? Rules.Dungeon(tile.Type,seat.Level,Randoms[2]) : 0;break;
                    case "unique item" when !Visited.Contains(pos):
                        dungeon=tile.Dungeon ? Rules.Dungeon(tile.Type,seat.Level,Randoms[2]) : 0;break;
                    case "gold goblin": case "rope": case "kick": dungeon=tile.Value;break;
                }
                break;
            }
            foreach(int visited in path) Visited.Add(visited);
            if(pos==1) seat.Exp=seat.Gold=seat.Drop=1;
            seat.Position=pos;seat.Dungeon=dungeon;seat.Item=item;
            Publish(NotificationType.ENUM_NOTIPACKET_BLUE_MARBLE_DICE_INFO,[(byte)index,(byte)dice]);
            using var w=new PacketWriter();w.U16(checked((ushort)dungeon));w.I32(item);
            Notify(seat.Member,NotificationType.ENUM_NOTIPACKET_BLUE_MARBLE_ACTION_INFO,w.ToArray());
        }
    }
    private readonly Dictionary<(int Group,int Channel,int Index),MarbleRoom> _marbleRooms=[];
    internal sealed partial class Selection
    {
        private MarbleRoom? _marble;
        internal bool InMarble=>_marble!=null;
        internal NativePvfRuntime.Lease? MarbleDungeonResources()
        {
            lock(owner._worldGate) return MarblePlayer()?.Fighting==true ? _marble!.Lease.Retain() : null;
        }
        private MarbleSeat? MarblePlayer()=>_marble?.Occupied.FirstOrDefault(s=>s.Member.SelectionId==_binding?.SelectionId);
        internal bool CanEnterMarbleDungeon(int dungeon,byte difficulty)
        {
            lock(owner._worldGate) return MarblePlayer() is { Fighting:true,Cleared:false } seat && seat.Dungeon==dungeon &&
                _marble!.Rules.Difficulty(dungeon)==difficulty;
        }
        internal void ClearedMarbleDungeon(int dungeon)
        {
            lock(owner._worldGate)
                if (MarblePlayer() is { Fighting:true } seat && seat.Dungeon==dungeon) seat.Cleared=true;
        }
        internal void ResumeMarbleBoard()
        {
            lock(owner._worldGate)
            {
                if(_marble==null || _binding==null) return;
                if(MarblePlayer() is { } seat) seat.Fighting=false;
                owner.PublishChannel((serverGroup,channelId),NotificationType.ENUM_NOTIPACKET_USER_STATE,[1,(byte)worldUid,(byte)(worldUid>>8),7]);
                _marble.PublishRoster();
            }
        }
        internal byte JoinMarble(LoadedCharacter role,NativePvfRuntime.Lease request,byte visible)
        {
            lock(owner._worldGate)
            {
                if(_binding==null || _marble!=null || InWarRoom || role.State.Village==7 || BusyPrivateStore || HasDisjointStore || InTrade || InPvpRoom)
                    return 23;
                long now=owner.DungeonTime.GetUtcNow().ToUnixTimeSeconds();
                if(!owner.DungeonStore.IsScheduleEventActive(95,now)) return 8;
                if(owner.DungeonStore.MercenaryRoster(role.Character.AccountId,request.Resources.PvpChannels.MinimumMercenaryLevel)
                    .Any(m=>m.Character==role.Character.Id && m.End>now)) return 21;
                var room=owner._marbleRooms.Where(p=>p.Key.Group==serverGroup && p.Key.Channel==channelId && p.Value.Map==0 &&
                    p.Value.Lease.Resources.Archive.ContentHash==request.Resources.Archive.ContentHash && p.Value.Seats.Contains(null))
                    .OrderBy(p=>p.Key.Index).Select(p=>p.Value).FirstOrDefault();
                var rules=request.Resources.MarbleBoard;
                if(role.Character.Level<rules.MinimumLevel || role.Character.Level>rules.MaximumLevel ||
                    owner.DungeonStore.MarbleEntries(role.Character.Id)>=rules.EntryLimit) return 23;
                if(room==null)
                {
                    int index=Enumerable.Range(0,300).FirstOrDefault(i=>!owner._marbleRooms.ContainsKey((serverGroup,channelId,i)),-1);
                    if(index<0) return 190;
                    room=new(index,request.Retain(),unchecked((uint)now));
                    owner._marbleRooms.Add((serverGroup,channelId,index),room);
                }
                if (HasTownParty) LeaveParty();
                _marble=room; room.Seats[Array.IndexOf(room.Seats,null)]=new(_binding,role.Character.Level);
                var entry=WorldPackets.TutorialEntryVanished(role,worldUid,visible);entry[3]=254;
                Notify(_binding,NotificationType.ENUM_NOTIPACKET_USER_AREA,entry);
                owner.PublishChannel((serverGroup,channelId),NotificationType.ENUM_NOTIPACKET_USER_STATE,[1,(byte)worldUid,(byte)(worldUid>>8),7]);
                room.PublishRoster();return 0;
            }
        }
        internal bool MarbleAction(byte action)
        {
            lock(owner._worldGate)
            {
                if(action==6){LeaveMarble();return true;}
                if(_marble is not { } room || _binding==null) return false;
                int slot=Array.FindIndex(room.Seats,s=>s?.Member.SelectionId==_binding.SelectionId);
                if(slot<0) return false;
                var me=room.Seats[slot]!;
                void Grant(IReadOnlyList<(MarbleSeat Seat,int Item,int Count)> orders)
                {
                    var result=owner.DungeonStore.GrantMarbleRewards(room.Lease.Resources,orders.Select(o=>
                        (owner._inWorld[o.Seat.Member.SelectionId].Character.Character,o.Item,o.Count)).ToArray());
                    foreach(var row in result)
                    {
                        var seat=room.Occupied.First(s=>s.Member.CharacterId==row.Role);
                        if(row.Update!=null) Notify(seat.Member,NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,row.Update);
                        if(row.Mail) seat.Member.Queue.TryWrite(new NativeMailPublication(row.Role));
                    }
                }
                switch(action)
                {
                    case 0 when room.Map==0 && room.Occupied.Count()==room.Seats.Length:
                        var seats=room.Occupied.ToArray();
                        var counts=owner.DungeonStore.BeginMarble(seats.Select(s=>s.Member.CharacterId).ToArray(),room.Rules.EntryLimit);
                        if(counts.Length!=seats.Length) return false;
                        room.Map=1+(int)(room.Randoms[1].NextUInt32()%(uint)room.Rules.Maps.Count);
                        for(int i=0;i<seats.Length;i++) Notify(seats[i].Member,NotificationType.ENUM_NOTIPACKET_BLUE_MARBLE_ENTER_COUNT_INFO,[counts[i]]);
                        room.Publish(NotificationType.ENUM_NOTIPACKET_BLUE_MARBLE_START,[(byte)room.Map]);break;
                    case 1: room.Roll(slot);break;
                    case 2 when room.Map!=0 && me.Dungeon!=0 && !me.Fighting: me.Fighting=true;me.Cleared=false;break;
                    case 3 when room.Map!=0:
                        var tile=room.Rules.Maps[room.Map][me.Position-1];
                        bool reset=tile.Type switch {"gold goblin" or "rope" or "kick"=>false,"move" or "jump"=>me.Position==1,_=>true};
                        if(reset)
                        {
                            me.Position=1;me.Gold=me.Exp=me.Drop=1;
                            room.Publish(NotificationType.ENUM_NOTIPACKET_BLUE_MARBLE_TILE_GIVE_UP_INFO,[(byte)slot]);
                        }
                        me.Fighting=false;me.Dungeon=0;me.Item=0;break;
                    case 5: me.Fighting=false;break;
                    case 4 when !room.Finished && room.Map!=0 && me.Cleared && me.Position==room.Rules.Maps[room.Map].Length:
                        var ranked=room.Occupied.Where(s=>s!=me).OrderByDescending(s=>s.Position).GroupBy(s=>s.Position);
                        var prizes=new List<(MarbleSeat,int,int)>();
                        void Award(MarbleSeat player,int rank)
                        {
                            if(rank>=room.Rules.Rewards.Length) return;
                            var reward=room.Rules.Rewards[rank]; prizes.Add((player,reward.Item,reward.Count));
                        }
                        Award(me,0);int rank=1;
                        foreach(var tier in ranked) { foreach(var player in tier) Award(player,rank); rank++; }
                        Grant(prizes);room.Finished=true;
                        room.Publish(NotificationType.ENUM_NOTIPACKET_BLUE_MARBLE_CLEAR_INFO,[(byte)slot]);break;
                    case 7 when room.Map!=0 && !room.Finished && !me.Fighting && me.Item!=0:
                        Grant([(me,me.Item,1)]);me.Item=0;me.Dungeon=0;break;
                }
                return true;
            }
        }
        private void LeaveMarble()
        {
            lock(owner._worldGate)
            {
                if(_marble is not { } room || _binding==null) return;
                int slot=Array.FindIndex(room.Seats,s=>s?.Member.SelectionId==_binding.SelectionId);
                if(slot>=0) room.Seats[slot]=null;
                _marble=null;
                owner.PublishChannel((serverGroup,channelId),NotificationType.ENUM_NOTIPACKET_USER_STATE,[1,(byte)worldUid,(byte)(worldUid>>8),0]);
                room.PublishRoster();
                if(!room.Occupied.Any()){owner._marbleRooms.Remove((serverGroup,channelId,room.Index));room.Lease.Dispose();}
            }
        }
    }
}
