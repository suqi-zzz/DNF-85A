using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed partial class NativeWorldSessions
{
    internal Func<NativePvfArchive,NativeTutorialMonsterDropGenerator> QuickPartyDrops { get; init; } = NativeTutorialMonsterDropGenerator.For;
    private sealed record QuickPartyGroup(WorldView[] Members, Recruitment? Original);
    private sealed class QuickPartyPool(ushort dungeon, byte difficulty, NativePvfRuntime.Lease lease)
    {
        internal readonly ushort Dungeon = dungeon;
        internal readonly byte Difficulty = difficulty;
        internal readonly NativePvfRuntime.Lease Lease = lease;
        internal readonly List<QuickPartyGroup> Groups = [];
        internal IEnumerable<WorldView> Members => Groups.SelectMany(g => g.Members);
        internal long? Due;
    }

    private readonly Dictionary<Guid,QuickPartyPool> _quickMembership = [];

    private void EndQuickPool(QuickPartyPool pool, bool notify)
    {
        foreach (var member in pool.Members)
        {
            _quickMembership.Remove(member.Member.SelectionId);
            if (notify) Notify(member.Member, NotificationType.ENUM_NOTIPACKET_CANCEL_QUICK_PARTY, []);
        }
        pool.Lease.Dispose();
    }

    private void CancelQuickPool(Guid member)
    {
        if (_quickMembership.TryGetValue(member, out var pool)) EndQuickPool(pool, true);
    }

    internal sealed partial class Selection
    {
        internal bool QuickPartyPending
        {
            get { lock (owner._worldGate) return _binding != null && owner._quickMembership.ContainsKey(_binding.SelectionId); }
        }
        internal long? QuickPartyDue
        {
            get { lock (owner._worldGate) return _binding == null ? null : owner._quickMembership.GetValueOrDefault(_binding.SelectionId)?.Due; }
        }
        internal byte CancelQuickParty()
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._quickMembership.TryGetValue(_binding.SelectionId,out var pool)) return 1;
                owner.EndQuickPool(pool,true);
                return 0;
            }
        }
        internal byte RegisterQuickParty(ushort dungeon,byte difficulty,NativePvfRuntime.Lease lease)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !_binding.InDungeon || !owner._inWorld.TryGetValue(_binding.SelectionId,out var me)) return 1;
                var original = CurrentParty;
                if (original?.Dungeon?.Run != null || original != null && original.Leader.Member.SelectionId != _binding.SelectionId) return 19;
                var members = original == null ? new[] { me } : original.Members.Select(p=>owner._inWorld[p.Member.SelectionId]).ToArray();
                if (members.Length > 3 || members.Any(m=>owner._quickMembership.ContainsKey(m.Member.SelectionId))) return 18;
                var resources=lease.Resources;
                if (difficulty>3 || !resources.Dungeons.Index.ContainsKey(dungeon)) return 1;
                var definition=resources.Dungeons.Get(dungeon);
                if (resources.QuickParties.Minimum(definition,difficulty)==0 ||
                    resources.GlobalTutorials.IsDungeon(dungeon) || resources.Templates.Keys.Any(job=>NativeTutorial.DungeonIdFor(job)==dungeon)) return 1;
                foreach (var peer in members)
                {
                    var role=peer.Character.Character;
                    var current=owner.DungeonStore.LoadCharacter(role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
                    if (!LocalStore.HasLeftIntroduction(current.State)) return 19;
                    byte error=NativeSoloDungeon.CheckEntry(resources.Archive,current,definition,difficulty,
                        members:definition.MaximumPartyMembers);
                    if (error!=0) return error;
                }
                int capacity=Math.Min(4,definition.MaximumPartyMembers);
                if (members.Length>capacity) return 1;
                var pool=owner._quickMembership.Values.Distinct().Where(p=>p.Dungeon==dungeon && p.Difficulty==difficulty &&
                    p.Lease.Resources==resources && p.Groups[0].Members[0].Member.ChannelId==channelId &&
                    p.Groups[0].Members[0].Member.ServerGroup==serverGroup && p.Members.Count()+members.Length<=capacity)
                    .MaxBy(p=>p.Members.Count()) ?? new QuickPartyPool(dungeon,difficulty,lease.Retain());
                pool.Groups.Add(new(members,original));
                foreach (var peer in members) owner._quickMembership.Add(peer.Member.SelectionId,pool);
                int count=pool.Members.Count();
                if (count==capacity && count>1) return StartQuickPool(pool);
                using var w=new PacketWriter();w.Byte((byte)count);w.U16(pool.Groups[0].Members[0].Member.WorldUid);
                w.Byte((byte)(pool.Groups.Count>1 ? 1 : 0));
                byte[] update=w.ToArray();
                foreach(var peer in pool.Members) Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_UPDATE_QUICK_PARTY,update);
                if (count>1) pool.Due=owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds()+20000;
                return 0;
            }
        }
        internal byte StartQuickParty(bool timer=false)
        {
            lock(owner._worldGate)
            {
                if (_binding==null || !owner._quickMembership.TryGetValue(_binding.SelectionId,out var pool)) return 1;
                if (timer && (pool.Due==null || pool.Due>owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds())) return 1;
                pool.Due=null;
                if(pool.Members.Count()==1) return 245;
                if(pool.Groups.Count==1) { owner.EndQuickPool(pool,true);return 1; }
                var resources=pool.Lease.Resources;
                if(pool.Members.Count()<resources.QuickParties.Minimum(resources.Dungeons.Get(pool.Dungeon),pool.Difficulty)) return 1;
                return StartQuickPool(pool);
            }
        }
        private byte StartQuickPool(QuickPartyPool pool)
        {
            var members=pool.Members.ToArray();
            if (owner._recruitments.Count >= ushort.MaxValue) { owner.EndQuickPool(pool,true);return 4; }
            while(owner._nextPartyId==ushort.MaxValue || owner._recruitments.ContainsKey(owner._nextPartyId))
                owner._nextPartyId=unchecked((ushort)(owner._nextPartyId+1));
            var joined=new Recruitment(owner._nextPartyId++,members[0],new(1,[],4,pool.Dungeon,pool.Difficulty)) { QuickMatched = true };
            for(int seat=1;seat<members.Length;seat++) joined.Seats[seat]=members[seat];
            var dungeon=new PartyDungeon(pool.Lease.Retain(),members.Select(m=>m.Member.SelectionId));
            bool attached=false;
            try
            {
                var result=PreparePartyEntry(joined,dungeon,pool.Dungeon,pool.Difficulty,
                    scene=>new TutorialRun(scene,(ushort)Random.Shared.Next(1000,50000),owner.DungeonTime,
                        monsterDrops:owner.QuickPartyDrops(pool.Lease.Resources.Archive)),()=>
                    {
                        foreach(var group in pool.Groups)
                        {
                            if(group.Original is not { } old) continue;
                            owner.BroadcastRecruitment(old,3);
                            owner._recruitments.Remove(old.Id);
                            old.Dungeon?.Lease.Dispose(); old.Dungeon=null;
                        }
                        joined.Dungeon=dungeon;
                        owner._recruitments.Add(joined.Id,joined);
                        foreach(var peer in members) owner._partyBySelection[peer.Member.SelectionId]=joined;
                        attached=true;
                        owner.SendPartyRealtime(joined);owner.SendPartyEndpoints(joined);owner.BroadcastRecruitment(joined,0);
                        SendParty(joined,NotificationType.ENUM_NOTIPACKET_MADE_QUICK_PARTY,[1]);
                        foreach(var peer in members) Post(peer.Member,dungeon,PartyDungeonPhase.QuickMatch,[]);
                    });
                return result.Error;
            }
            finally
            {
                if (!attached) dungeon.Lease.Dispose();
                owner.EndQuickPool(pool,!attached);
            }
        }
    }
}
