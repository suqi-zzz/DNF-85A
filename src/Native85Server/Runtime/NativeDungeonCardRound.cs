using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record NativeCardMember(int AccountId, int CharacterId, int NormalCost, int PaidCost,
    NativeCardReward PaidReward, byte MemberState)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GoldCardDisabled { get; init; }
    // Null is an ordinary card. Zero is a Champion Break card without a bonus buff.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ChampionBuff {get;init;}
    internal NativeCardMember PreviewPaid(WorldState state,NativeItemCatalog catalog,NativePaidCardCapacity capacity)
    {
        if(capacity.AllowOverflowMail) return this;
        var reward=PaidReward.Preview(state,catalog);
        if(capacity.RequireTwoEquipmentSlots && reward.Item is { Stackable:false } equipment)
        {
            int empty=catalog.Get(equipment.ItemId).StorageSlots(state.InventoryCapacity)
                .Count(slot=>!state.Items.Any(item=>item.Location=="main" && item.Slot==slot));
            if(empty<2) reward=reward with {Item=null};
        }
        return this with {PaidReward=reward};
    }
}
internal sealed record NativePaidCardCapacity(bool AllowOverflowMail, bool RequireTwoEquipmentSlots);
internal sealed record NativeCardRoundSnapshot(NativeCardMember?[] Members, byte[][] Owners,
    int Received, byte Phase, long? CardDeadlineMilliseconds, long? StageDeadlineMilliseconds);
internal sealed record NativeCardRoundChange(NativeDungeonCardRound Round, LoadedCharacter? ChargedOwner,
    int ChargedGold, bool PublishScore, bool PublishRights, bool PublishCards, bool Settle);

