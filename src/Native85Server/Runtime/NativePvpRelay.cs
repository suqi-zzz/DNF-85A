using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed partial class NativeMatchingQueue
{
    internal void RequestRelayFight(Guid selection)
    {
        lock (_gate)
        {
            if (!_matched.TryGetValue(selection, out var match) || match.Room == null || match.RankRequested
                || !match.Confirmed.ContainsKey(selection)) return;
            int seat = Array.FindIndex(match.Members, m => m?.Selection == selection);
            if (!match.FightRequests.Add(selection)) match.FightRequests.Remove(selection);
            RelayNotice(match, NotificationType.ENUM_NOTIPACKET_PVP_REQUEST_FIGHT, [(byte)seat]);
        }
    }

    private static void RelayNotice(Match match, NotificationType type, byte[] body)
    {
        foreach (int seat in OccupiedSeats(match))
            match.Occupant(seat).SendRoomPacket?.Invoke(match.Token, new(0,(ushort)type,body));
    }

    private void ScheduleRelayTurn(Match match, bool opening)
    {
        if (match.RelayTimer != null || match.RankRequested) return;
        ITimer? timer = null;
        timer = (clock ?? TimeProvider.System).CreateTimer(_ =>
        {
            lock (_gate)
            {
                if (match.RelayTimer != timer) return;
                match.RelayTimer = null;
                timer!.Dispose();
                if (match.State == 2 && !match.RankRequested && match.BattleMode == 3)
                    RelayTurn(match);
            }
        }, null, TimeSpan.FromSeconds(opening ? 7 : 3), Timeout.InfiniteTimeSpan);
        match.RelayTimer = timer;
    }

    private static void RelayTurn(Match match)
    {
        using var packet = new PacketWriter();
        packet.Byte(2);
        foreach (int team in new[] {1,2})
        {
            int[] seats = OccupiedSeats(match).Where(i => match.Team(i) == team).ToArray();
            var waiting = seats.Where(i => !match.Dead.Contains(match.Occupant(i).Selection) && !match.Fighters.Contains(i)).ToArray();
            var requested = waiting.Where(i => match.FightRequests.Contains(match.Occupant(i).Selection)).ToArray();
            int[] weights = [4,3,2,1];
            if (requested.Length != 0)
            {
                Array.Clear(weights);
                for (int i=0; i<weights.Length; i++)
                {
                    int value = 0;
                    for (int attempt=0; attempt<10; attempt++)
                    {
                        value = NativeLibcRandom.Shared.NextInt31()%100+1;
                        if (!weights.Contains(value)) break;
                    }
                    weights[i]=value;
                }
                Array.Sort(weights); Array.Reverse(weights);
                for (int i=1; i<requested.Length; i++)
                {
                    int j=NativeLibcRandom.Shared.NextInt31()%(i+1);
                    (weights[i],weights[j])=(weights[j],weights[i]);
                }
            }
            var order = requested.Concat(waiting.Except(requested)).ToArray();
            for (int i=0; i<order.Length; i++) match.RelaySequence[order[i]]=weights[i];
            int next = seats.Any(match.Fighters.Contains) || waiting.Length == 0 ? -1 : waiting.MaxBy(i => match.RelaySequence[i]);
            if (next >= 0) match.Fighters.Add(next);
            packet.Byte(unchecked((byte)next));
            int[] changed = seats.Where(i=>match.FightRequests.Contains(match.Occupant(i).Selection)).ToArray();
            packet.Byte((byte)changed.Length);
            foreach (int seat in changed) { packet.Byte((byte)seat); packet.U16((ushort)match.RelaySequence[seat]); }
        }
        match.FightRequests.Clear();
        RelayNotice(match,NotificationType.ENUM_NOTIPACKET_PVP_TURN_PLAYER,packet.ToArray());
    }

    private static int RelaySweep(Match match, int[] occupied) => match.BattleMode != 3 ? -1 :
        occupied.FirstOrDefault(i => match.Fighters.Contains(i) && match.RelayKills[i] > 1 &&
            match.RelayKills[i] >= match.StartCount/2, -1);

    private static void CancelRelayTurn(Match match)
    {
        match.RelayTimer?.Dispose();
        match.RelayTimer=null;
    }
}
