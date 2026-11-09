using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record QuestActionResult(LoadedCharacter Loaded, byte Error, int Trigger)
{
    internal IReadOnlyList<ItemGrant> Granted { get; init; } = [];
    internal IReadOnlyList<NativeItemRemoval> Removed { get; init; } = [];
}
internal sealed record QuestFinishResult(LoadedCharacter Loaded, byte Error, int Experience,
    IReadOnlyList<ItemGrant> Granted, NativeQuestDefinition? Definition = null)
{
    internal IReadOnlyList<NativeItemRemoval> Consumed { get; init; } = [];
}
internal sealed partial class LocalStore
{
    internal QuestFinishResult FinishQuest(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeQuestCatalog catalog, NativeQuestRewardRules rules, QuestActionRequest request)
    {
        lock (_gate)
        {
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            QuestFinishResult Reject(byte error) => new(loaded, error, 0, []);
            var definition = catalog.Find(request.QuestId);
            var active = loaded.State.ActiveQuests.SingleOrDefault(quest => quest.QuestId == request.QuestId);
            if (request.Command != 34 || definition == null || active == null || active.Trigger != 0
                || (!definition.Repeatable && loaded.State.ClearedQuests[request.QuestId] != 0)
                || request.Multiplier != 1) return Reject(22);
            if (definition.RewardType != "[item]" || definition.HasComplexReward
                || definition.TriggerType is not ("[seeking]" or "[seek n meet npc]" or "[condition under clear]" or "[hunt monster]" or "[clear map]" or "[meet npc]"
                    or "[hunt enemy]" or "[use item]" or "[amplify item]"))
                throw new InvalidDataException("该任务的条件扣物或选择/特殊奖励尚待对应原生 owner，本次未领奖。");
            var deliver = definition.RewardsFor(loaded).ToList();
            var choices = definition.SelectableRewards.Where(item => item.Matches(loaded.Character)).ToArray();
            if (request.SelectedReward < -1 || request.SelectedReward >= choices.Length) return Reject(21);
            if (request.SelectedReward >= 0) deliver.Add(choices[request.SelectedReward]);
            var beforeReward = loaded.State;
            IReadOnlyList<NativeItemRemoval> consumed = [];
            if (definition.TriggerType is "[seeking]" or "[seek n meet npc]")
            {
                int length = definition.TriggerType == "[seek n meet npc]"
                    ? definition.Conditions.Length / 2 * 2 : definition.Conditions.Length;
                var needed = NativeItemPairs(definition.Conditions.Take(length).ToArray());
                if (!HasNativeEventItems(beforeReward, needed, NativeItemCatalog.For(archive))) return Reject(17);
                var removed = RemoveNativeEventItems(beforeReward, needed, NativeItemCatalog.For(archive));
                if (!removed.Complete || removed.Removed.Count is 0 or > byte.MaxValue) return Reject(17);
                beforeReward = removed.State; consumed = removed.Removed;
            }
            var reward = rules.Calculate(definition, loaded.Character.Level);
            var upgraded = NativeExperience.Add(loaded with { State = beforeReward }, reward.Experience, template, archive);
            var requested = new List<(int ItemId, int Count)>();
            foreach (var item in deliver)
            {
                if (item.ItemId > 0 && item.Count > 0) requested.Add((item.ItemId, item.Count));
            }
            // Preflight the complete new state before either database table
            // changes. A full page must not commit EXP, money or quest flags.
            if (!TryInsertNativeItems(upgraded.State, requested, NativeItemCatalog.For(archive), out var inserted)) return Reject(4);
            var grants = inserted.Changed.ToList();
            int moneyAdded = 0;
            foreach (var moneyReward in deliver.Where(item => item.ItemId == 0))
            {
                int amount = Math.Min(reward.Gold, Math.Max(0, rules.MoneyLimit(upgraded.Character.Level) - inserted.State.Money - moneyAdded));
                moneyAdded = checked(moneyAdded + amount); grants.Add(new(0, 0, amount));
            }
            if (grants.Count > byte.MaxValue) throw new InvalidDataException("任务插入物品记录超出原生回调数量范围。");
            byte[] cleared = (byte[])inserted.State.ClearedQuests.Clone();
            if (!definition.Repeatable) cleared[request.QuestId] = 1;
            var updated = inserted.State with
            {
                Money = checked(inserted.State.Money + moneyAdded),
                QuestPoints = checked(inserted.State.QuestPoints + definition.QuestPoint),
                QuestPieces = checked(inserted.State.QuestPieces + definition.QuestPiece),
                ClearedQuests = cleared,
                ActiveQuests = inserted.State.ActiveQuests.Where(quest => quest.QuestId != request.QuestId).ToArray()
            };
            ValidateWorldState(upgraded.Character, updated);
            using var db = Open(); using var transaction = db.BeginTransaction();
            using var command = db.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "UPDATE characters SET level=$level WHERE id=$id AND account_id=$account AND slot>=0 AND level=$before";
            command.Parameters.AddWithValue("$level", upgraded.Character.Level); command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$account", accountId); command.Parameters.AddWithValue("$before", loaded.Character.Level);
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("任务领奖角色事务竞争失败。");
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(upgraded with { State = updated }, 0, reward.Experience, grants, definition) { Consumed = consumed };
        }
    }
    internal QuestActionResult UpdateQuestTrigger(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeQuestCatalog catalog, QuestActionRequest request)
    {
        lock (_gate)
        {
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            var definition = catalog.Find(request.QuestId);
            var quest = loaded.State.ActiveQuests.SingleOrDefault(quest => quest.QuestId == request.QuestId);
            // Native check_quest_type_condition permits these ordinary
            // trigger families directly. Other families require inventory,
            // map/authentication or event context and are not made true here.
            if (request.Command != 33 || quest == null || definition == null || definition.TriggerType is not
                ("[seeking]" or "[condition under clear]" or "[hunt monster]" or "[meet npc]" or "[hunt enemy]" or "[amplify item]" or "[seek n meet npc]"))
                return new(loaded, 22, 0);
            int packed = ApplyQuestTrigger(quest.Trigger, request.TriggerFlags, request.Add);
            var updated = loaded.State with { ActiveQuests = loaded.State.ActiveQuests.Select(entry =>
                entry == quest ? entry with { Trigger = packed } : entry).ToArray() };
            ValidateWorldState(loaded.Character, updated);
            using var db = Open(); using var transaction = db.BeginTransaction();
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, packed);
        }
    }
    internal static int ApplyQuestTrigger(int packed, byte flags, bool add)
    {
        if (flags == 1) return checked(packed + 1);
        if (packed <= 0 && !add) return packed;
        uint low = (uint)packed & 511, middle = ((uint)packed >> 9) & 511, high = ((uint)packed >> 18) & 511;
        if (flags == 0)
        {
            if (add) return packed;
            // subTriggerState(0) decrements the first two physical u16
            // words, rather than the packed 27-bit value. Keep the high
            // word intact on a borrow, as in the native ABI.
            uint physical = unchecked((low | (middle << 16)) - 1);
            low = physical & 511; middle = (physical >> 16) & 511;
        }
        else
        {
            static uint Change(uint value, bool increment) => increment ? (value + 1) & 511 : value == 0 ? 0 : value - 1;
            if ((flags & 16) != 0) low = Change(low, add);
            if ((flags & 32) != 0) middle = Change(middle, add);
            if ((flags & 64) != 0) high = Change(high, add);
        }
        return (int)(low | (middle << 9) | (high << 18));
    }
    internal QuestActionResult ChangeQuest(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeQuestCatalog catalog, QuestActionRequest request)
    {
        lock (_gate)
        {
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            var definition = catalog.Find(request.QuestId);
            var existing = loaded.State.ActiveQuests.SingleOrDefault(quest => quest.QuestId == request.QuestId);
            if (definition == null || definition.Id is <= 0 or >= 30000 || request.Command is not (31 or 32)) return new(loaded, 1, 0);
            WorldState updated; int trigger = 0;
            IReadOnlyList<ItemGrant> granted = [];
            IReadOnlyList<NativeItemRemoval> removed = [];
            if (request.Command == 31)
            {
                if (existing != null || (!definition.Repeatable && loaded.State.ClearedQuests[definition.Id] != 0)) return new(loaded, 18, 0);
                if (!definition.CanAccept(loaded)) return new(loaded, 1, 0);
                var pending = MissingQuestDependItems(loaded.State, definition.GivenItems, NativeItemCatalog.For(archive));
                if (!TryInsertNativeItems(loaded.State, pending, NativeItemCatalog.For(archive), out var inserted)) return new(loaded, 17, 0);
                var acceptedState = inserted.State; granted = inserted.Changed;
                if (granted.Count > byte.MaxValue) return new(loaded, 17, 0);
                int slot = Enumerable.Range(0, 20).FirstOrDefault(slot => !loaded.State.ActiveQuests.Any(quest => quest.Slot == slot), -1);
                if (slot < 0) return new(loaded, 4, 0);
                trigger = definition.InitialTrigger();
                byte[] cleared = (byte[])acceptedState.ClearedQuests.Clone(); cleared[definition.Id] = 0;
                updated = acceptedState with { ActiveQuests = [..acceptedState.ActiveQuests, new(slot, definition.Id, trigger)], ClearedQuests = cleared };
            }
            else
            {
                if (existing == null || definition.CannotGiveUp) return new(loaded, 19, 0);
                var reclaimed = RemoveNativeEventItems(loaded.State, NativeItemPairs(definition.GivenItems), NativeItemCatalog.For(archive));
                // The native give-up owner clears the slot even when a
                // previously consumed dependency can no longer be reclaimed.
                // Commit its actual successful prefix, never invent a deletion.
                removed = reclaimed.Removed;
                updated = reclaimed.State with { ActiveQuests = reclaimed.State.ActiveQuests.Where(quest => quest.QuestId != request.QuestId).ToArray() };
            }
            ValidateWorldState(loaded.Character, updated);
            using var db = Open(); using var transaction = db.BeginTransaction();
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, trigger) { Granted = granted, Removed = removed };
        }
    }
}
