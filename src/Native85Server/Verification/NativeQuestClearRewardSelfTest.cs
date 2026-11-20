using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeQuestClearRewardSelfTest
{
    internal static void Run(NativePvfArchive source, string directory, CharacterTemplate sourceTemplate)
    {
        // Accounts, owned quest slots, balances and added reward rows in this
        // suite are ISOLATED SYNTHETIC. All variants have real PVF CRC/encryption
        // and all commits use the actual new native85 persistence owners.
        Directory.CreateDirectory(directory); var original = NativeQuestCatalog.Load(source);
        Check(original.Quests.Values.Where(quest => quest.ClearRewards.Length != 0).Select(quest => quest.Id).Order()
            .SequenceEqual(new[] { 203, 2105, 8402, 8404 }) && original.Quests.Values.Sum(quest => quest.ClearRewards.Length) == 4,
            "the four quest.lst-registered clear rows load; the unregistered Seria-ring script is not invented as an active quest");
        var quest = original.Find(201)!;
        Check(quest.ClearRewards.Length == 0, "isolated addition starts from the real quest201 without such a table");
        int[] rows = [1, 0, 8474, 3, 50, 0, 1, 2, 1055, 2, 100, 7,
            1, 0, 100260012, 0, 100, 0, 2, -1, 8474, 5, 100, 0];
        string variantPath = Path.Combine(directory, "quest-clear.pvf");
        NativePvfFixture.Write(source, variantPath, new Dictionary<string, byte[]> { [quest.Resource] =
            NativePvfFixture.PrependIntegerList(source, quest.Resource, "[clear reward item]", rows) });
        using var archive = new NativePvfArchive(variantPath);
        var catalog = NativeItemCatalog.For(archive); var quests = NativeQuestCatalog.Load(archive);
        var templates = CharacterTemplates.Load(archive); var template = templates[sourceTemplate.Job];
        var storePath = Path.Combine(directory, "native85.db"); var store = new LocalStore(storePath);
        var account = store.Login("isolated-quest-clear", 20, 1);
        Check(store.Create(account, "QuestClear"u8.ToArray(), template) == 0, "create actual isolated quest owner");
        var character = store.Characters(account.Id).Single(); var owner = store.LoadCharacter(account.Id, character.Id, template, archive);
        var definition = quests.Find(201)!;
        var accepted = new WorldQuest(0, definition.Id, 1)
        {
            AcceptedTrigger = new(definition.TriggerType, definition.TriggerSubtype, definition.Conditions.ToArray())
        };
        owner = owner with { State = owner.State with { Money = 1000, ActiveQuests = [accepted] } };
        var itemTime = new FixedItemTime();
        var factory = new NativeItemFactory(17, 1, itemTime);
        var plan = NativeQuestClearRewards.Generate(owner, 1, 0, archive, factory);
        Check(plan.Items.Length == 3 && plan.Items[0].Item is { ItemId: 8474, Count: 2 }
            && plan.Items[1].Item is { ItemId: 1055, Count: 2 }
            && plan.Items[2].Item is { ItemId: 100260012, Count: 1, AdditionalInfo: 783368690 }
            && factory.Random.NextInt31() == 1102520059,
            "one matching difficulty gates the quest, then all DGN rows roll before make_item; gear ignores the row's zero attempts and keeps the correct next libc seed");
        var applied = NativeQuestClearRewards.Apply(plan, owner, 1, 0, archive);
        Check(applied.Receipts.Count == 3 && applied.Receipts[0].DestinationSlot == 3
            && applied.Receipts[2].DestinationSlot == 9 && applied.State.LuckPoint == 0
            && applied.State.Items.Single(item => item.ItemId == 100260012) == plan.Items[2].Item with { Slot = 9 },
            "ordinary quest insertion preserves prepared gear and the native zero initial luck point");
        var noRollFactory = new NativeItemFactory(17, 1);
        Check(NativeQuestClearRewards.Generate(owner, 1, 4, archive, noRollFactory).Items.Length == 0
            && noRollFactory.Random.NextInt31() == 1804289383,
            "a quest failing the native difficulty gate consumes no random draws");
        var completedQuest = owner with { State = owner.State with { ActiveQuests = [new(0, 201, 0)] } };
        Check(NativeQuestClearRewards.Generate(completedQuest, 1, 0, archive, new(17, 1)).Items.Length == 0
            && InvalidRejected(() => NativeQuestClearRewards.Apply(plan, completedQuest, 1, 0, archive)),
            "a zero trigger suppresses clear items and a retained plan cannot replace a changed actual quest slot");
        var wildcard = NativeQuestClearRewards.Generate(owner, 2, 4, archive, new(17, 1));
        Check(wildcard.Items.Single().Item is { ItemId: 8474, Count: 5 }, "the native minus-one difficulty sentinel remains a wildcard");

        string driftedPath = Path.Combine(directory, "quest-clear-trigger.pvf");
        NativePvfFixture.Write(archive, driftedPath, new Dictionary<string, byte[]>
        {
            [definition.Resource] = NativePvfFixture.ChangeAfter(archive, definition.Resource, "[int data]", 1, 8474)
        });
        using var drifted = new NativePvfArchive(driftedPath);
        var driftedDefinition = NativeQuestCatalog.Load(drifted).Find(definition.Id)!;
        var driftedFactory = new NativeItemFactory(17, 1, itemTime);
        var stalePlan = NativeQuestClearRewards.Generate(owner, 1, 0, drifted, driftedFactory);
        var skipped = NativeQuestClearRewards.Apply(stalePlan, owner, 1, 0, drifted);
        Check(!accepted.AcceptedTrigger!.Matches(driftedDefinition) && definition.ClearRewards.SequenceEqual(driftedDefinition.ClearRewards)
            && stalePlan.Sources.Length == 0 && stalePlan.Items.Length == 0 && skipped.Receipts.Count == 0
            && ReferenceEquals(owner.State, skipped.State) && driftedFactory.Random.NextInt31() == 1804289383,
            "a PVF trigger edit excludes the old acceptance without changing progress, inventory, luck, or the random stream");
        var refreshedQuest = accepted with
        {
            AcceptedTrigger = new(driftedDefinition.TriggerType, driftedDefinition.TriggerSubtype, driftedDefinition.Conditions.ToArray())
        };
        var refreshedOwner = owner with { State = owner.State with { ActiveQuests = [refreshedQuest] } };
        var refreshedPlan = NativeQuestClearRewards.Generate(refreshedOwner, 1, 0, drifted, new(17, 1, itemTime));
        Check(refreshedPlan.Items.SequenceEqual(plan.Items)
            && NativeQuestClearRewards.Apply(refreshedPlan, refreshedOwner, 1, 0, drifted).Receipts.Count == plan.Items.Length
            && InvalidRejected(() => NativeQuestClearRewards.Apply(refreshedPlan, owner, 1, 0, drifted)),
            "a plan under the new condition applies only when the saved trigger belongs to that condition");
        var legacyOwner = owner with { State = owner.State with { ActiveQuests = [accepted with { AcceptedTrigger = null }] } };
        Check(NativeQuestClearRewards.Generate(legacyOwner, 1, 0, drifted, new(17, 1, itemTime)).Items.SequenceEqual(plan.Items),
            "legacy saves without an acceptance snapshot still use the selected archive");

        var oldPotion = NativeItemFactory.Standalone.CreateDefault(catalog.Get(8474), 998, 3);
        owner = owner with { State = owner.State with { Items = [..owner.State.Items, oldPotion] } };
        PersistFixture(storePath, owner);
        var completed = CompletedLorien(archive, template.Job);
        var result = NativeDungeonResult.FromCompletedRun(completed, NativeDungeonRankRules.Load(archive),
            new(0, 0, [(0, 0, 95)], 95, 1, 0, new int[5], 0));
        int exp = NativeCharacterInitialData.LevelExperience(archive, 2); uint[] components = new uint[21]; components[0] = (uint)exp;
        var onePotion = NativeItemFactory.Standalone.CreateDefault(catalog.Get(8474), 1, 0);
        NativeDungeonMemberPreparation?[] members = [new(account.Id, character.Id, new((uint)exp, (uint)exp, 0, components),
            new(26, onePotion), null, new(0, null), 0, 100, 1, new(false, false), false) { QuestClear = plan }, null, null, null];
        var missingPlan = members.ToArray(); missingPlan[0] = missingPlan[0]! with { QuestClear = null };
        Check(InvalidRejected(() => store.PrepareDungeonClear(completed, result, archive, templates, missingPlan))
            && store.LoadCharacter(account.Id, character.Id, template, archive).State.Experience == 0,
            "real qualifying active quests cannot silently prepare an empty quest section or commit EXP without their retained draw plan");
        Sql(storePath, "CREATE TRIGGER fixture_quest_clear_abort BEFORE INSERT ON native_dungeon_rounds BEGIN SELECT RAISE(ABORT,'isolated quest clear write failure'); END");
        Check(SqlRejected(() => store.PrepareDungeonClear(completed, result, archive, templates, members)), "inject failure after actual quest item preparation");
        var rolledBack = store.LoadCharacter(account.Id, character.Id, template, archive);
        Check(rolledBack.State.Experience == 0 && rolledBack.State.Items.Single(item => item.ItemId == 8474).Count == 998
            && !rolledBack.State.Items.Any(item => item.ItemId == 100260012),
            "quest insertions and EXP roll back together after a failed preparation record");
        Sql(storePath, "DROP TRIGGER fixture_quest_clear_abort");
        var prepared = store.PrepareDungeonClear(completed, result, archive, templates, members);
        var loaded = store.LoadCharacter(account.Id, character.Id, template, archive);
        Check(prepared.Created && loaded.Character.Level == 2 && loaded.State.Items.Single(item => item.ItemId == 8474).Count == 1000
            && prepared.Stored.Document.QuestItems.Length == 3 && prepared.Stored.Document.Members[0]!.Normal.Item == null
            && prepared.Stored.Document.QuestItems[0].CreatedItem.Count == 2 && prepared.Stored.Document.QuestItems[0].StoredItem.Count == 1000,
            "EXP precedes committed quest grants, which precede normal-card preflight; original added quantities remain separate from the resulting stack total");
        var presentation = DungeonRewardNotifications.InitialPresentation(prepared, account.Id, character.Id, new(0, false, false, false))
            ?? throw new InvalidDataException("newly committed fixture presentation missing");
        var resultBody = DungeonRewardPackets.ClearReward(presentation);
        Check(presentation.QuestItems.Count == 3 && presentation.QuestItems[0].Item.Count == 2
            && resultBody[85] == 3 && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(resultBody.AsSpan(92)) == 2,
            "the committed NOTI35 task section contains actual inserted quest rows and their original added quantity rather than the resulting stack total");
        var replayedPreparation = new LocalStore(storePath).PrepareDungeonClear(completed, result, archive, templates, members);
        Check(!replayedPreparation.Created
            && DungeonRewardNotifications.InitialPresentation(replayedPreparation, account.Id, character.Id, new(0, false, false, false)) == null
            && store.LoadCharacter(account.Id, character.Id, template, archive).State.Items.Single(item => item.ItemId == 8474).Count == 1000,
            "a reloaded preparation receipt does not reroll or grant quest rewards twice");

        string updatedPath = Path.Combine(directory, "quest-clear-rare.pvf");
        byte[] changedQuest = NativePvfFixture.ChangeAfter(archive, quest.Resource, "[clear reward item]", 4, 4);
        changedQuest = NativePvfFixture.ChangeAfter(archive, quest.Resource, "[clear reward item]", 5, 100, changedQuest);
        string bootResource = catalog.Get(100260012).Resource;
        NativePvfFixture.Write(archive, updatedPath, new Dictionary<string, byte[]> { [quest.Resource] = changedQuest,
            [bootResource] = NativePvfFixture.SetIntegerTags(archive, bootResource, new Dictionary<string, int> { ["[rarity]"] = 2 }) });
        using var updated = new NativePvfArchive(updatedPath);
        var knownPointOwner = owner with { State = owner.State with { Items = owner.State.Items.Where(item => item.ItemId != 8474).ToArray(), LuckPoint = 50000 } };
        var newPlan = NativeQuestClearRewards.Generate(knownPointOwner, 1, 0, updated, new(17, 1));
        Check(newPlan.Items[0].Item.Count == 4 && quests.Find(201)!.ClearRewards[0].Attempts == 3
            && NativeQuestCatalog.Load(updated).Find(201)!.ClearRewards[0].Attempts == 4,
            "an actual encrypted quest edit changes new draws while the retained old quest catalog stays immutable");
        Check(InvalidRejected(() => NativeQuestClearRewards.Apply(newPlan, knownPointOwner with { State = knownPointOwner.State with { LuckPoint = null } }, 1, 0, updated)),
            "a successful rarity2 quest item cannot omit the real luck deduction when its original value is unknown");
        var newApplied = NativeQuestClearRewards.Apply(newPlan, knownPointOwner, 1, 0, updated);
        int rate = NativeLuckRules.Load(updated).RareDeduction(knownPointOwner.Character.Level,
            Math.Abs(NativeItemDropCatalog.For(updated).Definitions[100260012].Grade - knownPointOwner.Character.Level));
        Check(newApplied.State.LuckPoint == Math.Clamp(50000 - 50000 * rate / 10000, 0, 99999)
            && newApplied.Receipts.Single(item => !item.CreatedItem.Stackable).LuckBefore == 50000,
            "a known isolated persisted luck value follows the actual PVF rarity2 deduction after successful insertion");
        var carriedGear = knownPointOwner.State.Items.First(item => !item.Stackable);
        var noEquipmentSpace = knownPointOwner with { State = knownPointOwner.State with { Items = [..knownPointOwner.State.Items,
            ..Enumerable.Range(3, 6).Concat(Enumerable.Range(9, 40)).Select(slot => carriedGear with { Location = "main", Slot = slot })] } };
        var skippedGear = NativeQuestClearRewards.Apply(newPlan, noEquipmentSpace, 1, 0, updated);
        Check(skippedGear.State.LuckPoint == 50000 && skippedGear.Receipts.All(item => item.CreatedItem.Stackable),
            "a quest gear insertion rejected by actual capacity does not consume the native luck points");

        string rarePath = Path.Combine(directory, "rare-native85.db"); var rareStore = new LocalStore(rarePath);
        var rareTemplates = CharacterTemplates.Load(updated); var rareTemplate = rareTemplates[template.Job];
        var rareAccount = rareStore.Login("isolated-known-luck", 20, 1);
        Check(rareStore.Create(rareAccount, "RareQuest"u8.ToArray(), rareTemplate) == 0, "create an isolated actual rare-item owner");
        var rareCharacter = rareStore.Characters(rareAccount.Id).Single();
        var rareOwner = rareStore.LoadCharacter(rareAccount.Id, rareCharacter.Id, rareTemplate, updated);
        // Explicitly model an older persisted sidecar that predates LuckPoint.
        rareOwner = rareOwner with { State = rareOwner.State with { LuckPoint = null, ActiveQuests = [new(0, 201, 1)] } };
        PersistFixture(rarePath, rareOwner);
        var rarePlan = NativeQuestClearRewards.Generate(rareOwner, 1, 0, updated, new(17, 1));
        var rareRun = CompletedLorien(updated, template.Job);
        var rareResult = NativeDungeonResult.FromCompletedRun(rareRun, NativeDungeonRankRules.Load(updated),
            new(0, 0, [(0, 0, 95)], 95, 1, 0, new int[5], 0));
        NativeDungeonMemberPreparation?[] rareMembers = [new(rareAccount.Id, rareCharacter.Id, new((uint)exp, (uint)exp, 0, components),
            new(0, null), null, new(0, null), 0, 100, 1, new(false, false), false) { QuestClear = rarePlan }, null, null, null];
        Check(InvalidRejected(() => rareStore.PrepareDungeonClear(rareRun, rareResult, updated, rareTemplates, rareMembers))
            && rareStore.LoadCharacter(rareAccount.Id, rareCharacter.Id, rareTemplate, updated).State.Experience == 0
            && !rareStore.LoadCharacter(rareAccount.Id, rareCharacter.Id, rareTemplate, updated).State.Items.Any(item => item.ItemId == 8474),
            "missing original luck data prevents a real rare-item preparation commit, including earlier staged EXP and stackable grants");
        // 50000 is explicit isolated test data, never a runtime initialization.
        rareOwner = rareOwner with { State = rareOwner.State with { LuckPoint = 50000 } }; PersistFixture(rarePath, rareOwner);
        var rarePrepared = rareStore.PrepareDungeonClear(rareRun, rareResult, updated, rareTemplates, rareMembers);
        int afterLevelRate = NativeLuckRules.Load(updated).RareDeduction(2,
            Math.Abs(NativeItemDropCatalog.For(updated).Definitions[100260012].Grade - 2));
        int expectedPoint = Math.Clamp(50000 - 50000 * afterLevelRate / 10000, 0, 99999);
        var rareReloaded = new LocalStore(rarePath).LoadCharacter(rareAccount.Id, rareCharacter.Id, rareTemplate, updated);
        Check(rarePrepared.Created && rareReloaded.Character.Level == 2 && rareReloaded.State.LuckPoint == expectedPoint
            && rarePrepared.Stored.Document.QuestItems.Single(item => !item.CreatedItem.Stackable).LuckAfter == expectedPoint
            && !new LocalStore(rarePath).PrepareDungeonClear(rareRun, rareResult, updated, rareTemplates, rareMembers).Created
            && rareStore.LoadCharacter(rareAccount.Id, rareCharacter.Id, rareTemplate, updated).State.LuckPoint == expectedPoint,
            "a known original luck value, post-EXP level, quest gear and receipt commit together and survive reloading without a second deduction");
        Console.WriteLine("PASS 原生任务通关六列PVF/随机顺序、成品入包、幸运点副作用、真实准备事务及重放/版本隔离；未部署");
    }

    private sealed class FixedItemTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 19, 0, 0, 0, TimeSpan.Zero);
    }

    private static TutorialRun CompletedLorien(NativePvfArchive archive, byte job)
    {
        var definition = NativeDungeonCatalog.For(archive).Get(1); var maze = definition.Mazes.Single();
        var scene = NativeDungeonSceneLoader.Load(archive, job, definition, maze, (0, 0), (0, 2));
        var run = new TutorialRun(scene, 1000,
            monsterDrops: NativeTutorialMonsterDropGenerator.For(archive));
        void Clear()
        {
            run.FinishLoading();
            foreach (ushort uid in run.Current.Monsters.Where(pair => pair.Value.Team == 100).Select(pair => pair.Key).ToArray())
                Check(run.TryKill(new(uid, 0, 0, 0, 0, 0, 0, 0), out _), "clear actual fixture enemies");
        }
        Clear();
        for (byte y = 1; y <= 2; y++) { Check(run.Move(new(0, y, 0)) == 0, "walk the actual connected Lorien maze"); Clear(); }
        Check(run.TryComplete(), "actual server boss-clear proof precedes quest reward preparation"); return run;
    }
    private static void PersistFixture(string path, LoadedCharacter owner)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
        using var tx = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = tx;
        command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$character; DELETE FROM character_items WHERE character_id=$character";
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(owner.State)); command.Parameters.AddWithValue("$character", owner.Character.Id);
        command.ExecuteNonQuery();
        foreach (var item in owner.State.Items)
        {
            command.Parameters.Clear(); command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($character,$location,$slot,$item,$count)";
            command.Parameters.AddWithValue("$character", owner.Character.Id); command.Parameters.AddWithValue("$location", item.Location);
            command.Parameters.AddWithValue("$slot", item.Slot); command.Parameters.AddWithValue("$item", item.ItemId); command.Parameters.AddWithValue("$count", item.Count);
            command.ExecuteNonQuery();
        }
        tx.Commit();
    }
    private static void Sql(string path, string text)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
        using var command = db.CreateCommand(); command.CommandText = text; command.ExecuteNonQuery();
    }
    private static bool SqlRejected(Action action) { try { action(); return false; } catch (SqliteException) { return true; } }
    private static bool InvalidRejected(Action action) { try { action(); return false; } catch (InvalidDataException) { return true; } }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native quest clear selftest failed: " + operation); }
}
