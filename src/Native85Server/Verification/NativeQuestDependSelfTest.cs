using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeQuestDependSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory, CharacterTemplate template, NativeQuestCatalog catalog)
    {
        // All level/stock variants below are explicitly isolated synthetic
        // fixtures. Nothing is written to runtime85 or the user's role database.
        Directory.CreateDirectory(directory); string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database); var account = store.Login("quest-depend-fixtures", 20, 1);
        var items = NativeItemCatalog.For(archive); var rules = NativeQuestRewardRules.Load(archive);
        var material = items.Get(3080);
        Check(material.Stackable && material.StackableType == "[quest]" && material.StackLimit == 9999999,
            "real material 3080 uses the native absent-stack-limit default");
        LoadedCharacter Create(string name, int level = 14, int[]? completedQuests = null)
        {
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), template) == 0, "create real isolated quest owner");
            var role = store.Characters(account.Id).Last();
            var loaded = store.LoadCharacter(account.Id, role.Id, template, archive);
            loaded = NativeExperience.Add(loaded, NativeCharacterInitialData.LevelExperience(archive, level), template, archive);
            if (completedQuests != null)
            {
                var cleared = (byte[])loaded.State.ClearedQuests.Clone();
                foreach (int quest in completedQuests) cleared[quest] = 1;
                loaded = loaded with { State = loaded.State with { ClearedQuests = cleared } };
            }
            PersistFixture(loaded); return loaded;
        }
        void PersistFixture(LoadedCharacter loaded)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "UPDATE characters SET level=$level WHERE id=$id";
            command.Parameters.AddWithValue("$id", loaded.Character.Id); command.Parameters.AddWithValue("$level", loaded.Character.Level);
            command.ExecuteNonQuery();
            command.Parameters.RemoveAt("$level"); command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(loaded.State));
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; command.ExecuteNonQuery();
            command.Parameters.RemoveAt("$document");
            command.CommandText = "DELETE FROM character_items WHERE character_id=$id"; command.ExecuteNonQuery();
            command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,$location,$slot,$item,$count)";
            var location = command.Parameters.Add("$location", SqliteType.Text); var slot = command.Parameters.Add("$slot", SqliteType.Integer);
            var itemId = command.Parameters.Add("$item", SqliteType.Integer); var count = command.Parameters.Add("$count", SqliteType.Integer);
            foreach (var item in loaded.State.Items)
            {
                location.Value = item.Location; slot.Value = item.Slot; itemId.Value = item.ItemId; count.Value = item.Count;
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        QuestActionResult Act(LoadedCharacter role, ushort command, ushort quest = 201) =>
            store.ChangeQuest(account.Id, role.Character.Id, template, archive, catalog, new(command, quest));
        LoadedCharacter Reload(LoadedCharacter role) => store.LoadCharacter(account.Id, role.Character.Id, template, archive);
        var role = Create("DependStart");
        var accepted = Act(role, 31);
        Check(accepted.Error == 0 && accepted.Granted.Single() == new ItemGrant(177, 3080, 1)
            && accepted.Loaded.State.ActiveQuests.Single().QuestId == 201
            && accepted.Loaded.State.Items.Single(item => item.ItemId == 3080).Count == 1,
            "accepting the actual quest201 grants its missing dependency and persists the task together");
        var ack = QuestPackets.ActionResult(31, 201, accepted.Trigger, accepted.Error, accepted.Granted, accepted.Loaded.State);
        Check(ack.Length == 18 && ack[7] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(8)) == 177
            && BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(10)) == 3080 && BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(14)) == 1,
            "CMD31 carries the native dependency slot/id/added-info tuple");
        Check(Act(role, 31).Error == 18 && Reload(role).State.Items.Single(item => item.ItemId == 3080).Count == 1,
            "replayed acceptance cannot issue a second dependency");
        store.UpdateQuestTrigger(account.Id, role.Character.Id, template, archive, catalog, new(33, 201));
        var finished = store.FinishQuest(account.Id, role.Character.Id, template, archive, catalog, rules, new(34, 201));
        Check(finished.Error == 0 && finished.Consumed.Single() == new NativeItemRemoval(0, 177, 1)
            && !finished.Loaded.State.Items.Any(item => item.ItemId == 3080)
            && finished.Loaded.State.ClearedQuests[201] == 1 && finished.Loaded.State.Money > 0,
            "collection completion consumes the owned material and commits the actual PVF reward once");
        var finishAck = QuestPackets.FinishResult(201, finished);
        Check(finishAck[3] == 0 && finishAck[8] == 1 && finishAck[9] == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(finishAck.AsSpan(10)) == 177
            && BinaryPrimitives.ReadInt32LittleEndian(finishAck.AsSpan(12)) == 1 && finishAck[16] == 0,
            "CMD34 collection branch serializes deletion records before its reward type");
        Check(store.FinishQuest(account.Id, role.Character.Id, template, archive, catalog, rules, new(34, 201)).Error == 22,
            "collection reward replay cannot spend or award twice");

        var stocked = Create("DependStock");
        var owned = new WorldItem("main", 177, 3080, 3, 0, true, material.StackLimit);
        PersistFixture(stocked with { State = stocked.State with { Items = [..stocked.State.Items, owned] } });
        var stockedAccept = Act(stocked, 31);
        Check(stockedAccept.Error == 0 && stockedAccept.Granted.Count == 0
            && stockedAccept.Loaded.State.Items.Single(item => item.ItemId == 3080).Count == 3,
            "own-page stock prevents unnecessary dependency grants");
        var abandoned = Act(stocked, 32);
        Check(abandoned.Error == 0 && abandoned.Removed.Single() == new NativeItemRemoval(0, 177, 1)
            && Reload(stocked).State.Items.Single(item => item.ItemId == 3080).Count == 2
            && Reload(stocked).State.ActiveQuests.Length == 0 && Reload(stocked).State.ClearedQuests[201] == 0,
            "give-up reclaims the native dependency amount without claiming quest completion");
        var itemUpdate = InventoryPackets.UpdatedSlot(abandoned.Loaded.State, abandoned.Removed.Single());
        Check(itemUpdate.Length == 35 && itemUpdate[0] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(itemUpdate.AsSpan(3)) == 177
            && BinaryPrimitives.ReadInt32LittleEndian(itemUpdate.AsSpan(9)) == 2,
            "NOTI14 reports the authoritative remaining stack, not a subtraction applied twice");

        var noMaterial = Create("DependSpent");
        var granted = Act(noMaterial, 31);
        PersistFixture(granted.Loaded with { State = granted.Loaded.State with { Items = granted.Loaded.State.Items.Where(item => item.ItemId != 3080).ToArray() } });
        store.UpdateQuestTrigger(account.Id, noMaterial.Character.Id, template, archive, catalog, new(33, 201));
        var beforeRejectedReward = JsonSerializer.Serialize(Reload(noMaterial).State);
        Check(store.FinishQuest(account.Id, noMaterial.Character.Id, template, archive, catalog, rules, new(34, 201)).Error == 17
            && JsonSerializer.Serialize(Reload(noMaterial).State) == beforeRejectedReward,
            "a zero client trigger cannot substitute for missing server-owned collection items");
        Check(Act(noMaterial, 32).Error == 0 && Reload(noMaterial).State.ActiveQuests.Length == 0,
            "a consumed dependency does not trap the player in a quest that cannot be abandoned");

        var full = Create("DependFull");
        var filler = items.Get(3105);
        var filled = full with { State = full.State with { Items = [..full.State.Items,
            ..Enumerable.Range(177, 40 + full.State.InventoryCapacity).Select(slot => new WorldItem("main", slot, 3105, 1, 0, true, filler.StackLimit))] } };
        PersistFixture(filled);
        string beforeFull = JsonSerializer.Serialize(Reload(full).State);
        Check(Act(full, 31).Error == 17 && JsonSerializer.Serialize(Reload(full).State) == beforeFull,
            "a full dependency page rolls back acceptance and all attempted grants");

        var split = stocked.State with { Items = [owned with { Count = 1 }, owned with { Slot = 178, Count = 3 }] };
        Check(!LocalStore.HasNativeEventItems(split, [(3080, 2)], items),
            "collection preflight follows the native first-stack rule rather than summing unrelated stacks");

        var choice = Create("ChoiceSword", 33, [27]);
        Check(catalog.Find(28)!.SelectableRewards.Where(item => item.Matches(choice.Character)).Select(item => item.ItemId)
            .SequenceEqual(new[] { 27516, 27061 }),
            "real quest28 has two swordman choices after filtering all native job-specific rows");
        choice = choice with { State = LocalStore.InsertNativeItems(choice.State, [(4033, 50)], items).State };
        PersistFixture(choice);
        Check(Act(choice, 31, 28).Error == 0, "accept the actual choice quest with explicit isolated prerequisite/level fixtures");
        store.UpdateQuestTrigger(account.Id, choice.Character.Id, template, archive, catalog, new(33, 28));
        string beforeWrongChoice = JsonSerializer.Serialize(Reload(choice).State);
        Check(store.FinishQuest(account.Id, choice.Character.Id, template, archive, catalog, rules, new(34, 28, SelectedReward: 2)).Error == 21
            && JsonSerializer.Serialize(Reload(choice).State) == beforeWrongChoice,
            "a choice outside the filtered job list cannot consume materials or mark the task cleared");
        var choiceFinish = store.FinishQuest(account.Id, choice.Character.Id, template, archive, catalog, rules, new(34, 28, SelectedReward: 1));
        Check(choiceFinish.Error == 0 && choiceFinish.Consumed.Single().Count == 50
            && choiceFinish.Granted.Any(item => item.ItemId == 27061)
            && !choiceFinish.Loaded.State.Items.Any(item => item.ItemId == 4033)
            && !choiceFinish.Loaded.State.Items.Any(item => item.ItemId == 29961),
            "selection1 maps to the second swordman reward rather than the second row for another job");

        var choiceFull = Create("ChoiceFull", 33, [27]);
        choiceFull = choiceFull with { State = LocalStore.InsertNativeItems(choiceFull.State, [(4033, 50)], items).State };
        choiceFull = choiceFull with { State = choiceFull.State with { Items = [..choiceFull.State.Items,
            ..Enumerable.Range(9, 40 + choiceFull.State.InventoryCapacity).Select(slot => new WorldItem("main", slot, 100260012, 1, 20))] } };
        PersistFixture(choiceFull);
        Check(Act(choiceFull, 31, 28).Error == 0, "accepting a no-gift quest does not require an equipment reward slot yet");
        store.UpdateQuestTrigger(account.Id, choiceFull.Character.Id, template, archive, catalog, new(33, 28));
        string beforeFullChoice = JsonSerializer.Serialize(Reload(choiceFull).State);
        Check(store.FinishQuest(account.Id, choiceFull.Character.Id, template, archive, catalog, rules, new(34, 28, SelectedReward: 0)).Error == 4
            && JsonSerializer.Serialize(Reload(choiceFull).State) == beforeFullChoice,
            "full chosen-reward page returns native error4 and rolls back consumed materials, EXP, gold and quest progress together");

        var dependencyQuest = catalog.Find(201)!;
        var noDependencyQuest = catalog.Find(28)!;
        byte[] revisedDependencyQuest = NativePvfFixture.ChangeAfter(archive, dependencyQuest.Resource,
            "[depend give item]", 1, (uint)filler.Id);
        string variantPath = Path.Combine(directory, "quest-dependencies-reloaded.pvf");
        NativePvfFixture.Write(archive, variantPath, new Dictionary<string, byte[]>
        {
            [dependencyQuest.Resource] = NativePvfFixture.ChangeAfter(archive, dependencyQuest.Resource,
                "[int data]", 1, (uint)filler.Id, revisedDependencyQuest),
            [noDependencyQuest.Resource] = NativePvfFixture.PrependIntegerList(archive, noDependencyQuest.Resource,
                "[depend give item]", [filler.Id, 1])
        });
        using var variant = new NativePvfArchive(variantPath);
        var revisedCatalog = NativeQuestCatalog.Load(variant);
        var reopened = new LocalStore(database);
        Check(revisedCatalog.Find(201)!.GivenItems.SequenceEqual(new[] { filler.Id, 1 })
            && revisedCatalog.Find(28)!.GivenItems.SequenceEqual(new[] { filler.Id, 1 }),
            "the replacement adds or changes the dependency lists in both existing quests");

        LoadedCharacter StockFiller(LoadedCharacter owner)
        {
            var stockedOwner = owner with { State = LocalStore.InsertNativeItems(owner.State, [(filler.Id, 2)], items).State };
            PersistFixture(stockedOwner);
            return stockedOwner;
        }
        QuestActionResult DropRevised(LoadedCharacter owner, ushort id) =>
            reopened.ChangeQuest(account.Id, owner.Character.Id, template, variant, revisedCatalog, new(32, id));

        var oldDependency = StockFiller(Create("OldDependency"));
        Check(Act(oldDependency, 31).Error == 0, "accept quest201 under the original PVF");
        var oldSnapshot = reopened.LoadCharacter(account.Id, oldDependency.Character.Id, template, variant).State.ActiveQuests.Single();
        Check(oldSnapshot.AcceptedDependencies?.SequenceEqual(new[] { new WorldQuestDependency(3080, 1, material.InventoryCategory) }) == true,
            "reopening with an updated PVF retains the original dependency list and category");
        var revisedQuest = revisedCatalog.Find(201)!;
        Check(oldSnapshot.AcceptedTrigger?.Matches(dependencyQuest) == true
            && revisedQuest.TriggerType == dependencyQuest.TriggerType && revisedQuest.Conditions.SequenceEqual(new[] { filler.Id, 1 }),
            "the saved trigger description distinguishes a condition edit within the same trigger type");
        string beforeDrift = JsonSerializer.Serialize(Reload(oldDependency).State);
        Check(reopened.UpdateQuestTrigger(account.Id, oldDependency.Character.Id, template, variant, revisedCatalog, new(33, 201)).Error == 22
            && JsonSerializer.Serialize(Reload(oldDependency).State) == beforeDrift,
            "the changed conditions cannot advance the trigger recorded under the old conditions");
        Check(store.UpdateQuestTrigger(account.Id, oldDependency.Character.Id, template, archive, catalog, new(33, 201)).Trigger == 0,
            "the original conditions still accept progress when that archive is in use");
        string beforeFinishDrift = JsonSerializer.Serialize(Reload(oldDependency).State);
        Check(reopened.FinishQuest(account.Id, oldDependency.Character.Id, template, variant, revisedCatalog,
                NativeQuestRewardRules.Load(variant), new(34, 201)).Error == 22
            && JsonSerializer.Serialize(Reload(oldDependency).State) == beforeFinishDrift,
            "a completed old trigger neither consumes the new dependency nor pays the changed quest");
        var droppedOriginal = DropRevised(oldDependency, 201);
        Check(droppedOriginal.Error == 0 && droppedOriginal.Removed.Count == 1
            && !droppedOriginal.Loaded.State.Items.Any(item => item.ItemId == 3080)
            && droppedOriginal.Loaded.State.Items.Single(item => item.ItemId == filler.Id).Count == 2,
            "abandoning the task after a PVF change reclaims the old dependency and preserves the newly listed item");
        Check(reopened.ChangeQuest(account.Id, oldDependency.Character.Id, template, variant, revisedCatalog, new(31, 201))
                .Loaded.State.ActiveQuests.Single().AcceptedTrigger?.Matches(revisedQuest) == true
            && reopened.UpdateQuestTrigger(account.Id, oldDependency.Character.Id, template, variant, revisedCatalog, new(33, 201))
                is { Error: 0, Trigger: 0 },
            "abandoning and reaccepting records the new conditions and permits progress again");

        var emptyDependency = StockFiller(Create("EmptyDependency", 33, [27]));
        Check(Act(emptyDependency, 31, 28).Error == 0, "accept quest28 with an explicitly empty dependency list");
        var emptySnapshot = reopened.LoadCharacter(account.Id, emptyDependency.Character.Id, template, variant).State.ActiveQuests.Single();
        var droppedEmpty = DropRevised(emptyDependency, 28);
        Check(emptySnapshot.AcceptedDependencies is { Length: 0 } && droppedEmpty.Error == 0 && droppedEmpty.Removed.Count == 0
            && droppedEmpty.Loaded.State.Items.Single(item => item.ItemId == filler.Id).Count == 2,
            "a persisted empty snapshot prevents reclaiming a dependency introduced after acceptance");

        var legacy = StockFiller(Create("LegacyDependency"));
        PersistFixture(legacy with { State = legacy.State with { ActiveQuests = [new WorldQuest(0, 201, 1)] } });
        var droppedLegacy = DropRevised(legacy, 201);
        Check(droppedLegacy.Error == 0 && droppedLegacy.Removed.Count == 1
            && droppedLegacy.Loaded.State.Items.Single(item => item.ItemId == filler.Id).Count == 1,
            "older saves without a dependency snapshot retain their existing current-PVF fallback");

        var mismatch = StockFiller(Create("DependencyDrift"));
        var mismatchedState = mismatch.State with
        {
            ActiveQuests = [new WorldQuest(0, 201, 1) { AcceptedDependencies = [new(filler.Id, 1, 1)] }]
        };
        PersistFixture(mismatch with { State = mismatchedState });
        string beforeMismatch = JsonSerializer.Serialize(Reload(mismatch).State);
        bool rejected = false;
        try { _ = DropRevised(mismatch, 201); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected && JsonSerializer.Serialize(Reload(mismatch).State) == beforeMismatch,
            "abandonment cannot remove anything if a dependency's saved category conflicts with its current definition");

        const string questIndexPath = "n_quest/quest.lst";
        var questIndex = archive.Tokens(questIndexPath);
        int orphanIndex = Enumerable.Range(0, questIndex.Count / 2).Select(row => row * 2)
            .Single(at => questIndex[at].Integer == 201);
        int indexStart = questIndex[orphanIndex].SourceOffset, indexEnd = questIndex[orphanIndex + 1].SourceOffset + 5;
        byte[] indexBytes = archive.Read(questIndexPath);
        string orphanPath = Path.Combine(directory, "quest-removed.pvf");
        NativePvfFixture.Write(archive, orphanPath, new Dictionary<string, byte[]>
        {
            [questIndexPath] = indexBytes.Take(indexStart).Concat(indexBytes.Skip(indexEnd)).ToArray()
        });
        using var orphanArchive = new NativePvfArchive(orphanPath);
        var orphanCatalog = NativeQuestCatalog.Load(orphanArchive);
        var orphan = StockFiller(Create("RemovedQuest"));
        Check(orphanCatalog.Find(201) == null && Act(orphan, 31).Error == 0,
            "accept before removing the quest from an isolated archive index");
        var orphanLoaded = reopened.LoadCharacter(account.Id, orphan.Character.Id, template, orphanArchive);
        Check(orphanLoaded.State.ActiveQuests.Single().QuestId == 201,
            "reading a character during a temporary definition omission preserves the saved task");
        var droppedOrphan = reopened.ChangeQuest(account.Id, orphan.Character.Id, template, orphanArchive, orphanCatalog, new(32, 201));
        Check(droppedOrphan.Error == 0 && droppedOrphan.Removed.Count == 1
            && droppedOrphan.Loaded.State.ActiveQuests.Length == 0 && droppedOrphan.Loaded.State.ClearedQuests[201] == 0
            && !droppedOrphan.Loaded.State.Items.Any(item => item.ItemId == 3080)
            && droppedOrphan.Loaded.State.Items.Single(item => item.ItemId == filler.Id).Count == 2,
            "explicit orphan abandonment reclaims only snapshotted dependencies and does not complete the task");
        var legacyOrphan = StockFiller(Create("LegacyRemoved"));
        PersistFixture(legacyOrphan with { State = legacyOrphan.State with { ActiveQuests = [new WorldQuest(0, 201, 1)] } });
        var droppedLegacyOrphan = reopened.ChangeQuest(account.Id, legacyOrphan.Character.Id, template, orphanArchive, orphanCatalog, new(32, 201));
        Check(droppedLegacyOrphan.Error == 0 && droppedLegacyOrphan.Removed.Count == 0
            && droppedLegacyOrphan.Loaded.State.ActiveQuests.Length == 0 && Reload(legacyOrphan).State.Items.SequenceEqual(legacyOrphan.State.Items),
            "an old orphan with no recorded dependencies clears only its active slot");
        Console.WriteLine("PASS real quest dependencies, collection spend, job-filtered reward choices, native error codes and atomic rollback");
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native quest dependency selftest failed: " + operation); }
}
