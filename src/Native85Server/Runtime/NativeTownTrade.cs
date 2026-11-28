using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed partial class NativeWorldSessions
{
    private sealed class TradeSession(WorldView first, WorldView second, NativePvfRuntime.Lease lease)
    {
        internal WorldView[] Participants { get; } = [first, second];
        internal NativeTradeOffer[] Offers { get; } = [new(first.Character.Character), new(second.Character.Character)];
        internal NativePvfRuntime.Lease Lease { get; } = lease;
        internal bool Locked => Offers.All(o => o.State is 1 or 3);
    }
    private readonly Dictionary<Guid, TradeSession> _trades = [];
    private readonly Dictionary<Guid, Guid> _tradeInvitations = [];

    private void EndTrade(TradeSession trade, NativeTradeReceipt[]? receipts = null)
    {
        for (int i = 0; i < trade.Participants.Length; i++)
        {
            var binding = trade.Participants[i].Member;
            _trades.Remove(binding.SelectionId);
            if (receipts != null) Notify(binding, NotificationType.ENUM_NOTIPACKET_FINISH_ITEMTRADE, NativeTradePackets.Result(receipts[i]));
            else
            {
                var offer = trade.Offers[i];
                using var cancelled = new PacketWriter();
                cancelled.U16(checked((ushort)(offer.Items.Count + (offer.Gold > 0 ? 1 : 0))));
                if (offer.Gold > 0) { cancelled.U16(0); cancelled.Byte(0); cancelled.U16(0); }
                foreach (var row in offer.Items)
                {
                    cancelled.U16((ushort)row.TradeSlot); cancelled.Byte(0); cancelled.U16((ushort)row.Source.Slot);
                }
                Notify(binding, NotificationType.ENUM_NOTIPACKET_CANCEL_ITEMTRADE, cancelled.ToArray());
            }
            binding.Queue.TryWrite(new NativeTradeInventoryReload(binding.SelectionId));
        }
        trade.Lease.Dispose();
    }

    private void LeaveTrade(Binding binding)
    {
        _tradeInvitations.Remove(binding.SelectionId);
        foreach (var pair in _tradeInvitations.Where(p => p.Value == binding.SelectionId).ToArray())
            _tradeInvitations.Remove(pair.Key);
        if (_trades.TryGetValue(binding.SelectionId, out var trade)) EndTrade(trade);
    }

    private byte TradeInvite(WorldView requester, WorldView target, int input)
    {
        if (_trades.ContainsKey(requester.Member.SelectionId) || _trades.ContainsKey(target.Member.SelectionId)) return 18;
        if (target.Member.InDungeon) return 19;
        if (target.SoloPlay || target.RejectTrade)
        {
            using var deny = new PacketWriter(); deny.Dstr(target.Character.Character.Name); deny.I32(target.SoloPlay ? 1 : 0); deny.I32(0);
            Notify(requester.Member, NotificationType.ENUM_NOTIPACKET_SOLOPLAY_REJECT_MSG, deny.ToArray()); return 0;
        }
        if (store!.BlocksCharacter(target.Account.Id, requester.Character.Character.Id)) return 77;
        using var invite = new PacketWriter(); invite.U16(requester.Member.WorldUid); invite.Byte(1);
        invite.I32(input); invite.I32(unchecked((int)requester.Character.State.CreatedUtc));
        _partyInvitations.Remove(target.Member.SelectionId);
        _tradeInvitations[target.Member.SelectionId] = requester.Member.SelectionId;
        Notify(target.Member, NotificationType.ENUM_NOTIPACKET_REQUEST_PEER, invite.ToArray());
        return 0;
    }

    internal sealed partial class Selection
    {
        internal bool InTrade
        {
            get { lock (owner._worldGate) return _binding != null && owner._trades.ContainsKey(_binding.SelectionId); }
        }
        internal byte TradePeer(ushort uid, int input, bool accept, NativePvfRuntime.Lease lease)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || _binding.InDungeon || !owner._inWorld.TryGetValue(_binding.SelectionId, out var me)) return 19;
                var other = owner._inWorld.Values.FirstOrDefault(v => v.Member.WorldUid == uid && v.Member.ServerGroup == serverGroup && v.Member.ChannelId == channelId);
                if (other == null || other.Member.SelectionId == _binding.SelectionId) return 3;
                if (owner._enchantMissions.ContainsKey(_binding.SelectionId) || owner._enchantMissions.ContainsKey(other.Member.SelectionId)) return 19;
                if (CurrentParty?.Dungeon != null || owner._partyBySelection.GetValueOrDefault(other.Member.SelectionId)?.Dungeon != null) return 19;
                if (!accept) return owner.TradeInvite(me, other, input);
                if (!owner._tradeInvitations.TryGetValue(_binding.SelectionId, out var inviter) || inviter != other.Member.SelectionId) return 255;
                owner._tradeInvitations.Remove(_binding.SelectionId);
                if (other.Member.InDungeon) return 19;
                if (owner._trades.ContainsKey(inviter) || owner._trades.ContainsKey(_binding.SelectionId)) return 18;
                var trade = new TradeSession(other, me, lease.Retain());
                owner._trades[inviter] = trade; owner._trades[_binding.SelectionId] = trade;
                using var notice = new PacketWriter(); notice.U16(worldUid); notice.Byte(1); notice.I32(input);
                notice.Byte(0); notice.I32(unchecked((int)me.Character.State.CreatedUtc));
                Notify(other.Member, NotificationType.ENUM_NOTIPACKET_RESPONSE_PEER, notice.ToArray());
                return 0;
            }
        }

        internal (byte Error, short Slot) MoveTradeItem(LoadedCharacter character, InventoryMoveRequest move)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._trades.TryGetValue(_binding.SelectionId, out var trade)) return (1, -1);
                if (trade.Locked || trade.Offers.Any(row => row.State == 3) || move.SourceCount <= 0) return (17, -1);
                int who = trade.Participants[0].Member.SelectionId == _binding.SelectionId ? 0 : 1;
                var offer = trade.Offers[who]; short slot; int quantity; WorldItem? item = null;
                bool add = move.DestinationSpace == 4 && move.SourceSpace == 0;
                if (!add && !(move.SourceSpace == 4 && move.DestinationSpace == 0)) return (17, -1);
                short actual;
                if (move.SourceSlot == 0)
                {
                    if (move.SourceItem != 0 || !add && move.DestinationSlot != 0) return (17, -1);
                    long next = (long)offer.Gold + (add ? move.SourceCount : -move.SourceCount);
                    if (next < 0 || next > character.State.Money) return (17, -1);
                    quantity = offer.Gold = (int)next; actual = slot = 0;
                }
                else if (add)
                {
                    item = character.State.Items.SingleOrDefault(i => i.Location == "main" && i.Slot == move.SourceSlot);
                    if (item?.UnlockAtUtc != null) return (213, -1);
                    if (item == null || item.ItemId != move.SourceItem || !LocalStore.CanOfferItem(item,
                        NativeItemCatalog.For(trade.Lease.Resources.Archive).Get(item.ItemId))) return (17, -1);
                    var existing = offer.Items.Find(row => row.Source.Slot == item.Slot);
                    if (existing != null && existing.Source != item) return (17, -1);
                    long next = (long)(existing?.Quantity ?? 0) + move.SourceCount;
                    if (next > item.Count) return (17, -1);
                    slot = existing?.TradeSlot ?? (short)Enumerable.Range(3, 24).FirstOrDefault(s => offer.Items.All(row => row.TradeSlot != s), -1);
                    if (slot < 0) return (17, -1);
                    if (existing != null) offer.Items.Remove(existing);
                    quantity = (int)next; actual = slot;
                    offer.Items.Add(new(slot, item, quantity));
                }
                else
                {
                    slot = move.SourceSlot;
                    var row = offer.Items.Find(o => o.TradeSlot == slot);
                    if (row == null || move.SourceItem != row.Source.ItemId || move.SourceCount > row.Quantity) return (17, -1);
                    offer.Items.Remove(row);
                    item = row.Source; quantity = row.Quantity - move.SourceCount; actual = checked((short)item.Slot);
                    if (quantity > 0) offer.Items.Add(row with { Quantity = quantity });
                }
                foreach (var side in trade.Offers) side.State = 0;
                Notify(trade.Participants[1-who].Member, NotificationType.ENUM_NOTIPACKET_CHANGE_ITEMTRADE_ITEM,
                    NativeTradePackets.Offer(slot, item, quantity));
                return (0, actual);
            }
        }

        internal byte ChangeTradeState(byte requested, long dayStart)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._trades.TryGetValue(_binding.SelectionId, out var trade)) return 1;
                int who = trade.Participants[0].Member.SelectionId == _binding.SelectionId ? 0 : 1;
                void Publish(int side, byte state)
                {
                    trade.Offers[side].State = state;
                    using var w = new PacketWriter(); w.U16(trade.Participants[side].Member.WorldUid); w.Byte(state);
                    foreach (var view in trade.Participants) Notify(view.Member, NotificationType.ENUM_NOTIPACKET_STATE_ITEMTRADE, w.ToArray());
                }
                switch (requested)
                {
                    case 0:
                    case 1:
                        if (trade.Locked || trade.Offers[who].State == 3) return 7;
                        if (requested == 1)
                        {
                            byte check = owner.ValidateTrade(trade, dayStart, false, out _);
                            if (check != 0) return check;
                        }
                        Publish(who, requested); return 0;
                    case 2: owner.EndTrade(trade); return 0;
                    case 3:
                        if (!trade.Locked || trade.Offers[who].State != 1) return 7;
                        if (trade.Offers[1-who].State != 3) { trade.Offers[who].State = 3; return 0; }
                        byte error = owner.ValidateTrade(trade, dayStart, true, out var receipts);
                        if (error != 0) { Publish(who, 0); Publish(1-who, 0); return error; }
                        owner.EndTrade(trade, receipts); return 0;
                    case 4:
                        if (!trade.Locked) return 7;
                        Publish(who, 0); Publish(1-who, 0); return 0;
                    default: return 1;
                }
            }
        }
    }

    private byte ValidateTrade(TradeSession trade, long dayStart, bool commit, out NativeTradeReceipt[] receipts) =>
        store!.ExchangeOffers(trade.Offers, trade.Lease.Resources, dayStart, commit, out receipts);
}
