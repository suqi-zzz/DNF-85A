using Native85Server.Data;

namespace Native85Server.Protocol;

internal sealed record NativeClearPresentationContext(int HellPartyPercent, bool ReturnParty, bool EventCharacterParty, bool DeathPenalty);

/// <summary>Only committed database results are accepted here. Preserve the
/// native pair-by-pair balances and item totals; never fabricate a full-bag
/// resynchronization as a replacement for the original reward publication.</summary>
internal static class DungeonRewardNotifications
{
    internal static NativeClearRewardPresentation? InitialPresentation(NativeDungeonClearPrepared committed,
        int accountId, int characterId, NativeClearPresentationContext context)
    {
        // NOTI35's quest rows carry additions, not absolute inventory totals.
        // Replaying an existing preparation must not apply those additions
        // a second time to the client's in-memory inventory either.
        if (!committed.Created) return null;
        var stored = committed.Stored;
        if (stored.Settled || stored.Document.Cards.Phase != 2)
            throw new InvalidDataException("结算首次展示必须来自已提交的奖励准备阶段。");
        var member = stored.Document.Members.SingleOrDefault(member => member?.AccountId == accountId && member.CharacterId == characterId)
            ?? throw new InvalidDataException("该角色不属于已准备的结算。");
        var quests = stored.Document.QuestItems.Where(item => item.CharacterId == characterId)
            .Select(item => new NativeQuestClearItem(checked((ushort)item.DestinationSlot), item.CreatedItem, 0, 0)).ToArray();
        return new(member.Experience, quests, stored.Document.Members.Select(member => member?.Normal).ToArray(), member.PaidCost,
            stored.Document.Members.Select(member => member?.Special).ToArray(), context.HellPartyPercent,
            context.ReturnParty, context.EventCharacterParty, context.DeathPenalty);
    }

    internal static IReadOnlyList<NativePacket> CardCost(NativeDungeonCardCommit committed)
    {
        if (committed.Change.ChargedGold == 0) return [];
        var owner = committed.Change.ChargedOwner ?? throw new InvalidDataException("已提交扣费缺少真实角色状态。");
        return [Update([InventoryPackets.UpdatedSlot(owner.State, new(0, 0, 0))])];
    }

    internal static IReadOnlyList<NativePacket> Cards(NativeDungeonCardCommit committed)
    {
        var packets = new List<NativePacket>();
        var change = committed.Change;
        if (change.PublishScore)
            packets.Add(new(1, (ushort)CommandType.ENUM_CMDPACKET_SCORE_SCROLL_STATE, [1]));
        if (change.PublishRights)
        {
            var members = committed.Stored.Document.Members.Select(member => member == null ? null
                : committed.Members.SingleOrDefault(owner => owner.Character.AccountId == member.AccountId
                    && owner.Character.Id == member.CharacterId)
                    ?? throw new InvalidDataException("已提交翻牌权限缺少该成员的事务快照。")).ToArray();
            packets.Add(new(1, (ushort)CommandType.ENUM_CMDPACKET_CARD_SELECT_RIGHT_STATE,
                DungeonRewardPackets.OrdinaryCardRights(members,change.Round.Champion)));
        }
        if (change.PublishCards)
            packets.Add(new(1, (ushort)CommandType.ENUM_CMDPACKET_SELECT_CARD,
                DungeonRewardPackets.SelectedCards(change.Round.CardRows())));
        return packets;
    }

    internal static IReadOnlyList<NativePacket> Payout(NativeDungeonClearPaid committed, int accountId, int characterId)
    {
        if (!committed.Stored.Settled) throw new InvalidDataException("奖励尚未提交，不能发布到账通知。");
        var owner = committed.Members.SingleOrDefault(member => member.Character.AccountId == accountId && member.Character.Id == characterId)
            ?? throw new InvalidDataException("领奖通知缺少真实角色归属。");
        var receipt = committed.Receipts.SingleOrDefault(receipt => receipt.AccountId == accountId && receipt.CharacterId == characterId)
            ?? throw new InvalidDataException("领奖通知缺少已提交凭据。");
        if (!committed.Applied) return []; // a receipt replay does not publish another grant
        var packets = new List<NativePacket>();
        foreach (var pair in receipt.Pairs)
        {
            // CParty::_putItemIntoUser emits MONEY_FULL before its item list.
            if (pair.RequestedGold > 0 && pair.RequestedGold > pair.GoldDelta)
            {
                using var full = new PacketWriter(); full.Byte(0); full.I32(pair.RequestedGold); full.I32(pair.GoldDelta);
                packets.Add(new(0, (ushort)NotificationType.ENUM_NOTIPACKET_MONEY_FULL, full.ToArray()));
            }
            var state = owner.State with { Money = pair.MoneyAfter, Items = pair.ItemsAfter };
            var rows = new List<byte[]>();
            if (pair.RequestedGold > 0) rows.Add(InventoryPackets.UpdatedSlot(state, new(0, 0, 0)));
            foreach (var item in pair.ItemsAfter.Where(i=>i.ItemSpace==0))
                rows.Add(InventoryPackets.UpdatedSlot(state, new(0, item.Slot, 0)));
            if (rows.Count != 0) packets.Add(Update(rows));
            foreach(var item in pair.ItemsAfter.Where(i=>i.ItemSpace==7))
                packets.Add(CreatureUpdate(state,item.Slot));
        }
        return packets;
    }

    internal static IReadOnlyList<NativePacket> ReconcileRecoveredPayout(NativeDungeonClearPaid committed, LoadedCharacter current)
    {
        if (!committed.Applied || !committed.Stored.Settled) return [];
        var receipt = committed.Receipts.SingleOrDefault(receipt => receipt.AccountId == current.Character.AccountId
            && receipt.CharacterId == current.Character.Id) ?? throw new InvalidDataException("恢复通知与当前已选角色归属不符。");
        // A queued recovery may be observed after another legitimate inventory
        // change. Reconcile only the affected slots from the current owned
        // state; do not reapply NOTI35's quest additions or old item totals.
        var items=receipt.Pairs.SelectMany(pair=>pair.ItemsAfter).ToArray();
        var slots = items.Where(item=>item.ItemSpace==0).Select(item=>item.Slot)
            .Concat(receipt.Pairs.Any(pair => pair.RequestedGold > 0) ? [0] : Array.Empty<int>()).Distinct().Order().ToArray();
        var packets=new List<NativePacket>();
        if(slots.Length!=0) packets.Add(Update(slots.Select(slot => InventoryPackets.UpdatedSlot(current.State, new(0, slot, 0))).ToArray()));
        foreach(int slot in items.Where(item=>item.ItemSpace==7).Select(item=>item.Slot).Distinct().Order())
            packets.Add(CreatureUpdate(current.State,slot));
        return packets;
    }

    private static NativePacket CreatureUpdate(WorldState state,int slot) =>
        new(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
            state.Items.Any(i=>i.Location=="creature" && i.Slot==slot)
                ? WorldPackets.CreatureFeedList(state,slot) : InventoryPackets.RemovedSlot(7,slot));

    private static NativePacket Update(IReadOnlyList<byte[]> rows)
    {
        using var writer = new PacketWriter(); writer.Byte(0); writer.U16(checked((ushort)rows.Count));
        foreach (var row in rows)
        {
            if (row.Length < 3 || row[0] != 0 || row[1] != 1 || row[2] != 0)
                throw new InvalidDataException("普通结算只能合并原生主背包单项记录。");
            writer.Bytes(row.AsSpan(3).ToArray());
        }
        return new(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST, writer.ToArray());
    }
}
