using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record QuestActionResult(LoadedCharacter Loaded, byte Error, int Trigger)
{
    internal IReadOnlyList<ItemGrant> Granted { get; init; } = [];
    internal IReadOnlyList<NativeItemRemoval> Removed { get; init; } = [];
}
internal sealed record QuestMoneyFull(int Requested, int Inserted);
internal sealed record QuestFinishResult(LoadedCharacter Loaded, byte Error, int Experience,
    IReadOnlyList<ItemGrant> Granted, NativeQuestDefinition? Definition = null)
{
    internal IReadOnlyList<NativeItemRemoval> Consumed { get; init; } = [];
    internal LoadedCharacter? ProgressBeforeQuestCompletion { get; init; }
    internal int PremiumExperience { get; init; }
    internal QuestMoneyFull? MoneyFull { get; init; }
}
internal sealed record UrgentQuestRequestResult(LoadedCharacter Loaded, byte Error, int? QuestId);
internal sealed partial class LocalStore
{
    internal LoadedCharacter SaveQuestNotify(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeQuestCatalog catalog, uint[] questIds)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (questIds.Length != 10 || questIds.Any(id => id != 0 && (id > int.MaxValue || catalog.Find((int)id) == null)))
                throw new InvalidDataException("任务提醒包含不存在的原生任务 ID。");
            var updated = loaded.State with { QuestNotify = questIds.ToArray() };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return loaded with { State = updated };
        }
    }

    internal UrgentQuestRequestResult RequestUrgentQuest(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, NativeQuestCatalog catalog)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (loaded.Character.Level is <= 26 or >= 85 || catalog.WaitingUrgentQuest(loaded.State) != null
                || catalog.Available(loaded).Any(quest => quest.IsEpicBlockerForUrgent(loaded)))
                return new(loaded, 1, null);
            var candidates = catalog.UrgentCandidates(loaded);
            if (candidates.Count == 0) return new(loaded, 4, null);
            var selected = candidates[Random.Shared.Next(candidates.Count)];
            var updated = loaded.State with { UrgentQuestIndex = selected.Id };
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, selected.Id);
        }
    }

    internal QuestFinishResult FinishQuest(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeQuestCatalog catalog, NativeQuestRewardRules rules, QuestActionRequest request, bool gmTurnIn = false)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            QuestFinishResult Reject(byte error) => new(loaded, error, 0, []);
            var definition = catalog.Find(request.QuestId);
            var active = loaded.State.ActiveQuests.SingleOrDefault(quest => quest.QuestId == request.QuestId);
            if (request.Command != 34 || definition == null || active == null || active.Trigger != 0
                || active.AcceptedTrigger?.Matches(definition) == false
                || (!definition.Repeatable && loaded.State.ClearedQuests[request.QuestId] != 0)
                || request.Multiplier <= 0 || (definition.Grade != 4 && request.Multiplier != 1)) return Reject(22);
            int multiplier = request.Multiplier;
            if (definition.RewardType is not ("[item]" or "[slot expansion]" or "[ridable]" or "[hell challenge]" or "[expert job]" or "[grow type]" or "[awakening type]" or "[title]" or "[creature evolution]")
                || !definition.ChecksOwnedItemIndex && !definition.ReportsPvpAction && definition.TriggerType is not ("[seeking]" or "[seek n meet npc]" or "[condition under clear]" or "[hunt monster]" or "[clear map]" or "[meet npc]" or "[pvp rank]"
                    or "[hunt enemy]" or "[use item]" or "[amplify item]" or "[disjoint item]" or "[custom quest]"))
                throw new InvalidDataException("该任务的条件扣物或选择/特殊奖励尚待对应原生 owner，本次未领奖。");
            var deliver = definition.RewardsFor(loaded).Select(item => item.ItemId == 0
                ? item : item with { Count = ScaleQuestQuantity(item.Count, multiplier) }).ToList();
            var choices = definition.SelectableRewardsFor(loaded.Character);
            if (request.SelectedReward < -1 || request.SelectedReward >= choices.Length) return Reject(21);
            if (request.SelectedReward >= 0)
            {
                var choice = choices[request.SelectedReward];
                deliver.Add(choice.ItemId == 0 ? choice
                    : choice with { Count = ScaleQuestQuantity(choice.Count, multiplier) });
            }
            var beforeReward = loaded.State;
            IReadOnlyList<NativeItemRemoval> consumed = [];
            if (!gmTurnIn && definition.TriggerType is ("[seeking]" or "[seek n meet npc]"))
            {
                int length = definition.TriggerType == "[seek n meet npc]"
                    ? definition.Conditions.Length / 2 * 2 : definition.Conditions.Length;
                var needed = ScaleQuestItemPairs(NativeItemPairs(definition.Conditions.Take(length).ToArray()), multiplier);
                if (!HasNativeEventItems(beforeReward, needed, NativeItemCatalog.For(archive))) return Reject(17);
                var removed = RemoveNativeEventItems(beforeReward, needed, NativeItemCatalog.For(archive));
                if (!removed.Complete || removed.Removed.Count is 0 or > byte.MaxValue) return Reject(17);
                beforeReward = removed.State; consumed = removed.Removed;
            }
            var now = _clock.GetUtcNow();
            int premiumRate = loaded.Character.GrowthContract(archive,now.ToUnixTimeSeconds())?.ExperiencePercent ?? 0;
            var reward = rules.Calculate(definition, loaded.Character.Level, loaded.State.HelpControlRatio,premiumRate,out int premiumBonus);
            var upgraded = NativeExperience.Add(loaded with { State = beforeReward }, reward.Experience, template, archive);
            // CUser::quest_reward restores stamina before sending the level-up USERINFO.
            if (upgraded.Character.Level > loaded.Character.Level && upgraded.State.Stamina < 100)
                upgraded = upgraded with { State = upgraded.State with { Stamina = 100 } };
            var requested = new List<(int ItemId, int Count)>();
            foreach (var item in deliver)
            {
                if (item.ItemId > 0 && item.Count > 0) requested.Add((item.ItemId, item.Count));
            }
            // Preflight the complete new state before either database table
            // changes. A full page must not commit EXP, money or quest flags.
            if (!TryInsertNativeItems(upgraded.State, requested, NativeItemCatalog.For(archive), out var inserted)) return Reject(4);
            var grants = inserted.Changed.ToList();
            int moneyAdded = 0, requestedMoney = 0;
            foreach (var moneyReward in deliver.Where(item => item.ItemId == 0))
            {
                requestedMoney = ScaleQuestQuantity(reward.Gold, multiplier);
                int amount = Math.Min(requestedMoney, Math.Max(0, rules.MoneyLimit(upgraded.Character.Level) - inserted.State.Money - moneyAdded));
                moneyAdded = checked(moneyAdded + amount); grants.Add(new(0, 0, amount));
            }
            if (grants.Count > byte.MaxValue) throw new InvalidDataException("任务插入物品记录超出原生回调数量范围。");
            long questPoints = (long)inserted.State.QuestPoints + Math.Max(0, definition.QuestPoint);
            long questPieces = (long)inserted.State.QuestPieces + Math.Max(0, definition.QuestPiece);
            if (questPoints is < 0 or > int.MaxValue || questPieces is < 0 or > int.MaxValue)
                throw new InvalidDataException($"任务 {definition.Id} 的点数或碎片奖励超出本地保存范围。");
            byte[] cleared = (byte[])inserted.State.ClearedQuests.Clone();
            if (!definition.Repeatable) cleared[request.QuestId] = 1;
            var updated = inserted.State with
            {
                Money = checked(inserted.State.Money + moneyAdded),
                QuestPoints = (int)questPoints,
                QuestPieces = (int)questPieces,
                ExpandedEquipmentSlots = (byte)(inserted.State.ExpandedEquipmentSlots |
                    (definition.EquipmentSlotReward switch { 21 => 1, 22 => 2, _ => 0 })),
                ClearedQuests = cleared,
                ActiveQuests = inserted.State.ActiveQuests.Where(quest => quest.QuestId != request.QuestId).ToArray(),
                UrgentQuestIndex = definition.Grade == 8 ? null : inserted.State.UrgentQuestIndex
            };
            if (definition.RewardType == "[expert job]")
            {
                if (definition.RewardData is not [>= 1 and <= 4] || upgraded.Character.Level < definition.MinimumLevel) return Reject(22);
                updated = NativeCharacterSkillGrants.For(archive).SetProfession(upgraded.Character,updated,definition.RewardData[0]);
            }
            if (definition.RewardType == "[creature evolution]")
            {
                if (definition.RewardData is not [> 0 and var species]) return Reject(22);
                var evolved = NativeCreatureCatalog.For(archive).Evolve(updated,species,definition.CreatureLevel);
                if (evolved == null) return Reject(22);
                updated = evolved;
            }
            var beforeGrowth = upgraded;
            if (definition.RewardType == "[title]" && definition.RewardData is [> 0, ..])
                updated = NativeTitleBook.For(archive).Award(updated,definition.RewardData[0],archive);
            if (definition.RewardType is "[grow type]" or "[awakening type]")
            {
                if (definition.RewardData is not [var value]) return Reject(22);
                int first = definition.RewardType == "[grow type]" ? value : upgraded.Character.FirstGrowType;
                int second = definition.RewardType == "[awakening type]" ? value : upgraded.Character.SecondGrowType;
                if (first is < 0 or > 5 || second is < 0 or > 2) return Reject(22);
                byte packed = checked((byte)((upgraded.Character.GrowType & 0x80) | first | second << 4));
                var changed = upgraded.Character with { GrowType = packed };
                updated = NativeCharacterSkillGrants.For(archive).ChangeGrowth(changed,template,updated);
                upgraded = upgraded with { Character = changed };
            }
            ValidateWorldState(upgraded.Character, updated);
            using var command = db.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "UPDATE characters SET level=$level,grow_type=$grow WHERE id=$id AND account_id=$account AND slot>=0 AND level=$before";
            command.Parameters.AddWithValue("$grow",upgraded.Character.GrowType);
            command.Parameters.AddWithValue("$level", upgraded.Character.Level); command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$account", accountId); command.Parameters.AddWithValue("$before", loaded.Character.Level);
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("任务领奖角色事务竞争失败。");
            bool mailSent = PostLevelQuestMail(db, transaction, loaded.Character.Level, upgraded, archive, now);
            if (definition.Mail is { Timing: not 0 } completionMail && definition.CanSendMail(upgraded))
                mailSent |= PostQuestMail(db, transaction, characterId, completionMail, archive, now);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            if (mailSent) QuestMailDelivered?.Invoke(accountId, characterId);
            return new(upgraded with { State = updated }, 0, reward.Experience, grants, definition)
            {
                Consumed = consumed,
                ProgressBeforeQuestCompletion = beforeGrowth,
                PremiumExperience = premiumBonus,
                MoneyFull = moneyAdded < requestedMoney ? new QuestMoneyFull(requestedMoney, moneyAdded) : null
            };
        }
    }
    private static int ScaleQuestQuantity(int count, int multiplier)
    {
        long scaled = (long)count * multiplier;
        if (count < 0 || multiplier <= 0 || scaled > int.MaxValue)
            throw new InvalidDataException("重复任务数量缩放超出原生正整数范围。");
        return (int)scaled;
    }
    private static (int ItemId, int Count)[] ScaleQuestItemPairs(
        IReadOnlyList<(int ItemId, int Count)> items, int multiplier)
        => items.Select(item => (item.ItemId, ScaleQuestQuantity(item.Count, multiplier))).ToArray();
    internal QuestActionResult UpdateQuestTrigger(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeQuestCatalog catalog, QuestActionRequest request, bool gmReady = false)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            var definition = catalog.Find(request.QuestId);
            var quest = loaded.State.ActiveQuests.SingleOrDefault(quest => quest.QuestId == request.QuestId);
            // Native check_quest_type_condition permits these ordinary
            // trigger families directly. Other families require inventory,
            // map/authentication or event context and are not made true here.
            if (request.Command != 33 || quest == null || definition == null || quest.AcceptedTrigger?.Matches(definition) == false)
                return new(loaded, 22, 0);
            int packed = 0;
            if (!gmReady)
            {
                if (definition.ChecksOwnedItemIndex)
                {
                    if (request.TriggerFlags != 1 && !OwnsQuestItemCandidate(loaded.State, definition.Conditions, NativeItemCatalog.For(archive)))
                        return new(loaded, 22, 0);
                }
                else if (definition.TriggerType=="[pvp rank]")
                {
                    if(request.TriggerFlags!=1 && (definition.Conditions.Length==0 || loaded.Character.PvpRecord.Grade<definition.Conditions[0]))
                        return new(loaded,22,0);
                }
                else if (!definition.ReportsPvpAction && definition.TriggerType is not
                    ("[seeking]" or "[condition under clear]" or "[hunt monster]" or "[meet npc]" or "[hunt enemy]" or "[amplify item]"
                        or "[disjoint item]" or "[custom quest]" or "[seek n meet npc]"))
                    return new(loaded, 22, 0);
                packed = ApplyQuestTrigger(quest.Trigger, request.TriggerFlags, request.Add);
            }
            var updated = loaded.State with { ActiveQuests = loaded.State.ActiveQuests.Select(entry =>
                entry == quest ? entry with { Trigger = packed } : entry).ToArray() };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, packed);
        }
    }
    internal static bool OwnsQuestItemCandidate(WorldState state, int[] candidates, NativeItemCatalog catalog)
    {
        if (candidates.Length == 0 || candidates.Any(id => id <= 0 || !catalog.Contains(id))) return false;
        foreach (var item in state.Items)
        {
            if (!candidates.Contains(item.ItemId)) continue;
            if (item.Location == "equipment" && item.Slot is >= 0 and < 27) return true;
            if (item.Location == "main" && (item.Slot is >= 3 and <= 8 ||
                catalog.Get(item.ItemId).StorageSlots(state.InventoryCapacity).Contains(item.Slot))) return true;
        }
        return false;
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
        NativePvfArchive archive, NativeQuestCatalog catalog, QuestActionRequest request, bool gmAccept = false)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (request.QuestId is <= 0 or >= 30000 || request.Command is not (31 or 32)) return new(loaded, 1, 0);
            var definition = catalog.Find(request.QuestId);
            QuestActionResult result;
            if (request.Command == 31)
            {
                if (definition == null) return new(loaded, 1, 0);
                result = PlanQuestAcceptance(loaded, archive, definition, gmAccept);
                if (result.Error != 0) return result;
            }
            else
            {
                var active = loaded.State.ActiveQuests.SingleOrDefault(quest => quest.QuestId == request.QuestId);
                if (active == null || definition?.CannotGiveUp == true)
                    return new(loaded, 19, 0);
                var items = NativeItemCatalog.For(archive);
                var reclaim = QuestDependenciesToReclaim(loaded.State, active, definition, items);
                var reclaimed = RemoveNativeEventItems(loaded.State, reclaim, items);
                // The native give-up owner clears the slot even when a
                // previously consumed dependency can no longer be reclaimed.
                // Commit its actual successful prefix, never invent a deletion.
                var updated = reclaimed.State with { ActiveQuests = reclaimed.State.ActiveQuests.Where(quest => quest.QuestId != request.QuestId).ToArray() };
                result = new(loaded with { State = updated }, 0, 0) { Removed = reclaimed.Removed };
            }
            ValidateWorldState(loaded.Character, result.Loaded.State);
            SaveWorldAndItems(db, transaction, characterId, result.Loaded.State); transaction.Commit();
            return result;
        }
    }

    private static QuestActionResult PlanQuestAcceptance(LoadedCharacter loaded, NativePvfArchive archive,
        NativeQuestDefinition definition, bool gmAccept = false)
    {
        var state = loaded.State;
        if (state.ActiveQuests.Any(quest => quest.QuestId == definition.Id)
            || !definition.Repeatable && state.ClearedQuests[definition.Id] != 0) return new(loaded, 18, 0);
        if (!gmAccept && !definition.CanAccept(loaded)) return new(loaded, 1, 0);
        var items = NativeItemCatalog.For(archive);
        var pending = MissingQuestDependItems(state, definition.GivenItems, items);
        if (!TryInsertNativeItems(state, pending, items, out var inserted) || inserted.Changed.Count > byte.MaxValue)
            return new(loaded, 17, 0);
        int slot = Enumerable.Range(0, 20).FirstOrDefault(slot => !state.ActiveQuests.Any(quest => quest.Slot == slot), -1);
        if (slot < 0) return new(loaded, 4, 0);
        int trigger = definition.InitialTrigger();
        byte[] cleared = (byte[])state.ClearedQuests.Clone(); cleared[definition.Id] = 0;
        var accepted = new WorldQuest(slot, definition.Id, trigger)
        {
            AcceptedDependencies = NativeItemPairs(definition.GivenItems).Select(item => new WorldQuestDependency(
                item.ItemId, item.Count, item.ItemId is 0 or 2 ? null : items.Get(item.ItemId).InventoryCategory)).ToArray(),
            AcceptedTrigger = new(definition.TriggerType, definition.TriggerSubtype, definition.Conditions.ToArray())
        };
        var updated = inserted.State with { ActiveQuests = [..state.ActiveQuests, accepted], ClearedQuests = cleared };
        return new(loaded with { State = updated }, 0, trigger) { Granted = inserted.Changed };
    }

    private static IReadOnlyList<(int ItemId, int Count)> QuestDependenciesToReclaim(WorldState state,
        WorldQuest quest, NativeQuestDefinition? definition, NativeItemCatalog items)
    {
        if (quest.AcceptedDependencies is not { } accepted)
            return definition == null ? [] : NativeItemPairs(definition.GivenItems);
        foreach (var dependency in accepted)
        {
            if (dependency.ItemId is 0 or 2) continue;
            var item = items.Get(dependency.ItemId);
            if (item.InventoryCategory != dependency.InventoryCategory || HasConflictingItemKind(state.Items, item))
                throw new InvalidDataException($"任务 {quest.QuestId} 的接取物品 {dependency.ItemId} 分类已变更，无法安全回收。");
        }
        return accepted.Select(dependency => (dependency.ItemId, dependency.Count)).ToArray();
    }

    /// <summary>
    /// Grants the class's first quest when the character has provably left the
    /// introduction without receiving it.
    ///
    /// The native client only hands out the opening quest through the NPC
    /// CMD31 flow reached from the tutorial chain. Two documented client
    /// branches end that chain with an empty quest log: <c>sub_1377730</c>
    /// skips CMD15 when the highest tutorial flag is already >= 31, and
    /// <c>sub_137AD50</c> sends CMD143(77) for out-of-sequence progress, which
    /// marks every flag complete. Either way the character is left finished
    /// with the tutorial but holding no quest.
    ///
    /// Explicit maintenance recovery is idempotent: it returns null when a
    /// quest is already active, when the opening quest
    /// was already cleared, or when the introduction is still in progress.
    /// "Left the introduction" is the same native flag condition the client
    /// uses (highest tutorial flag >= 31), so a character still inside the
    /// tutorial is never given content out of order.
    /// </summary>
    internal InitialQuestGrant? GrantInitialQuestIfMissing(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, NativeQuestCatalog catalog,
        NativeInitialQuestCatalog initialQuests)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (!HasLeftIntroduction(loaded.State)) return null;
            if (loaded.State.ActiveQuests.Length != 0) return null;
            int? questId = initialQuests.ForJob(loaded.Character.Job);
            if (questId is not int id) return null;
            var definition = catalog.Find(id)
                ?? throw new InvalidDataException($"首个任务 {id} 不在原生任务目录中。");
            if (definition.Id is <= 0 or >= 30000) throw new InvalidDataException($"首个任务 {id} 超出原生记事范围。");
            var accepted = PlanQuestAcceptance(loaded, archive, definition);
            if (accepted.Error == 17)
                throw new InvalidDataException($"首个任务 {id} 的依赖物品无法放入背包。");
            if (accepted.Error != 0) return null;
            var state = accepted.Loaded.State;
            ValidateWorldState(loaded.Character, state);
            SaveWorldAndItems(db, transaction, characterId, state); transaction.Commit();
            return new InitialQuestGrant(accepted.Loaded, id, state.ActiveQuests.Single().Slot, accepted.Trigger);
        }
    }

    /// <summary>
    /// True when the native introduction can no longer run for this character.
    /// The client gates the first-run dungeon on the highest tutorial flag
    /// being below 31 (<c>sub_1377730</c>), and flags 30/31 are the tutorial's
    /// own completion pair, so bit 31 set means the introduction is over.
    /// </summary>
    internal static bool HasLeftIntroduction(WorldState state) => (state.TutorialFlags & (1u << 31)) != 0;
}

internal sealed record InitialQuestGrant(LoadedCharacter Loaded, int QuestId, int Slot, int Trigger);
