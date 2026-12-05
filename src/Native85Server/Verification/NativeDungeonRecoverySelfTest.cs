using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDungeonRecoverySelfTest
{
    private sealed record Fixture(string Path, LocalStore Store, LocalAccount Account, LoadedCharacter Owner,
        IReadOnlyDictionary<byte, CharacterTemplate> Templates);
    private sealed class FixedTime(long value) : TimeProvider
    { public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(value); }
    private sealed record SeparateRun(TutorialRun Completed, Guid InstanceId) : INativeDungeonRun
    {
        public TutorialScene Scene => Completed.Scene;
        public NativeDungeonClock Clock => Completed.Clock;
        public bool CanReportResult => Completed.CanReportResult;
    }

    internal static void Run(NativePvfArchive source, TutorialRun completed, string directory, CharacterTemplate template)
    {
        // All databases, balances and supplied reward/timer contexts are
        // ISOLATED SYNTHETIC. No production process, PVF or account is changed.
        Directory.CreateDirectory(directory); long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), old = now - 600000;
        var rank = NativeDungeonRankRules.Load(source);
        var result = NativeDungeonResult.FromCompletedRun(completed, rank, new(0, 0, [(0, 0, 95)], 95, 1, 0, new int[5], 0));
        var factory = new NativeItemFactory(17, 1); var catalog = NativeItemCatalog.For(source);
        var boots = factory.CreateDefault(catalog.Get(100260012), 1, 9);
        var potion = factory.CreateDefault(catalog.Get(8474), 2, 3);

        Fixture Create(string name, NativePvfArchive archive)
        {
            string path = Path.Combine(directory, name, "native85.db"); var store = new LocalStore(path);
            var account = store.Login("isolated-recovery-" + name, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes("Recover" + name), template) == 0, "create an actual isolated recovery owner");
            var character = store.Characters(account.Id).Single(); var owner = store.LoadCharacter(account.Id, character.Id, template, archive);
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
            using var command = db.CreateCommand(); command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$character";
            command.Parameters.AddWithValue("$character", character.Id); command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(owner.State with { Money = 1000 }));
            command.ExecuteNonQuery();
            return new(path, store, account, store.LoadCharacter(account.Id, character.Id, template, archive),
                new Dictionary<byte, CharacterTemplate> { [template.Job] = template });
        }
        NativeDungeonClearPrepared Prepare(Fixture fixture, NativePvfArchive archive, long at, INativeDungeonRun? run = null)
        {
            uint[] components = new uint[21];
            NativeDungeonMemberPreparation?[] members = [new(fixture.Account.Id, fixture.Owner.Character.Id, new(0, 0, 0, components),
                new(26, boots), null, new(7, potion), 0, 100, 1, new(false, false), false), null, null, null];
            return fixture.Store.PrepareDungeonClear(run ?? completed, result, archive, fixture.Templates, members, at);
        }
        LoadedCharacter Reload(Fixture fixture, NativePvfArchive archive) => fixture.Store.LoadCharacter(fixture.Account.Id, fixture.Owner.Character.Id, template, archive);
        NativeDungeonCardCommit Advance(Fixture fixture, NativePvfArchive archive, NativeDungeonCardOperation operation, long at, NativeCardSelectRequest? selection = null) =>
            fixture.Store.AdvanceDungeonCards(completed.InstanceId, archive, fixture.Templates, operation, fixture.Account.Id, fixture.Owner.Character.Id, at, selection);

        string live = Path.Combine(directory, "Script.pvf");
        using (var output = new FileStream(live, FileMode.CreateNew, FileAccess.Write, FileShare.None)) source.CopySnapshotTo(output);
        using (var selected = new NativePvfArchive(live))
        {
            string update = Path.Combine(directory, "replacement.pvf");
            NativePvfFixture.Write(selected, update, new Dictionary<string, byte[]> { ["etc/goldlimitbylevel.etc"] =
                NativePvfFixture.ChangeAfter(selected, "etc/goldlimitbylevel.etc", "[gold limit from level]", 4, 10) });
            // Windows can refuse MoveFileEx(REPLACE_EXISTING) while a reader
            // holds the destination. Exercise the equally valid editor
            // rename/publish sequence without changing sharing/security.
            File.Move(live, Path.Combine(directory, "retired-source.pvf"), false);
            File.Move(update, live, false);
            using var newest = new NativePvfArchive(live);
            Check(selected.ContentHash == source.ContentHash && newest.ContentHash != selected.ContentHash
                && NativeGoldLimits.Load(newest).AtLevel(1) == 10, "the selected open handle retains the old PVF after an actual path replacement");
            var main = Create("Process", selected); var prepared = Prepare(main, selected, old);
            using (var durable = main.Store.OpenDungeonArchive(prepared.Stored.Document.ArchiveHash))
                Check(durable.ContentHash == selected.ContentHash && NativeGoldLimits.Load(durable).AtLevel(1) == 100000,
                    "preservation copies the original selected handle instead of the newer bytes now at its Path");
            new NativePvfHistory(main.Store.PvfHistoryDirectory).Preserve(selected);
            Check(Directory.GetFiles(main.Store.PvfHistoryDirectory, "*.pvf").Length == 1
                && Directory.GetFiles(main.Store.PvfHistoryDirectory, "*.partial").Length == 0,
                "multiple real preparations reuse one complete hash archive and leave no successful staging files");
            var child = RecoverInNewProcess(main.Path);
            using (var report = JsonDocument.Parse(child))
            {
                Check(report.RootElement.GetProperty("advanced").GetInt32() == 3 && report.RootElement.GetProperty("paid").GetInt32() == 1
                    && report.RootElement.GetProperty("errors").GetArrayLength() == 0,
                    "a separate process catches up the original30/30/4-second timers and commits the pending ordinary reward");
                string backup = report.RootElement.GetProperty("backup").GetString()!;
                Check(File.Exists(backup) && Scalar(backup, "SELECT settled FROM native_dungeon_rounds") == 0
                    && SqliteIntegrityOk(backup)
                    && Directory.GetFiles(Path.GetDirectoryName(backup)!, "*.partial").Length == 0,
                    "the recovery command publishes only a complete validated pre-write database backup without staging files");
            }
            var settled = new LocalStore(main.Path);
            Check(settled.PendingDungeonRounds(main.Account.Id, main.Owner.Character.Id).Count == 0
                && settled.LoadCharacter(main.Account.Id, main.Owner.Character.Id, template, selected).State.Money == 1026
                && settled.LoadCharacter(main.Account.Id, main.Owner.Character.Id, template, selected).State.Items.Single(item => item.ItemId == boots.ItemId) == boots,
                "cross-process recovery uses the old cap and original prepared item without buying an unselected paid card");
            string second = RecoverInNewProcess(main.Path);
            using var repeated = JsonDocument.Parse(second);
            Check(repeated.RootElement.GetProperty("pending").GetInt32() == 0 && repeated.RootElement.GetProperty("paid").GetInt32() == 0
                && Directory.GetFiles(Path.Combine(Path.GetDirectoryName(main.Path)!, "Backups"), "*.db").Length == 1
                && Reload(main, selected).State.Money == 1026,
                "a second process invocation detects no pending work without another backup, schema initialization or payout");
        }

        CheckBackupFailurePreservesFiles(Path.Combine(directory, "BackupFailure"));
        CheckBackupIncludesWal(Path.Combine(directory, "BackupWal"));

        var scoped = Create("BackupScope", source);
        Prepare(scoped, source, old);
        var firstBackup = LocalStore.BackupBeforeDungeonRecovery(scoped.Path);
        var laterRun = new SeparateRun(completed, Guid.NewGuid());
        var otherStore = new LocalStore(scoped.Path);
        Prepare(scoped with { Store = otherStore }, source, old, laterRun);
        string scopedRunId = completed.InstanceId.ToString("N");
        byte[] binaryRunId = System.Text.Encoding.UTF8.GetBytes(scopedRunId);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = scoped.Path }.ToString()))
        {
            db.Open();
            using var clone = db.CreateCommand();
            clone.CommandText = """
                INSERT INTO native_dungeon_rounds(run_id,dungeon_id,pvf_hash,preparation_hash,revision,format,document,settled,created_utc)
                SELECT CAST(run_id AS BLOB),dungeon_id,pvf_hash,preparation_hash,revision,format,document,settled,created_utc
                  FROM native_dungeon_rounds WHERE run_id=$run
                """;
            clone.Parameters.AddWithValue("$run", scopedRunId);
            Check(clone.ExecuteNonQuery() == 1, "add the same identifier bytes with a distinct SQLite BLOB key after backup");
        }
        var scopedRecovery = new NativeDungeonRecovery(scoped.Store, new FixedTime(now));
        var firstPass = scopedRecovery.RecoverDue(includedRoundVersions: firstBackup.PendingRoundVersions);
        Check(firstBackup.Pending == 1 && firstPass.Failures.Count == 0
            && firstPass.Rounds.Single() is { Settled: true } first && first.RunId == completed.InstanceId
            && scoped.Store.PendingDungeonRounds().Single().RunId == laterRun.InstanceId
            && Reload(scoped, source).State.Money == 1026,
            "maintenance recovery leaves later unbacked records outside the scope, including an identical BLOB identity");
        var laterBackup = LocalStore.BackupBeforeDungeonRecovery(scoped.Path);
        var laterPass = scopedRecovery.RecoverDue(includedRoundVersions: laterBackup.PendingRoundVersions);
        Check(laterBackup.Pending == 2 && laterPass.Failures.Single() is { RunId: var scopedFailedRun, Error: var scopedFailureText }
            && scopedFailedRun == Guid.Empty && scopedFailureText.Contains($"BLOB:{Convert.ToHexString(binaryRunId)}", StringComparison.Ordinal)
            && scopedFailureText.Contains("run_id", StringComparison.Ordinal)
            && laterPass.Rounds.Single() is { Settled: true } later && later.RunId == laterRun.InstanceId
            && Reload(scoped, source).State.Money == 1052
            && Scalar(scoped.Path, "SELECT COUNT(*) FROM native_dungeon_rounds WHERE settled=0 AND typeof(run_id)='blob'") == 1,
            "the next backup includes both records so the valid sibling settles and the malformed key is preserved and reported");

        var changed = Create("BackupChanged", source);
        var changedRun = Prepare(changed, source, old);
        var originalBackup = LocalStore.BackupBeforeDungeonRecovery(changed.Path);
        var originalSnapshot = changed.Store.ScanPendingDungeonRounds(includedRoundVersions: originalBackup.PendingRoundVersions).Rounds.Single();
        Check(originalSnapshot.BackupVersion != null && originalSnapshot.Revision == changedRun.Stored.Revision,
            "the backup qualifies the initial isolated round for maintenance");
        var competingStore = new LocalStore(changed.Path);
        var newer = competingStore.AdvanceDungeonCards(completed.InstanceId, source, changed.Templates,
            NativeDungeonCardOperation.Rights, changed.Account.Id, changed.Owner.Character.Id, old);
        Check(newer.Stored.Revision == originalSnapshot.Revision + 1 && newer.Stored.Document.Cards.Phase == 4,
            "another connection commits changes to the same backed-up ID");
        var changedRecovery = new NativeDungeonRecovery(changed.Store, new FixedTime(now));
        var rejectedRecovery = changedRecovery.RecoverDue(includedRoundVersions: originalBackup.PendingRoundVersions);
        Check(rejectedRecovery.Rounds.Count == 0 && rejectedRecovery.Failures.Single().RunId == completed.InstanceId
            && rejectedRecovery.Failures.Single().Error.Contains("备份后变更", StringComparison.Ordinal)
            && InvalidRejected(() => changed.Store.AdvanceDungeonCards(completed.InstanceId, source, changed.Templates,
                NativeDungeonCardOperation.Timeout, 0, 0, now, expectedVersion: originalSnapshot.BackupVersion))
            && changed.Store.LoadDungeonRound(completed.InstanceId, source) is { Settled: false } retained
            && retained.Revision == newer.Stored.Revision && retained.Document.Cards.Phase == 4
            && Reload(changed, source).State.Money == 1000
            && Scalar(changed.Path, "SELECT COUNT(*) FROM native_dungeon_reward_receipts") == 0,
            "the original backup refuses the newer version in both the scan and the writer transaction without changing it");

        var newerBackup = LocalStore.BackupBeforeDungeonRecovery(changed.Path);
        var newerSnapshot = changed.Store.ScanPendingDungeonRounds(includedRoundVersions: newerBackup.PendingRoundVersions).Rounds.Single();
        var transition = changed.Store.AdvanceDungeonCards(completed.InstanceId, source, changed.Templates,
            NativeDungeonCardOperation.Timeout, 0, 0, now, expectedVersion: newerSnapshot.BackupVersion);
        Check(transition.Stored.BackupVersion != null && transition.Stored.BackupVersion != newerSnapshot.BackupVersion
            && transition.Stored.Document.Cards.Phase == 5 && transition.Stored.Revision == newer.Stored.Revision + 1,
            "a maintenance writer returns the version created by its own committed transition");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = changed.Path }.ToString()))
        {
            db.Open();
            using var update = db.CreateCommand();
            update.CommandText = "UPDATE native_dungeon_rounds SET document=document || ' ' WHERE run_id=$run";
            update.Parameters.AddWithValue("$run", scopedRunId);
            Check(update.ExecuteNonQuery() == 1, "change the persisted document between maintenance writes without changing its revision");
        }
        Check(InvalidRejected(() => changed.Store.PayDungeonClear(completed.InstanceId, source, changed.Templates, transition.Stored.BackupVersion))
            && Reload(changed, source).State.Money == 1000
            && Scalar(changed.Path, "SELECT COUNT(*) FROM native_dungeon_reward_receipts") == 0,
            "the payout transaction refuses a competing document version even when the revision is unchanged");
        var retryBackup = LocalStore.BackupBeforeDungeonRecovery(changed.Path);
        var retryRecovery = changedRecovery.RecoverDue(includedRoundVersions: retryBackup.PendingRoundVersions);
        Check(retryRecovery.Failures.Count == 0 && retryRecovery.Rounds.Single() is { Settled: true, Transitions: 0 }
            && Reload(changed, source).State.Money == 1026
            && Scalar(changed.Path, "SELECT COUNT(*) FROM native_dungeon_reward_receipts") == 1,
            "a fresh backup captures the latest version and the original round settles exactly once");

        var future = Create("Future", source); var waiting = Prepare(future, source, now + 86400000);
        var notDue = new NativeDungeonRecovery(new LocalStore(future.Path), new FixedTime(now)).RecoverDue();
        Check(notDue.Failures.Count == 0 && notDue.Rounds.Single() is { Phase: 2, Settled: false, Transitions: 0, Payout: null }
            && future.Store.LoadDungeonRound(completed.InstanceId, source).Revision == waiting.Stored.Revision && Reload(future, source).State.Money == 1000,
            "restart recovery neither skips future native deadlines nor grants rewards before the phase actually expires");

        var partial = Create("Partial", source); Prepare(partial, source, old);
        Advance(partial, source, NativeDungeonCardOperation.Rights, old);
        Advance(partial, source, NativeDungeonCardOperation.Select, old + 1, new(1, 2));
        var partialRecovery = new NativeDungeonRecovery(new LocalStore(partial.Path), new FixedTime(now)).RecoverDue();
        Check(partialRecovery.Failures.Count == 0 && partialRecovery.Rounds.Single().Transitions == 1
            && Reload(partial, source).State.Money == 933 && Reload(partial, source).State.Items.Single(item => item.ItemId == 8474).Count == 2,
            "recovery preserves a committed paid selection/debit, fills only the missing normal row and pays both original pairs once");

        // A malformed pending document must remain intact and be reported by
        // its durable run_id, while a valid sibling in the same scan still
        // advances and settles. This guards the maintenance boundary where a
        // single JsonException used to escape the row loop and block all work.
        var mixed = Create("Mixed", source);
        var mixedPrepared = Prepare(mixed, source, old);
        string mixedRun = completed.InstanceId.ToString("N");
        var corruptRun = Guid.NewGuid();
        var missingDeadline = Guid.NewGuid();
        var malformedStatusRun = Guid.NewGuid();
        const string invalidRun = "invalid-run-id";
        (Guid RunId, string Table, string Field, object Value)[] badNumbers =
        [
            (Guid.NewGuid(), "native_dungeon_rounds", "dungeon_id", "invalid dungeon"),
            (Guid.NewGuid(), "native_dungeon_rounds", "revision", 0.5),
            (Guid.NewGuid(), "native_dungeon_rounds", "revision", long.MaxValue),
            (Guid.NewGuid(), "native_dungeon_round_members", "seat", 0.5),
            (malformedStatusRun, "native_dungeon_rounds", "settled", 0.5)
        ];
        (Guid RunId, string Field)[] binaryFields =
        [
            (Guid.NewGuid(), "pvf_hash"),
            (Guid.NewGuid(), "format"),
            (Guid.NewGuid(), "document")
        ];
        var originalText = new Dictionary<Guid, string>();
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = mixed.Path }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = """
                INSERT INTO native_dungeon_rounds(run_id,dungeon_id,pvf_hash,preparation_hash,revision,format,document,settled,created_utc)
                SELECT $clone,dungeon_id,pvf_hash,preparation_hash,revision,format,$document,settled,created_utc-1
                  FROM native_dungeon_rounds WHERE run_id=$source;
                INSERT INTO native_dungeon_round_members(run_id,seat,character_id,account_id)
                SELECT $clone,seat,character_id,account_id FROM native_dungeon_round_members WHERE run_id=$source;
                """;
            command.Parameters.AddWithValue("$source", mixedRun);
            var clone = command.Parameters.Add("$clone", SqliteType.Text);
            var document = command.Parameters.Add("$document", SqliteType.Text);
            foreach (var (id, content) in new[] { (corruptRun.ToString("N"), "{"),
                (missingDeadline.ToString("N"), """{"Cards":{"Phase":2,"StageDeadlineMilliseconds":null}}"""),
                (invalidRun, "{}") })
            {
                clone.Value = id;
                document.Value = content;
                command.ExecuteNonQuery();
            }
            foreach (var bad in badNumbers)
            {
                clone.Value = bad.RunId.ToString("N");
                document.Value = JsonSerializer.Serialize(mixedPrepared.Stored.Document with { RunId = bad.RunId });
                command.ExecuteNonQuery();
                using var damage = db.CreateCommand();
                if (bad.Field == "settled")
                {
                    damage.CommandText = "PRAGMA ignore_check_constraints=ON";
                    damage.ExecuteNonQuery();
                }
                damage.CommandText = $"UPDATE {bad.Table} SET {bad.Field}=$value WHERE run_id=$run";
                damage.Parameters.AddWithValue("$value", bad.Value);
                damage.Parameters.AddWithValue("$run", clone.Value);
                Check(damage.ExecuteNonQuery() == 1, "set one damaged numeric field on the isolated settlement sibling");
                if (bad.Field == "settled")
                {
                    damage.CommandText = "PRAGMA ignore_check_constraints=OFF";
                    damage.ExecuteNonQuery();
                }
            }
            foreach (var bad in binaryFields)
            {
                clone.Value = bad.RunId.ToString("N");
                document.Value = JsonSerializer.Serialize(mixedPrepared.Stored.Document with { RunId = bad.RunId });
                Check(command.ExecuteNonQuery() == 2, $"clone a valid round and membership for {bad.Field}");
                using var damage = db.CreateCommand();
                damage.Parameters.AddWithValue("$run", clone.Value);
                damage.CommandText = $"SELECT {bad.Field} FROM native_dungeon_rounds WHERE run_id=$run";
                originalText.Add(bad.RunId, (string)damage.ExecuteScalar()!);
                damage.CommandText = $"UPDATE native_dungeon_rounds SET {bad.Field}=CAST({bad.Field} AS BLOB) WHERE run_id=$run";
                Check(damage.ExecuteNonQuery() == 1, $"store {bad.Field} bytes using SQLite BLOB type");
            }
        }
        foreach (var bad in badNumbers)
            Check(InvalidRejected(() => mixed.Store.LoadDungeonRound(bad.RunId, source)),
                $"direct settlement load rejects a damaged {bad.Field}");
        foreach (var bad in binaryFields)
            Check(InvalidRejected(() => mixed.Store.LoadDungeonRound(bad.RunId, source)),
                $"direct settlement load rejects a BLOB {bad.Field}");
        var mixedRecovery = new NativeDungeonRecovery(new LocalStore(mixed.Path), new FixedTime(now)).RecoverDue();
        Check(mixedRecovery.Rounds.Count == 1 && mixedRecovery.Rounds[0].Settled,
            $"the healthy round settles alongside invalid records (rounds: {JsonSerializer.Serialize(mixedRecovery.Rounds.Select(round => new { round.RunId, round.Phase, round.Settled, round.NextDeadlineMilliseconds }))}; "
            + $"failures: {string.Join(" | ", mixedRecovery.Failures.Select(failure => $"{failure.RunId:N} {failure.Error}"))})");
        Check(mixedRecovery.Failures.Count == 3 + badNumbers.Length + binaryFields.Length
            && binaryFields.All(field => mixedRecovery.Failures.Any(failure =>
                failure.RunId == field.RunId && failure.Error.Contains(field.Field, StringComparison.Ordinal)))
            && mixedRecovery.Failures.Any(failure => failure.RunId == corruptRun)
            && mixedRecovery.Failures.Any(failure => failure.RunId == missingDeadline
                && failure.Error.Contains("StageDeadlineMilliseconds", StringComparison.Ordinal))
            && mixedRecovery.Failures.Any(failure => failure.Error.Contains(invalidRun, StringComparison.Ordinal))
            && badNumbers.All(bad => mixedRecovery.Failures.Any(failure => failure.RunId == bad.RunId
                && failure.Error.Contains(bad.Field, StringComparison.Ordinal)))
            && mixedRecovery.Rounds.Single() is { Settled: true } good && good.RunId == completed.InstanceId
            && Reload(mixed, source).State.Money == 1026
            && Scalar(mixed.Path, "SELECT COUNT(*) FROM native_dungeon_rounds WHERE settled=0 AND revision=0") == 5 + binaryFields.Length
            && Scalar(mixed.Path, "SELECT COUNT(*) FROM native_dungeon_rounds WHERE settled=0 AND document='{'") == 1,
            "malformed pending rows remain intact and identifiable while the valid sibling settles once");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = mixed.Path }.ToString()))
        {
            db.Open();
            foreach (var bad in badNumbers)
            {
                using var check = db.CreateCommand();
                check.CommandText = $"SELECT {bad.Field} FROM {bad.Table} WHERE run_id=$run";
                check.Parameters.AddWithValue("$run", bad.RunId.ToString("N"));
                Check(Equals(check.ExecuteScalar(), bad.Value), $"recovery preserves the raw damaged {bad.Field}");
            }
            foreach (var bad in binaryFields)
            {
                using var check = db.CreateCommand();
                check.Parameters.AddWithValue("$run", bad.RunId.ToString("N"));
                check.CommandText = $"SELECT {bad.Field} FROM native_dungeon_rounds WHERE run_id=$run";
                string expected = originalText[bad.RunId];
                Check(check.ExecuteScalar() is byte[] savedBytes && savedBytes.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(expected)),
                    $"recovery preserves every byte and the SQLite type of {bad.Field}");
                check.CommandText = $"UPDATE native_dungeon_rounds SET {bad.Field}=$text WHERE run_id=$run";
                check.Parameters.AddWithValue("$text", expected);
                Check(check.ExecuteNonQuery() == 1
                    && mixed.Store.LoadDungeonRound(bad.RunId, source) is { Revision: 0, Settled: false } restored
                    && restored.Document.RunId == bad.RunId, $"restoring {bad.Field} as TEXT restores the original load");
            }
        }

        var finalPhase = Create("FinalPhase", source); Prepare(finalPhase, source, old);
        Advance(finalPhase, source, NativeDungeonCardOperation.Rights, old);
        Advance(finalPhase, source, NativeDungeonCardOperation.Select, old + 1, new(0, 0));
        Advance(finalPhase, source, NativeDungeonCardOperation.Select, old + 2, new(1, 1));
        var payPending = new NativeDungeonRecovery(new LocalStore(finalPhase.Path), new FixedTime(now)).RecoverDue();
        Check(payPending.Rounds.Single() is { Phase: 5, Settled: true, Transitions: 0 } && Reload(finalPhase, source).State.Money == 933,
            "a stop between committed phase5 and payout resumes its receipt transaction without repeating selection or fees");
        var statusRecovery = new NativeDungeonRecovery(new LocalStore(finalPhase.Path), new FixedTime(now));
        var statusOnlyBackup = LocalStore.BackupBeforeDungeonRecovery(finalPhase.Path);
        Check(statusOnlyBackup.Pending == 0 && statusOnlyBackup.Path == null && statusRecovery.RecoverDue().Rounds.Count == 0,
            "the backup and scan both skip a finalized settlement status");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = finalPhase.Path }.ToString()))
        {
            db.Open();
            using var damage = db.CreateCommand();
            damage.CommandText = """
                PRAGMA ignore_check_constraints=ON;
                UPDATE native_dungeon_rounds SET settled=0.5;
                PRAGMA ignore_check_constraints=OFF;
                """;
            damage.ExecuteNonQuery();
        }
        InvalidDataException? backupRefusal = null;
        try { _ = LocalStore.BackupBeforeDungeonRecovery(finalPhase.Path); }
        catch (InvalidDataException failure) { backupRefusal = failure; }
        string backupDirectory = Path.Combine(Path.GetDirectoryName(finalPhase.Path)!, "Backups");
        Check(backupRefusal?.Message.Contains(completed.InstanceId.ToString("N"), StringComparison.Ordinal) == true
            && backupRefusal.Message.Contains("settled", StringComparison.Ordinal)
            && Directory.Exists(backupDirectory) && Directory.GetFiles(backupDirectory).Length == 0
            && Scalar(finalPhase.Path, "SELECT COUNT(*) FROM native_dungeon_rounds WHERE typeof(settled)='real' AND settled=0.5") == 1,
            "strict backup integrity reports a malformed settled status even when no valid pending rows exist");

        var missing = Create("Missing", source); Prepare(missing, source, old);
        string archived = Path.GetFullPath(Path.Combine(missing.Store.PvfHistoryDirectory, source.ContentHash + ".pvf"));
        Check(archived.StartsWith(Path.GetFullPath(directory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "owned recovery fixture path boundary");
        string withheld = archived + ".withheld"; File.Move(archived, withheld, false);
        var absent = new NativeDungeonRecovery(new LocalStore(missing.Path), new FixedTime(now)).RecoverDue();
        Check(absent.Failures.Count == 1 && Reload(missing, source).State.Money == 1000 && missing.Store.PendingDungeonRounds().Count == 1,
            "a missing exact archive preserves the pending record instead of falling back to a live/source/default PVF");
        File.Move(withheld, archived, false);
        Check(new NativeDungeonRecovery(new LocalStore(missing.Path), new FixedTime(now)).RecoverDue().Rounds.Single().Settled,
            "restoring the actual original archive makes the same pending record retryable without regenerating it");

        var mismatched = Create("Mismatch", source); Prepare(mismatched, source, old);
        string mismatchPath = Path.Combine(mismatched.Store.PvfHistoryDirectory, source.ContentHash + ".pvf"), saved = mismatchPath + ".saved";
        File.Move(mismatchPath, saved, false); File.Copy(live, mismatchPath, false);
        var mismatch = new NativeDungeonRecovery(new LocalStore(mismatched.Path), new FixedTime(now)).RecoverDue();
        Check(mismatch.Failures.Count == 1 && mismatched.Store.PendingDungeonRounds().Count == 1 && Reload(mismatched, source).State.Money == 1000,
            "a valid but different archive under an old hash name is rejected without altering rewards or overwriting the file");
        Check(InvalidRejected(() => new NativePvfHistory(mismatched.Store.PvfHistoryDirectory).Preserve(source)),
            "preservation cannot silently replace a mismatched existing history file");
        File.Delete(mismatchPath); File.Move(saved, mismatchPath, false);
        Check(new NativeDungeonRecovery(new LocalStore(mismatched.Path), new FixedTime(now)).RecoverDue().Rounds.Single().Settled,
            "the original restored bytes recover the pending reward after an archive-integrity failure");
        Console.WriteLine("PASS 持久PVF原句柄快照、原生全阶段期限、独立进程恢复/备份、部分选牌与缺失/错版归档重试；未操作客户端");
    }

    private static string RecoverInNewProcess(string database)
    {
        string executable = Environment.ProcessPath ?? throw new InvalidDataException("selftest process path unavailable");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(database)! };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.GetFullPath(Environment.GetCommandLineArgs()[0]));
        start.ArgumentList.Add("--recover-dungeon-clears"); start.ArgumentList.Add(database);
        using var process = Process.Start(start) ?? throw new InvalidDataException("cannot start isolated recovery child");
        Console.WriteLine($"SELFTEST_RECOVERY_PROCESS pid={process.Id} database={database}");
        Task<string> output = process.StandardOutput.ReadToEndAsync(), error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30000))
        {
            process.Kill(true); process.WaitForExit();
            throw new InvalidDataException("isolated recovery child exceeded its bounded timeout; only that owned process was terminated");
        }
        string text = output.GetAwaiter().GetResult(), details = error.GetAwaiter().GetResult();
        if (process.ExitCode != 0) throw new InvalidDataException("isolated recovery child failed: " + details + text);
        return text.Trim();
    }
    private static long Scalar(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString()); db.Open();
        using var command = db.CreateCommand(); command.CommandText = sql; return Convert.ToInt64(command.ExecuteScalar());
    }
    private static bool SqliteIntegrityOk(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open(); using var command = db.CreateCommand(); command.CommandText = "PRAGMA integrity_check";
        using var rows = command.ExecuteReader();
        return rows.Read() && rows.GetString(0) == "ok" && !rows.Read();
    }

    private static void CheckBackupIncludesWal(string directory)
    {
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        using var writer = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = database, Pooling = false }.ToString());
        writer.Open();
        using var command = writer.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL";
        Check(Equals(command.ExecuteScalar(), "wal"), "enable local WAL backup fixture");
        command.CommandText = """
            PRAGMA wal_autocheckpoint=0;
            CREATE TABLE native_metadata(id INTEGER PRIMARY KEY,baseline TEXT NOT NULL);
            INSERT INTO native_metadata VALUES(1,'native85-local-v1');
            CREATE TABLE native_dungeon_rounds(run_id TEXT PRIMARY KEY,settled INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
        command.ExecuteNonQuery();
        command.CommandText = "INSERT INTO native_dungeon_rounds VALUES('committed-in-wal',0)";
        command.ExecuteNonQuery();
        Check(new FileInfo(database + "-wal").Length > 0, "keep committed fixture data in the WAL");

        var backup = LocalStore.BackupBeforeDungeonRecovery(database);
        Check(backup.Pending == 1 && backup.Path != null
            && Scalar(backup.Path, "SELECT COUNT(*) FROM native_dungeon_rounds WHERE run_id='committed-in-wal' AND settled=0") == 1
            && SqliteIntegrityOk(backup.Path)
            && Directory.GetFiles(Path.GetDirectoryName(backup.Path)!).SequenceEqual(new[] { backup.Path }),
            "the published single-file backup includes committed WAL rows without staging or journal files");
    }

    private static void CheckBackupFailurePreservesFiles(string directory)
    {
        Directory.CreateDirectory(directory); string database = Path.Combine(directory, "native85.db");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = database, Pooling = false }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE native_metadata(id INTEGER PRIMARY KEY,baseline TEXT NOT NULL);
                INSERT INTO native_metadata VALUES(1,'native85-local-v1');
                CREATE TABLE native_dungeon_rounds(run_id TEXT PRIMARY KEY,settled INTEGER NOT NULL);
                INSERT INTO native_dungeon_rounds VALUES('backup-failure-fixture',0);
                """;
            command.ExecuteNonQuery();
        }
        string blocker = Path.Combine(directory, "Backups"); byte[] blockerBytes = "owned-by-fixture"u8.ToArray();
        File.WriteAllBytes(blocker, blockerBytes);
        byte[] sourceBytes = File.ReadAllBytes(database); IOException? failure = null;
        try { LocalStore.BackupBeforeDungeonRecovery(database); }
        catch (IOException error) { failure = error; }
        Check(failure != null && File.ReadAllBytes(blocker).AsSpan().SequenceEqual(blockerBytes)
            && File.ReadAllBytes(database).AsSpan().SequenceEqual(sourceBytes)
            && Scalar(database, "SELECT COUNT(*) FROM native_dungeon_rounds WHERE settled=0") == 1
            && Directory.GetFiles(directory, "*.partial").Length == 0,
            "a real backup directory failure preserves its original I/O error, the source and the pre-existing blocking file");
    }
    private static bool InvalidRejected(Action action) { try { action(); return false; } catch (InvalidDataException) { return true; } }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native durable recovery selftest failed: " + operation); }
}
