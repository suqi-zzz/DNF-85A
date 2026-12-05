using Native85Server.Protocol;
using Native85Server.Data;

namespace Native85Server.Runtime;

internal sealed record MachineOffer(byte[] Title,int Fee,ushort X,ushort Y)
{
    internal static MachineOffer Read(byte[] body)
    {
        var r = new PacketReader(body);
        var offer = new MachineOffer(r.Dstr(255),r.I32(),r.U16(),r.U16()); r.EndWithCipherTail(); return offer;
    }
    internal void Write(PacketWriter w,ushort uid,byte village,byte area)
    {
        w.U16(uid); w.Dstr(Title); w.Byte(village); w.Byte(area); w.U16(X); w.U16(Y); w.I32(Fee);
    }
}

internal sealed partial class NativeWorldSessions
{
    private sealed record MachineStore(Binding Owner,MachineOffer Offer);
    private readonly Dictionary<Guid,MachineStore> _machines = [];

    private void MachineNotice(Binding owner,NotificationType type,byte[] body,Guid? except=null)
    {
        foreach (var peer in _inWorld.Values.Select(v=>v.Member))
            if (peer.SelectionId!=except && !peer.InDungeon && peer.ServerGroup==owner.ServerGroup && peer.ChannelId==owner.ChannelId &&
                peer.Village==owner.Village && peer.Area==owner.Area) Notify(peer,type,body);
    }
    private bool CloseMachine(Guid selection,Guid? except=null)
    {
        if (!_machines.Remove(selection,out var machine)) return false;
        using var w = new PacketWriter(); w.U16(machine.Owner.WorldUid);
        MachineNotice(machine.Owner,NotificationType.ENUM_NOTIPACKET_CLOSE_DISJOINT_STORE,w.ToArray(),except);
        return true;
    }
    internal sealed partial class Selection
    {
        internal bool HasDisjointStore
        {
            get { lock (owner._worldGate) return _binding != null && owner._machines.ContainsKey(_binding.SelectionId); }
        }

        internal byte OpenMachine(MachineOffer offer,LoadedCharacter role,NativePvfResources resources)
        {
            lock(owner._worldGate)
            {
                if (_binding is not { InDungeon:false } b || role.State.ExpertJobType!=3 || CurrentParty!=null ||
                    owner._machines.ContainsKey(b.SelectionId)) return 19;
                if (offer.Fee<0 || offer.Fee>resources.Machines.MaximumFee) return 10;
                if (owner._preparingStores.ContainsKey(b.SelectionId) || owner._storeVisitors.ContainsKey(b.SelectionId) ||
                    owner._trades.ContainsKey(b.SelectionId) || b.Village==7) return 190;
                if (!resources.TownTravel.TryGetArea(b.Village,b.Area,out var area)) return 190;
                var map=area.ServerMap;
                if (!map.VirtualAreas.Any(a=>a.Rectangle.X<=offer.X && (long)a.Rectangle.X+a.Rectangle.Width>=offer.X &&
                    a.Rectangle.Y<=offer.Y && (long)a.Rectangle.Y+a.Rectangle.Height>=offer.Y)) return 190;
                if (!resources.Towns.Towns[b.Village].Areas[b.Area].PrivateStoreEnabled) return 62;
                if (map.NpcPositions.Any(n=>Math.Abs((long)n.X-offer.X)<80 && Math.Abs((long)n.Y-offer.Y)<150)) return 82;
                if (role.State.DisjointEndurance<=0) return 22;
                if (owner._machines.Values.Any(m=>m.Owner.ServerGroup==serverGroup && m.Owner.ChannelId==channelId &&
                    m.Owner.Village==b.Village && m.Owner.Area==b.Area && m.Offer.X==offer.X && m.Offer.Y==offer.Y)) return 20;
                owner._machines.Add(b.SelectionId,new(b,offer));
                using var w=new PacketWriter(); offer.Write(w,worldUid,(byte)b.Village,(byte)b.Area);
                owner.MachineNotice(b,NotificationType.ENUM_NOTIPACKET_CREATE_DISJOINT_STORE,w.ToArray());
                return 0;
            }
        }
        private MachineStore? FindMachine(ushort uid) => _binding is { InDungeon:false } b ?
            owner._machines.Values.FirstOrDefault(m=>m.Owner.WorldUid==uid && m.Owner.ServerGroup==serverGroup &&
                m.Owner.ChannelId==channelId && m.Owner.Village==b.Village && m.Owner.Area==b.Area) : null;
        internal byte[] InspectMachine(ushort uid,NativePvfResources resources)
        {
            lock(owner._worldGate)
            {
                if (FindMachine(uid) is not { } m) return [0,19];
                var merchant=owner._inWorld[m.Owner.SelectionId].Character.Character;
                var state=owner.DungeonStore.LoadCharacter(merchant.AccountId,merchant.Id,resources.Templates[merchant.Job],resources.Archive).State;
                using var w=new PacketWriter(); w.Byte(1); w.Byte((byte)(state.DisjointGrade+1)); w.I32(m.Offer.Fee); w.I32(state.DisjointEndurance);
                return w.ToArray();
            }
        }
        internal MachineServiceResult RequestMachine(ushort uid,NativeDisassemblyRequest item,NativePvfResources resources)
        {
            lock(owner._worldGate)
            {
                if (_binding==null || FindMachine(uid) is not { } m) return new(19);
                var result=owner.DungeonStore.UseDisjointMachine(owner._inWorld[_binding.SelectionId].Character.Character,
                    owner._inWorld[m.Owner.SelectionId].Character.Character,item,m.Offer.Fee,resources);
                if (result.Error is 10 or 189)
                {
                    if (uid!=worldUid) Notify(m.Owner,NotificationType.ENUM_NOTIPACKET_REQUEST_DISJOINT_ITEM,[0,result.Error]);
                    if (result.Error==10) owner.CloseMachine(m.Owner.SelectionId,_binding.SelectionId);
                    return result;
                }
                if (result.Merchant != null && uid!=worldUid)
                {
                    if(NativeExpertProgressNotice.Create(m.Owner.SelectionId,result.Merchant,result.Progress,resources) is { } progress)
                        m.Owner.Queue.TryWrite(progress);
                    using var w=new PacketWriter(); w.Byte(1); w.I32(result.Merchant.State.Money); w.I32(result.Merchant.State.DisjointEndurance);
                    Notify(m.Owner,NotificationType.ENUM_NOTIPACKET_REQUEST_DISJOINT_ITEM,w.ToArray());
                    m.Owner.Queue.TryWrite(new NativeTradeInventoryReload(m.Owner.SelectionId));
                }
                if (result.Merchant?.State.DisjointEndurance==0) owner.CloseMachine(m.Owner.SelectionId);
                return result;
            }
        }
        internal bool CloseMachine()
        {
            lock(owner._worldGate) return _binding!=null && owner.CloseMachine(_binding.SelectionId);
        }
    }
}
