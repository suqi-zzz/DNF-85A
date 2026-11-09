using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeQuestSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, NativeQuestCatalog catalog)
    {
        Directory.CreateDirectory(directory); string path = Path.Combine(directory, "native85.db");
        var store = new LocalStore(path); var account = store.Login("quest-regression", 20, 1);
        Check(store.Create(account, "QuestGirl"u8.ToArray(), templates[11]) == 0, "create quest fixture");
        var role = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, role.Id, templates[11], archive);
        QuestActionResult Change(ushort command, ushort quest) =>
            store.ChangeQuest(account.Id, role.Id, templates[11], archive, catalog, new(command, quest));
        Check(Change(31, 4635).Error == 1 && Change(31, 65535).Error == 1,
            "missing prerequisites and unknown quest IDs cannot grant progress");
        var accepted = Change(31, 4634);
        Check(accepted.Error == 0 && accepted.Trigger == 1 && accepted.Loaded.State.ActiveQuests.Single() == new WorldQuest(0, 4634, 1)
            && accepted.Loaded.State.Items.SequenceEqual(initial.State.Items), "accept real first quest without unrelated inventory changes");
        byte[] ack = QuestPackets.ActionResult(31, 4634, accepted.Trigger, accepted.Error);
        Check(ack.Length == 8 && ack[0] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(1)) == 4634
            && BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(3)) == 1 && ack[7] == 0, "native accept ACK field layout");
        Check(Change(31, 4634).Error == 18, "active quest cannot be accepted twice");
        var reopened = new LocalStore(path).LoadCharacter(account.Id, role.Id, templates[11], archive);
        byte[] selected = LobbyPackets.SelectResult(reopened, account.CreatedUtc, 42);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(selected.AsSpan(22)) == 4634
            && BinaryPrimitives.ReadInt32LittleEndian(selected.AsSpan(24)) == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(selected.AsSpan(28)) == ushort.MaxValue,
            "re-login publishes persisted quest ID and trigger in the exact CMD4 slot");
        var completedCondition = store.UpdateQuestTrigger(account.Id, role.Id, templates[11], archive, catalog, new(33, 4634));
        Check(completedCondition.Error == 0 && completedCondition.Trigger == 0
            && new LocalStore(path).LoadCharacter(account.Id, role.Id, templates[11], archive).State.ActiveQuests.Single().Trigger == 0,
            "native meet-NPC condition update persists without marking its reward complete");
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
        var finished = store.FinishQuest(account.Id, role.Id, templates[11], archive, catalog, rules, new(34, 4634));
        Check(finished.Error == 0 && finished.Experience == 156 && finished.Loaded.State.ClearedQuests[4634] == 1
            && finished.Loaded.State.ActiveQuests.Length == 0 && finished.Loaded.State.Items.Count(item => item.ItemId == 100260012) == 1
            && finished.Loaded.State.Items.Single(item => item.ItemId == 1055).Count == 3
            && finished.Loaded.State.Items.Single(item => item.ItemId == 1004).Count == 3,
            "first quest awards the actual PVF items and EXP in the same completion transaction");
        byte[] finishAck = QuestPackets.FinishResult(4634, finished);
        var actualBoots = finished.Loaded.State.Items.Single(item => item.ItemId == 100260012);
        int bootsGrant = finished.Granted.Select((item, at) => (item, at)).Single(pair => pair.item.ItemId == 100260012).at;
        Check(actualBoots.Identity != null
            && BinaryPrimitives.ReadInt32LittleEndian(finishAck.AsSpan(10 + bootsGrant * 17 + 6)) == actualBoots.AdditionalInfo
            && new LocalStore(path).LoadCharacter(account.Id, role.Id, templates[11], archive).State.Items.Single(item => item.ItemId == 100260012) == actualBoots,
            "real quest equipment creation, callback seed and committed/reloaded intrinsic data agree");
        Check(finishAck[0] == 1 && finishAck[3] == 4 && BinaryPrimitives.ReadInt32LittleEndian(finishAck.AsSpan(4)) == 156
            && finishAck[8] == 0 && finishAck[9] == 3,
            "finish ACK uses native trigger, EXP, reward type and complete item records");
        var replay = store.FinishQuest(account.Id, role.Id, templates[11], archive, catalog, rules, new(34, 4634));
        Check(replay.Error == 22 && replay.Loaded.State.Experience == finished.Loaded.State.Experience
            && replay.Loaded.State.Items.SequenceEqual(finished.Loaded.State.Items), "finished quest cannot grant its reward twice");
        int targetBoots = finished.Loaded.State.Items.SingleOrDefault(item => item.Location == "equipment" && item.Slot == 16)?.ItemId ?? 0;
        var worn = store.MoveInventory(account.Id, role.Id, templates[11], archive,
            new(0, (short)actualBoots.Slot, (uint)actualBoots.ItemId, 0, 3, 16, (uint)targetBoots, 0, 0, 0));
        var wornBoots = store.LoadCharacter(account.Id, role.Id, templates[11], archive).State.Items
            .Single(item => item.Location == "equipment" && item.Slot == 16);
        Check(worn.Error == 0 && wornBoots.Identity == actualBoots.Identity && wornBoots.AdditionalInfo == actualBoots.AdditionalInfo
            && wornBoots.SealState == 0,
            "equipping actual quest-created equipment preserves its persisted seed and identity through the native swap owner");
        Check(Change(31, 4635).Error == 0, "first completion actually unlocks the PVF prerequisite of the next quest");
        store.UpdateQuestTrigger(account.Id, role.Id, templates[11], archive, catalog, new(33, 4635));
        var nextFinished = store.FinishQuest(account.Id, role.Id, templates[11], archive, catalog, rules, new(34, 4635));
        Check(nextFinished.Error == 0 && nextFinished.Loaded.Character.Level == 2 && nextFinished.Loaded.State.Experience == 1092
            && nextFinished.Loaded.State.Money == 10 && nextFinished.Loaded.State.QuestPoints == 10
            && nextFinished.Loaded.State.ClearedQuests[4635] == 1,
            "next quest uses PVF difficulty/EXP/gold tables and commits level, SP, QP and completion together");
        Check(store.Create(account, "QuestSword"u8.ToArray(), templates[0]) == 0, "create different job fixture");
        var other = store.Characters(account.Id).Last();
        Check(store.ChangeQuest(account.Id, other.Id, templates[0], archive, catalog, new(31, 4634)).Error == 1,
            "female-slayer quest rejects another actual job");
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
        var boosted = NativeExperience.Add(initial, NativeCharacterInitialData.LevelExperience(archive, 50), templates[11], archive);
        Check(boosted.Character.Level == 50 && boosted.State.Sfp == 1
            && boosted.State.Sp == initial.State.Sp + Enumerable.Range(2, 49).Sum(level => NativeCharacterInitialData.SpAtLevelUp(archive, level)),
            "experience crossing multiple levels uses all actual SP rows and the native level50 SFP boundary");
        Console.WriteLine("PASS native quest ownership, prerequisites, accept/give-up transactions and persisted CMD4 slots");
    }
    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native quest selftest failed: " + operation);
    }
}
