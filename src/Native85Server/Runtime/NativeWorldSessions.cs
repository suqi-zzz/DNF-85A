using System.Collections.Concurrent;
using System.Threading.Channels;
using Native85Server.Data;

namespace Native85Server.Runtime;

/// <summary>Route committed recovery work to the actual selected account and
/// character. The recipient event loop alone encodes/writes its own stream.</summary>
internal sealed class NativeWorldSessions
{
    private sealed record Binding(Guid Session, int CharacterId, int ServerGroup, int ChannelId,
        int Village, int Area, bool InDungeon, bool IsPvp, bool GateArea,
        ChannelWriter<NativeDungeonPublication> Queue);
    private readonly ConcurrentDictionary<int, Binding> _accounts = new();
    internal sealed class Selection(NativeWorldSessions owner, Guid session, int serverGroup, int channelId,
        bool initialIsPvp, ChannelWriter<NativeDungeonPublication> queue) : IDisposable
    {
        private int _account; private Binding? _binding;
        private bool _isPvp = initialIsPvp;
        internal bool TrySelect(int accountId, int characterId, int village, int area)
        {
            if (_binding != null || accountId <= 0 || characterId <= 0) return false;
            var binding = new Binding(session, characterId, serverGroup, channelId, village, area, false, _isPvp, false, queue);
            if (!owner._accounts.TryAdd(accountId, binding)) return false;
            _account = accountId; _binding = binding; return true;
        }
        internal void UpdateLocation(int village, int area, bool inDungeon, bool gateArea)
        {
            if (_binding is not { } binding) return;
            var updated = binding with { Village = village, Area = area, InDungeon = inDungeon, GateArea = gateArea };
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
        internal void Clear()
        {
            if (_binding == null) return;
            ((ICollection<KeyValuePair<int, Binding>>)owner._accounts).Remove(new(_account, _binding));
            _binding = null; _account = 0;
        }
        public void Dispose() => Clear();
    }
    internal Selection ForConnection(Guid session, int serverGroup, int channelId, bool isPvp,
        ChannelWriter<NativeDungeonPublication> queue) => new(this, session, serverGroup, channelId, isPvp, queue);

    internal void PublishMail(int accountId, int characterId)
    {
        if (_accounts.TryGetValue(accountId, out var binding) && binding.CharacterId == characterId)
            binding.Queue.TryWrite(new NativeMailPublication(characterId));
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
