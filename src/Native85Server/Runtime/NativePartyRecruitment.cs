using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal readonly record struct NativePartyPeer(ushort Target, byte Type, int Input, ushort Extension)
{
    internal static NativePartyPeer Read(byte[] body, bool request)
    {
        var r = new PacketReader(body);
        ushort target = r.U16(); byte type = r.Byte(); int input = r.I32();
        ushort extension = request && type == 0 ? r.U16() : (ushort)0;
        r.EndWithCipherTail();
        return new(target, type, input, extension);
    }
}

internal sealed record NativePartySettings(byte TitleIndex, byte[] Title, byte Capacity, ushort Dungeon, byte Difficulty)
{
    internal static NativePartySettings Read(byte[] body)
    {
        var reader = new PacketReader(body);
        byte index = reader.Byte();
        byte[] title = index == 0 ? reader.Dstr(31) : [];
        var settings = new NativePartySettings(index, title, (byte)Math.Clamp((int)reader.Byte(), 1, 4),
            reader.U16(), reader.Byte());
        reader.EndWithCipherTail();
        return settings;
    }
}

internal sealed partial class NativeWorldSessions
{
    private sealed class Recruitment(ushort id, WorldView leader, NativePartySettings settings)
    {
        internal ushort Id { get; } = id;
        internal WorldView?[] Seats { get; } = [leader, null, null, null];
        internal int ManagerSeat { get; set; }
        internal float? HellGauge { get; set; }
        internal bool QuickMatched { get; set; }
        internal PartyTravel? Travel { get; set; }
        internal PartyDungeon? Dungeon { get; set; }
        internal WorldView Leader => Seats[ManagerSeat]!;
        internal NativePartySettings Settings { get; set; } = settings;
        internal IEnumerable<WorldView> Members => Seats.OfType<WorldView>();
    }
    private readonly Dictionary<ushort, Recruitment> _recruitments = [];
    private readonly Dictionary<Guid, Recruitment> _partyBySelection = [];
    private readonly Dictionary<Guid, Guid> _partyInvitations = [];
    private ushort _nextPartyId;

    private static void WriteRecruitment(PacketWriter w, Recruitment party, byte kind)
    {
        w.U16(party.Id); w.Byte(kind);
        if (kind == 3) return;
        var config = party.Settings;
        byte returning = (byte)(party.Members.Any(m => m.Account.RestingUser) ? 1 : 0);
        if (kind <= 1)
        {
            w.Byte(config.TitleIndex);
            if (config.TitleIndex == 0) w.Dstr(config.Title);
            w.Byte(returning); w.Byte(0); w.Byte(config.Capacity); w.U16(config.Dungeon); w.Byte(config.Difficulty); w.Byte(0);
        }
        if (kind is 0 or 2)
        {
            for (int slot = 0; slot < 8; slot++)
            {
                var member = slot < party.Seats.Length ? party.Seats[slot] : null;
                w.U16(member?.Member.WorldUid ?? ushort.MaxValue);
                w.Byte(member?.Account.Sex ?? byte.MaxValue);
            }
            w.Byte(returning); w.Byte(0); w.Byte((byte)party.ManagerSeat); w.Byte(0); w.Byte(0);
        }
        w.Byte(0);
    }

    private void BroadcastRecruitment(Recruitment party, byte kind)
    {
        using var writer = new PacketWriter(); writer.U16(1); WriteRecruitment(writer, party, kind);
        var source = party.Leader.Member;
        PublishChannel((source.ServerGroup, source.ChannelId), NotificationType.ENUM_NOTIPACKET_PARTY_INFO, writer.ToArray());
    }

    private void PublishRecruitmentList(Binding recipient)
    {
        var visible = _recruitments.Values.Where(party => party.Leader.Member.ServerGroup == recipient.ServerGroup
            && party.Leader.Member.ChannelId == recipient.ChannelId).OrderBy(party => party.Id).ToArray();
        using var writer = new PacketWriter(); writer.U16(checked((ushort)visible.Length));
        foreach (var party in visible) WriteRecruitment(writer, party, 0);
        recipient.Queue.TryWrite(new NativeMatchingPublication(recipient.SelectionId,
            NotificationType.ENUM_NOTIPACKET_PARTY_INFO, writer.ToArray()));
    }

