using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

// One instance per game channel, as in the reference game process.
internal sealed partial class NativeMatchingQueue(Action<NotificationType, byte[]>? publishChannel = null,
    TimeProvider? clock = null, Func<IReadOnlyList<NativePvpScoreAward>, IReadOnlyList<NativePvpWalletReceipt>>? settle = null,
    Action<string>? log = null)
{
    internal sealed record Member(Guid Selection, ushort Uid, Action<NotificationType, byte[]> Notify)
    {
        internal Action<uint, NativePacket>? SendRoomPacket { get; init; }
        internal Action<uint, NativePvpWalletReceipt, NativePvpGrades>? SendWinPoints { get; init; }
        internal Action<int>? ExcludeManager { get; init; }
        internal Action<bool>? ReturnFromPvp { get; init; }
    }
    private sealed record Waiting(Member Member, ushort Mode, NativePvpMode Rules);
    private sealed class Match(uint token, ushort mode, Member?[] members, NativePvpMode rules, NativePvpBattleRules battleRules)
    {
        internal uint Token { get; } = token;
        internal ushort Mode { get; } = mode;
        internal Member?[] Members { get; } = members;
        internal Member Occupant(int seat) => Members[seat] ?? throw new InvalidOperationException("决斗席位为空。");
        internal NativePvpRoomPackets.RoomSettings? Manual { get; set; }
        internal byte[] Teams { get; } = Enumerable.Repeat(byte.MaxValue,8).ToArray();
        internal byte Team(int seat) => Manual != null ? Teams[seat] : Mode == 2 ? (byte)0 : seat < Rules.LeftSeats ? (byte)1 : (byte)2;
        internal NativePvpMode Rules { get; } = rules;
        internal NativePvpBattleRules BattleRules { get; set; } = battleRules;
        internal int StartCount { get; set; }
        internal HashSet<Guid> Ready { get; } = [];
        internal Dictionary<Guid, NativePvpParticipant> Confirmed { get; } = [];
        internal ushort? Room { get; set; }
        internal byte BattleMode { get; set; }
        internal byte ManagerSeat { get; set; }
        internal bool RankRequested { get; set; }
        internal int WinningSide { get; set; } = -1;
        internal NativePvpRating? Rating { get; set; }
        internal HashSet<Guid> Dead { get; } = [];
        internal int[] DeathmatchKills { get; } = new int[8];
        internal int[] DeathmatchDeaths { get; } = new int[8];
        internal int[] BattleTeams { get; } = new int[8];
        internal Dictionary<Guid, ITimer> Revivals { get; } = [];
        internal HashSet<Guid> FightRequests { get; } = [];
        internal HashSet<int> Fighters { get; } = [];
        internal int[] RelaySequence { get; } = new int[8];
        internal int[] RelayKills { get; } = new int[8];
        internal ITimer? RelayTimer { get; set; }
        internal bool Deathmatch => BattleMode is 4 or 5;
        internal Dictionary<Guid, NativePvpResult> RankReports { get; } = [];
        internal byte State { get; set; } = 1;
        internal bool Settled { get; set; }
        internal HashSet<Guid> EndConfirmations { get; } = [];
        internal Dictionary<Guid, byte> Choices { get; } = [];
        internal int RewardedRounds { get; set; }
        internal NativePvpBattleRules? RematchRules { get; set; }
        internal ITimer? Deadline { get; set; }
        internal long DeadlineKey { get; set; }
    }

    private readonly object _gate = new();
    private readonly List<Waiting> _waiting = [];
    private readonly Dictionary<Guid, Match> _matched = [];
    private readonly HashSet<ushort> _rooms = [];
    private uint _lastToken;

    internal int[] Counts()
    {
        lock (_gate)
        {
            var counts = new int[4];
            foreach (var waiting in _waiting) counts[waiting.Mode]++;
            return counts;
        }
    }

    internal byte Request(Member member, ushort mode, NativePvpMode rules, NativePvpBattleRules battleRules)
    {
        lock (_gate)
        {
            if (_matched.ContainsKey(member.Selection)) return 19;
            var current = _waiting.Find(row => row.Member.Selection == member.Selection);
            if (current != null && current.Mode != mode) return 19;
            if (current == null) _waiting.Add(new(member, mode, rules));
            // CMD518 success opens SEARCH. NOTI503 state 1 displays dstr 36390 (match failed).
            TryMatch(mode, current?.Rules ?? rules, battleRules);
            return 0;
        }
    }

    private void TryMatch(ushort mode, NativePvpMode rules, NativePvpBattleRules battleRules)
    {
        // A later PVF generation may specify a different seat layout.
        var group = _waiting.Where(row => row.Mode == mode && row.Rules == rules).Take(rules.Capacity).ToArray();
        if (group.Length != rules.Capacity) return;
        uint token = NextToken();
        var members = group.Select(row => row.Member).ToArray();
        var match = new Match(token, mode, members, rules, battleRules);
        var roster = NativeMatchingPackets.Roster(token, members.Select(m => m.Uid).ToArray(), mode, rules.LeftSeats);
        foreach (var row in group)
        {
            _waiting.Remove(row);
            _matched.Add(row.Member.Selection, match);
            // The 0828 search window starts its confirmation countdown on 502 and clears
            // the old roster/token there. Install this match's roster only afterwards.
            row.Member.Notify(NotificationType.ENUM_NOTIPACKET_INTEGRATE_MATCHING_COMPLETE, []);
            row.Member.Notify(NotificationType.ENUM_NOTIPACKET_INTEGRATE_MATCHING_PLAYER_UID_LIST, roster);
        }
    }

    internal byte Cancel(Member member, ushort mode)
    {
        lock (_gate)
        {
            var waiting = _waiting.Find(row => row.Member.Selection == member.Selection);
            if (waiting != null && waiting.Mode != mode) return 19;
            if (_matched.TryGetValue(member.Selection, out var match))
            {
                if (match.Mode != mode || match.Room.HasValue) return 19;
                CancelMatch(match);
            }
            else
            {
                if (waiting != null) _waiting.Remove(waiting);
                member.Notify(NotificationType.ENUM_NOTIPACKET_INTEGRATE_MATCHING_STATE, [2]);
            }
            return 0;
        }
    }

    internal void ChangeMode(Member member, ushort mode, NativePvpMode rules, NativePvpBattleRules battleRules)
    {
        lock (_gate)
        {
            int index = _waiting.FindIndex(row => row.Member.Selection == member.Selection);
            if (_matched.TryGetValue(member.Selection, out var match)) mode = match.Mode;
            member.Notify(NotificationType.ENUM_NOTIPACKET_INTEGRATED_MATCHING_MODE_CHANGE, [NativeMatchingRequest.Integrated, (byte)mode, 0]);
            if (index < 0) return;
            _waiting.RemoveAt(index);
            _waiting.Add(new(member, mode, rules));
            TryMatch(mode, rules, battleRules);
        }
    }

    internal bool InRoom(Guid selection, uint? token = null)
    {
        lock (_gate) return _matched.TryGetValue(selection, out var match) && match.Room.HasValue
            && (!token.HasValue || match.Token == token.Value);
    }

    internal byte[] RoomList()
    {
        lock (_gate)
        {
            var rooms = _matched.Values.Where(m => m.Room.HasValue).DistinctBy(m => m.Token).OrderBy(m => m.Room).ToArray();
            using var writer = new PacketWriter();
            writer.U16(checked((ushort)rooms.Length));
            foreach (var match in rooms)
            {
                var seats = Enumerable.Range(0,8).Select(i =>
                {
                    var member = i < match.Members.Length ? match.Members[i] : null;
                    if (member != null && match.Confirmed.ContainsKey(member.Selection)) return (match.Team(i), member.Uid);
                    return (match.Manual == null ? byte.MaxValue : match.Teams[i], ushort.MaxValue);
                }).ToArray();
                NativePvpRoomPackets.WriteRoom(writer, match.Room!.Value, match.BattleMode, match.State, match.ManagerSeat, seats, match.Manual);
            }
            return writer.ToArray();
        }
    }

    internal void Confirm(Guid selection, uint token, NativePvpParticipant participant)
    {
        lock (_gate)
        {
            if (!_matched.TryGetValue(selection, out var match) || token != match.Token || match.Room.HasValue) return;
            if (!match.Confirmed.TryAdd(selection, participant)) return;
            if (match.Confirmed.Count != match.Members.Length) return;
            var draw = match.BattleRules.Maps.Draw(match.Mode, Random.Shared);
            int free = Enumerable.Range(0, 600).FirstOrDefault(i => !_rooms.Contains((ushort)i), -1);
            if (free < 0 || draw == null || match.Members.Length is < 2 or > 8)
            {
                CancelMatch(match);
                return;
            }
            ushort room = (ushort)free;
            var players = match.Members.Select(m => match.Confirmed[m!.Selection]).ToArray();
            var packets = NativePvpRoomPackets.Start(room, match.Mode, match.Rules.LeftSeats, players, draw.Value);
            _rooms.Add(room);
            match.Room = room;
            BeginRound(match, draw.Value.BattleMode);
            foreach (var (recipient, packet) in packets)
                match.Occupant(recipient).SendRoomPacket?.Invoke(token, packet);
        }
    }

    private void BeginRound(Match match, byte mode)
    {
        match.State = 2;
        match.BattleMode = mode;
        Array.Clear(match.DeathmatchKills);
        Array.Clear(match.DeathmatchDeaths);
        Array.Clear(match.RelaySequence);
        Array.Clear(match.RelayKills);
        match.Fighters.Clear();
        match.StartCount = match.Confirmed.Count;
        var sides = new int[match.Members.Length];
        var grades = new byte[match.Members.Length];
        for (int seat = 0; seat < sides.Length; seat++)
        {
            if (match.Members[seat] is { } member && match.Confirmed.TryGetValue(member.Selection, out var participant))
            { sides[seat] = Side(match, seat); grades[seat] = participant.Grade; }
            else sides[seat] = -1;
        }
        Array.Copy(sides,match.BattleTeams,sides.Length);
        match.Rating = new(sides, grades);
        if (mode == 3) ScheduleRelayTurn(match,true);
    }

    internal byte SetReady(Guid selection, bool ready, NativePvpBattleRules currentRules)
    {
        lock (_gate)
        {
            if (!_matched.TryGetValue(selection, out var match) || match.Room is not ushort room || match.State != 1) return 0;
            int seat = Array.FindIndex(match.Members, m => m?.Selection == selection);
            bool manager = seat == match.ManagerSeat;
            if (manager && !ready) return 0;
            if (ready) match.Ready.Add(selection); else match.Ready.Remove(selection);
            var occupied = OccupiedSeats(match);
            if (manager && !match.Confirmed.Keys.All(match.Ready.Contains))
            { match.Ready.Remove(selection); return 22; }
            if (manager && match.BattleMode is 2 or 3 or 5 && currentRules.Environment != 7 &&
                occupied.Count(i => match.Team(i) == 1) * 2 != occupied.Length) return 14;
            foreach (int i in occupied)
                match.Occupant(i).SendRoomPacket?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_PVP_READY_STATE,
                    [(byte)seat, ready ? (byte)1 : (byte)0]));
            if (!manager || occupied.Length <= 1) return 0;
            return RestartRound(match, room, occupied, currentRules);
        }
    }

    private byte RestartRound(Match match, ushort room, int[] occupied, NativePvpBattleRules rules)
    {
        var draw = match.Manual is { } manual ? rules.Maps.ManualMap(manual.Map, match.BattleMode)
            : rules.Maps.Draw(match.Mode, Random.Shared);
        if (draw == null) return 19;
        match.BattleRules = rules;
        BeginRound(match, draw.Value.BattleMode);
        foreach (int i in occupied)
            match.Occupant(i).SendRoomPacket?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_PVP,
                [draw.Value.Map, draw.Value.BattleMode]));
        publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_ROOM_STATE,
            NativePvpRoomPackets.State(room, match.State, match.BattleMode, match.ManagerSeat, match.Manual?.Map ?? 0));
        return 0;
    }

    internal byte ReportTimeout(Guid selection, int[] scores)
    {
        lock (_gate)
        {
            if (!_matched.TryGetValue(selection, out var match) || match.Room == null || match.State != 2) return 0;
            if (match.RankRequested) return 0;
            if (match.BattleMode is < 1 or > 5) return 19;
            var occupied = OccupiedSeats(match);
            // The native test compares all eight wire scores, including unused seats.
            if (match.Deathmatch) match.WinningSide = DeathmatchWinner(match, occupied);
            else if (scores.Any(score => score != scores[0]))
            {
                int lowest = int.MaxValue;
                int winner = 0;
                foreach (var side in occupied.GroupBy(i => Side(match, i)).OrderBy(g => g.Key))
                {
                    int sum = 0;
                    foreach (int seat in side) sum = unchecked(sum + scores[seat]);
                    if (sum >= lowest) continue;
                    lowest = sum;
                    winner = side.Key;
                }
                match.WinningSide = winner;
            }
            match.RankRequested = true;
            CancelRelayTurn(match);
            CancelRevivals(match);
            foreach (int seat in occupied)
                match.Occupant(seat).SendRoomPacket?.Invoke(match.Token,
                    new(0, (ushort)NotificationType.ENUM_NOTIPACKET_REQ_PVP_RANK, []));
            return 0;
        }
    }

    internal byte ReportDeath(Guid selection, ushort killerUid)
    {
        lock (_gate)
        {
            if (!_matched.TryGetValue(selection, out var match) || match.Room == null) return 0;
            if (match.State != 2) return 19;
            if (match.BattleMode is < 1 or > 5) return 19;
            if (match.Dead.Contains(selection)) return 18;
            if (match.RankRequested) return 19;
            match.Dead.Add(selection);
            int dead = Array.FindIndex(match.Members, m => m?.Selection == selection);
            int killer = Array.FindIndex(match.Members, m => m != null && m.Uid == killerUid && match.Confirmed.ContainsKey(m.Selection));
            var death = new NativePacket(0, (ushort)NotificationType.ENUM_NOTIPACKET_DIE_PVP_CHARACTER,
                [(byte)dead, unchecked((byte)killer)]);
            var occupied = OccupiedSeats(match);
            if (match.Deathmatch)
            {
                match.DeathmatchDeaths[dead]++;
                if (killer >= 0) match.DeathmatchKills[killer]++;
            }
            if (match.BattleMode == 3)
            {
                match.Fighters.Remove(dead);
                if (killer >= 0) match.RelayKills[killer]++;
            }
            bool rank = RequestRankIfDecided(match, occupied);
            if (match.Deathmatch && !rank) ScheduleRevival(match, selection, dead);
            if (match.BattleMode == 3 && !rank) ScheduleRelayTurn(match,false);
            foreach (int i in occupied)
            {
                var send = match.Occupant(i).SendRoomPacket;
                send?.Invoke(match.Token, death);
                if (rank) send?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_REQ_PVP_RANK, []));
            }
            return 0;
        }
    }

    internal void ReportRank(Guid selection, NativePvpResult report,
        Func<IReadOnlyList<NativePvpScoreAward>, IReadOnlyList<NativePvpWalletReceipt>> save)
    {
        lock (_gate)
        {
            if (!_matched.TryGetValue(selection, out var match) || match.State != 2 || match.Settled || !match.RankRequested ||
                !match.Confirmed.ContainsKey(selection) || match.BattleMode is < 1 or > 5 ||
                match.RankReports.ContainsKey(selection)) return;
            var occupied = OccupiedSeats(match);
            bool complete = occupied.All(i => match.Occupant(i).Selection == selection || match.RankReports.ContainsKey(match.Occupant(i).Selection));
            var awards = complete ? Awards(match, occupied, i => match.Occupant(i).Selection == selection
                ? report : match.RankReports[match.Occupant(i).Selection]) : [];
            var wallets = save(awards);
            match.RankReports.Add(selection, report);
            if (complete) PublishResults(match, occupied, wallets);
            else ArmDeadline(match);
        }
    }

    private static List<NativePvpScoreAward> Awards(Match match, int[] occupied, Func<int, NativePvpResult> stats)
    {
        var awards = new List<NativePvpScoreAward>();
        int left = occupied.Count(i => match.Team(i) == 1);
        bool duel = match.StartCount == 2 || (left == 1 && occupied.Length - left == 1);
        var category = match.BattleMode == 3 ? NativePvpScoreMode.Relay : match.BattleMode is 1 or 4 ? NativePvpScoreMode.Individual :
            duel ? NativePvpScoreMode.Duel : NativePvpScoreMode.Team;
        int[] ranking = occupied.OrderByDescending(i => match.Deathmatch ? match.DeathmatchKills[i] : stats(i).BattleScore).ToArray();
        var changes = match.Rating!.Changes(match.WinningSide, match.BattleMode is 2 or 3 or 5);
        int sweep = RelaySweep(match, occupied);
        bool winnerPresent = occupied.Any(i => Side(match, i) == match.WinningSide);
        for (int rank = 0; rank < ranking.Length; rank++)
        {
            int seat = ranking[rank];
            Guid player = match.Occupant(seat).Selection;
            int side = Side(match, seat);
            bool won = side == match.WinningSide;
            int points = 0;
            if (match.BattleRules.PaysWinPoints)
            {
                int count = match.StartCount;
                if (match.BattleMode is 1 or 4)
                    points = won ? count + 1 : rank == 0 ? 1 : (count + 1) >> rank;
                else
                {
                    bool bestOnTeam = !ranking.Take(rank).Any(i => Side(match, i) == side);
                    points = won ? count / 2 + (bestOnTeam ? 2 : 0) : 1;
                }
                if (won) points++; // CUser::add_pvp_result
            }
            int delta = changes[seat];
            if (sweep >= 0 && match.Team(seat) == match.Team(sweep))
                delta += delta * 5 * left / 100;
            awards.Add(new(match.Confirmed[player].CharacterId, category, won, winnerPresent && !won,
                match.BattleMode == 3 ? match.RelayKills[seat] : match.Deathmatch ? match.DeathmatchKills[seat] : Math.Max(0, stats(seat).Kills),
                points, delta, match.BattleRules));
        }
        return awards;
    }

    private static void PublishResults(Match match, int[] occupied, IReadOnlyList<NativePvpWalletReceipt> wallets)
    {
        CancelDeadline(match);
        match.Settled = true;
        match.RewardedRounds++;
        var ranked = new List<NativePvpRoomPackets.RankedPlayer>();
        foreach (int seat in occupied)
        {
            var member = match.Occupant(seat);
            var wallet = wallets.Single(w => w.Character == match.Confirmed[member.Selection].CharacterId);
            var stats = match.RankReports[member.Selection];
            match.Confirmed[member.Selection] = match.Confirmed[member.Selection] with { Grade = wallet.Record.Grade };
            ranked.Add(new((byte)seat, member.Uid, stats.BattleScore, stats.Kills, Side(match, seat) == match.WinningSide, wallet,
                match.DeathmatchKills[seat],match.DeathmatchDeaths[seat]));
        }
        var publishedRanking = ranked.OrderByDescending(player => match.Deathmatch ? player.DeathmatchKills : player.Score).ToArray();
        int sweep = RelaySweep(match,occupied);
        foreach (var player in publishedRanking)
        {
            var member = match.Occupant(player.Seat);
            using var remaining = new PacketWriter();
            remaining.I32(Math.Max(0, match.BattleRules.Grades.RematchLimit - match.RewardedRounds));
            member.SendRoomPacket?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_REMATCH_REMAIN_COUNT, remaining.ToArray()));
            member.SendWinPoints?.Invoke(match.Token, player.Wallet, match.BattleRules.Grades);
            member.SendRoomPacket?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_END_PVP,
                NativePvpRoomPackets.End(player, publishedRanking, match.BattleRules.Grades,
                    sweep < 0 ? ushort.MaxValue : match.Occupant(sweep).Uid,
                    match.BattleMode == 3 ? (byte)match.RelayKills[player.Seat] : byte.MaxValue)));
        }
    }

    private static int[] OccupiedSeats(Match match) => Enumerable.Range(0, match.Members.Length)
        .Where(i => match.Members[i] is { } member && match.Confirmed.ContainsKey(member.Selection)).ToArray();

    private static int Side(Match match, int seat) => match.BattleMode is 1 or 4 ? seat : match.Team(seat);

    private void ScheduleRevival(Match match, Guid selection, int seat)
    {
        ITimer? timer = null;
        timer = (clock ?? TimeProvider.System).CreateTimer(_ =>
        {
            lock (_gate)
            {
                if (match.Revivals.GetValueOrDefault(selection) != timer) return;
                match.Revivals.Remove(selection);
                timer!.Dispose();
                if (match.State != 2 || match.RankRequested || !match.Confirmed.ContainsKey(selection) || !match.Dead.Remove(selection)) return;
                var packet = new NativePacket(0,(ushort)NotificationType.ENUM_NOTIPACKET_PVP_REVIVE,
                    [(byte)seat, (byte)(NativeLibcRandom.Shared.NextInt31() % 256)]);
                foreach (int index in OccupiedSeats(match)) match.Occupant(index).SendRoomPacket?.Invoke(match.Token,packet);
            }
        },null,TimeSpan.FromSeconds(3),Timeout.InfiniteTimeSpan);
        match.Revivals.Add(selection,timer);
    }

    private static void CancelRevivals(Match match)
    {
        foreach (var timer in match.Revivals.Values) timer.Dispose();
        match.Revivals.Clear();
    }

    private static int DeathmatchWinner(Match match, int[] occupied)
    {
        if (match.BattleMode == 4) return occupied.MaxBy(i=>match.DeathmatchKills[i]);
        int difference = occupied.Sum(i => (match.Team(i)==1 ? 1 : -1)*match.DeathmatchKills[i]);
        if (difference == 0)
            difference = occupied.Where(i => !match.Dead.Contains(match.Occupant(i).Selection)).Sum(i=>match.Team(i)==1 ? 1 : -1);
        return difference > 0 ? 1 : difference < 0 ? 2 : 1 + (NativeLibcRandom.Shared.NextInt31() & 1);
    }

    private static bool DeathmatchFinished(Match match, int[] occupied)
    {
        if (match.BattleMode == 4) return occupied.Length <= 1 ||
            match.DeathmatchKills.Max() >= Math.Max(2, occupied.Length - 1);
        int size = occupied.Count(i=>match.Team(i)==1);
        if (size * 2 != occupied.Length) return true;
        int target = size switch { 1 => 2, 2 => 5, 3 => 8, 4 => 10, _ => 0 };
        return Enumerable.Range(1,2).Any(team => Enumerable.Range(0,match.BattleTeams.Length)
            .Where(i=>match.BattleTeams[i]==team).Sum(i=>match.DeathmatchKills[i])>=target);
    }

    private static void CancelDeadline(Match match)
    {
        match.DeadlineKey++;
        match.Deadline?.Dispose();
        match.Deadline = null;
    }

    private void ArmDeadline(Match match)
    {
        if (match.Deadline != null) return;
        long key = ++match.DeadlineKey;
        // Native rank timer 60 and IMatch::GetEndPvPResultTimeout both allow ten seconds.
        match.Deadline = (clock ?? TimeProvider.System).CreateTimer(_ => OnDeadline(match, key), null,
            TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan);
    }

    private void OnDeadline(Match match, long key)
    {
        lock (_gate)
        {
            if (key != match.DeadlineKey || match.Room is not ushort room || match.State != 2) return;
            CancelDeadline(match);
            if (match.Settled)
            {
                if (match.EndConfirmations.Overlaps(match.Confirmed.Keys)) FinishResults(match, room);
                return;
            }
            var occupied = OccupiedSeats(match);
            var reporting = occupied.Where(i => match.RankReports.ContainsKey(match.Occupant(i).Selection)).ToArray();
            IReadOnlyList<NativePvpWalletReceipt> wallets = [];
            if (reporting.Length > 0)
            {
                var awards = Awards(match, reporting, i => match.RankReports[match.Occupant(i).Selection]);
                try { wallets = settle!(awards); }
                catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                {
                    log?.Invoke($"PVP_RANK timeout settlement unavailable room={room} reason={e.Message}");
                    ArmDeadline(match);
                    return;
                }
            }
            foreach (int seat in occupied.Except(reporting))
            {
                Guid departed = match.Occupant(seat).Selection;
                _matched.Remove(departed);
                match.Confirmed.Remove(departed);
                if (match.Manual != null) { match.Members[seat]=null; match.Teams[seat]=byte.MaxValue; }
                publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_SEAT_STATE,
                    NativePvpRoomPackets.Seat(room, match.BattleMode, (byte)seat, byte.MaxValue, ushort.MaxValue));
            }
            if (reporting.Length == 0)
            {
                _rooms.Remove(room);
                publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_ROOM_STATE,
                    NativePvpRoomPackets.State(room, 0, match.BattleMode, match.ManagerSeat));
                return;
            }
            if (!reporting.Contains(match.ManagerSeat))
            {
                match.ManagerSeat = (byte)reporting[0];
                publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_ROOM_STATE,
                    NativePvpRoomPackets.State(room, match.State, match.BattleMode, match.ManagerSeat, match.Manual?.Map ?? 0));
            }
            PublishResults(match, reporting, wallets);
        }
    }

    internal void ChooseAfterBattle(Guid selection, byte answer, NativePvpBattleRules nextRules)
    {
        lock (_gate)
        {
            if (!_matched.TryGetValue(selection, out var match) || !match.Settled || answer > 2 ||
                !match.Choices.TryAdd(selection, answer)) return;
            var seats = OccupiedSeats(match);
            int seat = Array.FindIndex(match.Members, m => m?.Selection == selection);
            bool canRematch = seats.Length == match.StartCount && match.RewardedRounds < match.BattleRules.Grades.RematchLimit;
            if (answer == 2 && (!canRematch || match.Choices.Values.Any(value => value != 2)))
                match.Choices[selection] = 1;
            bool allRematch = seats.All(i => match.Choices.GetValueOrDefault(match.Occupant(i).Selection, byte.MaxValue) == 2);
            if (allRematch) match.RematchRules = nextRules;
            foreach (int i in seats)
            {
                var member = match.Occupant(i);
                if (allRematch || (match.Choices[selection] != 2 &&
                    (Side(match, i) == Side(match, seat) || match.Choices.GetValueOrDefault(member.Selection) == 2)))
                    member.SendRoomPacket?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_END_PVP_RESULT, []));
                member.SendRoomPacket?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_ANSWER_REMATCH,
                    [answer, (byte)seat, 0]));
            }
        }
    }

    internal void ConfirmEnd(Guid selection)
    {
        lock (_gate)
        {
            if (!_matched.TryGetValue(selection, out var match) || match.Room is not ushort room ||
                match.State != 2 || !match.Settled || !match.EndConfirmations.Add(selection)) return;
            if (match.Confirmed.Keys.All(match.EndConfirmations.Contains)) FinishResults(match, room);
            else ArmDeadline(match);
        }
    }

    private void FinishResults(Match match, ushort room)
    {
        CancelDeadline(match);
        var occupied = OccupiedSeats(match);
        if (Side(match, match.ManagerSeat) != match.WinningSide)
        {
            int winner = Array.FindIndex(occupied, i => Side(match, i) == match.WinningSide);
            if (winner >= 0) match.ManagerSeat = (byte)occupied[winner];
        }
        match.State = 1;
        bool sameOpponents = occupied.Length == match.StartCount && occupied.All(i =>
            match.Choices.GetValueOrDefault(match.Occupant(i).Selection, byte.MaxValue) == 2);
        foreach (int seat in occupied)
        {
            var member = match.Occupant(seat);
            if (!match.Choices.TryGetValue(member.Selection, out byte choice) || sameOpponents) continue;
            match.Confirmed.Remove(member.Selection);
            if (match.Manual != null) { match.Members[seat]=null; match.Teams[seat]=byte.MaxValue; }
            _matched.Remove(member.Selection);
            member.ReturnFromPvp?.Invoke(choice != 0);
            publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_SEAT_STATE,
                NativePvpRoomPackets.Seat(room, match.BattleMode, (byte)seat, byte.MaxValue, ushort.MaxValue));
        }
        occupied = OccupiedSeats(match);
        if (occupied.Length == 0)
        {
            _rooms.Remove(room);
            match.State = 0;
        }
        else if (!occupied.Contains(match.ManagerSeat)) match.ManagerSeat = (byte)occupied[0];
        var state = NativePvpRoomPackets.State(room, match.State, match.BattleMode, match.ManagerSeat, match.Manual?.Map ?? 0);
        publishChannel?.Invoke(NotificationType.ENUM_NOTIPACKET_PVP_ROOM_STATE, state);
        match.Dead.Clear();
        match.Ready.Clear();
        match.FightRequests.Clear();
        match.RankReports.Clear();
        match.EndConfirmations.Clear();
        match.Choices.Clear();
        match.RankRequested = false;
        match.Settled = false;
        match.WinningSide = -1;
        if (sameOpponents && match.RematchRules != null) RestartRound(match, room, occupied, match.RematchRules);
        match.RematchRules = null;
    }

    private static bool RequestRankIfDecided(Match match, int[] occupied)
    {
        if (match.RankRequested) return false;
        var live = occupied.Where(i => !match.Dead.Contains(match.Occupant(i).Selection)).ToArray();
        bool decided = match.BattleMode switch
        {
            1 => live.Length == 1,
            2 or 3 => live.Length > 0 && live.All(i => match.Team(i) == match.Team(live[0])),
            4 or 5 => DeathmatchFinished(match, occupied),
            _ => false
        };
        match.RankRequested = decided;
        if (decided) CancelRelayTurn(match);
        if (decided && match.Deathmatch)
        {
            CancelRevivals(match);
            if (occupied.Length > 0) match.WinningSide = DeathmatchWinner(match, occupied);
        }
        else if (decided && live.Length > 0) match.WinningSide = Side(match, live[0]);
        return decided;
    }

    internal void Leave(Guid selection)
    {
        lock (_gate)
        {
            _waiting.RemoveAll(row => row.Member.Selection == selection);
            if (!_matched.TryGetValue(selection, out var match)) return;
            if (match.Room is ushort room) LeaveRoom(selection, match, room);
            else CancelMatch(match);
        }
    }

    private void LeaveRoom(Guid selection, Match match, ushort room)
    {
        int seat = Array.FindIndex(match.Members, member => member?.Selection == selection);
        if(match.Manual != null && match.State == 1)
        {
            RemoveManualSeat(match,room,seat,false,3);
            return;
        }
        _matched.Remove(selection);
        match.Confirmed.Remove(selection);
        if (match.Revivals.Remove(selection,out var revival)) revival.Dispose();
        bool activeRelay = match.Fighters.Remove(seat);
        match.FightRequests.Remove(selection);
        if (match.Confirmed.Count == 0)
        {
            CancelDeadline(match);
            CancelRelayTurn(match);
            _rooms.Remove(room);
            return;
        }
        var occupied = OccupiedSeats(match);
        if(match.Manual != null) { match.Members[seat]=null; match.Teams[seat]=byte.MaxValue; }
        bool managerLeft = seat == match.ManagerSeat;
        if (managerLeft) match.ManagerSeat = (byte)occupied[0];
        bool requestRank = match.State == 2 && RequestRankIfDecided(match, occupied);
        if (activeRelay && !match.RankRequested && match.State == 2) ScheduleRelayTurn(match,false);
        foreach (int i in occupied)
        {
            var send = match.Occupant(i).SendRoomPacket;
            send?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_WALKOUT, [(byte)seat, 3]));
            if (requestRank) send?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_REQ_PVP_RANK, []));
            send?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_PVP_SEAT_STATE,
                NativePvpRoomPackets.Seat(room, match.BattleMode, (byte)seat, byte.MaxValue, ushort.MaxValue)));
            if (managerLeft || requestRank)
                send?.Invoke(match.Token, new(0, (ushort)NotificationType.ENUM_NOTIPACKET_PVP_ROOM_STATE,
                    NativePvpRoomPackets.State(room, match.State, match.BattleMode, match.ManagerSeat, match.Manual?.Map ?? 0)));
        }
    }

    private void CancelMatch(Match match)
    {
        foreach (var member in match.Members.OfType<Member>())
        {
            _matched.Remove(member.Selection);
            member.Notify(NotificationType.ENUM_NOTIPACKET_INTEGRATE_MATCHING_STATE, [2]);
        }
    }
}
