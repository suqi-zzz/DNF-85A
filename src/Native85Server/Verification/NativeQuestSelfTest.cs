using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeQuestSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, NativeQuestCatalog catalog)
    {
        var throttleTime = new QuestThrottleTime();
        var throttle = new NativeQuestRewardThrottle(throttleTime);
        Check(throttle.TryAcquire() && throttle.TryAcquire() && !throttle.TryAcquire(),
            "native quest reward owner allows two submissions, then rejects the third inside one second");
        throttleTime.Advance(1000);
        Check(!throttle.TryAcquire(), "native quest reward window remains active at exactly one second");
        throttleTime.Advance(1);
        Check(throttle.TryAcquire() && throttle.TryAcquire() && !throttle.TryAcquire(),
            "native quest reward throttle resets only after the one-second window expires");

        Directory.CreateDirectory(directory); string path = Path.Combine(directory, "native85.db");
        VerifyQuestMail(archive, directory, templates[0], catalog);
        VerifyHellChallenge(archive, directory, templates[1], catalog);
        VerifyEquipmentSlotQuests(archive, directory, templates[0], catalog);
        var store = new LocalStore(path); var account = store.Login("quest-regression", 20, 1);
        Check(store.Create(account, "QuestGirl"u8.ToArray(), templates[11]) == 0, "create quest fixture");
        var role = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, role.Id, templates[11], archive);
        var itemIndexQuest = catalog.Find(4805)
            ?? throw new InvalidDataException("The PVF item-index quest is missing.");
        var indexedItem = itemIndexQuest.Conditions.First();
        var indexItems = NativeItemCatalog.For(archive);
        Check(itemIndexQuest.ChecksOwnedItemIndex
            && LocalStore.OwnsQuestItemCandidate(initial.State with
                { Items = [..initial.State.Items, new WorldItem("main", 9, indexedItem, 1, 0)] },
                itemIndexQuest.Conditions, indexItems)
            && LocalStore.OwnsQuestItemCandidate(initial.State with
                { Items = [..initial.State.Items, new WorldItem("main", 3, indexedItem, 1, 0)] },
                itemIndexQuest.Conditions, indexItems)
            && !LocalStore.OwnsQuestItemCandidate(initial.State with
                { Items = [..initial.State.Items, new WorldItem("main", 49, indexedItem, 1, 0)] },
                itemIndexQuest.Conditions, indexItems)
            && !LocalStore.OwnsQuestItemCandidate(initial.State with
                { Items = [..initial.State.Items, new WorldItem("creature", 189, indexedItem, 1, 0, true, 9999999)] },
                itemIndexQuest.Conditions, indexItems)
            && !LocalStore.OwnsQuestItemCandidate(initial.State with
                { Items = [..initial.State.Items, new WorldItem("main", 9, indexedItem, 1, 0)] },
                [indexedItem, int.MaxValue], indexItems),
            "the PVF get-item-check-index condition requires a valid candidate in its native equipment, quick-slot, or owned inventory range");
        var initialCandidates = ReadAcceptable(QuestPackets.AcceptableList(initial, catalog));
        Check(initialCandidates.Contains(4634) && !initialCandidates.Contains(4635),
            "fresh slayer receives the PVF-owned first NPC quest while its prerequisite-locked successor stays hidden");
        var openingQuest = catalog.Find(4634)!;
        foreach (byte job in templates.Keys)
        {
            var actor = initial with { Character = initial.Character with { Job = job, GrowType = 0x11 } };
            var targetQuest = openingQuest with { Targets = [new(job, 1, -1)] };
            Check(targetQuest.CanAccept(actor) && !(targetQuest with { JobChangeQuest = 1 }).CanAccept(actor)
                && !(targetQuest with { Targets = [new(job, 1, 1)] }).CanAccept(actor)
                && (targetQuest with { Targets = [new(job, -1, 1)] }).CanAccept(actor)
                && (targetQuest with { JobChangeQuest = 10, Targets = [new(job, 2, 1)] }).CanAccept(actor)
                && !(targetQuest with { JobChangeQuest = 20, Targets = [new((job + 1) % 12, 2, 1)] }).CanAccept(actor),
                $"job {job}: native job-change modes and wildcard targets use the quest eligibility reader");
        }
        Check(openingQuest.NpcIndex == 2 && catalog.Available(initial).All(quest => quest.Grade is >= 0 and <= 6)
            && catalog.Available(initial).Any(quest => quest.Id == 4634),
            "NOTI21 candidates follow the native NPC-index and grade-selector set for Seria");
        foreach (int gatedType in new[] { 1, 2 })
        {
            var gatedDefinition = openingQuest with { QuestType = gatedType };
            Check(!gatedDefinition.CanAccept(initial) && !gatedDefinition.CanAppearInNpcList(initial, false),
                $"quest type {gatedType} stays unavailable until its native revenge/schedule admission owner is present");
        }
        Check(!catalog.Find(4634)!.CanAppearInNpcList(
                initial with { State = initial.State with { ClearedQuests = Completed(4634) } },
                selectorRepeatsCleared: false),
            "non-repeatable NPC selector omits a quest after its PVF completion bit is set");
        QuestActionResult Change(ushort command, ushort quest) =>
            store.ChangeQuest(account.Id, role.Id, templates[11], archive, catalog, new(command, quest));
        Check(Change(31, 4635).Error == 1 && Change(31, 65535).Error == 1,
            "missing prerequisites and unknown quest IDs cannot grant progress");
        var accepted = Change(31, 4634);
        Check(accepted.Error == 0 && accepted.Trigger == 1 && accepted.Loaded.State.ActiveQuests.Single()
                is { Slot: 0, QuestId: 4634, Trigger: 1, AcceptedDependencies.Length: 0 }
            && accepted.Loaded.State.Items.SequenceEqual(initial.State.Items), "accept real first quest without unrelated inventory changes");
        using (var meetNpcRequest = new PacketWriter())
        {
            meetNpcRequest.U16(33); meetNpcRequest.U16(4634); meetNpcRequest.Byte(0);
            meetNpcRequest.Bytes(Enumerable.Range(0, 11).Select(value => (byte)(0xA0 + value)).ToArray());
            var parsed = QuestPackets.ReadAction(meetNpcRequest.ToArray());
            Check(parsed == new QuestActionRequest(33, 4634, 0, false, -1, 1),
                "native CMD33 echo/quest/zero-flag grammar accepts the bounded nonzero cipher tail");
        }
        Check(ReadAcceptable(QuestPackets.AcceptableList(accepted.Loaded, catalog)).Contains(4634),
            "native quest candidate notification remains independent from the CMD4 active quest slot");
        byte[] ack = QuestPackets.ActionResult(31, 4634, accepted.Trigger, accepted.Error);
        Check(ack.Length == 8 && ack[0] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(1)) == 4634
            && BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(3)) == 1 && ack[7] == 0, "native accept ACK field layout");
        Check(Change(31, 4634).Error == 18, "active quest cannot be accepted twice");
        var reopened = new LocalStore(path).LoadCharacter(account.Id, role.Id, templates[11], archive);
        byte[] selected = LobbyPackets.SelectResult(reopened, account.CreatedUtc, 42, 0);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(selected.AsSpan(22)) == 4634
            && BinaryPrimitives.ReadInt32LittleEndian(selected.AsSpan(24)) == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(selected.AsSpan(28)) == ushort.MaxValue,
            "re-login publishes persisted quest ID and trigger in the exact CMD4 slot");
        var completedCondition = store.UpdateQuestTrigger(account.Id, role.Id, templates[11], archive, catalog, new(33, 4634));
        Check(completedCondition.Error == 0 && completedCondition.Trigger == 0
            && new LocalStore(path).LoadCharacter(account.Id, role.Id, templates[11], archive).State.ActiveQuests.Single().Trigger == 0,
            "native meet-NPC condition update persists without marking its reward complete");
        byte[] triggerAck = QuestPackets.ActionResult(33, 4634, completedCondition.Trigger, completedCondition.Error);
        Check(triggerAck.Length == 7 && triggerAck[0] == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(triggerAck.AsSpan(1)) == 4634
            && BinaryPrimitives.ReadInt32LittleEndian(triggerAck.AsSpan(3)) == 0,
            "native CMD33 success ACK serializes status, quest ID and signed 32-bit trigger in VM order");
        var repeatedCondition = store.UpdateQuestTrigger(account.Id, role.Id, templates[11], archive, catalog, new(33, 4634));
        Check(repeatedCondition.Error == 0 && repeatedCondition.Trigger == 0
            && QuestPackets.ActionResult(33, 4634, repeatedCondition.Trigger, repeatedCondition.Error).SequenceEqual(triggerAck),
            "replayed zero-flag meet-NPC trigger is an idempotent native success");
        var missingQuest = store.UpdateQuestTrigger(account.Id, role.Id, templates[11], archive, catalog, new(33, 65535));
        Check(missingQuest.Error == 22 && QuestPackets.ActionResult(33, 65535, missingQuest.Trigger, missingQuest.Error)
            .SequenceEqual(new byte[] { 0, 22 }),
            "CMD33 without an active quest slot returns the native error-22 ACK without progression");
        Check(Change(31, 65535).Error == 1, "unknown quest IDs remain rejected");
        Check(LocalStore.ApplyQuestTrigger(1 << 18, 0, false) == ((1 << 18) | 511 | (511 << 9))
            && LocalStore.ApplyQuestTrigger(511, 16, true) == 0
            && LocalStore.ApplyQuestTrigger(1, 16, false) == 0,
            "quest trigger selectors retain native physical-word borrow and nine-bit wrapping");
        Check(Change(32, 4634).Error == 0 && Change(32, 4634).Error == 19
            && store.LoadCharacter(account.Id, role.Id, templates[11], archive).State.ActiveQuests.Length == 0,
            "give-up releases the actual quest slot and preserves completed-quest flags");
        var rules = NativeQuestRewardRules.Load(archive);
        Change(31, 4634);
        Check(store.FinishQuest(account.Id, role.Id, templates[11], archive, catalog, rules, new(34, 4634)).Error == 22,
            "unmet quest condition cannot award any items or experience");
        store.UpdateQuestTrigger(account.Id, role.Id, templates[11], archive, catalog, new(33, 4634));
        var beforeFirstReward = store.LoadCharacter(account.Id, role.Id, templates[11], archive);
        var expectedRewards=catalog.Find(4634)!.RewardsFor(beforeFirstReward).Where(r=>r.ItemId>0).ToArray();
        var rewardEquipment=expectedRewards.Select(r=>NativeItemCatalog.For(archive).Get(r.ItemId)).Single(d=>!d.Stackable);
        PersistRepeatState(role.Id, beforeFirstReward.State with { Stamina = 25 });
        var finished = store.FinishQuest(account.Id, role.Id, templates[11], archive, catalog, rules, new(34, 4634));
        Check(finished.Error == 0 && finished.Experience == 156 && finished.Loaded.State.Stamina == 25
            && finished.Loaded.State.ClearedQuests[4634] == 1
            && finished.Loaded.State.ActiveQuests.Length == 0 && expectedRewards.All(r=>
                finished.Loaded.State.Items.Where(i=>i.Location=="main" && i.ItemId==r.ItemId).Sum(i=>i.Count)-
                beforeFirstReward.State.Items.Where(i=>i.Location=="main" && i.ItemId==r.ItemId).Sum(i=>i.Count)==r.Count),
            "first quest awards the actual PVF items and EXP in the same completion transaction");
        Check(ReadAcceptable(QuestPackets.AcceptableList(finished.Loaded, catalog)).Contains(4635),
            "finishing the NPC quest publishes its newly unlocked PVF successor");
        byte[] finishAck = QuestPackets.FinishResult(4634, finished);
        var actualEquipment = finished.Loaded.State.Items.Single(item => item.ItemId == rewardEquipment.Id);
        int equipmentGrant = finished.Granted.Select((item, at) => (item, at)).Single(pair => pair.item.ItemId == rewardEquipment.Id).at;
        Check(actualEquipment.Identity != null
            && BinaryPrimitives.ReadInt32LittleEndian(finishAck.AsSpan(10 + equipmentGrant * 17 + 6)) == actualEquipment.AdditionalInfo
            && new LocalStore(path).LoadCharacter(account.Id, role.Id, templates[11], archive).State.Items.Single(item => item.ItemId == rewardEquipment.Id) == actualEquipment,
            "real quest equipment creation, callback seed and committed/reloaded intrinsic data agree");
        Check(finishAck[0] == 1 && finishAck[3] == 4 && BinaryPrimitives.ReadInt32LittleEndian(finishAck.AsSpan(4)) == 156
            && finishAck[8] == 0 && finishAck[9] == finished.Granted.Count,
            "finish ACK uses native trigger, EXP, reward type and complete item records");
        var replay = store.FinishQuest(account.Id, role.Id, templates[11], archive, catalog, rules, new(34, 4634));
        Check(replay.Error == 22 && replay.Loaded.State.Experience == finished.Loaded.State.Experience
            && replay.Loaded.State.Items.SequenceEqual(finished.Loaded.State.Items), "finished quest cannot grant its reward twice");
        short equipSlot=checked((short)rewardEquipment.EquipmentSlot);
        int targetItem = finished.Loaded.State.Items.SingleOrDefault(item => item.Location == "equipment" && item.Slot == equipSlot)?.ItemId ?? 0;
        var worn = store.MoveInventory(account.Id, role.Id, templates[11], archive,
            new(0, (short)actualEquipment.Slot, (uint)actualEquipment.ItemId, 0, 3, equipSlot, (uint)targetItem, 0, 0, 0));
        var equipped = store.LoadCharacter(account.Id, role.Id, templates[11], archive).State.Items
            .Single(item => item.Location == "equipment" && item.Slot == equipSlot);
        Check(worn.Error == 0 && equipped.Identity == actualEquipment.Identity && equipped.AdditionalInfo == actualEquipment.AdditionalInfo
            && equipped.SealState == 0,
            "equipping actual quest-created equipment preserves its persisted seed and identity through the native swap owner");
        Check(Change(31, 4635).Error == 0, "first completion actually unlocks the PVF prerequisite of the next quest");
        store.UpdateQuestTrigger(account.Id, role.Id, templates[11], archive, catalog, new(33, 4635));
        VerifyRewardRange(archive, directory, store, account, role, templates[11], catalog.Find(4635)!);
        var nextFinished = store.FinishQuest(account.Id, role.Id, templates[11], archive, catalog, rules, new(34, 4635));
        Check(nextFinished.Error == 0 && nextFinished.Loaded.Character.Level == 2 && nextFinished.Loaded.State.Experience == 1092
            && store.LoadCharacter(account.Id, role.Id, templates[11], archive).State.Stamina == 100
            && nextFinished.Loaded.State.Money == 10 && nextFinished.Loaded.State.QuestPoints == 10
            && nextFinished.Loaded.State.ClearedQuests[4635] == 1,
            "next quest uses PVF difficulty/EXP/gold tables and commits level, SP, QP and completion together");
        var slayerFollowup = catalog.Find(4637) ?? throw new InvalidDataException("Missing female Slayer follow-up quest");
        Check(slayerFollowup.NpcIndex == 150 && slayerFollowup.TriggerType == "[hunt enemy]"
            && ReadAcceptable(QuestPackets.AcceptableList(nextFinished.Loaded, catalog)).Contains(4637)
            && !ReadAcceptable(QuestPackets.AcceptableList(nextFinished.Loaded, catalog)).Contains(102),
            "female Slayer receives the NPC 150 hunting quest after finishing 4635");
        var acceptedFollowup = Change(31, 4637);
        var reloadedFollowup = new LocalStore(path).LoadCharacter(account.Id, role.Id, templates[11], archive);
        Check(acceptedFollowup.Error == 0 && reloadedFollowup.State.ActiveQuests.Any(q => q.QuestId == 4637
            && q.Trigger == slayerFollowup.InitialTrigger()) && reloadedFollowup.State.ClearedQuests[4635] == 1,
            "female Slayer follow-up survives reopening the character store with its PVF hunt counter");
        Check(store.Create(account, "QuestSword"u8.ToArray(), templates[0]) == 0, "create different job fixture");
        var other = store.Characters(account.Id).Last();
        Check(store.ChangeQuest(account.Id, other.Id, templates[0], archive, catalog, new(31, 4634)).Error == 1,
            "female-slayer quest rejects another actual job");
        var sword = store.LoadCharacter(account.Id, other.Id, templates[0], archive);
        var indexState = sword.State with { ActiveQuests = [new WorldQuest(0, itemIndexQuest.Id, 1)] };
        PersistRepeatState(other.Id, indexState);
        var indexTrigger = new QuestActionRequest(33, checked((ushort)itemIndexQuest.Id));
        Check(store.UpdateQuestTrigger(account.Id, other.Id, templates[0], archive, catalog, indexTrigger).Error == 22,
            "missing all candidate items preserves the pending type-18 trigger");
        var ownedWeapon = new WorldItem("equipment", 11, indexedItem, 1, 7);
        PersistRepeatState(other.Id, indexState with
            { Items = [..indexState.Items.Where(item => item.Location != "equipment" || item.Slot != 11), ownedWeapon] });
        var indexedProgress = store.UpdateQuestTrigger(account.Id, other.Id, templates[0], archive, catalog, indexTrigger);
        Check(indexedProgress.Error == 0 && indexedProgress.Trigger == 0, "equipped PVF candidate completes type-18 trigger");
        var indexReward = store.FinishQuest(account.Id, other.Id, templates[0], archive, catalog, rules,
            new(34, checked((ushort)itemIndexQuest.Id)));
        Check(indexReward.Error == 0 && indexReward.Consumed.Count == 0
            && indexReward.Loaded.State.Items.Contains(ownedWeapon) && indexReward.Loaded.State.ClearedQuests[itemIndexQuest.Id] == 1
            && QuestPackets.FinishResult(checked((ushort)itemIndexQuest.Id), indexReward)[3] == 18,
            "item-index quest grants its PVF reward once without taking the qualifying weapon");
        Check(store.Create(account, "FullQuest"u8.ToArray(), templates[11]) == 0, "create full-inventory quest fixture");
        var fullRole = store.Characters(account.Id).Last();
        var fullLoaded = store.LoadCharacter(account.Id, fullRole.Id, templates[11], archive);
        store.ChangeQuest(account.Id, fullRole.Id, templates[11], archive, catalog, new(31, 4634));
        fullLoaded = store.UpdateQuestTrigger(account.Id, fullRole.Id, templates[11], archive, catalog, new(33, 4634)).Loaded;
        var filled = LocalStore.InsertNativeItems(fullLoaded.State, [(100260012, 40 + fullLoaded.State.InventoryCapacity)], NativeItemCatalog.For(archive)).State;
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(filled)); command.Parameters.AddWithValue("$id", fullRole.Id);
            command.ExecuteNonQuery();
            command.Parameters.Clear(); command.Parameters.AddWithValue("$id", fullRole.Id);
            command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,100260012,1)";
            var slot = command.Parameters.Add("$slot", SqliteType.Integer);
            foreach (var item in filled.Items.Where(item => item.Location == "main")) { slot.Value = item.Slot; command.ExecuteNonQuery(); }
        }
        bool fullRejected = store.FinishQuest(account.Id, fullRole.Id, templates[11], archive, catalog, rules, new(34, 4634)).Error == 4;
        var unchanged = new LocalStore(path).LoadCharacter(account.Id, fullRole.Id, templates[11], archive);
        Check(fullRejected && unchanged.Character.Level == fullRole.Level && JsonSerializer.Serialize(unchanged.State) == JsonSerializer.Serialize(filled),
            "full equipment page rejects the entire quest reward, including EXP, levels, QP, completed flag and earlier stackable inserts");

        var itemCatalog = NativeItemCatalog.For(archive);
        bool ScaleableSeekQuest(NativeQuestDefinition quest, IEnumerable<NativeQuestRewardItem> rewardRows)
        {
            if (quest.TriggerType != "[seeking]" || quest.Conditions.Length == 0 || quest.Conditions.Length % 2 != 0
                || quest.Mail != null || quest.GivenItems.Length != 0 || quest.ReplacementRewards.Length != 0) return false;
            var rewards = rewardRows.ToArray();
            if (rewards.Length == 0 || rewards.Any(item => item.ItemId <= 0 || item.Count <= 0
                || !itemCatalog.Get(item.ItemId).Stackable || (long)item.Count * 3 > itemCatalog.Get(item.ItemId).StackLimit)) return false;
            var requiredIds = new HashSet<int>();
            for (int index = 0; index < quest.Conditions.Length; index += 2)
            {
                int itemId = quest.Conditions[index], count = quest.Conditions[index + 1];
                if (itemId <= 0 || count <= 0 || !requiredIds.Add(itemId)) return false;
                var item = itemCatalog.Get(itemId);
                if (!item.Stackable || (long)count * 3 > item.StackLimit || rewards.Any(reward => reward.ItemId == itemId)) return false;
            }
            return true;
        }
        var gradeFourQuest = catalog.Quests.Values
            .Where(quest => quest.Grade == 4 && quest.RewardType == "[item]" && quest.Mail == null
                && quest.TriggerType == "[seeking]" && quest.Conditions.Length > 0 && quest.Conditions.Length % 2 == 0
                && quest.SelectableRewards.Length == 0 && quest.ReplacementRewards.Length == 0
                && quest.GivenItems.Length == 0
                && quest.RewardItems.Any(item => item.ItemId == 0 && item.Count > 0)
                && quest.RewardItems.Any(item => item.ItemId > 0 && item.Count > 0)
                && quest.RewardItems.All(item => item.ItemId == 0 && item.Count > 0
                    || item.ItemId > 0 && item.Count > 0 && itemCatalog.Get(item.ItemId).Stackable)
                && Enumerable.Range(0, quest.Conditions.Length / 2).Select(pair => quest.Conditions[pair * 2]).Distinct().Count()
                    == quest.Conditions.Length / 2
                && Enumerable.Range(0, quest.Conditions.Length / 2).All(pair =>
                {
                    int id = quest.Conditions[pair * 2], count = quest.Conditions[pair * 2 + 1];
                    if (id <= 0 || count <= 0) return false;
                    var item = itemCatalog.Get(id);
                    return item.Stackable && (long)count * 3 <= item.StackLimit
                        && !quest.RewardItems.Any(reward => reward.ItemId == id);
                }))
            .OrderBy(quest => quest.Id).FirstOrDefault()
            ?? throw new InvalidDataException("PVF lacks a grade-4 repeatable seek quest with directly modeled stackable requirements and rewards.");
        Check(store.Create(account, "RepeatQuest"u8.ToArray(), templates[11]) == 0,
            "create native grade-4 repeatable quest fixture");
        var repeatRole = store.Characters(account.Id).Last();
        var repeatLoaded = store.LoadCharacter(account.Id, repeatRole.Id, templates[11], archive);
        var required = LocalStore.NativeItemPairs(gradeFourQuest.Conditions);
        WorldState PrepareRepeatState(WorldState baseline, bool addRequiredItems)
        {
            var activeState = baseline with
            {
                ActiveQuests = [new WorldQuest(0, checked((ushort)gradeFourQuest.Id), 0)],
                ClearedQuests = (byte[])baseline.ClearedQuests.Clone()
            };
            if (!addRequiredItems) return activeState;
            var additions = required.Select(item => (item.ItemId, Count: ScaleTestQuantity(item.Count, 3))).ToArray();
            return LocalStore.InsertNativeItems(activeState, additions, itemCatalog).State;
        }
        void PersistRepeatState(int characterId, WorldState state)
        {
            using var db = new SqliteConnection($"Data Source={path}"); db.Open();
            using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
            command.Parameters.AddWithValue("$id", characterId);
            Check(command.ExecuteNonQuery() == 1, "persist isolated grade-4 active quest state");
            command.Parameters.Clear(); command.Parameters.AddWithValue("$id", characterId);
            command.CommandText = "DELETE FROM character_items WHERE character_id=$id"; command.ExecuteNonQuery();
            foreach (var item in state.Items)
            {
                command.Parameters.Clear(); command.Parameters.AddWithValue("$id", characterId);
                command.Parameters.AddWithValue("$location", item.Location); command.Parameters.AddWithValue("$slot", item.Slot);
                command.Parameters.AddWithValue("$item", item.ItemId); command.Parameters.AddWithValue("$count", item.Count);
                command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,$location,$slot,$item,$count)";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        static int ScaleTestQuantity(int count, int multiplier) => checked(count * multiplier);

        var emptyRepeatState = PrepareRepeatState(repeatLoaded.State, addRequiredItems: false);
        PersistRepeatState(repeatRole.Id, emptyRepeatState);
        var missingRepeatItems = store.FinishQuest(account.Id, repeatRole.Id, templates[11], archive, catalog,
            rules, new(34, checked((ushort)gradeFourQuest.Id), SelectedReward: -1, Multiplier: 3));
        Check(missingRepeatItems.Error == 17
            && JsonSerializer.Serialize(store.LoadCharacter(account.Id, repeatRole.Id, templates[11], archive).State)
                == JsonSerializer.Serialize(emptyRepeatState),
            "repeat quest multiplier preflights the scaled seek requirements before any reward mutation");

        var repeatState = PrepareRepeatState(repeatLoaded.State, addRequiredItems: true);
        PersistRepeatState(repeatRole.Id, repeatState);
        repeatLoaded = store.LoadCharacter(account.Id, repeatRole.Id, templates[11], archive);
        var beforeRepeatCounts = repeatState.Items.Where(item => item.Location == "main")
            .GroupBy(item => item.ItemId).ToDictionary(group => group.Key, group => group.Sum(item => item.Count));
        var repeatedFinish = store.FinishQuest(account.Id, repeatRole.Id, templates[11], archive, catalog,
            rules, new(34, checked((ushort)gradeFourQuest.Id), SelectedReward: -1, Multiplier: 3));
        var baseRepeatRewards = gradeFourQuest.RewardsFor(repeatLoaded);
        var repeatRewardTotals = baseRepeatRewards.Where(item => item.ItemId > 0 && item.Count > 0)
            .GroupBy(item => item.ItemId).ToDictionary(group => group.Key, group => group.Sum(item => item.Count) * 3);
        int expectedRepeatGold = Math.Min(checked(rules.Calculate(gradeFourQuest, repeatRole.Level).Gold * 3),
            rules.MoneyLimit(repeatRole.Level) - repeatState.Money);
        bool requirementsConsumed = required.All(item => repeatState.Items
            .Where(entry => entry.Location == "main" && entry.ItemId == item.ItemId).Sum(entry => entry.Count)
            - repeatedFinish.Loaded.State.Items.Where(entry => entry.Location == "main" && entry.ItemId == item.ItemId)
                .Sum(entry => entry.Count) == item.Count * 3);
        byte[] repeatedAck = repeatedFinish.Error == 0
            ? QuestPackets.FinishResult(checked((ushort)gradeFourQuest.Id), repeatedFinish) : [];
        int consumedCountOffset = 9;
        int rewardTypeOffset = consumedCountOffset + repeatedFinish.Consumed.Count * 7;
        int grantCountOffset = rewardTypeOffset + 1;
        bool repeatedAckMatches = repeatedAck.Length >= grantCountOffset + 1
            && repeatedAck[0] == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(repeatedAck.AsSpan(1)) == gradeFourQuest.Id
            && repeatedAck[3] == 0
            && BinaryPrimitives.ReadInt32LittleEndian(repeatedAck.AsSpan(4)) == 0
            && repeatedAck[8] == repeatedFinish.Consumed.Count
            && repeatedAck[rewardTypeOffset] == 0
            && repeatedAck[grantCountOffset] == repeatedFinish.Granted.Count
            && repeatedFinish.Consumed.Sum(item => item.Count) == required.Sum(item => item.Count) * 3;
        var ackRewardTotals = new Dictionary<int, int>();
        for (int index = 0; repeatedAckMatches && index < repeatedFinish.Granted.Count; index++)
        {
            int row = grantCountOffset + 1 + index * 17;
            if (row + 17 > repeatedAck.Length) { repeatedAckMatches = false; break; }
            int id = BinaryPrimitives.ReadInt32LittleEndian(repeatedAck.AsSpan(row + 2));
            int count = BinaryPrimitives.ReadInt32LittleEndian(repeatedAck.AsSpan(row + 6));
            ackRewardTotals[id] = ackRewardTotals.GetValueOrDefault(id) + count;
        }
        repeatedAckMatches &= ackRewardTotals.Where(pair => pair.Key > 0)
            .ToDictionary(pair => pair.Key, pair => pair.Value).Count == repeatRewardTotals.Count
            && repeatRewardTotals.All(pair => ackRewardTotals.GetValueOrDefault(pair.Key) == pair.Value);
        Check(repeatedFinish.Error == 0 && repeatedFinish.Experience == 0 && requirementsConsumed
            && repeatedFinish.Loaded.State.Money - repeatState.Money == expectedRepeatGold
            && repeatedFinish.Loaded.State.QuestPoints - repeatState.QuestPoints == gradeFourQuest.QuestPoint
            && repeatedFinish.Loaded.State.QuestPieces - repeatState.QuestPieces == gradeFourQuest.QuestPiece
            && repeatedFinish.Loaded.State.ClearedQuests[gradeFourQuest.Id] == 0
            && repeatedFinish.Loaded.State.ActiveQuests.Length == 0
            && repeatedAckMatches
            && repeatRewardTotals.All(reward => repeatedFinish.Loaded.State.Items
                .Where(item => item.Location == "main" && item.ItemId == reward.Key)
                .Sum(item => item.Count) - beforeRepeatCounts.GetValueOrDefault(reward.Key) == reward.Value),
            "grade-4 multiplier scales seek costs and item/gold rewards while EXP, QP, pieces and repeatable clear flags retain native behavior");
        Console.WriteLine($"PASS PVF grade-4 repeatable multiplier quest id={gradeFourQuest.Id} consumed={required.Sum(item => item.Count) * 3} multiplier=3");

        NativeQuestDefinition? selectableRepeatQuest = null;
        LocalCharacter? selectableRole = null;
        LoadedCharacter? selectableLoaded = null;
        NativeQuestRewardItem[] selectableRewards = [];
        foreach (byte job in templates.Keys.Order())
        {
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"Choice{job}"), templates[job]) == 0,
                $"create class-{job} grade-4 selection fixture");
            var candidateRole = store.Characters(account.Id).Last();
            var candidateLoaded = store.LoadCharacter(account.Id, candidateRole.Id, templates[job], archive);
            var candidate = catalog.Quests.Values
                .Where(quest => quest.Grade == 4 && quest.RewardType == "[item]" && quest.SelectableRewards.Length > 0
                    && ScaleableSeekQuest(quest, quest.RewardsFor(candidateLoaded).Concat(quest.SelectableRewards)))
                .Select(quest => new
                {
                    Quest = quest,
                    Rewards = quest.SelectableRewardsFor(candidateLoaded.Character)
                })
                .Where(row => row.Rewards.Length != 0)
                .OrderBy(row => row.Quest.Id).FirstOrDefault();
            if (candidate == null) continue;
            selectableRepeatQuest = candidate.Quest;
            selectableRole = candidateRole;
            selectableLoaded = candidateLoaded;
            selectableRewards = candidate.Rewards;
            break;
        }
        if (selectableRepeatQuest == null || selectableRole == null || selectableLoaded == null)
            throw new InvalidDataException("PVF lacks a grade-4 repeatable seek quest whose first eligible selectable reward follows an ineligible raw row.");
        var selectableRequirements = LocalStore.NativeItemPairs(selectableRepeatQuest.Conditions);
        int mismatchJob = selectableRole.Job == 0 ? 11 : 0;
        var indexFixture = selectableRepeatQuest with
        {
            SelectableRewards = [new(1, 1, Job: mismatchJob), new(10001203, 1, Job: selectableRole.Job)]
        };
        var filteredIndexRewards = indexFixture.SelectableRewardsFor(selectableRole);
        Check(filteredIndexRewards.Length == 1 && filteredIndexRewards[0].ItemId == 10001203,
            $"native repeatable reward selection uses the character-filtered PVF list (job={selectableRole.Job}, count={filteredIndexRewards.Length}, first={filteredIndexRewards.FirstOrDefault()?.ItemId})");
        var selectableRepeatState = selectableLoaded.State with
        {
            ClearedQuests = (byte[])selectableLoaded.State.ClearedQuests.Clone(),
            ActiveQuests = [new WorldQuest(0, checked((ushort)selectableRepeatQuest.Id), 0)]
        };
        selectableRepeatState = LocalStore.InsertNativeItems(selectableRepeatState,
            selectableRequirements.Select(item => (item.ItemId, Count: ScaleTestQuantity(item.Count, 3))).ToArray(), itemCatalog).State;
        PersistRepeatState(selectableRole.Id, selectableRepeatState);
        var selectableBefore = store.LoadCharacter(account.Id, selectableRole.Id, templates[selectableRole.Job], archive);
        var chosenReward = selectableRewards[0];
        var selectableFinish = store.FinishQuest(account.Id, selectableRole.Id, templates[selectableRole.Job], archive, catalog,
            rules, new(34, checked((ushort)selectableRepeatQuest.Id), SelectedReward: 0, Multiplier: 3));
        var selectableAck = selectableFinish.Error == 0
            ? QuestPackets.FinishResult(checked((ushort)selectableRepeatQuest.Id), selectableFinish) : [];
        int chosenBefore = selectableBefore.State.Items.Where(item => item.Location == "main" && item.ItemId == chosenReward.ItemId).Sum(item => item.Count);
        int chosenAfter = selectableFinish.Loaded.State.Items.Where(item => item.Location == "main" && item.ItemId == chosenReward.ItemId).Sum(item => item.Count);
        int expectedChosen = ScaleTestQuantity(chosenReward.Count, 3);
        int selectedGrantIndex = selectableFinish.Granted.Select((item, index) => (item, index))
            .Where(pair => pair.item.ItemId == chosenReward.ItemId).Select(pair => pair.index).FirstOrDefault(-1);
        int selectableGrantCountOffset = 10 + selectableFinish.Consumed.Count * 7;
        int selectedAckRow = selectableGrantCountOffset + 1 + selectedGrantIndex * 17;
        Check(selectableFinish.Error == 0 && chosenAfter - chosenBefore == expectedChosen
            && selectableFinish.Experience == 0
            && selectableAck.Length >= 10 && selectableAck[3] == 0
            && selectableAck[8] == selectableFinish.Consumed.Count
            && selectableAck[9 + selectableFinish.Consumed.Count * 7] == 0
            && selectedGrantIndex >= 0 && selectedAckRow + 10 <= selectableAck.Length
            && BinaryPrimitives.ReadInt32LittleEndian(selectableAck.AsSpan(selectedAckRow + 2)) == chosenReward.ItemId
            && BinaryPrimitives.ReadInt32LittleEndian(selectableAck.AsSpan(selectedAckRow + 6)) == expectedChosen
            && selectableFinish.Consumed.Sum(item => item.Count) == selectableRequirements.Sum(item => item.Count) * 3,
            "grade-4 selectable reward index maps through the character-filtered PVF list and scales selected items and seek costs");
        Console.WriteLine($"PASS PVF grade-4 selectable multiplier quest id={selectableRepeatQuest.Id} filteredOptionIndex=0 selected={chosenReward.ItemId}:{expectedChosen}");

        var openingQuests = NativeInitialQuestCatalog.For(catalog);
        for (byte job = 0; job < NativeJobIds.Count; job++)
        {
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"AllQuest{job:D2}"), templates[job]) == 0,
                $"create profession-{job} opening-quest fixture");
            var classRole = store.Characters(account.Id).Last();
            var classTemplate = templates[job];
            int questId = openingQuests.ForJob(job)
                ?? throw new InvalidDataException($"PVF does not define an opening quest for profession {job}.");
            var classLoaded = store.LoadCharacter(account.Id, classRole.Id, classTemplate, archive);
            var definition = catalog.Find(questId)
                ?? throw new InvalidDataException($"Opening quest {questId} for profession {job} is missing from the PVF catalog.");
            Check(catalog.Available(classLoaded).Any(quest => quest.Id == questId) && definition.CanAccept(classLoaded),
                $"profession-{job} has its PVF-derived opening quest available through the native selector");
            var acceptedClassQuest = store.ChangeQuest(account.Id, classRole.Id, classTemplate, archive, catalog,
                new(31, checked((ushort)questId)));
            var triggeredClassQuest = store.UpdateQuestTrigger(account.Id, classRole.Id, classTemplate, archive, catalog,
                new(33, checked((ushort)questId)));
            var finishedClassQuest = store.FinishQuest(account.Id, classRole.Id, classTemplate, archive, catalog, rules,
                new(34, checked((ushort)questId)));
            Check(acceptedClassQuest.Error == 0 && acceptedClassQuest.Trigger == definition.InitialTrigger()
                && triggeredClassQuest.Error == 0 && triggeredClassQuest.Trigger == 0
                && finishedClassQuest.Error == 0 && finishedClassQuest.Loaded.State.ClearedQuests[questId] == 1
                && finishedClassQuest.Loaded.State.ActiveQuests.All(quest => quest.QuestId != questId),
                $"profession-{job} completes its own native CMD31/CMD33/CMD34 opening quest workflow");
            if (questId == 1016)
            {
                Check(store.ChangeQuest(account.Id, classRole.Id, classTemplate, archive, catalog, new(31, 101)).Error == 0
                    && store.UpdateQuestTrigger(account.Id, classRole.Id, classTemplate, archive, catalog, new(33, 101)).Trigger == 0,
                    $"profession-{job} accepts and meets Linus");
                var linus = store.FinishQuest(account.Id, classRole.Id, classTemplate, archive, catalog, rules, new(34, 101));
                var reader = new PacketReader(QuestPackets.AcceptableList(linus.Loaded, catalog));
                _ = reader.Byte();
                int count = reader.U16();
                var offered = Enumerable.Range(0, count).Select(_ => (int)reader.U16()).ToArray();
                int[] selectorOrder = [0, 5, 4, 3, 1, 2, 6];
                var selectors = offered.Select(id => Array.IndexOf(selectorOrder, catalog.Find(id)!.Grade)).ToArray();
                Check(linus.Error == 0 && offered.Contains(102) && !offered.Contains(101)
                    && selectors.SequenceEqual(selectors.Order()),
                    $"profession-{job} receives Adventure Begins after Linus among offers in native selector order");
                Check(store.ChangeQuest(account.Id, classRole.Id, classTemplate, archive, catalog, new(31, 102)).Error == 0,
                    $"profession-{job} can accept the offered dungeon quest");
            }
        }
        var urgentDefinitions=catalog.Quests.Values.Where(quest=>quest.Grade==8).ToArray();
        int[] urgentPrerequisites = urgentDefinitions
            .SelectMany(quest => quest.Prerequisites).SelectMany(group => group).Distinct().ToArray();
        if (urgentPrerequisites.Any(id => id is <= 0 or >= 30000))
            throw new InvalidDataException("PVF urgent quests do not expose a valid prerequisite set for the isolated regression.");

        var urgentAccount = store.Login("urgent-regression", 20, 1);
        int? firstUrgentLevel = null;
        for (byte job = 0; job < NativeJobIds.Count; job++)
        {
            var template = templates[job];
            Check(store.Create(urgentAccount, System.Text.Encoding.ASCII.GetBytes($"Urgent{job:D2}"), template) == 0,
                $"create isolated profession-{job} urgent-quest requester");
            var urgentRole = store.Characters(urgentAccount.Id).Last();
            var initialRole = store.LoadCharacter(urgentAccount.Id, urgentRole.Id, template, archive);
            if(urgentDefinitions.Length==0)
            {
                var eligible=NativeExperience.Add(initialRole,NativeCharacterInitialData.LevelExperience(archive,35),template,archive);
                eligible=WithUrgentPrerequisites(eligible,catalog.Quests.Values.Where(q=>q.Grade==0).Select(q=>q.Id).ToArray());
                PersistUrgentProgress(path,urgentRole.Id,eligible);
                var empty=store.RequestUrgentQuest(urgentAccount.Id,urgentRole.Id,template,archive,catalog);
                Check(empty.Error==4 && empty.QuestId==null && store.LoadCharacter(urgentAccount.Id,urgentRole.Id,template,archive).State.UrgentQuestIndex==null,
                    $"profession-{job} gets no urgent assignment when the current archive registers none");
                continue;
            }

            LoadedCharacter? blockerProgress = null;
            for (int level = 27; level < 85; level++)
            {
                var progress = NativeExperience.Add(initialRole,
                    NativeCharacterInitialData.LevelExperience(archive, level), template, archive);
                if (progress.Character.Level != level) continue;
                progress = WithUrgentPrerequisites(progress, urgentPrerequisites);
                var blockers = catalog.Available(progress)
                    .Where(quest => quest.IsEpicBlockerForUrgent(progress)).ToArray();
                if (blockers.Length == 0) continue;
                blockerProgress = progress;
                break;
            }
            if (blockerProgress is not null)
            {
                PersistUrgentProgress(path, urgentRole.Id, blockerProgress);
                var blocked = store.RequestUrgentQuest(urgentAccount.Id, urgentRole.Id, template, archive, catalog);
                Check(blocked.Error == 1 && blocked.QuestId == null,
                    $"profession-{job} is blocked by its currently available PVF epic quest");
            }

            LoadedCharacter? urgentProgress = null;
            int targetUrgentLevel = 0;
            for (int level = 27; level < 85; level++)
            {
                var progress = NativeExperience.Add(initialRole,
                    NativeCharacterInitialData.LevelExperience(archive, level), template, archive);
                if (progress.Character.Level != level) continue;
                progress = WithUrgentPrerequisites(progress, urgentPrerequisites);
                for (int pass = 0; pass < catalog.Quests.Count; pass++)
                {
                    var blockers = catalog.Available(progress)
                        .Where(quest => quest.IsEpicBlockerForUrgent(progress)).ToArray();
                    if (blockers.Length == 0) break;
                    byte[] cleared = (byte[])progress.State.ClearedQuests.Clone();
                    foreach (var blocker in blockers) cleared[blocker.Id] = 1;
                    progress = progress with { State = progress.State with { ClearedQuests = cleared } };
                }
                if (catalog.Available(progress).Any(quest => quest.IsEpicBlockerForUrgent(progress))
                    || catalog.UrgentCandidates(progress).Count == 0) continue;
                urgentProgress = progress;
                targetUrgentLevel = level;
                break;
            }
            if (urgentProgress is null)
                throw new InvalidDataException($"PVF has no eligible urgent candidate for profession {job} within native level bounds.");
            var expiringUrgent = catalog.UrgentCandidates(urgentProgress)
                .FirstOrDefault(quest => quest.MaximumLevel is > 27 and < 85)
                ?? throw new InvalidDataException($"PVF has no finite-level urgent quest for profession {job}.");
            byte[] noEpicBlockers = (byte[])urgentProgress.State.ClearedQuests.Clone();
            foreach (var epic in catalog.Quests.Values.Where(quest => quest.Grade == 0)) noEpicBlockers[epic.Id] = 1;
            int expiryLevel = expiringUrgent.MaximumLevel;
            int expiryExperience = NativeCharacterInitialData.LevelExperience(archive, expiryLevel);
            LoadedCharacter AtUrgentLevel(bool active) => urgentProgress with
            {
                Character = urgentProgress.Character with { Level = checked((byte)(expiryLevel - 1)) },
                State = urgentProgress.State with
                {
                    Experience = expiryExperience - 1,
                    ClearedQuests = noEpicBlockers,
                    UrgentQuestIndex = expiringUrgent.Id,
                    ActiveQuests = active ? [new WorldQuest(0, checked((ushort)expiringUrgent.Id), 1)] : []
                }
            };
            var expiredUrgent = NativeExperience.Add(AtUrgentLevel(active: false), 1, template, archive);
            Check(expiredUrgent.Character.Level == expiryLevel && expiredUrgent.State.UrgentQuestIndex == null,
                $"profession-{job} level-up clears an urgent quest once the PVF maximum level is reached");
            var activeUrgent = NativeExperience.Add(AtUrgentLevel(active: true), 1, template, archive);
            Check(activeUrgent.Character.Level == expiryLevel && activeUrgent.State.UrgentQuestIndex == expiringUrgent.Id,
                $"profession-{job} level-up preserves urgent index while that grade-8 quest is active");
            PersistUrgentProgress(path, urgentRole.Id, urgentProgress);
            firstUrgentLevel ??= targetUrgentLevel;

            var urgent = store.RequestUrgentQuest(urgentAccount.Id, urgentRole.Id, template, archive, catalog);
            int selectedUrgentId = urgent.QuestId
                ?? throw new InvalidDataException($"CMD451 returned no urgent quest ID for profession {job}.");
            Check(urgent.Error == 0 && catalog.Find(selectedUrgentId) is { Grade: 8 }
                && urgent.Loaded.State.UrgentQuestIndex == urgent.QuestId,
                $"profession-{job} CMD451 selects and persists an actual PVF urgent quest");
            var urgentReloaded = new LocalStore(path).LoadCharacter(urgentAccount.Id, urgentRole.Id, template, archive);
            Check(urgentReloaded.State.UrgentQuestIndex == urgent.QuestId
                && NativeQuestSelfTest.ReadAcceptable(QuestPackets.AcceptableList(urgentReloaded, catalog))
                    .Contains(checked((ushort)selectedUrgentId)),
                $"profession-{job} urgentQuestIndex survives reload and is appended to the native NOTI21 candidate list");
            var urgentDuplicate = store.RequestUrgentQuest(urgentAccount.Id, urgentRole.Id, template, archive, catalog);
            Check(urgentDuplicate.Error == 1 && urgentDuplicate.QuestId == null
                && urgentDuplicate.Loaded.State.UrgentQuestIndex == urgent.QuestId,
                $"profession-{job} duplicate CMD451 is rejected while the selected urgent quest remains pending");
            int otherUrgent = catalog.UrgentCandidates(urgentReloaded)
                .Select(quest => quest.Id).FirstOrDefault(id => id != selectedUrgentId, -1);
            var alternateUrgentAccepted = otherUrgent > 0
                ? store.ChangeQuest(urgentAccount.Id, urgentRole.Id, template, archive, catalog,
                    new(31, checked((ushort)otherUrgent)))
                : throw new InvalidDataException($"PVF has no alternate urgent quest for profession {job}.");
            Check(alternateUrgentAccepted.Error == 0
                && alternateUrgentAccepted.Loaded.State.UrgentQuestIndex == urgent.QuestId,
                $"profession-{job} native CMD31 accepts another independently valid grade-8 quest without rewriting urgentQuestIndex");
            var urgentAccepted = store.ChangeQuest(urgentAccount.Id, urgentRole.Id, template, archive, catalog,
                new(31, checked((ushort)selectedUrgentId)));
            Check(urgentAccepted.Error == 0 && urgentAccepted.Trigger == catalog.Find(selectedUrgentId)!.InitialTrigger()
                && urgentAccepted.Loaded.State.UrgentQuestIndex == urgent.QuestId,
                $"profession-{job} CMD31 accepts the selected urgent quest while retaining its urgent-list identity");
            if (job == 0)
                VerifyInvalidUrgentMarker(archive, directory, path, store, template, urgentAccepted.Loaded, catalog.Find(selectedUrgentId)!);
        }
        Console.WriteLine(urgentDefinitions.Length==0 ? "PASS CMD451 empty PVF urgent pool for all 12 professions" :
            $"PASS PVF CMD451 urgent selection, epic blocker, persistence, NOTI21 and CMD31 acceptance for all 12 professions; first eligible level={firstUrgentLevel}");
        Console.WriteLine("PASS actual PVF opening-quest accept/trigger/reward transaction for all 12 professions");
        var boosted = NativeExperience.Add(initial, NativeCharacterInitialData.LevelExperience(archive, 50), templates[11], archive);
        Check(boosted.Character.Level == 50 && boosted.State.Sfp == 1
            && boosted.State.Sp == initial.State.Sp + Enumerable.Range(2, 49).Sum(level => NativeCharacterInitialData.SpAtLevelUp(archive, level)),
            "experience crossing multiple levels uses all actual SP rows and the native level50 SFP boundary");
        Console.WriteLine("PASS native quest ownership, prerequisites, accept/give-up transactions and persisted CMD4 slots");
    }

    private static void VerifyInvalidUrgentMarker(NativePvfArchive source, string directory, string database,
        LocalStore store, CharacterTemplate template, LoadedCharacter original, NativeQuestDefinition waiting)
    {
        const string questIndexPath = "n_quest/quest.lst";
        var index = source.Tokens(questIndexPath);
        int row = Enumerable.Range(0, index.Count / 2).Select(entry => entry * 2).Single(at => index[at].Integer == waiting.Id);
        byte[] indexBytes = source.Read(questIndexPath);
        byte[] indexWithoutWaiting = [.. indexBytes.AsSpan(0, index[row].SourceOffset), .. indexBytes.AsSpan(index[row + 1].SourceOffset + 5)];
        byte[] regraded = NativePvfFixture.ChangeStringAfter(source, waiting.Resource, "[grade]", 1, "[common unique]");
        var variants = new[]
        {
            (Name: "urgent-removed.pvf", Entry: questIndexPath, Bytes: indexWithoutWaiting),
            (Name: "urgent-regraded.pvf", Entry: waiting.Resource, Bytes: regraded)
        };
        int accountId = original.Character.AccountId;
        int characterId = original.Character.Id;
        string active = JsonSerializer.Serialize(original.State.ActiveQuests);
        foreach (var (name, entry, bytes) in variants)
        {
            string archivePath = Path.Combine(directory, name);
            NativePvfFixture.Write(source, archivePath, new Dictionary<string, byte[]> { [entry] = bytes });
            using var variant = new NativePvfArchive(archivePath);
            var updatedCatalog = NativeQuestCatalog.Load(variant);
            PersistUrgentProgress(database, characterId, original);
            var loaded = store.LoadCharacter(accountId, characterId, template, variant);
            var withoutWaiting = loaded with { State = loaded.State with { UrgentQuestIndex = null } };
            Check(updatedCatalog.WaitingUrgentQuest(loaded.State) == null
                && ReadAcceptable(QuestPackets.AcceptableList(loaded, updatedCatalog))
                    .SetEquals(ReadAcceptable(QuestPackets.AcceptableList(withoutWaiting, updatedCatalog)))
                && JsonSerializer.Serialize(updatedCatalog.ResetUrgentQuestWaitingList(loaded).State)
                    == JsonSerializer.Serialize(withoutWaiting.State),
                "an invalid waiting marker is omitted from the projection and the level-up reset clears only that marker");

            var blocked = loaded with { Character = loaded.Character with { Level = 26 } };
            PersistUrgentProgress(database, characterId, blocked);
            var refused = store.RequestUrgentQuest(accountId, characterId, template, variant, updatedCatalog);
            Check(refused is { Error: 1, QuestId: null }
                && store.LoadCharacter(accountId, characterId, template, variant).State.UrgentQuestIndex == waiting.Id,
                "a request without a replacement preserves the saved marker");

            PersistUrgentProgress(database, characterId, original);
            var replaced = store.RequestUrgentQuest(accountId, characterId, template, variant, updatedCatalog);
            var reopened = new LocalStore(database).LoadCharacter(accountId, characterId, template, variant);
            Check(replaced.Error == 0 && replaced.QuestId != waiting.Id && replaced.QuestId == reopened.State.UrgentQuestIndex
                && updatedCatalog.WaitingUrgentQuest(reopened.State)?.Id == replaced.QuestId
                && JsonSerializer.Serialize(reopened.State.ActiveQuests) == active,
                "a successful selection replaces the waiting marker and preserves all saved active quests");
        }
    }

    private static LoadedCharacter WithUrgentPrerequisites(LoadedCharacter loaded, int[] prerequisiteIds)
    {
        byte[] cleared = (byte[])loaded.State.ClearedQuests.Clone();
        foreach (int id in prerequisiteIds)
        {
            if (id <= 0 || id >= cleared.Length) throw new InvalidDataException("PVF urgent prerequisite exceeds the native quest-clear bitset.");
            cleared[id] = 1;
        }
        return loaded with { State = loaded.State with { ClearedQuests = cleared } };
    }

    private static void PersistUrgentProgress(string path, int characterId, LoadedCharacter loaded)
    {
        using var db = new SqliteConnection($"Data Source={path}");
        db.Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE characters SET level=$level WHERE id=$id";
        command.Parameters.AddWithValue("$level", loaded.Character.Level);
        command.Parameters.AddWithValue("$id", characterId);
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("Could not persist isolated urgent-test character level.");
        command.Parameters.Clear();
        command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(loaded.State));
        command.Parameters.AddWithValue("$id", characterId);
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("Could not persist isolated urgent-test character progress.");
        transaction.Commit();
    }

    internal static void VerifyEquipmentSlotQuests(NativePvfArchive archive, string directory, CharacterTemplate template,
        NativeQuestCatalog catalog, NativePvfResources? revised = null)
    {
        string path = Path.Combine(directory, "equipment-slot-quests.db");
        var store = new LocalStore(path);
        var account = store.Login("slot-quests", 20, 1);
        Check(store.Create(account, "SlotQuest"u8.ToArray(), template) == 0, "create isolated equipment-slot quest owner");
        var role = store.Characters(account.Id).Single();
        var owner = store.LoadCharacter(account.Id, role.Id, template, archive);
        var ready = NativeExperience.Add(owner, NativeCharacterInitialData.LevelExperience(archive, 65) - owner.State.Experience, template, archive);
        var cleared = (byte[])ready.State.ClearedQuests.Clone(); cleared[674] = cleared[675] = 1;
        PersistUrgentProgress(path, role.Id, ready with { State = ready.State with { Money = 1200000, ClearedQuests = cleared } });
        var items = NativeItemCatalog.For(archive);
        var rules = NativeQuestRewardRules.Load(archive);
        foreach (ushort id in new ushort[] { 650, 649 })
        {
            var def = catalog.Find(id)!;
            Check(store.ChangeQuest(account.Id, role.Id, template, archive, catalog, new(31, id)).Error == 0, "accept the native equipment slot quest");
            var triggered = store.UpdateQuestTrigger(account.Id, role.Id, template, archive, catalog, new(33, id));
            Check(triggered is { Error: 0, Trigger: 0 }, "the slot quest is ready for material preflight");
            // The player accepts both quests under the original rules. Switch resources
            // between collecting the second quest's materials and claiming its reward.
            var rewardResources = id == 649 ? revised : null;
            var rewardArchive = rewardResources?.Archive ?? archive;
            var rewardTemplate = rewardResources?.Templates[role.Job] ?? template;
            var rewardCatalog = rewardResources?.Quests ?? catalog;
            byte slot = id == 650 || rewardResources != null ? (byte)22 : (byte)21;
            byte mask = slot == 22 ? (byte)2 : (byte)3;
            var requiredConditions=LocalStore.NativeItemPairs(def.Conditions);
            var requiredMaterials=requiredConditions.Where(p=>p.ItemId>0).ToArray();
            QuestFinishResult Finish() => store.FinishQuest(account.Id, role.Id, rewardTemplate, rewardArchive,
                rewardCatalog, rewardResources?.QuestRewards ?? rules, new(34, id));
            if(requiredMaterials.Length==0)
            {
                var poor=triggered.Loaded with {State=triggered.Loaded.State with {Money=def.Conditions[1]-1}};
                PersistUrgentProgress(path,role.Id,poor);
                var refused=Finish();
                var readBack=store.LoadCharacter(account.Id,role.Id,rewardTemplate,rewardArchive);
                Check(refused.Error==17 && JsonSerializer.Serialize(readBack.State)==JsonSerializer.Serialize(poor.State),
                    "one gold below the equipment-slot fee preserves the active quest and the entire inventory");
                PersistUrgentProgress(path,role.Id,triggered.Loaded);
            }
            if(requiredMaterials.Length!=0)
            {
                var denied = Finish();
                Check(denied.Error==17 && denied.Loaded.State.Money==triggered.Loaded.State.Money
                    && denied.Loaded.State.ExpandedEquipmentSlots==triggered.Loaded.State.ExpandedEquipmentSlots,
                    "missing quest materials preserve gold and slots");
                foreach (var material in requiredMaterials)
                {
                    var stack = NativeItemFactory.Standalone.CreateDefault(items.Get(material.ItemId), material.Count, 0);
                    Check(store.PickupMonsterStackable(account.Id, role.Id, template, archive, stack).Error == 0, "collect real slot quest materials");
                }
            }
            var success = Finish();
            var saved = new LocalStore(path).LoadCharacter(account.Id, role.Id, rewardTemplate, rewardArchive);
            if(!(success.Error == 0 && success.Consumed.Count == requiredConditions.Length && saved.State.ExpandedEquipmentSlots == mask
                && saved.State.Money == triggered.Loaded.State.Money - def.Conditions[1] && saved.State.ClearedQuests[id] == 1
                && QuestPackets.FinishResult(id, success).AsSpan()[^3..].SequenceEqual(new byte[] {22, mask, slot})
                && WorldPackets.Detail(saved, 55)[14 + saved.State.Stats.Length] == mask && Finish().Error == 22))
                throw new InvalidDataException($"领奖任务 {id}: err={success.Error} consumed={success.Consumed.Count}/{requiredConditions.Length} slots={saved.State.ExpandedEquipmentSlots}/{mask} money={saved.State.Money}/{triggered.Loaded.State.Money-def.Conditions[1]} clear={saved.State.ClearedQuests[id]} ack={Convert.ToHexString(QuestPackets.FinishResult(id,success))}");
            if (id == 650 && revised != null)
            {
                var reloaded = new LocalStore(path).LoadCharacter(account.Id, role.Id, revised.Templates[role.Job], revised.Archive);
                Check(revised.Quests.Find(id)?.EquipmentSlotReward == 21 && reloaded.State.ClearedQuests[id] == 1
                    && reloaded.State.ExpandedEquipmentSlots == 2, "changing a completed quest's target preserves its granted slot");
            }
        }
        Console.WriteLine("PASS magic stone and auxiliary equipment quest unlocks, material checks, native replies and saved selection state");
    }

    private static void VerifyQuestMail(NativePvfArchive archive, string directory, CharacterTemplate template, NativeQuestCatalog catalog)
    {
        string path = Path.Combine(directory, "story-mail.db");
        var store = new LocalStore(path);
        var account = store.Login("quest-letters", 20, 1);
        Check(store.Create(account, "QuestLetter"u8.ToArray(), template) == 0, "create an isolated story mail recipient");
        var role = store.Characters(account.Id).Single();
        var fresh = store.LoadCharacter(account.Id, role.Id, template, archive);
        var ready = NativeExperience.Add(fresh, NativeCharacterInitialData.LevelExperience(archive, 49) - fresh.State.Experience,
            template, archive);
        var completed = (byte[])ready.State.ClearedQuests.Clone(); completed[4105] = 1;
        PersistUrgentProgress(path, role.Id, ready with { State = ready.State with { ClearedQuests = completed } });
        var accept = store.ChangeQuest(account.Id, role.Id, template, archive, catalog, new(31, 4106));
        Check(accept.Error == 0, "accept the actual epic quest that sends a letter on completion");
        var progress = store.UpdateQuestTrigger(account.Id, role.Id, template, archive, catalog, new(33, 4106));
        Check(progress.Error == 0 && progress.Trigger == 0, "finish the real hunt condition before requesting its reward");
        int alarms = 0;
        store.QuestMailDelivered += (a, c) => { if (a == account.Id && c == role.Id) alarms++; };
        var rules = NativeQuestRewardRules.Load(archive);
        QuestFinishResult Finish() => store.FinishQuest(account.Id, role.Id, template, archive, catalog, rules, new(34, 4106));
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var fault = db.CreateCommand();
            fault.CommandText = "CREATE TRIGGER refuse_story_letter BEFORE INSERT ON native_mail BEGIN SELECT RAISE(ABORT,'letter'); END";
            fault.ExecuteNonQuery();
            bool failed = false;
            try { Finish(); } catch (SqliteException) { failed = true; }
            finally { fault.CommandText = "DROP TRIGGER refuse_story_letter"; fault.ExecuteNonQuery(); }
            var retryable = store.LoadCharacter(account.Id, role.Id, template, archive);
            Check(failed && alarms == 0 && retryable.State.ClearedQuests[4106] == 0
                && retryable.State.Experience == progress.Loaded.State.Experience && retryable.State.Money == progress.Loaded.State.Money,
                "a failed letter insert rolls back the quest flag, experience and gold");
        }
        var paid = Finish();
        var after = new LocalStore(path).MailPage(account.Id, role.Id, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), new(), false);
        var letter = after.Rows.Single();
        Check(paid.Error == 0 && paid.Experience > 0 && paid.Loaded.State.Money > progress.Loaded.State.Money
            && alarms == 1 && letter is { SenderId: 0, Item: null, Money: 0 }
            && letter.SenderName.AsSpan().SequenceEqual(NativeScriptStrings.For(archive).Lookup(11, "mail_title_5"u8, true).Span)
            && letter.Text.AsSpan().SequenceEqual(NativeScriptStrings.For(archive).Lookup(11, "mail_contents_5"u8, true).Span)
            && Finish().Error == 22 && alarms == 1, "the epic quest pays once and delivers one real PVF letter to the recipient");
        var mailPacket = NativeMailPackets.List(after, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var expectedBody = System.Text.Encoding.Convert(System.Text.Encoding.GetEncoding(950), System.Text.Encoding.UTF8, letter.Text);
        Check(mailPacket.AsSpan().IndexOf(expectedBody) >= 0,"existing quest letters are displayed as UTF-8");
        Console.WriteLine("PASS native quest 4106 reward and localized system letter, atomic retry and replay");
    }

    internal static void VerifyRidableQuest(NativePvfResources old, NativePvfResources current, string directory)
    {
        const ushort id = 5486;
        string path = Path.Combine(directory, "ridable-quest.db");
        var store = new LocalStore(path);
        var account = store.Login("ridable-quest", 20, 1);
        var template = current.Templates[11];
        Check(store.Create(account, "RideQuest"u8.ToArray(), template) == 0, "create the isolated event quest recipient");
        var role = store.Characters(account.Id).Single();
        var archive = current.Archive;
        var owner = store.LoadCharacter(account.Id, role.Id, template, archive);
        var eligible = NativeExperience.Add(owner, NativeCharacterInitialData.LevelExperience(archive, 15) - owner.State.Experience, template, archive);
        var completed = eligible.State.ClearedQuests.ToArray();
        completed[5485] = 1;
        PersistUrgentProgress(path, role.Id, eligible with { State = eligible.State with { ClearedQuests = completed } });
        Check(store.ChangeQuest(account.Id, role.Id, old.Templates[11], old.Archive, old.Quests, new(31, id)).Error == 1
            && store.ChangeQuest(account.Id, role.Id, template, archive, current.Quests, new(31, id)).Error == 0,
            "the original event quest is hidden and the revised PVF exposes it");
        var items = NativeItemCatalog.For(archive);
        var material = NativeItemFactory.Standalone.CreateDefault(items.Get(7913), 20, 0);
        Check(store.PickupMonsterStackable(account.Id, role.Id, template, archive, material).Error == 0
            && store.UpdateQuestTrigger(account.Id, role.Id, template, archive, current.Quests, new(33, id)).Error == 0, "collect the twenty event materials");
        QuestFinishResult Finish() => store.FinishQuest(account.Id, role.Id, template, archive, current.Quests, current.QuestRewards, new(34, id));
        var paid = Finish();
        var packet = QuestPackets.FinishResult(id, paid);
        Check(paid.Error == 0 && paid.Consumed.Single().Count == 20 && paid.Granted.Count == 0
            && packet.Length == 17 && packet[^1] == 23 && paid.Loaded.State.ClearedQuests[id] == 1 && Finish().Error == 22,
            "the native ridable finish packet ends at its type and the material payment commits once");
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var reopened = new LocalStore(path);
        var parcel = reopened.MailPage(account.Id, role.Id, now, new(), false).Rows.Single();
        Check(parcel.Item is { ItemId: 10000877, Count: 1 }
            && reopened.ClaimMail(account.Id, role.Id, template, archive, (uint)parcel.Id, now).Error == 0
            && reopened.LoadCharacter(account.Id, role.Id, template, archive).State.Items.Any(item => item.ItemId == 10000877 && item.Count == 1)
            && reopened.ClaimMail(account.Id, role.Id, template, archive, (uint)parcel.Id, now).Error == 21,
            "the configured booster arrives once in event quest mail and can be claimed after relog");
    }

    private static void VerifyHellChallenge(NativePvfArchive archive, string directory, CharacterTemplate template, NativeQuestCatalog catalog)
    {
        string path = Path.Combine(directory, "hell-challenge.db");
        var store = new LocalStore(path);
        var account = store.Login("hell-challenge", 20, 1);
        Check(store.Create(account, "HellQuest"u8.ToArray(), template) == 0, "create the abyss quest recipient");
        var role = store.Characters(account.Id).Single();
        var owner = store.LoadCharacter(account.Id, role.Id, template, archive);
        var ready = NativeExperience.Add(owner, NativeCharacterInitialData.LevelExperience(archive, 50) - owner.State.Experience, template, archive);
        PersistUrgentProgress(path, role.Id, ready);
        Check(store.ChangeQuest(account.Id, role.Id, template, archive, catalog, new(31, 2610)).Error == 1
            && store.ChangeQuest(account.Id, role.Id, template, archive, catalog, new(31, 2603)).Error == 0,
            "the next regional challenge requires completion of the preceding quest");
        Check(store.UpdateQuestTrigger(account.Id, role.Id, template, archive, catalog, new(33, 2603)).Trigger == 0,
            "the original abyss hunt trigger is ready");
        QuestFinishResult Claim() => store.FinishQuest(account.Id, role.Id, template, archive, catalog,
            NativeQuestRewardRules.Load(archive), new(34, 2603));
        var claimed = Claim();
        var ack = QuestPackets.FinishResult(2603, claimed);
        var reopened = new LocalStore(path);
        Check(claimed.Error == 0 && ack.Length == 9 && ack[^1] == 3
            && reopened.LoadCharacter(account.Id, role.Id, template, archive).State.ClearedQuests[2603] == 1
            && Claim().Error == 22 && reopened.ChangeQuest(account.Id, role.Id, template, archive, catalog, new(31, 2610)).Error == 0,
            "type 3 ends after the reward tag and the persisted completion unlocks the next regional challenge");
    }

    private static void VerifyRewardRange(NativePvfArchive archive, string directory, LocalStore store,
        LocalAccount account, LocalCharacter role, CharacterTemplate template, NativeQuestDefinition quest)
    {
        const string resource = "n_quest/questparameter.etc";
        var tokens = archive.Tokens(resource);
        int difficulty = NativePvfSections.FindUnique(tokens, resource, "[difficulty]");
        int weightAt = Enumerable.Range(difficulty + 1, tokens.Count - difficulty - 1)
            .TakeWhile(index => tokens[index].Type != 5)
            .First(index => tokens[index].Type == 7 && archive.StringFirstByte(tokens[index].Raw) == quest.Difficulty) + 1;
        int expAt = NativePvfSections.FindUnique(tokens, resource, "[exp reward table]") + 1 + quest.MinimumLevel;
        var bytes = NativePvfFixture.ChangeToken(archive, resource, tokens[weightAt], int.MaxValue);
        bytes = NativePvfFixture.ChangeToken(archive, resource, tokens[expAt], int.MaxValue, bytes);
        string path = Path.Combine(directory, "quest-reward-range.pvf");
        NativePvfFixture.Write(archive, path, new Dictionary<string, byte[]> { [resource] = bytes });
        using var variant = new NativePvfArchive(path);
        var before = store.LoadCharacter(account.Id, role.Id, template, archive);
        bool rejected = false;
        try
        {
            _ = store.FinishQuest(account.Id, role.Id, template, variant, NativeQuestCatalog.Load(variant),
                NativeQuestRewardRules.Load(variant), new(34, checked((ushort)quest.Id)));
        }
        catch (InvalidDataException error)
        {
            rejected = error.Message.Contains(quest.Id.ToString(), StringComparison.Ordinal);
        }
        var after = store.LoadCharacter(account.Id, role.Id, template, archive);
        Check(rejected && JsonSerializer.Serialize(after) == JsonSerializer.Serialize(before),
            "an out-of-range PVF reward leaves the active quest, balance and inventory intact");

        var nearLimit = before with { State = before.State with { Experience = int.MaxValue - 1 } };
        var capped = NativeExperience.Add(nearLimit, 2, template, archive);
        Check(capped.Character.Level == 85 && capped.State.Experience == NativeCharacterInitialData.LevelExperience(archive, 85),
            "the intermediate experience sum can exceed Int32 when the final value is capped by the PVF");
    }

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native quest selftest failed: " + operation);
    }

    private static byte[] Completed(int questId)
    {
        var result = new byte[30000];
        result[questId] = 1;
        return result;
    }

    private sealed class QuestThrottleTime : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        internal void Advance(int milliseconds) => _timestamp += milliseconds * TimeSpan.TicksPerMillisecond;
    }

    internal static HashSet<ushort> ReadAcceptable(byte[] body)
    {
        var reader = new PacketReader(body);
        if (reader.Byte() is < 1 or > 85) throw new InvalidDataException("可接任务通知没有合法的原生角色等级。");
        int count = reader.U16();
        var result = new HashSet<ushort>();
        for (int index = 0; index < count; index++)
            if (!result.Add(reader.U16())) throw new InvalidDataException("原生可接任务列表包含重复任务。");
        reader.EndWithCipherTail();
        return result;
    }
}