/// <summary>Immutable ordinary-card transitions from the native party owner.
/// A caller must commit the returned round and ChargedOwner in one transaction
/// before publishing a reply. This class neither writes records nor dispatches
/// success.</summary>
internal sealed class NativeDungeonCardRound
{
    private readonly NativeCardMember?[] _members;
    private readonly byte[][] _owners;
    private readonly int _received;
    internal byte Phase { get; }
    internal bool Champion=>_members.Any(m=>m?.ChampionBuff!=null);
    internal long? CardDeadlineMilliseconds { get; }
    internal long? StageDeadlineMilliseconds { get; }
    internal NativeCardRoundSnapshot Snapshot() => new(_members.ToArray(), _owners.Select(group => group.ToArray()).ToArray(),
        _received, Phase, CardDeadlineMilliseconds, StageDeadlineMilliseconds);
    internal static NativeDungeonCardRound Restore(NativeCardRoundSnapshot state)
    {
        ValidateMembers(state.Members);
        int mask = 0; for (int seat = 0; seat < 4; seat++) if (state.Members[seat] != null) mask |= 1 << seat;
        if (state.Phase is < 2 or > 5 || state.Owners is not { Length: 2 }
            || state.Owners.Any(group => group is not { Length: 4 }
                || group.Any(owner => owner != 255 && (owner > 3 || state.Members[owner] == null))
                || group.Where(owner => owner != 255).Distinct().Count() != group.Count(owner => owner != 255))
            || (state.Received & ~mask) != 0 || state.Phase == 4 && state.CardDeadlineMilliseconds == null
            || (state.Phase is 2 or 3) && state.StageDeadlineMilliseconds == null)
            throw new InvalidDataException("已存原生翻牌状态或归属无效。");
        var restored = new NativeDungeonCardRound(state.Members, state.Owners, state.Received, state.Phase,
            state.CardDeadlineMilliseconds, state.StageDeadlineMilliseconds);
        if (state.Phase == 5 && !restored.Complete(0)) throw new InvalidDataException("已完成的翻牌状态缺少普通牌归属。");
        return restored;
    }
    internal static void ValidateMembers(IReadOnlyList<NativeCardMember?> members)
    {
        if (members == null || members.Count != 4 || members.All(member => member == null)
            || members.Any(member => member != null && (member.AccountId <= 0 || member.CharacterId <= 0
                || member.NormalCost < 0 || member.PaidCost < 0 || member.PaidReward == null ||
                member.ChampionBuff.HasValue && (member.ChampionBuff<0 || member.PaidCost!=0 || member.GoldCardDisabled)))
            || members.OfType<NativeCardMember>().Select(m=>m.ChampionBuff.HasValue).Distinct().Count()!=1
            || members.Where(member => member != null).Select(member => member!.CharacterId).Distinct().Count()
                != members.Count(member => member != null))
            throw new InvalidDataException("普通翻牌缺少真实成员或已准备费用/奖励。");
    }
    private NativeDungeonCardRound(NativeCardMember?[] members, byte[][] owners, int received, byte phase, long? deadline, long? stageDeadline)
    {
        _members = members.ToArray(); _owners = owners.Select(group => group.ToArray()).ToArray();
        _received = received; Phase = phase; CardDeadlineMilliseconds = deadline;
        StageDeadlineMilliseconds = stageDeadline;
    }
    internal static NativeDungeonCardRound AfterRewardPreparation(INativeDungeonRun completedRun,
        IReadOnlyList<NativeCardMember?> members, long? nowMilliseconds = null)
    {
        if (!completedRun.CanReportResult)
            throw new InvalidDataException("普通翻牌必须绑定已完成副本、真实成员和已准备费用/奖励。");
        ValidateMembers(members);
        return new(members.ToArray(), [[255, 255, 255, 255], [255, 255, 255, 255]], 0, 2, null,
            checked((nowMilliseconds ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) + (completedRun.Scene.Aincrad ? 2000 : 30000)));
    }
    internal byte Owner(byte type, int card) => type < 2 && card is >= 0 and < 4
        ? _owners[type][card] : throw new InvalidDataException("翻牌索引无效。");
    private int MemberSeat(LoadedCharacter user) => Array.FindIndex(_members,
        member => member?.CharacterId == user.Character.Id && member.AccountId == user.Character.AccountId);
    private NativeCardRoundChange Unchanged() => new(this, null, 0, false, false, false, false);
    private (int Received, bool All) Receive(int seat)
    {
        int mask = 0; for (int at = 0; at < 4; at++) if (_members[at] != null) mask |= 1 << at;
        int received = _received | (1 << seat); bool all = (received & mask) == mask;
        return (all ? 0 : received, all);
    }
    private NativeDungeonCardRound Copy(byte? phase = null, int? received = null, long? deadline = null,
        byte[][]? owners = null, NativeCardMember?[]? members = null, long? stageDeadline = null) =>
        new(members ?? _members, owners ?? _owners, received ?? _received, phase ?? Phase,
            deadline ?? CardDeadlineMilliseconds, stageDeadline ?? StageDeadlineMilliseconds);

    internal NativeCardRoundChange ScoreScrolled(LoadedCharacter user, long? nowMilliseconds = null)
    {
        int seat = MemberSeat(user); if (seat < 0 || Phase == 5) return Unchanged();
        var received = Receive(seat); var next = Copy(received: received.Received);
        if (!received.All || Phase > 2) return new(next, null, 0, false, false, false, false);
        return new(next.Copy(phase: 3, stageDeadline: checked((nowMilliseconds ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) + 30000)),
            null, 0, true, false, false, false);
    }
    internal NativeCardRoundChange RightsShown(LoadedCharacter user, long nowMilliseconds)
    {
        int seat = MemberSeat(user); if (seat < 0 || Phase == 5) return Unchanged();
        var received = Receive(seat); var next = Copy(received: received.Received);
        if (!received.All || Phase > 3) return new(next, null, 0, false, false, false, false);
        return new(next.Copy(phase: 4, deadline: checked(nowMilliseconds + 4000)), null, 0, false, true, false, false);
    }
    private bool Complete(byte type) => Enumerable.Range(0, 4).All(seat => _members[seat] == null
        || _owners[type].Count(owner => owner == seat) == 1);

