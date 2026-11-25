using System.Collections.Concurrent;
using System.Threading.Channels;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

/// <summary>Route committed recovery work to the actual selected account and
/// character. The recipient event loop alone encodes/writes its own stream.</summary>
internal sealed class NativeWorldSessions(TimeProvider? clock = null, LocalStore? store = null, Action<string>? log = null)
{
    private sealed record Binding(Guid Session, Guid SelectionId, ushort WorldUid, int CharacterId, int ServerGroup, int ChannelId, int SchoolId,
        int Village, int Area, bool InDungeon, bool IsPvp, bool GateArea,
        ChannelWriter<NativeDungeonPublication> Queue)
    {
        internal Guid Visit { get; init; } = Guid.NewGuid();
    }
    private readonly ConcurrentDictionary<int, Binding> _accounts = new();
    private readonly ConcurrentDictionary<(int Group, int Channel), NativeMatchingQueue> _matching = new();
    private sealed record WorldView(Binding Member, LoadedCharacter Character, LocalAccount Account, byte Visibility);
    private readonly Dictionary<Guid, WorldView> _inWorld = [];
    private readonly object _worldGate = new();
    internal sealed class Selection(NativeWorldSessions owner, Guid session, int serverGroup, int channelId,
        bool initialIsPvp, ChannelWriter<NativeDungeonPublication> queue, ushort worldUid) : IDisposable
    {
        private int _account; private Binding? _binding;
        private bool _isPvp = initialIsPvp;
        internal NativeMatchingQueue Matching => owner.GetMatching((serverGroup, channelId));
        internal NativeMatchingQueue.Member MatchingMember()
        {
            var binding = _binding ?? throw new InvalidOperationException("决斗匹配需要已选角色。");
            return new(binding.SelectionId, worldUid, (type, body) =>
                queue.TryWrite(new NativeMatchingPublication(binding.SelectionId, type, body)))
            {
                SendRoomPacket = (token, packet) => queue.TryWrite(new NativePvpRoomPublication(binding.SelectionId, token, packet)),
                SendWinPoints = (token, wallet, grades) => queue.TryWrite(new NativePvpWalletPublication(binding.SelectionId, token, wallet, grades)),
                ReturnFromPvp = search => queue.TryWrite(new NativePvpReturn(binding.SelectionId, search))
            };
        }
        internal void LeaveMatching()
        {
            if (_binding != null && owner._matching.TryGetValue((serverGroup, channelId), out var matching))
                matching.Leave(_binding.SelectionId);
        }
        internal bool TrySelect(int accountId, int characterId, int village, int area, int schoolId = 0)
        {
            if (_binding != null || accountId <= 0 || characterId <= 0) return false;
            var binding = new Binding(session, Guid.NewGuid(), worldUid, characterId, serverGroup, channelId, schoolId, village, area, false, _isPvp, false, queue);
            if (!owner._accounts.TryAdd(accountId, binding)) return false;
            _account = accountId; _binding = binding; return true;
        }
        internal void UpdateLocation(int village, int area, bool inDungeon, bool gateArea)
        {
            if (_binding is not { } binding) return;
            if (inDungeon) LeaveMatching();
            if (binding.Village == village && binding.Area == area && binding.InDungeon == inDungeon && binding.GateArea == gateArea) return;
            var updated = binding with { Village = village, Area = area, InDungeon = inDungeon, GateArea = gateArea, Visit = Guid.NewGuid() };
            if (owner._accounts.TryUpdate(_account, updated, binding)) _binding = updated;
        }
        internal void UpdateChannelType(bool isPvp)
        {
            if (_isPvp == isPvp) return;
            _isPvp = isPvp;
            if (_binding is not { } binding) return;
            var updated = binding with { IsPvp = isPvp };
            if (owner._accounts.TryUpdate(_account, updated, binding)) _binding = updated;
        }
        internal bool IsCurrent(Guid selection) => _binding?.SelectionId == selection;

        internal byte[][] EnterWorld(LoadedCharacter character, LocalAccount account, byte visibility,
            ChannelDefinition channel, CharacterDisplayRules display)
        {
            var binding = _binding ?? throw new InvalidOperationException("进入世界需要已选角色。");
            lock (owner._worldGate)
            {
                var peers = owner._inWorld.Values.Where(v => v.Member.ServerGroup == serverGroup &&
                    v.Member.ChannelId == channelId).OrderBy(v => v.Member.WorldUid).ToArray();
                var existing = peers.Where(v => (v.Visibility & NativeGameOptionPackets.CharacterBaseVisible) != 0)
                    .Select(v => WorldPackets.Minimum(v.Character, v.Member.WorldUid, channel, v.Account, v.Visibility, display)).ToArray();
                var view = new WorldView(binding, character, account, visibility);
                owner._inWorld.Add(binding.SelectionId, view);
                if ((visibility & NativeGameOptionPackets.CharacterBaseVisible) != 0)
                {
                    var body = WorldPackets.Minimum(character, worldUid, channel, account, visibility, display);
                    foreach (var peer in peers)
                        peer.Member.Queue.TryWrite(new NativeUserInfoResponse(peer.Member.SelectionId, body));
                }
                return existing;
            }
        }

        internal void UpdateWorldView(LoadedCharacter character, byte visibility)
        {
            if (_binding is not { } binding) return;
            lock (owner._worldGate)
                if (owner._inWorld.TryGetValue(binding.SelectionId, out var view) &&
                    (!ReferenceEquals(view.Character, character) || view.Visibility != visibility))
                    owner._inWorld[binding.SelectionId] = view with { Character = character, Visibility = visibility };
        }

        internal bool CanReceive(NativeTownPositionPublication update) =>
            _binding?.Visit == update.RecipientVisit &&
            owner._accounts.TryGetValue(update.SourceAccount, out var source) && source.Visit == update.SourceVisit;

        internal void PublishTownPosition(byte[] body)
        {
            if (_binding is not { InDungeon: false, GateArea: false } source) return;
            foreach (var recipient in owner._accounts.Values)
                if (recipient.Session != source.Session && recipient.ServerGroup == source.ServerGroup &&
                    recipient.ChannelId == source.ChannelId && recipient.Village == source.Village && recipient.Area == source.Area &&
                    !recipient.InDungeon && !recipient.GateArea)
                    recipient.Queue.TryWrite(new NativeTownPositionPublication(recipient.Visit, _account, source.Visit, body));
        }

        private Binding? FindLocalUser(ushort uid) => uid is 0 or ushort.MaxValue ? null :
            owner._accounts.Values.FirstOrDefault(b => b.WorldUid == uid && b.ServerGroup == serverGroup && b.ChannelId == channelId);

        internal (Guid Selection, int Character)? PvpScoreTarget(ushort uid) =>
            FindLocalUser(uid) is { } target ? (target.SelectionId, target.CharacterId) : null;

        internal void RequestUserInfo(ushort targetUid, byte mode)
        {
            if (_binding is not { } requester || targetUid is 0 or ushort.MaxValue || mode > 1) return;
            var target = FindLocalUser(targetUid);
            target?.Queue.TryWrite(new NativeUserInfoRequest(target.SelectionId, mode,
                body => queue.TryWrite(new NativeUserInfoResponse(requester.SelectionId, body))));
        }
        internal void Clear()
        {
            if (_binding == null) return;
            LeaveMatching();
            lock (owner._worldGate)
            {
                if (owner._inWorld.Remove(_binding.SelectionId))
                {
                    using var leave = new PacketWriter();
                    leave.U16(worldUid);
                    var body = leave.ToArray();
                    foreach (var view in owner._inWorld.Values)
                        if (view.Member.ServerGroup == serverGroup && view.Member.ChannelId == channelId)
                            view.Member.Queue.TryWrite(new NativeMatchingPublication(view.Member.SelectionId, NotificationType.ENUM_NOTIPACKET_USER_LEAVE, body));
                }
            }
            ((ICollection<KeyValuePair<int, Binding>>)owner._accounts).Remove(new(_account, _binding));
            _binding = null; _account = 0;
        }
        public void Dispose() => Clear();
    }
    internal Selection ForConnection(Guid session, int serverGroup, int channelId, bool isPvp,
        ChannelWriter<NativeDungeonPublication> queue, ushort worldUid = 0) => new(this, session, serverGroup, channelId, isPvp, queue, worldUid);

