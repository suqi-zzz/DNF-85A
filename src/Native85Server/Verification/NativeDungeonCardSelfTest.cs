using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDungeonCardSelfTest
{
    internal static void Run(NativePvfArchive archive, TutorialRun completed, LoadedCharacter fixture)
    {
        // All member/balance arrangements below are ISOLATED SYNTHETIC
        // contexts. No runtime account, balance or selection is modified.
        var catalog = NativeItemCatalog.For(archive); var factory = new NativeItemFactory(17, 1);
        var boots = factory.CreateDefault(catalog.Get(100260012), 1, 9);
        int fee = NativeClearRewardRules.Load(archive).GoldCardCommission(1);
        var first = fixture with { State = fixture.State with { Money = 1000 } };
        var second = first with { Character = first.Character with { Id = first.Character.Id + 10000 } };
        NativeCardMember?[] members = [new(first.Character.AccountId, first.Character.Id, 0, fee, new(26, boots), 1),
            new(second.Character.AccountId, second.Character.Id, 0, fee, new(51, null), 1), null, null];
        var ordinaryCapacity = new NativePaidCardCapacity(false, false);
        var initial = NativeDungeonCardRound.AfterRewardPreparation(completed, members);
        var firstScroll = initial.ScoreScrolled(first);
        Check(firstScroll.Round.Phase == 2 && !firstScroll.PublishScore
            && !firstScroll.Round.ScoreScrolled(first).PublishScore,
            "repeated messages from one actual seat cannot satisfy the other member's receive barrier");
        var score = firstScroll.Round.ScoreScrolled(second);
        Check(score.Round.Phase == 3 && score.PublishScore, "all actual members advance the score stage together");
        var rights = score.Round.RightsShown(first, 100).Round.RightsShown(second, 100);
        Check(rights.Round.Phase == 4 && rights.PublishRights && rights.Round.CardDeadlineMilliseconds == 4100,
            "actual rights completion starts the native four-second selection deadline");
        var insufficient = first with { State = first.State with { Money = fee - 1 } };
        Check(ReferenceEquals(rights.Round.Select(insufficient, new(1, 2), catalog, ordinaryCapacity).Round, rights.Round),
            "insufficient paid-card funds leave both ownership and round state unchanged");
        var normal = rights.Round.Select(first, new(0, 3), catalog, ordinaryCapacity);
        Check(normal.PublishCards && normal.ChargedGold == 0 && normal.Round.Owner(0, 3) == 0
            && ReferenceEquals(normal.Round.Select(second, new(0, 3), catalog, ordinaryCapacity).Round, normal.Round)
            && ReferenceEquals(normal.Round.Select(first, new(0, 1), catalog, ordinaryCapacity).Round, normal.Round),
            "card collisions and a member's repeated selection cannot change either normal ownership row");
        var paid = normal.Round.Select(first, new(1, 1), catalog, ordinaryCapacity);
        Check(paid.ChargedGold == fee && paid.ChargedOwner?.State.Money == 1000 - fee
            && paid.Round.CardRows()[1].PaidReward == members[0]!.PaidReward
            && paid.Round.Select(paid.ChargedOwner!, new(1, 2), catalog, ordinaryCapacity).ChargedOwner == null,
            "paid selection debits its actual owner's PVF fee once and retains that member's prepared pair independently of card position");
        var both = paid.Round.Select(second, new(0, 0), catalog, ordinaryCapacity).Round
            .Select(second, new(1, 2), catalog, ordinaryCapacity);
        Check(both.Round.Phase == 4 && !both.Settle,
            "both selected groups still respect the native party receive barrier");
        var settled = both.Round.Select(paid.ChargedOwner!, new(0, 3), catalog, ordinaryCapacity);
        Check(settled.Settle && settled.Round.Phase == 5 && settled.ChargedGold == 0 && settled.ChargedOwner == null
            && !settled.Round.Expire(10000).Settle && !settled.Round.Select(first, new(1, 1), catalog, ordinaryCapacity).Settle,
            "a final barrier message settles once without charging again; completed-round replays and timers do not settle twice");

        var timeoutMembers = members.Select(member => member == null ? null : member with { NormalCost = 17 }).ToArray();
        var timeout = NativeDungeonCardRound.AfterRewardPreparation(completed, timeoutMembers)
            .RightsShown(first, 100).Round.RightsShown(second, 100).Round;
        Check(ReferenceEquals(timeout.Expire(4099).Round, timeout), "the normal card timer cannot expire early");
        var expired = timeout.Expire(4100);
        Check(expired.Settle && expired.PublishCards && expired.Round.Phase == 5 && expired.Round.Owner(0, 0) == 0
            && expired.Round.Owner(0, 1) == 1 && Enumerable.Range(0, 4).All(card => expired.Round.Owner(1, card) == 255)
            && expired.ChargedGold == 0 && expired.ChargedOwner == null,
            "timeout fills only free normal positions in card/member order and never auto-buys or charges paid cards");

        var oneEmpty = first with { State = first.State with { Items = Enumerable.Range(3, 6).Concat(Enumerable.Range(9, 39))
            .Select(slot => boots with { Slot = slot }).ToArray() } };
        var single = NativeDungeonCardRound.AfterRewardPreparation(completed, [members[0], null, null, null]);
        var limited = single.Select(oneEmpty, new(1, 0), catalog, new(false, true));
        Check(limited.ChargedGold == fee && limited.Round.CardRows()[0].PaidReward?.Item == null,
            "the actual two-equipment-slot policy clears a paid item when only one native equipment-page slot is free");
        var overflow = oneEmpty with { State = oneEmpty.State with { Items = [..oneEmpty.State.Items, boots with { Slot = 48 }] } };
        Check(single.Select(overflow, new(1, 0), catalog, new(true, true)).Round.CardRows()[0].PaidReward?.Item == boots,
            "an explicitly supplied overflow-event policy preserves the prepared item for its mail owner rather than substituting another drop");
        Console.WriteLine("PASS 原生普通翻牌接收屏障、费用/位置归属、容量条件和超时状态计划；尚未接生产扣费/领奖事务");
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native card round selftest failed: " + operation); }
}