    private bool LeaveRecruitment(Binding member)
    {
        CancelQuickPool(member.SelectionId);
        _partyInvitations.Remove(member.SelectionId);
        foreach (var pending in _partyInvitations.Where(p => p.Value == member.SelectionId).Select(p => p.Key).ToArray())
            _partyInvitations.Remove(pending);
        if (!_partyBySelection.Remove(member.SelectionId, out var party)) return false;
        if (party.Travel != null) CancelPartyTravel(party);
        RemoveDungeonMember(party, member);
        if (party.Members.Count() == 1)
        {
            BroadcastRecruitment(party, 3);
            _recruitments.Remove(party.Id);
            return true;
        }
        int seat = Array.FindIndex(party.Seats, s => s?.Member.SelectionId == member.SelectionId);
        party.Seats[seat] = null;
        if (party.Members.Count() == 1) party.QuickMatched = false;
        if (seat == party.ManagerSeat)
        {
            party.ManagerSeat = Array.FindIndex(party.Seats, s => s != null);
            SendParty(party, NotificationType.ENUM_NOTIPACKET_UDP_HOST, [(byte)party.ManagerSeat]);
        }
        BroadcastRecruitment(party, 2);
        SendPartyRealtime(party);
        return true;
    }

    private Recruitment? CreateRecruitment(WorldView view, NativePartySettings settings)
    {
        if (_recruitments.Count >= ushort.MaxValue) return null;
        while (_nextPartyId == ushort.MaxValue || _recruitments.ContainsKey(_nextPartyId))
            _nextPartyId = unchecked((ushort)(_nextPartyId + 1));
        var party = new Recruitment(_nextPartyId++, view, settings);
        _recruitments.Add(party.Id, party);
        _partyBySelection.Add(view.Member.SelectionId, party);
        return party;
    }

    private static void Notify(Binding to, NotificationType type, byte[] body) =>
        to.Queue.TryWrite(new NativeMatchingPublication(to.SelectionId, type, body));

    private static void SendParty(Recruitment party, NotificationType type, byte[] body)
    {
        foreach (var member in party.Members) Notify(member.Member, type, body);
    }

    private void SendPartyRealtime(Recruitment party)
    {
        using var w = new PacketWriter(); w.Byte((byte)party.Members.Count());
        for (int seat = 0; seat < party.Seats.Length; seat++)
        {
            if (party.Seats[seat] is not { } member) continue;
            var view = _inWorld[member.Member.SelectionId];
            w.U16(member.Member.WorldUid); w.Byte(view.Character.State.Stamina); w.Byte(0); w.Byte((byte)seat);
        }
        SendParty(party, NotificationType.ENUM_NOTIPACKET_PARTY_MEMBER_REALTIME_INFO, w.ToArray());
    }

    private void SendPartyEndpoints(Recruitment party)
    {
        using var w = new PacketWriter(); w.Byte((byte)party.Members.Count());
        foreach (var member in party.Members)
        {
            var view = _inWorld[member.Member.SelectionId];
            var net = view.Network;
            w.U16(member.Member.WorldUid); w.U32(net.InnerIp); w.U32(net.ExternalIp); w.U16(net.Port);
            w.I32(member.Account.Id); w.Byte(net.NatType); w.U32(net.Mtu); w.Byte(view.Character.State.Stamina);
        }
        SendParty(party, NotificationType.ENUM_NOTIPACKET_USER_UDP_IP_PORT, w.ToArray());
    }

