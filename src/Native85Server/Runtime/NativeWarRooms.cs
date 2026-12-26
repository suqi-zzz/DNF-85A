using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record WarRoomReply(Guid Selection,CommandType Command,byte[] Reply) : NativeDungeonPublication;
internal sealed record WarRoomExit(Guid Selection,ushort Room) : NativeDungeonPublication;

internal sealed partial class NativeWorldSessions
{
    private sealed class WarSeat(Binding member, NativePvpParticipant player)
    {
        internal readonly Binding Member = member;
        internal readonly NativePvpParticipant Player = player;
        internal byte State;
        internal int Points;
        internal bool Dead;
        internal int CoinsUsed;
        internal long? LastLifeRequest;
    }

    private sealed class WarRoom(NativeWarRoomSlot slot, NativePvfRuntime.Lease lease)
    {
        internal readonly NativeWarRoomSlot Slot = slot;
        internal readonly NativePvfRuntime.Lease Lease = lease;
        internal readonly WarSeat?[] Seats = new WarSeat?[6];
        internal long? Started;
        internal byte State;
        internal int Step;
        internal long? Due;
        internal long? DefeatDue;
        internal bool WaveTimedOut;
        internal bool PenaltySent;
        internal bool Closing;
        internal ushort NextUid;
        internal readonly NativeWarField Field = new(lease.Resources.Archive,lease.Resources.Dungeons.Get(slot.Dungeon));
        internal WarFieldMonster[] Monsters=[];
        internal NativeGroundItemRegistry Ground=new(0);
        internal readonly Dictionary<ushort,long> DroppedAt=[];
        internal readonly float[] ResultWeights=new float[4];
        internal int[]? Ranking;
        internal NativeWarRoomView View => new(Slot, State,
            Seats.Select(s => s == null ? (byte.MaxValue,ushort.MaxValue) : (s.State,s.Member.WorldUid)).ToArray());
    }

    private readonly Dictionary<(int Port, ushort Index), WarRoom> _warRooms = [];
    private readonly Dictionary<(int Port,ushort Room,int Account),long> _warBans=[];
    private void WarFailure(int dungeon,int code)=>log?.Invoke($"WARROOM entry deferred dungeon={dungeon} sqlite={code}");

    internal sealed partial class Selection
    {
        private WarRoom? _warRoom;
        private int WarPort => serverGroup * 10000 + channelId;
        internal bool InWarRoom => _warRoom != null;
        internal bool InWarRoomIndex(ushort index)=>_warRoom?.Slot.Index==index;
        internal long? WarDue
        {
            get
            {
                lock(owner._worldGate)
                    return _warRoom is {DefeatDue:long fail,Due:long wave} ? Math.Min(fail,wave) : _warRoom?.Due;
            }
        }
        private int WarHour => owner.DungeonTime.GetUtcNow().ToOffset(TimeSpan.FromHours(8)).Hour;
        internal byte[] WarRoomList(NativeWarRoomSchedule rules)
        {
            lock (owner._worldGate)
                return rules.List(WarPort, WarHour, owner._warRooms.Where(r => r.Key.Port == WarPort)
                    .ToDictionary(r => r.Key.Index,r => r.Value.View));
        }

