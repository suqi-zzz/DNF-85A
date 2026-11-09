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
        Console.WriteLine("PASS real quest dependencies, collection spend, job-filtered reward choices, native error codes and atomic rollback");
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native quest dependency selftest failed: " + operation); }
}
