using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeQuestClearSource(int Slot, int QuestId, int Trigger);
internal sealed record NativeQuestClearGeneratedItem(int QuestSlot, int QuestId, int Row, WorldItem Item);
internal sealed record NativeQuestClearPlan(int CharacterId, int DungeonId, byte Difficulty, string ArchiveHash,
    NativeQuestClearSource[] Sources, NativeQuestClearGeneratedItem[] Items);
internal sealed record NativeQuestClearReceipt(int CharacterId, int QuestSlot, int QuestId, int DestinationSlot,
    WorldItem CreatedItem, WorldItem StoredItem, int? LuckBefore, int? LuckAfter);
internal sealed record NativeQuestClearApplied(WorldState State, IReadOnlyList<NativeQuestClearReceipt> Receipts);

/// <summary>Quest::check_clear_item/get_clear_itemlist and the successful
/// AppendQuestClearItems insertion owner. Random creation is planned once;
/// applying a retained plan never redraws it during a transaction retry.</summary>
internal static class NativeQuestClearRewards
{
    private static NativeQuestClearSource[] Sources(WorldState state, NativeQuestCatalog quests, int dungeon, byte difficulty) =>
        state.ActiveQuests.Where(quest => quest.QuestId != 0 && quest.Trigger != 0
            && quests.Find(quest.QuestId) is { } definition
            && quest.AcceptedTrigger?.Matches(definition) != false
            && definition.HasClearReward(dungeon, difficulty))
            .OrderBy(quest => quest.Slot).Select(quest => new NativeQuestClearSource(quest.Slot, quest.QuestId, quest.Trigger)).ToArray();

    internal static NativeQuestClearPlan Generate(LoadedCharacter owner, int dungeon, byte difficulty,
        NativePvfArchive archive, NativeItemFactory factory)
    {
        if (dungeon <= 0 || difficulty > 4) throw new InvalidDataException("任务通关奖励的副本上下文无效。");
        var quests = NativeQuestCatalog.Load(archive); var items = NativeItemCatalog.For(archive);
        var sources = Sources(owner.State, quests, dungeon, difficulty);
        var generated = new List<NativeQuestClearGeneratedItem>();
        foreach (var source in sources)
        {
            var quest = quests.Find(source.QuestId)!;
            var requests = new List<(int Row, NativeItemDefinition Item, int Count)>();
            // Once any row passes check_clear_item, native get_clear_itemlist
            // visits all rows for this DGN, without another difficulty filter.
            for (int row = 0; row < quest.ClearRewards.Length; row++)
            {
                var reward = quest.ClearRewards[row];
                if (reward.DungeonId != dungeon || !items.Contains(reward.ItemId)) continue;
                var item = items.Get(reward.ItemId); int count = 0;
                if (item.Stackable)
                {
                    for (int attempt = 0; attempt < reward.Attempts; attempt++)
                        if (reward.Threshold >= factory.Random.GetRandInt(100)) count++;
                }
                else if (reward.Threshold >= factory.Random.GetRandInt(100)) count = 1;
                if (count > 0) requests.Add((row, item, count));
            }
            // All probability draws for one quest precede its make_item
            // calls; gear creation can advance the shared libc stream before
            // probability draws for the next actual quest slot.
            foreach (var request in requests)
                generated.Add(new(source.Slot, source.QuestId, request.Row,
                    factory.CreateDefaultForInventoryAttempt(request.Item, request.Count)));
        }
        return new(owner.Character.Id, dungeon, difficulty, archive.ContentHash, sources, generated.ToArray());
    }

    internal static NativeQuestClearApplied Apply(NativeQuestClearPlan? plan, LoadedCharacter owner,
        int dungeon, byte difficulty, NativePvfArchive archive)
    {
        if (plan == null && owner.State.ActiveQuests.Length == 0) return new(owner.State, []);
        var quests = NativeQuestCatalog.Load(archive); var sources = Sources(owner.State, quests, dungeon, difficulty);
        if (plan == null)
        {
            if (sources.Length != 0) throw new InvalidDataException("真实活动任务存在通关物品，须先保留原生抽样计划；未用空任务表替代。");
            return new(owner.State, []);
        }
        if (plan.CharacterId != owner.Character.Id || plan.DungeonId != dungeon || plan.Difficulty != difficulty
            || plan.ArchiveHash != archive.ContentHash || !sources.SequenceEqual(plan.Sources))
            throw new InvalidDataException("任务通关计划与真实角色、活动槽、触发值或已选PVF不符。");
        var catalog = NativeItemCatalog.For(archive); var state = owner.State; var receipts = new List<NativeQuestClearReceipt>();
        foreach (var generated in plan.Items)
        {
            if (!sources.Any(source => source.Slot == generated.QuestSlot && source.QuestId == generated.QuestId))
                throw new InvalidDataException("任务物品没有真实活动任务来源。");
            var quest = quests.Find(generated.QuestId)!;
            if (generated.Row < 0 || generated.Row >= quest.ClearRewards.Length)
                throw new InvalidDataException("任务物品原生记录序号无效。");
            var row = quest.ClearRewards[generated.Row]; var definition = catalog.Get(generated.Item.ItemId);
            if (row.DungeonId != dungeon || row.ItemId != generated.Item.ItemId || generated.Item.Count <= 0
                || definition.Stackable && generated.Item.Count > row.Attempts || !definition.Stackable && generated.Item.Count != 1)
                throw new InvalidDataException("任务成品与原生奖励记录或数量不符。");
            if (!LocalStore.TryInsertPreparedItems(state, [generated.Item], catalog, out var inserted)) continue;
            int? luckBefore = state.LuckPoint; var updated = inserted.State;
            if (!definition.Stackable)
            {
                var metadata = NativeItemDropCatalog.For(archive).Definitions[definition.Id];
                // Native CLuckPoint::UseLuckPoint ignores every rarity but2.
                // No initial value is invented for an unknown character.
                if (metadata.Rarity == 2)
                {
                    int point = state.LuckPoint ?? throw new InvalidDataException("稀有任务装备须真实角色幸运点；本次未提交经验或物品。");
                    int rate = NativeLuckRules.Load(archive).RareDeduction(owner.Character.Level,
                        Math.Abs(metadata.Grade - owner.Character.Level));
                    int target = unchecked(point - unchecked(point * rate) / 10000);
                    int after = unchecked(target - point) == 100000 ? 100000 : Math.Clamp(target, 0, 99999);
                    updated = updated with { LuckPoint = after };
                }
            }
            state = updated; int slot = inserted.Changed.Single().Slot;
            var stored = state.Items.Single(item => item.Location == "main" && item.Slot == slot);
            receipts.Add(new(owner.Character.Id, generated.QuestSlot, generated.QuestId, slot,
                generated.Item, stored, luckBefore, state.LuckPoint));
        }
        if (receipts.Count > byte.MaxValue) throw new InvalidDataException("任务通关物品成功记录超出原生单字节数量。");
        return new(state, receipts);
    }
}
