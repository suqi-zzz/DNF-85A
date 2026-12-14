using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

/// <summary>
/// Regression for the class-first-quest repair.
///
/// Two documented client branches end the introduction while leaving the
/// quest log empty: sub_1377730 skips CMD15 once the highest tutorial flag is
/// &gt;= 31, and sub_137AD50 sends CMD143(77) for out-of-sequence progress,
/// which marks every flag complete. Both used to leave a character that had
/// finished the tutorial holding no quest at all. These checks pin the derived
/// per-class mapping and the exact conditions under which the server restores
/// the missing quest, including that it never touches a character who is still
/// inside the tutorial.
/// </summary>
internal static class NativeInitialQuestSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, NativeQuestCatalog catalog)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "native85.db");
        var initial = NativeInitialQuestCatalog.For(catalog);

        // Mapping is derived from PVF fields, never an ID table. Every one of
        // the twelve classes must resolve, and the female slayer's opening
        // quest is distinct from the shared one because her chain is separate.
        for (int job = 0; job < NativeJobIds.Count; job++)
        {
            int expected = job == 11 ? 4634 : 1016;
            int? actual = initial.ForJob(job);
            Check(actual == expected,
                $"job {NativeJobIds.TagFor(job)} opening quest must resolve to {expected}, got {actual?.ToString() ?? "none"}");
        }
        Check(initial.ForJob(NativeJobIds.AllTag) == null, "the [all] wildcard is not a playable class");
        Check(catalog.Find(1016)!.Targets.Any(target => target.Job == 0)
            && !catalog.Find(1016)!.Targets.Any(target => target.Job == 11),
            "PVF 1016 covers every class except the female slayer");
        Check(catalog.Find(4634)!.Targets.Single().Job == 11,
            "PVF 4634 is the female slayer's own opening quest");
        Check(catalog.Find(9501) is {Event:true} && initial.ForJob(0)==1016,
            "the event quest 9501 does not collide with the permanent opening quest 1016");

        var store = new LocalStore(path);
        var account = store.Login("initial-quest-regression", 20, 1);

        // A fresh character is still inside the introduction, so the repair
        // must stay out of the way of the native tutorial flow.
        Check(store.Create(account, "FreshSlayer"u8.ToArray(), templates[11]) == 0, "create fresh slayer");
        var fresh = store.Characters(account.Id).Single();
        Check(!LocalStore.HasLeftIntroduction(store.LoadCharacter(account.Id, fresh.Id, templates[11], archive).State),
            "a fresh character has not left the introduction");
        Check(store.GrantInitialQuestIfMissing(account.Id, fresh.Id, templates[11], archive, catalog, initial) == null,
            "the introduction in progress is never given content out of order");

        // Simulate the damaged state both client exits produce: the tutorial
        // completion pair is set but no quest exists.
        SetTutorialFlags(store, path, account.Id, fresh.Id, templates[11], archive, 0xC0000002u);
        var damaged = store.LoadCharacter(account.Id, fresh.Id, templates[11], archive);
        Check(damaged.State.ActiveQuests.Length == 0 && LocalStore.HasLeftIntroduction(damaged.State),
            "fixture reproduces the empty quest log after the introduction ended");
        // Anchors why the repair stays an explicit recovery tool: the opening
        // quest is still offered by the native NPC candidate list, so the
        // character is not a data-level dead end and the normal CMD31 accept
        // path remains authoritative.
        Check(NativeQuestSelfTest.ReadAcceptable(QuestPackets.AcceptableList(damaged, catalog)).Contains(4634),
            "a character that left the introduction still has the opening quest on the NPC candidate list");

        var granted = store.GrantInitialQuestIfMissing(account.Id, fresh.Id, templates[11], archive, catalog, initial);
        Check(granted != null && granted.QuestId == 4634 && granted.Slot == 0 && granted.Trigger == 1
            && granted.Loaded.State.ActiveQuests.Single() is { Slot: 0, QuestId: 4634, Trigger: 1, AcceptedDependencies.Length: 0 },
            "the missing female-slayer opening quest is restored with the native initial trigger");

        // Idempotent: a second load must not add a duplicate or move the slot.
        Check(store.GrantInitialQuestIfMissing(account.Id, fresh.Id, templates[11], archive, catalog, initial) == null,
            "the repair never duplicates an already active opening quest");
        Check(new LocalStore(path).LoadCharacter(account.Id, fresh.Id, templates[11], archive).State.ActiveQuests.Single()
            is { Slot: 0, QuestId: 4634, Trigger: 1, AcceptedDependencies.Length: 0 }, "the restored quest survives a reopen");

        // A character that already cleared the opening quest stays cleared.
        SetActiveQuestsEmpty(store, path, account.Id, fresh.Id, templates[11], archive);
        ClearQuest(store, path, account.Id, fresh.Id, templates[11], archive, 4634);
        Check(store.GrantInitialQuestIfMissing(account.Id, fresh.Id, templates[11], archive, catalog, initial) == null,
            "an already cleared opening quest is not handed out again");

        // The other eleven classes take the shared PVF quest, not the slayer's.
        Check(store.Create(account, "FreshSword"u8.ToArray(), templates[0]) == 0, "create fresh swordman");
        var sword = store.Characters(account.Id).Last();
        SetTutorialFlags(store, path, account.Id, sword.Id, templates[0], archive, 0xFFFFFFFFu);
        var swordGrant = store.GrantInitialQuestIfMissing(account.Id, sword.Id, templates[0], archive, catalog, initial);
        Check(swordGrant != null && swordGrant.QuestId == 1016
            && swordGrant.Loaded.State.ActiveQuests.Single().QuestId == 1016,
            "a non-slayer class receives the shared PVF opening quest");
        Check(store.GrantInitialQuestIfMissing(account.Id, sword.Id, templates[0], archive, catalog, initial) == null,
            "repeated login does not re-grant the shared opening quest");

        // A character that already holds a different quest keeps it.
        Check(store.Create(account, "BusyPriest"u8.ToArray(), templates[4]) == 0, "create fresh priest");
        var priest = store.Characters(account.Id).Last();
        SetTutorialFlags(store, path, account.Id, priest.Id, templates[4], archive, 0xFFFFFFFFu);
        store.ChangeQuest(account.Id, priest.Id, templates[4], archive, catalog, new(31, 1016));
        var busy = store.LoadCharacter(account.Id, priest.Id, templates[4], archive);
        Check(busy.State.ActiveQuests.Length == 1
            && store.GrantInitialQuestIfMissing(account.Id, priest.Id, templates[4], archive, catalog, initial) == null,
            "a character already holding a quest is left untouched");

        VerifyDependencyRecovery(archive, directory, templates[11], catalog.Find(4634)!);
        Console.WriteLine("PASS native per-class opening quest derivation and idempotent restoration");
    }

    private static void VerifyDependencyRecovery(NativePvfArchive source, string directory,
        CharacterTemplate template, NativeQuestDefinition openingQuest)
    {
        const int dependencyId = 3080;
        const int dependencyCount = 2;
        string variant = Path.Combine(directory, "initial-quest-dependency.pvf");
        NativePvfFixture.Write(source, variant, new Dictionary<string, byte[]>
        {
            [openingQuest.Resource] = NativePvfFixture.PrependIntegerList(source, openingQuest.Resource,
                "[depend give item]", [dependencyId, dependencyCount])
        });
        using var archive = new NativePvfArchive(variant);
        var catalog = NativeQuestCatalog.Load(archive);
        var initial = NativeInitialQuestCatalog.For(catalog);
        string path = Path.Combine(directory, "initial-quest-dependency.db");
        var store = new LocalStore(path);
        var account = store.Login("initial-dependency-regression", 20, 1);
        LocalCharacter Create(string name)
        {
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), template) == 0,
                "create isolated dependency owner");
            var role = store.Characters(account.Id).Last();
            SetTutorialFlags(store, path, account.Id, role.Id, template, archive, 0xC0000002u);
            return role;
        }
        var normal = Create("OpeningNormal");
        var recovered = Create("OpeningRecover");
        var accepted = store.ChangeQuest(account.Id, normal.Id, template, archive, catalog,
            new(31, checked((ushort)openingQuest.Id)));
        var grant = store.GrantInitialQuestIfMissing(account.Id, recovered.Id, template, archive, catalog, initial);
        var reopened = new LocalStore(path).LoadCharacter(account.Id, recovered.Id, template, archive);
        Check(accepted.Error == 0 && grant != null && grant.Trigger == accepted.Trigger
            && JsonSerializer.Serialize(reopened.State.ActiveQuests) == JsonSerializer.Serialize(accepted.Loaded.State.ActiveQuests)
            && reopened.State.Items.Single(item => item.ItemId == dependencyId).Count == dependencyCount
            && reopened.State.Items.Single(item => item.ItemId == dependencyId)
                == accepted.Loaded.State.Items.Single(item => item.ItemId == dependencyId),
            "opening quest recovery commits the current dependency and initial slot like ordinary acceptance");
        Check(store.GrantInitialQuestIfMissing(account.Id, recovered.Id, template, archive, catalog, initial) == null,
            "repeated recovery does not grant opening quest dependencies again");

        var full = Create("OpeningFull");
        var loaded = store.LoadCharacter(account.Id, full.Id, template, archive);
        var items = NativeItemCatalog.For(archive);
        var filler = items.Get(3105);
        var fullPage = items.Get(dependencyId).StorageSlots(loaded.State.InventoryCapacity)
            .Select(slot => new WorldItem("main", slot, filler.Id, 1, 0, true, filler.StackLimit));
        var fullState = loaded.State with { Items = [..loaded.State.Items, ..fullPage] };
        Rewrite(path, full.Id, fullState);
        bool rejected = false;
        try { _ = store.GrantInitialQuestIfMissing(account.Id, full.Id, template, archive, catalog, initial); }
        catch (InvalidDataException error) when (error.Message.Contains("依赖物品", StringComparison.Ordinal)) { rejected = true; }
        var after = store.LoadCharacter(account.Id, full.Id, template, archive).State;
        Check(rejected && after.ActiveQuests.Length == 0 && after.Items.SequenceEqual(fullState.Items),
            "a full inventory leaves the dependency and opening quest uncommitted");
        Rewrite(path, full.Id, loaded.State);
        var retry = store.GrantInitialQuestIfMissing(account.Id, full.Id, template, archive, catalog, initial);
        Check(retry != null && retry.Loaded.State.Items.Single(item => item.ItemId == dependencyId).Count == dependencyCount,
            "opening quest recovery succeeds once the dependency can fit");
    }

    private static void SetTutorialFlags(LocalStore store, string path, int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, uint flags)
    {
        var loaded = store.LoadCharacter(accountId, characterId, template, archive);
        Rewrite(path, characterId, loaded.State with { TutorialFlags = flags });
    }

    private static void SetActiveQuestsEmpty(LocalStore store, string path, int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive)
    {
        var loaded = store.LoadCharacter(accountId, characterId, template, archive);
        Rewrite(path, characterId, loaded.State with { ActiveQuests = [] });
    }

    private static void ClearQuest(LocalStore store, string path, int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, int questId)
    {
        var loaded = store.LoadCharacter(accountId, characterId, template, archive);
        byte[] cleared = (byte[])loaded.State.ClearedQuests.Clone();
        cleared[questId] = 1;
        Rewrite(path, characterId, loaded.State with { ClearedQuests = cleared });
    }

    // These fixtures need states the public store API cannot produce (a
    // character that left the introduction with an empty quest log), so they
    // write the world document directly, exactly as the existing quest
    // self-test builds its full-inventory fixture.
    private static void Rewrite(string path, int characterId, WorldState state)
    {
        using var db = new SqliteConnection($"Data Source={path}");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
        command.Parameters.AddWithValue("$id", characterId);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidDataException("fixture world-state rewrite did not match exactly one row.");
    }

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native opening quest selftest failed: " + operation);
    }
}
