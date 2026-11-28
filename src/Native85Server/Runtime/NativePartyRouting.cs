using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed partial class NativeWorldSessions
{
    private sealed class RoutingVote(NativeGroundDrop drop,long due)
    {
        internal NativeGroundDrop Drop { get; } = drop;
        internal long Due { get; set; } = due;
        internal Dictionary<Guid,byte> Choices { get; } = [];
        internal Guid? Winner { get; set; }
    }

    private static void FinishRouting(Recruitment party, PartyDungeon dungeon, RoutingVote vote, byte reason,
        int seat = -1, byte category = 0, short slot = -1)
    {
        dungeon.Vote = null;
        using var w = new PacketWriter();
        w.Byte(seat < 0 ? (byte)0 : (byte)1); w.Byte(seat < 0 ? reason : (byte)seat); w.I32(vote.Drop.UniqueId);
        if (seat >= 0) { w.Byte(category); w.U16((ushort)slot); }
        byte[] body = w.ToArray();
        foreach (var peer in dungeon.Present(party)) Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_ROUTING_RESULT,body);
    }

    private void ResolveRouting(Recruitment party, PartyDungeon dungeon, RoutingVote vote)
    {
        var drop = vote.Drop;
        if (dungeon.Run == null || !dungeon.Run.TryGetGroundItem(drop.UniqueId,out var present) || !ReferenceEquals(drop,present))
        { FinishRouting(party,dungeon,vote,0); return; }
        var resources = dungeon.Lease.Resources;
        var definition = NativeItemCatalog.For(resources.Archive).Get(drop.Item.ItemId);
        var willing = dungeon.Present(party).Where(p => vote.Choices.TryGetValue(p.Member.SelectionId,out var choice) && choice==0).ToArray();
        if (willing.Length == 0) { FinishRouting(party,dungeon,vote,0); return; }
        int Priority(WorldView p)
        {
            var role = p.Character.Character;
            int growth = role.GrowType switch { >=1 and <=4 => role.GrowType, >=17 and <=20 => role.GrowType-16, _ => 0 };
            if (definition.PriorityJobs.Contains((role.Job,growth))) return 2;
            return definition.UsableJobs.Contains(role.Job) || definition.UsableJobs.Contains(NativeJobIds.AllTag) ? 1 : 0;
        }
        var winner = willing.FirstOrDefault(p => p.Member.SelectionId==vote.Winner);
        if (winner == null)
        {
            int priority = willing.Max(Priority);
            var eligible = willing.Where(p => Priority(p)==priority).ToArray();
            winner = eligible.Length==1 ? eligible[0] : eligible.MaxBy(_=>NativeLibcRandom.Shared.GetRandInt(100))!;
            vote.Winner=winner.Member.SelectionId;
        }
        MonsterStackablePickupResult acquired;
        try { acquired = DungeonStore.PickupPlayerItem(winner.Character.Character,resources,drop.Item); }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            vote.Due=DungeonTime.GetUtcNow().ToUnixTimeMilliseconds()+1000;
            log?.Invoke($"ROUTING retry visit={dungeon.Visit} uid={drop.UniqueId} reason={ex.Message}");
            return;
        }
        if (acquired.Error != 0) { FinishRouting(party,dungeon,vote,1); return; }
        if (!dungeon.Run.RemoveGroundItemAfterCommit(drop.UniqueId,drop))
            throw new InvalidOperationException("Committed routing item lost its room UID.");
        winner.Member.Queue.TryWrite(new PartyInventoryReload(winner.Member.SelectionId,dungeon.Visit));
        Notify(winner.Member,NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST, acquired.NotificationCategory==7
            ? WorldPackets.CreatureFeedList(acquired.Loaded.State,acquired.DestinationSlot)
            : InventoryPackets.UpdatedSlot(acquired.Loaded.State,new(0,acquired.DestinationSlot,0)));
        int seat = Array.FindIndex(party.Seats,p=>p?.Member.SelectionId==winner.Member.SelectionId);
        FinishRouting(party,dungeon,vote,0,seat,acquired.NotificationCategory,acquired.DestinationSlot);
    }

    internal sealed partial class Selection
    {
        internal long? RoutingDeadline(Guid visit)
        {
            lock (owner._worldGate) return CurrentParty?.Dungeon is {} d && d.Visit==visit ? d.Vote?.Due : null;
        }

        internal byte SubmitRoute(Guid visit, byte? choice, long sequence)
        {
            lock (owner._worldGate)
            {
                var party = CurrentParty;
                if (party?.Dungeon is not {} dungeon || dungeon.Visit != visit || dungeon.Vote is not {} vote ||
                    _binding==null || !dungeon.Members.Contains(_binding.SelectionId)) return 19;
                if (owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds() >= vote.Due)
                {
                    owner.ResolveRouting(party,dungeon,vote);
                    return choice.HasValue ? (byte)19 : (byte)0;
                }
                if (!choice.HasValue) return 0;
                if (choice>1 || sequence <= _lastRouteChoice || !vote.Choices.TryAdd(_binding.SelectionId,choice.Value)) return 19;
                _lastRouteChoice=sequence;
                if (dungeon.Members.All(vote.Choices.ContainsKey)) owner.ResolveRouting(party,dungeon,vote);
                return 0;
            }
        }

        private long? _lastRouteChoice;
    }
}
