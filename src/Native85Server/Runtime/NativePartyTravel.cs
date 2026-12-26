using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record PartyTravelArrival(Guid Selection) : NativeDungeonPublication;

internal sealed partial class NativeWorldSessions
{
    private sealed record PartyTravel(TownAreaRequest Destination,bool Gm)
    {
        internal Guid[] Members {get;init;}=[];
        internal HashSet<Guid> Accepted {get;}=[];
    }

    private static void TravelStatus(Recruitment party,byte phase,byte error=0,Guid? refusing=null)
    {
        var travel=party.Travel!;
        using var w=new PacketWriter();
        w.Byte(travel.Destination.Village); w.Byte(phase);
        foreach(var seat in party.Seats)
        {
            w.U16(seat?.Member.WorldUid ?? ushort.MaxValue);
            w.Byte(seat==null || refusing==seat.Member.SelectionId ? (byte)0 :
                travel.Accepted.Contains(seat.Member.SelectionId) ? (byte)1 : (byte)2);
        }
        w.Byte(error);
        SendParty(party,NotificationType.ENUM_NOTIPACKET_PARTY_TELEPORT_STATUS,w.ToArray());
    }

    private void CancelPartyTravel(Recruitment party)
    {
        TravelStatus(party,3);
        party.Travel=null;
    }

    private void TravelEffect(IEnumerable<WorldView> members,byte stage)
    {
        foreach(var occupants in members.GroupBy(v=>(v.Member.ServerGroup,v.Member.ChannelId,v.Member.Village,v.Member.Area)))
        {
            using var w=new PacketWriter();
            w.Byte(stage); w.Byte(checked((byte)occupants.Count()));
            foreach(var occupant in occupants) w.U16(occupant.Member.WorldUid);
            var body=w.ToArray();
            foreach(var peer in _inWorld.Values.Select(v=>v.Member))
                if(!peer.InDungeon && (peer.ServerGroup,peer.ChannelId,peer.Village,peer.Area)==occupants.Key)
                    Notify(peer,NotificationType.ENUM_NOTIPACKET_SHOW_EFFECT,body);
        }
    }

    private byte CanTravel(IReadOnlyList<WorldView> players)
    {
        foreach(var player in players)
        {
            var id=player.Member.SelectionId;
            if(player.Member.InDungeon || player.Member.IsPvp) return 19;
            if(_trades.ContainsKey(id)) return 218;
            if(_preparingStores.ContainsKey(id) || _storeVisitors.ContainsKey(id)) return 60;
            if(_machines.ContainsKey(id)) return 191;
        }
        return 0;
    }

    private void CompletePartyTravel(Recruitment party,NativePvfResources settings,long now)
    {
        var travel=party.Travel!;
        var players=party.Members.Select(v=>_inWorld[v.Member.SelectionId]).ToList();
        if(!travel.Members.ToHashSet().SetEquals(players.Select(v=>v.Member.SelectionId))) { CancelPartyTravel(party); return; }
        byte error=CanTravel(players);
        if(error!=0) { TravelStatus(party,2,error); party.Travel=null; return; }
        bool ready=players.All(v=>travel.Accepted.Contains(v.Member.SelectionId));
        if(!ready) { TravelStatus(party,0); return; }
        var place=travel.Destination;
        var moved=DungeonStore.PartyTeleport(players.Select(v=>v.Character.Character).ToArray(),
            party.Leader.Member.CharacterId,place,settings,true,travel.Gm,now);
        if(moved.Error!=0) { TravelStatus(party,2,moved.Error); party.Travel=null; return; }
        TravelStatus(party,1);
        PublishTravelArrival(players,place);
        party.Travel=null;
    }

    private void PublishTravelArrival(IReadOnlyList<WorldView> players,TownAreaRequest place)
    {
        TravelEffect(players,1);
        foreach(var player in players)
            player.Member.Queue.TryWrite(new PartyTravelArrival(player.Member.SelectionId));
        // Include the arriving party even before their individual event loops publish the new location.
        var origin=players[0].Member;
        using var effect=new PacketWriter(); effect.Byte(2); effect.Byte((byte)players.Count);
        foreach(var v in players) effect.U16(v.Member.WorldUid);
        var arrival=effect.ToArray();
        foreach(var peer in _inWorld.Values.Select(v=>v.Member))
            if(players.Any(v=>v.Member.SelectionId==peer.SelectionId) || (!peer.InDungeon && peer.ServerGroup==origin.ServerGroup &&
                peer.ChannelId==origin.ChannelId && peer.Village==place.Village && peer.Area==place.Area))
                Notify(peer,NotificationType.ENUM_NOTIPACKET_SHOW_EFFECT,arrival);
    }

    internal sealed partial class Selection
    {
        internal byte[] BeginTravel(TownAreaRequest target,NativePvfResources settings,bool gm,long now)
        {
            lock(owner._worldGate)
            {
                int remaining=0;
                byte error=19;
                if (_binding!=null && CurrentParty==null)
                {
                    var solo=owner._inWorld[_binding.SelectionId];
                    error=owner.CanTravel([solo]);
                    if(error==0)
                    {
                        var moved=owner.DungeonStore.PartyTeleport([solo.Character.Character],_binding.CharacterId,target,settings,true,gm,now);
                        error=moved.Error; remaining=moved.Remaining;
                        if(error==0)
                        {
                            owner.TravelEffect([solo],3);
                            owner.PublishTravelArrival([solo],target);
                            return [1];
                        }
                    }
                }
                else if (_binding!=null && CurrentParty is { Dungeon:null } party)
                {
                    var players=party.Members.Select(v=>owner._inWorld[v.Member.SelectionId]).ToList();
                    remaining=checked((int)Math.Max(0,players.Single(v=>v.Member.SelectionId==_binding.SelectionId).Character.State.PartyTeleportUntil-now));
                    error=party.Leader.Member.SelectionId!=_binding.SelectionId ? (byte)23 : owner.CanTravel(players);
                    if(error==0)
                    {
                        var check=owner.DungeonStore.PartyTeleport(players.Select(v=>v.Character.Character).ToArray(),
                            _binding.CharacterId,target,settings,false,gm,now);
                        error=check.Error; remaining=check.Remaining;
                        if(error==0)
                        {
                            var travel=new PartyTravel(target,gm) {Members=players.Select(v=>v.Member.SelectionId).ToArray()};
                            party.Travel=travel; travel.Accepted.Add(_binding.SelectionId);
                            owner.TravelEffect(players,3);
                            owner.CompletePartyTravel(party,settings,now);
                            return [1];
                        }
                    }
                }
                using var w=new PacketWriter(); w.Byte(0); w.Byte(error); w.Byte(target.Village); w.I32(remaining);
                return w.ToArray();
            }
        }

        internal byte[] ConfirmTravel(byte answer,NativePvfResources settings,long now)
        {
            lock(owner._worldGate)
            {
                if(_binding is not {InDungeon:false,IsPvp:false} || CurrentParty?.Travel==null) return [0,19];
                var party=CurrentParty;
                if(answer==1) { party.Travel.Accepted.Add(_binding.SelectionId); owner.CompletePartyTravel(party,settings,now); }
                else { TravelStatus(party,answer==0 ? (byte)2 : (byte)3,0,answer==0 ? _binding.SelectionId : null); party.Travel=null; }
                return [1];
            }
        }
    }
}
