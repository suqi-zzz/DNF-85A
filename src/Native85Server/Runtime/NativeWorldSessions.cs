using System.Collections.Concurrent;
using System.Threading.Channels;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

/// <summary>Route committed recovery work to the actual selected account and
/// character. The recipient event loop alone encodes/writes its own stream.</summary>
internal sealed partial class NativeWorldSessions(TimeProvider? clock = null, LocalStore? store = null, Action<string>? log = null)
{
    private sealed record Binding(Guid Session, Guid SelectionId, ushort WorldUid, int CharacterId, int ServerGroup, int ChannelId, int SchoolId,
        int Village, int Area, bool InDungeon, bool IsPvp, bool GateArea,
        ChannelWriter<NativeDungeonPublication> Queue)
    {
        internal Guid Visit { get; init; } = Guid.NewGuid();
    }
    private readonly ConcurrentDictionary<int, Binding> _accounts = new();
    private readonly ConcurrentDictionary<(int Group, int Channel), NativeMatchingQueue> _matching = new();
    private sealed record WorldView(Binding Member, LoadedCharacter Character, LocalAccount Account, byte Visibility)
    {
        internal long ApcPotionUntil { get; init; }
        internal bool IntegratedPvp { get; init; }
        internal TownDisguise? Disguise { get; init; }
        internal NativeUdpReport Network { get; init; }
        internal bool SoloPlay { get; init; }
        internal bool RejectParty { get; init; }
        internal bool RejectTrade { get; init; }
        internal bool RejectGuild { get; init; }
        internal bool RejectMentor { get; init; }
    }
    private readonly Dictionary<Guid, WorldView> _inWorld = [];
    private readonly object _worldGate = new();
    private readonly ConcurrentDictionary<(int Group,int Channel),NativeChannelEffects> _effects=new();
    internal NativeChannelEffects Effects(ChannelDefinition channel) => Effects(channel.ServerGroup,channel.ChannelId);
    private NativeChannelEffects Effects(int group,int channel) => _effects.GetOrAdd((group,channel),
        key=>new(clock ?? TimeProvider.System,body=>PublishChannel(key,NotificationType.ENUM_NOTIPACKET_GLOBAL_EFFECT_INFO,body)));
    internal void DisposeEffects()
    {
        foreach(var state in _effects.Values) state.Dispose();
    }
    internal sealed partial class Selection(NativeWorldSessions owner, Guid session, int serverGroup, int channelId,
        bool initialIsPvp, ChannelWriter<NativeDungeonPublication> queue, ushort worldUid) : IDisposable
    {
        private int _account; private Binding? _binding;
        internal TownDisguise? Disguise { get; private set; }
        internal void SetDisguise(TownDisguise? value)
        {
            Disguise=value;
            lock(owner._worldGate)
                if(_binding!=null && owner._inWorld.TryGetValue(_binding.SelectionId,out var view))
                    owner._inWorld[_binding.SelectionId]=view with {Disguise=value};
        }
        private bool _isPvp = initialIsPvp;
        internal NativeMatchingQueue Matching => owner.GetMatching((serverGroup, channelId));
        internal void BroadcastLottery(byte[] body) => owner.PublishChannel((serverGroup,channelId),NotificationType.ENUM_NOTIPACKET_SERVER_BROADCAST,body);
        internal void RefreshPeerSchedules()
        {
            foreach(var peer in owner._accounts.Values)
                if(peer.ServerGroup==serverGroup && peer.Session!=session)
                    peer.Queue.TryWrite(new NativeScheduleRefresh(peer.SelectionId));
        }
        internal void BroadcastAincradFloor(int floor)
        {
            using var w=new PacketWriter();w.I32(0);w.I32(floor);
            var body=w.ToArray();
            foreach(var member in owner._accounts.Values)
                if(member.ServerGroup==serverGroup)
                    member.Queue.TryWrite(new NativeMatchingPublication(member.SelectionId,NotificationType.ENUM_NOTIPACKET_SAO_CURRENT_FLOOR,body));
        }
        internal void BroadcastVendingText(byte[] body) => owner.PublishChannel((serverGroup,channelId),NotificationType.ENUM_NOTIPACKET_MESSAGE,body);
        internal void PublishAltarEntryState()
        {
            foreach (var peer in owner._accounts.Values)
                if (peer.Session != session && peer.ServerGroup == serverGroup && peer.ChannelId == channelId)
                    Notify(peer, NotificationType.ENUM_NOTIPACKET_USER_STATE, [1,(byte)worldUid,(byte)(worldUid >> 8),1]);
        }
        internal bool InPvpRoom => _binding != null && _isPvp && Matching.InRoom(_binding.SelectionId);
        private HashSet<int> _excludedManagers=[];
        internal byte QuickJoin(NativePvpParticipant player,NativePvpBattleRules rules) =>
            Matching.QuickJoin(MatchingMember(),player,rules,_excludedManagers);
        internal NativeMatchingQueue.Member MatchingMember()
        {
            var binding = _binding ?? throw new InvalidOperationException("决斗匹配需要已选角色。");
            var excludedManagers=_excludedManagers;
            return new(binding.SelectionId, worldUid, (type, body) =>
                queue.TryWrite(new NativeMatchingPublication(binding.SelectionId, type, body)))
            {
                SendRoomPacket = (token, packet) => queue.TryWrite(new NativePvpRoomPublication(binding.SelectionId, token, packet)),
                SendWinPoints = (token, wallet, grades) => queue.TryWrite(new NativePvpWalletPublication(binding.SelectionId, token, wallet, grades)),
                ExcludeManager = id=>excludedManagers.Add(id),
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
            lock (owner._worldGate)
            {
                if (!owner._accounts.TryUpdate(_account, updated, binding)) return;
                _binding = updated;
                if (updated.InDungeon || updated.Village != binding.Village || updated.Area != binding.Area)
                {
                    owner.RemovePreparingStore(binding.SelectionId);
                    owner.ExitUpgradeRoom(binding);
                    owner.CloseMachine(binding.SelectionId);
                    owner.LeaveEnchant(binding,true);
                }
                if (owner._inWorld.TryGetValue(updated.SelectionId, out var view))
                {
                    owner._inWorld[updated.SelectionId] = view with { Member = updated,
                        ApcPotionUntil=binding.InDungeon && !inDungeon ? 0 : view.ApcPotionUntil };
                    owner.PublishExistingStores(updated);
                    VillageList(updated);
                }
            }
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
        internal Guid SelectionId => _binding!.SelectionId;

        internal byte[][] EnterWorld(LoadedCharacter character, LocalAccount account, byte visibility,
            ChannelDefinition channel, CharacterDisplayRules display)
        {
            var binding = _binding ?? throw new InvalidOperationException("进入世界需要已选角色。");
            lock (owner._worldGate)
            {
                var peers = owner._inWorld.Values.Where(v => v.Member.ServerGroup == serverGroup &&
                    v.Member.ChannelId == channelId).OrderBy(v => v.Member.WorldUid).ToArray();
                var existing = peers.Where(v => (v.Visibility & NativeGameOptionPackets.CharacterBaseVisible) != 0)
                    .Select(v => WorldPackets.Minimum(v.Character, v.Member.WorldUid, channel, v.Account, v.Visibility,
                        owner.WarDisplay(v.Member,display with {Disguise=v.Disguise}))).ToArray();
                var view = new WorldView(binding, character, account, visibility) { IntegratedPvp=channel.IntegratedPvp };
                owner._inWorld.Add(binding.SelectionId, view);
                if(owner._pcRoomRealms.Contains(serverGroup)) owner._pcRoomSessions.Add(binding.SelectionId);
                VillageList(binding);
                owner.PublishExistingStores(binding);
                owner.PublishUpgradeRoomList(binding);
                owner.PublishRecruitmentList(binding);
                owner.PublishFriendPresence(view, true);
                owner.PublishPvpBuddyPresence(view,true);
                if ((visibility & NativeGameOptionPackets.CharacterBaseVisible) != 0)
                {
                    var body = WorldPackets.Minimum(character, worldUid, channel, account, visibility, owner.WarDisplay(binding,display));
                    foreach (var peer in peers)
                        peer.Member.Queue.TryWrite(new NativeUserInfoResponse(peer.Member.SelectionId, body));
                }
                return existing;
            }
        }

        internal void UpdateWorldView(LoadedCharacter character, byte visibility, NativeUdpReport network = default,
            bool soloPlay = false, bool rejectParty = false, bool rejectTrade = false, bool rejectGuild = false,
            bool rejectMentor = false)
        {
            if (_binding is not { } binding) return;
            lock (owner._worldGate)
                if (owner._inWorld.TryGetValue(binding.SelectionId, out var view) &&
                    (!ReferenceEquals(view.Character, character) || view.Visibility != visibility || view.Network != network
                    || view.SoloPlay != soloPlay || view.RejectParty != rejectParty || view.RejectTrade != rejectTrade || view.RejectGuild != rejectGuild || view.RejectMentor != rejectMentor || view.Member != binding))
                    owner._inWorld[binding.SelectionId] = view with { Member = binding, Character = character,
                        Visibility = visibility, Network = network, SoloPlay = soloPlay, RejectParty = rejectParty, RejectTrade = rejectTrade, RejectGuild = rejectGuild, RejectMentor = rejectMentor };
        }

        internal bool CanReceive(NativeTownPositionPublication update) =>
            _binding?.Visit == update.RecipientVisit &&
            owner._accounts.TryGetValue(update.SourceAccount, out var source) && source.Visit == update.SourceVisit;

        internal void PublishCharacterAppearance(LoadedCharacter character, LocalAccount account, ChannelDefinition channel,
            byte visibility, CharacterDisplayRules display)
        {
            if (_binding == null) return;
            var body = WorldPackets.Minimum(character, worldUid, channel, account, visibility, display with {Disguise=Disguise});
            PublishCharacterAppearance(character,body);
        }

        internal void PublishCharacterAppearance(LoadedCharacter character,byte[] body)
        {
            if (_binding == null) return;
            lock (owner._worldGate)
            {
                if (owner._inWorld.TryGetValue(_binding.SelectionId, out var view))
                    owner._inWorld[_binding.SelectionId] = view with { Character = character };
                foreach (var peer in owner._inWorld.Values.Select(v => v.Member))
                    if (peer.Session != session && peer.ServerGroup == serverGroup && peer.ChannelId == channelId)
                        peer.Queue.TryWrite(new NativeUserInfoResponse(peer.SelectionId,body));
            }
        }

        internal void PublishTownPosition(byte[] body, NotificationType type = NotificationType.ENUM_NOTIPACKET_USER_POSITION)
        {
            if (_binding is not { InDungeon: false, GateArea: false } source) return;
            foreach (var recipient in owner._accounts.Values)
                if (recipient.Session != source.Session && recipient.ServerGroup == source.ServerGroup &&
                    recipient.ChannelId == source.ChannelId && recipient.Village == source.Village && recipient.Area == source.Area &&
                    !recipient.InDungeon && !recipient.GateArea)
                    recipient.Queue.TryWrite(new NativeTownPositionPublication(recipient.Visit, _account, source.Visit, type, body));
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
        internal void RequestTitleBook(ushort targetUid, NativeTitleBook rules)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || FindLocalUser(targetUid) is not { } target ||
                    !owner._inWorld.TryGetValue(target.SelectionId,out var view)) return;
                foreach (var page in NativeTitleBookPackets.List(view.Character.State,rules,targetUid))
                    Notify(_binding,NotificationType.ENUM_NOTIPACKET_TITLE_BOOK_LIST,page);
            }
        }
        internal void Clear()
        {
            LeaveWarRoom();
            LeaveMarble();
            Disguise=null;
            if (_binding == null) return;
            LeaveMatching();
            _excludedManagers=[];
            bool leftWorld;
            lock (owner._worldGate)
            {
                owner.LeaveRecruitment(_binding);
                owner.RemovePreparingStore(_binding.SelectionId, disconnect: true);
                owner.ExitUpgradeRoom(_binding);
                owner.CloseMachine(_binding.SelectionId);
                owner.LeaveTrade(_binding);
                owner.LeaveEnchant(_binding,true);
                owner.ReleaseGuildInvitations(_binding.SelectionId);
                owner.ForgetMentorRequests(_binding.SelectionId);
                if(CurrentInvasionFight is { } fight) FinishVillageFight(fight,false);
                owner._pcRoomSessions.Remove(_binding.SelectionId);
                if(owner._powerWars.TryGetValue(serverGroup,out var war)) war.Players.Remove(_binding.SelectionId);
                leftWorld=owner._inWorld.Remove(_binding.SelectionId, out var departing);
                if (departing!=null)
                {
                    owner.PublishFriendPresence(departing, false);
                    owner.PublishPvpBuddyPresence(departing,false);
                    if (departing.Character.State.GuildId != 0)
                    {
                        try { owner.DungeonStore.RecordGuildLogout(departing.Character.Character.Id); }
                        catch (Microsoft.Data.Sqlite.SqliteException ex) { owner.LogGuildLogoutError(ex); }
                    }
                    using var leave = new PacketWriter();
                    leave.U16(worldUid);
                    var body = leave.ToArray();
                    foreach (var view in owner._inWorld.Values)
                        if (view.Member.ServerGroup == serverGroup && view.Member.ChannelId == channelId)
                            view.Member.Queue.TryWrite(new NativeMatchingPublication(view.Member.SelectionId, NotificationType.ENUM_NOTIPACKET_USER_LEAVE, body));
                }
            }
            try
            {
                if(leftWorld) owner.RecordWorldExit(_binding.CharacterId);
            }
            finally
            {
                ((ICollection<KeyValuePair<int, Binding>>)owner._accounts).Remove(new(_account, _binding));
                _binding = null; _account = 0;
                _townChat = new();
            }
        }
        public void Dispose() => Clear();
    }
    internal Selection ForConnection(Guid session, int serverGroup, int channelId, bool isPvp,
        ChannelWriter<NativeDungeonPublication> queue, ushort worldUid = 0) => new(this, session, serverGroup, channelId, isPvp, queue, worldUid);

