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
        NativeDungeonClearPrepared Prepare(Fixture fixture, NativePvfArchive archive, long at)
        {
            uint[] components = new uint[21];
            NativeDungeonMemberPreparation?[] members = [new(fixture.Account.Id, fixture.Owner.Character.Id, new(0, 0, 0, components),
                new(26, boots), null, new(7, potion), 0, 100, 1, new(false, false), false), null, null, null];
            return fixture.Store.PrepareDungeonClear(completed, result, archive, fixture.Templates, members, at);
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
                Check(File.Exists(backup) && Scalar(backup, "SELECT settled FROM native_dungeon_rounds") == 0,
                    "the recovery command creates a consistent pre-write native database backup");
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

        var finalPhase = Create("FinalPhase", source); Prepare(finalPhase, source, old);
        Advance(finalPhase, source, NativeDungeonCardOperation.Rights, old);
        Advance(finalPhase, source, NativeDungeonCardOperation.Select, old + 1, new(0, 0));
        Advance(finalPhase, source, NativeDungeonCardOperation.Select, old + 2, new(1, 1));
        var payPending = new NativeDungeonRecovery(new LocalStore(finalPhase.Path), new FixedTime(now)).RecoverDue();
        Check(payPending.Rounds.Single() is { Phase: 5, Settled: true, Transitions: 0 } && Reload(finalPhase, source).State.Money == 933,
            "a stop between committed phase5 and payout resumes its receipt transaction without repeating selection or fees");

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
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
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
    private static bool InvalidRejected(Action action) { try { action(); return false; } catch (InvalidDataException) { return true; } }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native durable recovery selftest failed: " + operation); }
}