    internal int SchoolUserCount(ChannelDefinition channel, int schoolId) => _accounts.Values.Count(binding =>
        binding.SchoolId == schoolId && binding.ServerGroup == channel.ServerGroup && binding.ChannelId == channel.ChannelId);

    internal int ChannelPopulation(ChannelDefinition channel) => _accounts.Values.Count(binding =>
        binding.ServerGroup == channel.ServerGroup && binding.ChannelId == channel.ChannelId);

    private NativeMatchingQueue GetMatching((int Group, int Channel) key) => _matching.GetOrAdd(key, channel =>
        new((type, body) => PublishChannel(channel, type, body), clock,
            awards => store!.SettleReportedPvp(awards, (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds()), log));

    private void PublishChannel((int Group, int Channel) channel, NotificationType type, byte[] body)
    {
        foreach (var binding in _accounts.Values)
            if (binding.ServerGroup == channel.Group && binding.ChannelId == channel.Channel)
                binding.Queue.TryWrite(new NativeMatchingPublication(binding.SelectionId, type, body));
    }

    internal void PublishMail(int accountId, int characterId)
    {
        if (_accounts.TryGetValue(accountId, out var binding) && binding.CharacterId == characterId)
            binding.Queue.TryWrite(new NativeMailPublication(characterId));
    }

    internal void PublishLimitedStock(int group, int product)
    {
        foreach (var binding in _accounts.Values)
            if (binding.ServerGroup == group)
                binding.Queue.TryWrite(new NativeLimitedStockChange(binding.SelectionId, product));
    }

    internal void PublishVisibleValues(int accountId, int characterId, byte[] body)
    {
        if (!_accounts.TryGetValue(accountId, out var source) || source.CharacterId != characterId) return;
        foreach (var pair in _accounts)
        {
            var recipient = pair.Value;
            if (pair.Key == accountId || recipient.ServerGroup != source.ServerGroup
                || recipient.ChannelId != source.ChannelId || recipient.InDungeon != source.InDungeon
                || recipient.IsPvp != source.IsPvp)
                continue;
            if (source.InDungeon)
            {
                // Dungeon membership/party seating is not represented by the
                // world-area registry; do not leak a party-local update.
                continue;
            }
            if (source.IsPvp || !source.GateArea && recipient.Village == source.Village && recipient.Area == source.Area)
                recipient.Queue.TryWrite(new NativeWorldVisibilityPublication((byte[])body.Clone()));
        }
    }
    internal void Publish(NativeDungeonCardCommit commit)
    {
        if (!commit.Change.PublishScore && !commit.Change.PublishRights && !commit.Change.PublishCards
            && commit.Change.ChargedGold == 0) return;
        foreach (var member in commit.Stored.Document.Members.OfType<NativeDungeonMemberPreparation>())
            if (_accounts.TryGetValue(member.AccountId, out var binding) && binding.CharacterId == member.CharacterId)
                binding.Queue.TryWrite(new NativeDungeonCardPublication(commit));
    }
    internal void Publish(NativeDungeonClearPaid payout)
    {
        if (!payout.Applied) return;
        foreach (var member in payout.Members)
            if (_accounts.TryGetValue(member.Character.AccountId, out var binding) && binding.CharacterId == member.Character.Id)
                binding.Queue.TryWrite(new NativeDungeonPayoutPublication(payout));
    }
}