    internal NativeCardRoundChange Select(LoadedCharacter user, NativeCardSelectRequest request,
        NativeItemCatalog catalog, NativePaidCardCapacity capacity)
    {
        int seat = MemberSeat(user);
        if (seat < 0 || Phase > 4 || request.Type > 1 || request.Card > 3) return Unchanged();
        if(Champion && Phase!=4) return Unchanged();
        // The native dispatcher skips SetCardNumber when both groups are
        // already complete, but still completes the party receive barrier.
        if (Complete(0) && Complete(1))
        {
            var barrier = Receive(seat); var next = Copy(received: barrier.Received, phase: barrier.All ? (byte)5 : Phase);
            return new(next, null, 0, false, false, false, barrier.All);
        }
        if (_owners[request.Type].Contains((byte)seat) || _owners[request.Type][request.Card] != byte.MaxValue)
            return Unchanged();
        var member = _members[seat]!; int fee = request.Type == 0 ? member.NormalCost : member.PaidCost;
        if(request.Type==1 && member.GoldCardDisabled) return Unchanged();
        if (user.State.Money < fee) return Unchanged();
        var owners = _owners.Select(group => group.ToArray()).ToArray(); owners[request.Type][request.Card] = (byte)seat;
        var members = _members.ToArray();
        if (request.Type == 1) members[seat]=member.PreviewPaid(user.State,catalog,capacity);
        var received = Receive(seat); var selected = Copy(received: received.Received, owners: owners, members: members);
        bool settle = received.All && selected.Complete(0) && selected.Complete(1);
        if (settle) selected = selected.Copy(phase: 5);
        return new(selected, user with { State = user.State with { Money = user.State.Money - fee } }, fee,
            false, false, true, settle);
    }

    internal NativeCardRoundChange Expire(long nowMilliseconds)
    {
        if (Phase is 2 or 3)
        {
            if (StageDeadlineMilliseconds is not { } due || nowMilliseconds < due) return Unchanged();
            return Phase == 2
                ? new(Copy(phase: 3, stageDeadline: checked(nowMilliseconds + 30000)), null, 0, true, false, false, false)
                : new(Copy(phase: 4, deadline: checked(nowMilliseconds + 4000)), null, 0, false, true, false, false);
        }
        if (Phase == 5 || CardDeadlineMilliseconds is not { } deadline || nowMilliseconds < deadline) return Unchanged();
        var owners = _owners.Select(group => group.ToArray()).ToArray(); bool changed = !Complete(0);
        for (int card = 0; card < 4; card++)
        {
            if (owners[0][card] != byte.MaxValue) continue;
            int seat = Enumerable.Range(0, 4).FirstOrDefault(candidate => _members[candidate] != null
                && !owners[0].Contains((byte)candidate), -1);
            if (seat >= 0) owners[0][card] = (byte)seat;
        }
        // Only the free Champion Break lower row is auto-assigned on timeout.
        if(Champion)
            for(int seat=0;seat<4;seat++)
            {
                if(_members[seat]==null || owners[1].Contains((byte)seat)) continue;
                owners[1][Array.IndexOf(owners[1],byte.MaxValue)]=(byte)seat;
                changed=true;
            }
        return new(Copy(phase: 5, owners: owners), null, 0, false, false, changed, true);
    }
    internal IReadOnlyList<NativeCardSelectionRow> CardRows() => Enumerable.Range(0, 4).Select(card =>
        new NativeCardSelectionRow(_owners[0][card], _owners[1][card], _owners[1][card] == byte.MaxValue
            ? null : _members[_owners[1][card]]!.PaidReward, _members[card]?.MemberState ?? 0)
            {ChampionBuff=_owners[1][card]==byte.MaxValue ? 0 : _members[_owners[1][card]]!.ChampionBuff.GetValueOrDefault()}).ToArray();
}