    internal sealed partial class Selection
    {
        internal byte PartyPeer(ushort targetUid, int input, ushort extension, bool accept)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || _binding.InDungeon || !owner._inWorld.TryGetValue(_binding.SelectionId, out var me)) return 19;
                var target = owner._inWorld.Values.FirstOrDefault(v => v.Member.WorldUid == targetUid &&
                    v.Member.ServerGroup == serverGroup && v.Member.ChannelId == channelId);
                if (accept && (!owner._partyInvitations.TryGetValue(_binding.SelectionId, out var from)
                    || from != target?.Member.SelectionId)) return 0;
                if (accept) owner._partyInvitations.Remove(_binding.SelectionId);
                if (target == null || target.Member.SelectionId == _binding.SelectionId) return 3;
                var mine = owner._partyBySelection.GetValueOrDefault(_binding.SelectionId);
                var theirs = owner._partyBySelection.GetValueOrDefault(target.Member.SelectionId);
                if (mine?.Dungeon != null || theirs?.Dungeon != null) return 19;
                if (!accept)
                {
                    if (target.SoloPlay || target.RejectParty)
                    {
                        using var denied = new PacketWriter(); denied.Dstr(target.Character.Character.Name);
                        denied.I32(target.SoloPlay ? 1 : 0); denied.I32(1);
                        Notify(_binding, NotificationType.ENUM_NOTIPACKET_SOLOPLAY_REJECT_MSG, denied.ToArray());
                        return 0;
                    }
                    if (me.Network.NatType == 0) return 19;
                    if (owner.IsPartyInviteBlocked(target, me)) return 77;
                    if (target.Network.NatType == 0 || target.Member.InDungeon) return 3;
                    if (mine != null && mine.Members.Count() >= 4) return 19;
                    if (mine != null && theirs != null) return 18;
                    using var invite = new PacketWriter();
                    invite.U16(worldUid); invite.Byte(0); invite.I32(input);
                    invite.U16(checked((ushort)Math.Max(0, me.Character.State.MaximumFatigue - me.Character.State.Fatigue)));
                    invite.U16(me.Character.State.Stamina); invite.U16(extension);
                    owner._partyInvitations[target.Member.SelectionId] = _binding.SelectionId;
                    owner._tradeInvitations.Remove(target.Member.SelectionId);
                    Notify(target.Member, NotificationType.ENUM_NOTIPACKET_REQUEST_PEER, invite.ToArray());
                    return 0;
                }
                if (target.Member.InDungeon) return 19;
                if (mine != null && theirs != null) return 18;
                var party = mine ?? theirs;
                bool created = party == null;
                if (party == null)
                {
                    var settings = new NativePartySettings((byte)Random.Shared.Next(1, 256), [], 4, 0, 5);
                    party = owner.CreateRecruitment(target, settings);
                    if (party == null) return 4;
                }
                if (party.Members.Count() >= party.Settings.Capacity) return 4;
                var joining = mine == null ? me : target;
                party.Seats[Array.IndexOf(party.Seats, null)] = joining;
                owner._partyBySelection.Add(joining.Member.SelectionId, party);
                owner.SendPartyRealtime(party);
                using var notice = new PacketWriter(); notice.U16(worldUid); notice.Byte(0); notice.I32(targetUid);
                Notify(target.Member, NotificationType.ENUM_NOTIPACKET_RESPONSE_PEER, notice.ToArray());
                owner.SendPartyEndpoints(party);
                owner.BroadcastRecruitment(party, created ? (byte)0 : (byte)2);
                return 0;
            }
        }

        internal byte SetPartyInfo(NativePartySettings settings)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || _binding.InDungeon || !owner._inWorld.TryGetValue(_binding.SelectionId, out var view)) return 19;
                if (owner._partyBySelection.TryGetValue(_binding.SelectionId, out var current))
                {
                    if (current.Leader.Member.SelectionId != _binding.SelectionId) return 8;
                    current.Settings = settings;
                    owner.BroadcastRecruitment(current, 1); return 0;
                }
                var party = owner.CreateRecruitment(view, settings);
                if (party == null) return 4;
                owner.BroadcastRecruitment(party, 0); return 0;
            }
        }

        internal byte LeaveParty()
        {
            lock (owner._worldGate)
                return _binding != null && owner.LeaveRecruitment(_binding) ? (byte)0 : (byte)18;
        }

        internal byte RemovePartyMember(byte seat)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._partyBySelection.TryGetValue(_binding.SelectionId, out var party)) return 19;
                if (party.Leader.Member.SelectionId != _binding.SelectionId) return 8;
                if (seat >= party.Seats.Length || party.Seats[seat] is not { } target) return 4;
                if (party.Dungeon != null) return 1;
                SendParty(party, NotificationType.ENUM_NOTIPACKET_WALKOUT, [seat, 0]);
                return owner.LeaveRecruitment(target.Member) ? (byte)0 : (byte)4;
            }
        }

        internal byte[]? MovePartySeat(byte origin, byte direction)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._partyBySelection.TryGetValue(_binding.SelectionId, out var party) ||
                    party.Dungeon != null || party.Leader.Member.SelectionId != _binding.SelectionId) return null;
                if (origin >= party.Seats.Length || direction is not (1 or 3)) return [0, origin, direction];
                int destination = (origin + direction) % party.Seats.Length;
                (party.Seats[origin], party.Seats[destination]) = (party.Seats[destination], party.Seats[origin]);
                if (party.ManagerSeat == origin) party.ManagerSeat = destination;
                else if (party.ManagerSeat == destination) party.ManagerSeat = origin;
                owner.SendPartyRealtime(party);
                owner.SendPartyEndpoints(party);
                return [1, origin, (byte)destination];
            }
        }
    }

    private bool IsPartyInviteBlocked(WorldView target, WorldView sender) =>
        store?.BlocksCharacter(target.Account.Id, sender.Character.Character.Id) == true;
}