    internal int SchoolUserCount(ChannelDefinition channel, int schoolId) => _accounts.Values.Count(binding =>
        binding.SchoolId == schoolId && binding.ServerGroup == channel.ServerGroup && binding.ChannelId == channel.ChannelId);

    internal int ChannelPopulation(ChannelDefinition channel) => _accounts.Values.Count(binding =>
        binding.ServerGroup == channel.ServerGroup && binding.ChannelId == channel.ChannelId);

    internal byte FriendChannel(int characterId)
    {
        lock (_worldGate)
        {
            var target = _inWorld.Values.FirstOrDefault(view => view.Character.Character.Id == characterId);
            return target == null ? byte.MaxValue : checked((byte)target.Member.ChannelId);
        }
    }

    private void LogGuildLogoutError(Exception ex) => log?.Invoke($"GUILD_LOGOUT {ex.Message}");
    private void RecordWorldExit(int characterId) => store?.RecordWorldExit(characterId);

    internal Dictionary<int, byte> GuildChannels(int group, int guild)
    {
        lock (_worldGate)
            return _inWorld.Values.Where(v => v.Member.ServerGroup == group && v.Character.State.GuildId == guild)
                .ToDictionary(v => v.Member.CharacterId, v => checked((byte)v.Member.ChannelId));
    }

    private void PublishFriendPresence(WorldView subject, bool online)
    {
        if (store == null) return;
        var character = subject.Character.Character;
        var type = online ? NotificationType.ENUM_NOTIPACKET_BUDDY_IN : NotificationType.ENUM_NOTIPACKET_BUDDY_OUT;
        foreach (var observer in store.FriendObservers(character))
        {
            var recipient = _inWorld.Values.FirstOrDefault(view => view.Member.CharacterId == observer.Character);
            if (recipient == null) continue;
            using var body = new PacketWriter();
            body.Byte(checked((byte)subject.Member.ChannelId)); body.I32(character.Id); body.Dstr(character.Name);
            body.Byte((byte)(observer.Blocked ? 1 : 0));
            recipient.Member.Queue.TryWrite(new NativeMatchingPublication(recipient.Member.SelectionId, type, body.ToArray()));
        }
    }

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