        internal byte JoinWarRoom(ushort index, NativePvfRuntime.Lease request, LoadedCharacter character, NativePvpParticipant player)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || _binding.InDungeon || _isPvp || InWarRoom || InMarble || InTrade ||
                    BusyPrivateStore || HasDisjointStore) return 19;
                var key = (WarPort,index);
                owner._warRooms.TryGetValue(key, out var room);
                var resources = room?.Lease.Resources ?? request.Resources;
                var rules = resources.WarRooms;
                var listed = rules.Rooms(WarPort,WarHour).FirstOrDefault(r => r.Slot.Index == index);
                if (listed.Slot == null || listed.State == byte.MaxValue || room?.Closing==true) return 19;
                var slot = listed.Slot;
                long now = owner.DungeonTime.GetUtcNow().ToUnixTimeSeconds();
                var role = character.Character;
                var ban=(WarPort,index,role.AccountId);
                if(owner._warBans.TryGetValue(ban,out long failed))
                {
                    if(now-failed<rules.BanSeconds) return 30;
                    owner._warBans.Remove(ban);
                }
                if(room?.State>=2) return 19;
                if (owner.DungeonStore.MercenaryRoster(role.AccountId,resources.PvpChannels.MinimumMercenaryLevel)
                    .Any(m => m.Character == role.Id && m.End > now)) return 21;
                if (character.State.Money < rules.EntryFee(slot.Number)) return 10;
                if (character.State.Fatigue >= character.State.MaximumFatigue) return 67;
                int minLevel = 10 * slot.Mode;
                if (slot.Mode is < 2 or > 6 || role.Level < minLevel ||
                    role.Level > (slot.Mode == 6 ? NativeExperience.MaximumLevel : minLevel + 9)) return 14;
                int seat = room == null ? 0 : Array.IndexOf(room.Seats,null);
                if (seat < 0) return 4;
                if (HasTownParty) LeaveParty();
                if (room == null) owner._warRooms.Add(key,room = new(slot,request.Retain()));
                _warRoom=room;
                var previous = room.Seats.OfType<WarSeat>().Select(s=>s.Player).ToArray();
                Notify(_binding,NotificationType.ENUM_NOTIPACKET_USERINFO,NativePvpRoomPackets.Details(previous));
                Notify(_binding,NotificationType.ENUM_NOTIPACKET_USER_UDP_IP_PORT,NativePvpRoomPackets.Peers(previous));
                room.Seats[seat]=new(_binding,player);
                var peers = NativePvpRoomPackets.Peers([player]);
                foreach (var other in room.Seats.OfType<WarSeat>())
                {
                    Notify(other.Member,NotificationType.ENUM_NOTIPACKET_USERINFO,player.Detail);
                    Notify(other.Member,NotificationType.ENUM_NOTIPACKET_USER_UDP_IP_PORT,peers);
                }
                using var ack = new PacketWriter();
                ack.Byte(1); ack.I32(character.State.Money); ack.U16(unchecked((ushort)(now - (room.Started ?? 0))));
                _binding.Queue.TryWrite(new WarRoomReply(_binding.SelectionId,CommandType.ENUM_CMDPACKET_ENTER_WARROOM,ack.ToArray()));
                PublishWarSeat(room,seat);
                var area=WorldPackets.TutorialEntryVanished(character,worldUid,player.VisibleValues);
                area[3]=254;
                Notify(_binding,NotificationType.ENUM_NOTIPACKET_USER_AREA,area);
                UpdateLocation(character.State.Village,character.State.Area,true,false);
                owner.PublishChannel((serverGroup,channelId),NotificationType.ENUM_NOTIPACKET_USER_STATE,
                    [1,(byte)worldUid,(byte)(worldUid>>8),3]);
                if (room.Started == null && previous.Length == 2)
                    StartWarCountdown(room);
                return 0;
            }
        }

        internal bool GmStartWarRoom()
        {
            lock(owner._worldGate)
            {
                if(_warRoom is not {State:0,Started:null} room) return false;
                StartWarCountdown(room);
                return true;
            }
        }

        private void StartWarCountdown(WarRoom room)
        {
            var now=owner.DungeonTime.GetUtcNow();
            room.Started=now.ToUnixTimeSeconds();
            foreach(var member in room.Seats.OfType<WarSeat>())
                Notify(member.Member,NotificationType.ENUM_NOTIPACKET_START_WARROOM,[]);
            room.State=1;
            room.Due=checked(now.ToUnixTimeMilliseconds()+room.Lease.Resources.WarRooms.ReadyMilliseconds);
            PublishWarState(room);
        }

        private void PublishWarState(WarRoom room)
        {
            using var notice=new PacketWriter();
            notice.U16(1);notice.U16(room.Slot.Index);notice.Byte(room.State);notice.U16(checked((ushort)room.Step));
            owner.PublishChannel((serverGroup,channelId),NotificationType.ENUM_NOTIPACKET_WARROOM_STATE,notice.ToArray());
        }

        internal void TickWar(long now)
        {
            lock(owner._worldGate)
            {
                if(_warRoom is not {Due:long due} room) return;
                if(room.DefeatDue is long failed && failed<=now && failed<=due)
                {
                    room.DefeatDue=null;room.Due=null;room.Closing=true;room.State=0;room.Step=0;
                    foreach(var seat in room.Seats.OfType<WarSeat>())
                    {
                        if(owner.DungeonStore.GameMasterLevel(seat.Player.Account) is not >0)
                            owner._warBans[(WarPort,room.Slot.Index,seat.Player.Account)]=now/1000;
                        Notify(seat.Member,NotificationType.ENUM_NOTIPACKET_WALKOUT,[0,4]);
                        seat.Member.Queue.TryWrite(new WarRoomExit(seat.Member.SelectionId,room.Slot.Index));
                    }
                    PublishWarState(room);
                    return;
                }
                if(due>now) return;
                if(room.State==1)
                {
                    room.State=2;PublishWarState(room);room.Step=1;
                    room.Due=now+11000;
                    return;
                }
                if(room.State is 2 or 4)
                {
                    var seats=room.Seats.OfType<WarSeat>().ToArray();
                    var field=room.Field;
                    var wave=field.Spawn(room.Step-1,room.Slot.Mode,seats.Length,room.NextUid);
                    var characters=seats.Select(s=>owner._inWorld[s.Member.SelectionId].Character.Character).ToArray();
                    var resources=room.Lease.Resources;
                    int fee=room.State==2 ? resources.WarRooms.EntryFee(room.Slot.Mode) : 0;
                    try { owner.DungeonStore.EnterWarBattle(resources,characters,fee,field.Fatigue); }
                    catch(Microsoft.Data.Sqlite.SqliteException e)
                    {
                        room.Due=now+1000;
                        owner.WarFailure(room.Slot.Dungeon,e.SqliteErrorCode);
                        return;
                    }
                    room.WaveTimedOut=false;room.PenaltySent=false;
                    room.State=3;room.Monsters=wave.Monsters;room.NextUid=wave.NextUid;
                    PublishWarState(room);
                    foreach(var seat in seats)
                    {
                        Notify(seat.Member,NotificationType.ENUM_NOTIPACKET_WARROOM_MONSTER_SPAWN,wave.Packet);
                        seat.Member.Queue.TryWrite(new NativeTradeInventoryReload(seat.Member.SelectionId));
                    }
                    room.Due=now+(field.BattleMilliseconds/1000)*1000L;
                }
                else if(room.State==3)
                {
                    CompleteWarWave(room,now,room.Monsters.Length!=0);
                }
                else if(room.State==5)
                {
                    ReviveWarSeats(room);
                    var kicked=room.Ranking!;
                    room.State=0;room.Due=null;room.Step=0;room.Started=null;
                    Array.Clear(room.ResultWeights);
                    foreach(int index in kicked)
                    {
                        var member=room.Seats[index]!;
                        member.Member.Queue.TryWrite(new WarRoomExit(member.Member.SelectionId,room.Slot.Index));
                    }
                    foreach(var seat in room.Seats.OfType<WarSeat>()) {seat.Points=0;seat.CoinsUsed=0;}
                    room.Ranking=null;PublishWarState(room);
                    if(room.Seats.OfType<WarSeat>().Count()-kicked.Length>2)
                    {
                        room.State=1;room.Started=now/1000;room.Due=now+room.Lease.Resources.WarRooms.ReadyMilliseconds;
                        PublishWarState(room);
                    }
                }
            }
        }

        private void CompleteWarWave(WarRoom room,long now,bool timeout)
        {
            room.WaveTimedOut=timeout;
            room.DefeatDue=null;
            if(room.Step<room.Field.Steps)
            {
                ReviveWarSeats(room);
                room.Monsters=[];room.State=4;PublishWarState(room);room.Step++;room.Due=now+10000;
                return;
            }
            var resources=room.Lease.Resources;
            int[] seats=Enumerable.Range(0,6).Where(i=>room.Seats[i]!=null).ToArray();
            var totals=seats.ToDictionary(i=>i,i=>Math.Max(0,room.Seats[i]!.Points-(timeout ? resources.WarRooms.Penalty : 0)));
            int unit=Enumerable.Range(0,4).Sum(i=>(int)(room.ResultWeights[i]*(double)room.Field.MonsterExperience((byte)i)));
            var channel=resources.Channels.Single(c=>c.Port==WarPort);
            var awards=seats.Select(i=>(owner._inWorld[room.Seats[i]!.Member.SelectionId].Character.Character,
                checked((int)((totals[i]*room.Field.FinishFactor+1f)*(double)unit)),totals[i])).ToArray();
            var result=owner.DungeonStore.CreditWarExperience(resources,channel,resources.Dungeons.Get(room.Slot.Dungeon),awards,true);
            room.Monsters=[];room.State=5;room.Due=now+24000;PublishWarState(room);
            using var ranks=new PacketWriter();ranks.Byte((byte)seats.Length);
            int minimum=totals.Values.Min();
            var kick=new List<int>();
            for(int n=0;n<seats.Length;n++)
            {
                int i=seats[n]; var member=room.Seats[i]!;
                member.Points=totals[i];if(member.Points==0) member.State=6;
            }
            if(timeout) PublishWarPenalty(room);
            foreach(int i in seats.OrderByDescending(i=>totals[i]).ThenByDescending(i=>i))
            {
                byte reason=(byte)(seats.Length>4 && totals[i]==minimum ? 10 : totals[i]<resources.WarRooms.KickPoint ? 9 : 0);
                if(reason!=0) kick.Add(i);
                ranks.Byte((byte)i); ranks.Byte(reason);
            }
            room.Ranking=kick.ToArray();
            for(int n=0;n<seats.Length;n++)
            {
                var member=room.Seats[seats[n]]!;
                Notify(member.Member,(NotificationType)92,result[n].Result!);
                Notify(member.Member,(NotificationType)96,ranks.ToArray());
                member.Member.Queue.TryWrite(new NativeTradeInventoryReload(member.Member.SelectionId));
            }
        }

        private static void PublishWarPenalty(WarRoom room)
        {
            using var penalty=new PacketWriter();
            penalty.Byte((byte)room.Seats.Count(s=>s!=null));
            for(int i=0;i<room.Seats.Length;i++)
                if(room.Seats[i] is { } seat) { penalty.Byte((byte)i);penalty.I32(seat.Points); }
            var packet=penalty.ToArray();
            foreach(var peer in room.Seats.OfType<WarSeat>())
                Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_WARROOM_PENALTY_WP,packet);
            room.PenaltySent=true;
        }
        private static void WarLife(WarRoom room,int index,bool alive,bool byCoin,ushort points,ushort killer)
        {
            room.Seats[index]!.Dead=!alive;
            using var w=new PacketWriter();
            w.Byte((byte)index);w.Byte(alive ? (byte)1 : (byte)0);w.Byte(byCoin ? (byte)1 : (byte)0);
            w.U16(points);w.U16(killer);
            var packet=w.ToArray();
            foreach(var peer in room.Seats.OfType<WarSeat>())
                Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_WARROOM_DIE_STATE,packet);
        }
        private static void ReviveWarSeats(WarRoom room)
        {
            room.DefeatDue=null;
            for(int i=0;i<room.Seats.Length;i++)
                if(room.Seats[i] is {Dead:true}) WarLife(room,i,true,false,0,0);
        }
        internal byte WarDeath(byte killer,long sequence)
        {
            lock(owner._worldGate)
            {
                if(_warRoom is not {State:3 or 4 or 5,Closing:false} room) return 19;
                int index=Array.FindIndex(room.Seats,s=>s?.Member.SelectionId==SelectionId);
                var seat=room.Seats[index]!;
                if(seat.Dead || sequence<=seat.LastLifeRequest) return 18;
                var attacker=killer==255 ? null : room.Seats[killer];
                ushort points=attacker==null || room.State==5 && !room.WaveTimedOut ? (ushort)0 : room.Field.PlayerKillPoints;
                seat.LastLifeRequest=sequence;
                WarLife(room,index,false,false,points,attacker?.Member.WorldUid ?? ushort.MaxValue);
                if(attacker!=null)
                {
                    attacker.Points=checked(attacker.Points+points);
                    foreach(var peer in room.Seats.OfType<WarSeat>())
                        peer.Member.Queue.TryWrite(new WarRoomReply(peer.Member.SelectionId,CommandType.ENUM_CMDPACKET_DIE_WARROOM_CHARACTER,[1,killer]));
                }
                // Only HandleTimerTimeBomb enables immediate revival for a new death during intermission.
                if(room.WaveTimedOut)
                {
                    ReviveWarSeats(room);
                    if(room.Step!=room.Field.Steps && !room.PenaltySent)
                    {
                        int penalty=room.Lease.Resources.WarRooms.Penalty;
                        foreach(var peer in room.Seats.OfType<WarSeat>())
                            peer.Points=Math.Max(0,peer.Points-penalty);
                        PublishWarPenalty(room);
                    }
                }
                else if(room.Seats.OfType<WarSeat>().All(s=>s.Dead))
                    room.DefeatDue=owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds()+10000;
                return 0;
            }
        }
        internal (byte Error,LoadedCharacter? Owner) ReviveWarMember(ushort uid,long sequence)
        {
            lock(owner._worldGate)
            {
                if(_warRoom is not {State:3 or 4,Closing:false} room) return (19,null);
                var payer=room.Seats.Single(s=>s?.Member.SelectionId==SelectionId)!;
                int index=Array.FindIndex(room.Seats,s=>s?.Member.WorldUid==uid);
                var resources=room.Lease.Resources;
                int limit=resources.Dungeons.Get(room.Slot.Dungeon).CoinLimit;
                byte error=index<0 ? (byte)21 : !room.Seats[index]!.Dead || sequence<=payer.LastLifeRequest ? (byte)18 :
                    payer.CoinsUsed>=limit ? (byte)22 : (byte)0;
                var role=owner._inWorld[SelectionId].Character.Character;
                var paid=owner.DungeonStore.ReviveSoloCharacter(role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive,false,error);
                if(paid.Error!=0) return (paid.Error,null);
                payer.CoinsUsed++;payer.LastLifeRequest=sequence;room.DefeatDue=null;
                WarLife(room,index,true,true,0,0);
                return (0,paid.Owner);
            }
        }

        private int WarPoints(WarRoom room,WarSeat? seat,WarFieldMonster monster,int health)
        {
            if(seat==null || room.Lease.Resources.WarRooms.HitPoints(monster.Health,health,monster.Group) is not int amount) return 0;
            var target=owner._inWorld[seat.Member.SelectionId];
            var catalog=NativeItemCatalog.For(room.Lease.Resources.Archive);
            var gear=target.Character.State.Items.Where(i=>i.Location=="equipment" && i.Slot is >=11 and <=22)
                .Select(i=>catalog.Get(i.ItemId).WarPointBonus).ToArray();
            amount=checked(amount+gear.Where(b=>!b.Percent).Sum(b=>b.Value));
            return checked(amount+(int)(amount*(double)gear.Where(b=>b.Percent).Sum(b=>b.Value)/100+0.5));
        }

        internal bool KillWarMonster(ushort monsterId,ushort uid)
        {
            lock(owner._worldGate)
            {
                if(_warRoom is not {State:3} room || room.Monsters.FirstOrDefault(m=>m.Uid==monsterId) is not { } monster) return false;
                var seats=room.Seats.OfType<WarSeat>().ToArray();
                var target=seats.FirstOrDefault(s=>s.Member.WorldUid==uid);
                if(target==null && uid!=ushort.MaxValue) return false;
                var resources=room.Lease.Resources;var dungeon=resources.Dungeons.Get(room.Slot.Dungeon);
                var recipient=target==null ? null : owner._inWorld[target.Member.SelectionId].Character;
                var drops=NativeTutorialMonsterDropGenerator.For(resources.Archive).WarDrops(dungeon,monster,recipient);
                var prepared=room.Ground.Prepare(drops,uid,true);
                var items=MonsterDropPackets.DropList(prepared,NativeItemCatalog.For(resources.Archive));
                int points=WarPoints(room,target,monster,0);
                int basis=(int)(room.Field.MonsterExperience(monster.Group)*monster.KillScale);
                var awards=seats.Select(s=>(owner._inWorld[s.Member.SelectionId].Character.Character,basis,s.Points)).ToArray();
                var channel=resources.Channels.Single(c=>c.Port==WarPort);
                var credits=owner.DungeonStore.CreditWarExperience(resources,channel,dungeon,awards,false);
                if(!room.Ground.CommitPrepared(prepared)) throw new InvalidOperationException("战场掉落标识冲突。");
                long now=owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds();
                foreach(var drop in prepared) room.DroppedAt[drop.UniqueId]=now/1000;
                room.Monsters=room.Monsters.Where(m=>m!=monster).ToArray();
                room.ResultWeights[monster.Group]+=monster.ResultScale;
                if(target!=null) target.Points=checked(target.Points+Math.Max(0,points));
                using var w=new PacketWriter();w.U16(monsterId);w.Bytes(items);w.Byte(1);w.U16(uid);w.U16(unchecked((ushort)points));
                var packet=w.ToArray();foreach(var seat in seats) Notify(seat.Member,NotificationType.ENUM_NOTIPACKET_DIE_MONSTER,packet);
                for(int i=0;i<seats.Length;i++)
                    if(credits[i].InventoryChanged) seats[i].Member.Queue.TryWrite(new NativeTradeInventoryReload(seats[i].Member.SelectionId));
                if(room.Monsters.Length==0) room.Due=now;
                return true;
            }
        }

        internal byte PickupWarDrop(ushort id)
        {
            lock(owner._worldGate)
            {
                if(_binding==null || _warRoom is not {Closing:false} room || !room.Ground.TryGet(id,out var drop) || drop==null) return 21;
                if(owner.DungeonTime.GetUtcNow().ToUnixTimeSeconds()-room.DroppedAt[id]<=9 &&
                    drop.MonsterType!=ushort.MaxValue && drop.MonsterType!=worldUid) return 28;
                var resources=room.Lease.Resources;
                var role=owner._inWorld[_binding.SelectionId].Character.Character;
                var template=resources.Templates[role.Job];
                using var w=new PacketWriter();w.U16(id);w.U16(worldUid);
                if(drop.Item.ItemId==0)
                {
                    var pickup=owner.DungeonStore.PickupMonsterGold(role.AccountId,role.Id,template,resources.Archive,drop.Item.Count);
                    if(pickup.Error!=0) return pickup.Error;
                    w.I32(pickup.Gained);
                }
                else if(drop.Item.Stackable)
                {
                    var pickup=owner.DungeonStore.PickupMonsterStackable(role.AccountId,role.Id,template,resources.Archive,drop.Item);
                    if(pickup.Error!=0) return pickup.Error;
                    w.U16(unchecked((ushort)pickup.DestinationSlot));
                }
                else
                {
                    var pickup=owner.DungeonStore.PickupMonsterEquipment(role.AccountId,role.Id,template,resources.Archive,drop.Item);
                    if(pickup.Error!=0) return pickup.Error;
                    w.U16(unchecked((ushort)pickup.DestinationSlot));
                }
                room.Ground.RemoveAfterCommit(id,drop);room.DroppedAt.Remove(id);
                foreach(var seat in room.Seats.OfType<WarSeat>()) Notify(seat.Member,NotificationType.ENUM_NOTIPACKET_WARROOM_GET_ITEM,w.ToArray());
                _binding.Queue.TryWrite(new NativeTradeInventoryReload(_binding.SelectionId));return 0;
            }
        }

        private void PublishWarSeat(WarRoom room, int seat)
        {
            using var w=new PacketWriter();
            w.U16(room.Slot.Index); w.Byte(1); w.Byte((byte)seat);
            w.Byte(room.Seats[seat]?.State ?? byte.MaxValue); w.U16(room.Seats[seat]?.Member.WorldUid ?? ushort.MaxValue);
            owner.PublishChannel((serverGroup,channelId),NotificationType.ENUM_NOTIPACKET_WARROOM_SEAT_STATE,w.ToArray());
        }

        internal void SetWarSeat(byte seat, byte state)
        {
            lock(owner._worldGate)
            {
                if (_warRoom == null || seat >= _warRoom.Seats.Length || _warRoom.Seats[seat] is not { } member ||
                    member.Member.SelectionId != _binding?.SelectionId) return;
                if (state == 255) LeaveWarRoom();
                else if (state <= 2) { member.State=state; PublishWarSeat(_warRoom,seat); }
            }
        }

        internal void ReportWarHit(int monsterId,int hp,ushort uid)
        {
            lock(owner._worldGate)
            {
                if(_warRoom is not { State:3 } room) return;
                var target=room.Seats.FirstOrDefault(s=>s?.Member.WorldUid==uid);
                var monster=room.Monsters.FirstOrDefault(m=>m.Uid==monsterId);
                if(target==null && uid!=ushort.MaxValue) return;
                int points=0;
                if(target!=null && monster!=null && room.Lease.Resources.WarRooms.HitPoints(monster.Health,hp,monster.Group) is int basePoints)
                {
                    points=WarPoints(room,target,monster,hp);
                    target.Points=checked(target.Points+Math.Max(0,points));
                    monster.Health=hp;
                }
                using var w=new PacketWriter();w.I32(monsterId);w.U16(uid);w.I32(hp);w.U16(unchecked((ushort)points));
                byte[] body=w.ToArray();
                foreach(var member in room.Seats.OfType<WarSeat>())
                    Notify(member.Member,NotificationType.ENUM_NOTIPACKET_WARROOM_WP_PER_MONSTER,body);
            }
        }

        internal void LeaveWarRoom()
        {
            lock(owner._worldGate)
            {
                if (_warRoom is not { } room || _binding == null) return;
                int seat=Array.FindIndex(room.Seats,s=>s?.Member.SelectionId==_binding.SelectionId);
                if (seat < 0) throw new InvalidOperationException("战场席位与角色不一致。");
                _warRoom=null;
                room.Seats[seat]=null;
                if(room.Ranking!=null) room.Ranking=room.Ranking.Where(i=>i!=seat).ToArray();
                UpdateLocation(_binding.Village,_binding.Area,false,false);
                owner.PublishChannel((serverGroup,channelId),NotificationType.ENUM_NOTIPACKET_USER_STATE,
                    [1,(byte)worldUid,(byte)(worldUid>>8),0]);
                PublishWarSeat(room,seat);
                if (room.Seats.All(s=>s==null))
                {
                    owner._warRooms.Remove((WarPort,room.Slot.Index));
                    room.Lease.Dispose();
                }
            }
        }
    }
}
