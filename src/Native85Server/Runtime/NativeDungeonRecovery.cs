using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;

namespace Native85Server.Runtime;

internal sealed record NativeRecoveredDungeonRound(Guid RunId, byte Phase, bool Settled, int Transitions, NativeDungeonClearPaid? Payout)
{
    public long? NextDeadlineMilliseconds { get; init; }
}
internal sealed record NativeDungeonRecoveryFailure(Guid RunId, string Error);
internal sealed record NativeDungeonRecoveryResult(IReadOnlyList<NativeRecoveredDungeonRound> Rounds,
    IReadOnlyList<NativeDungeonRecoveryFailure> Failures)
{
    public IReadOnlyList<NativeDungeonCardCommit> CardCommits { get; init; } = [];
}

/// <summary>Recover committed pending rewards against their exact durable PVF.
/// Only real elapsed native timers advance a round. No paid card is auto-bought,
/// EXP/quest preparation is not repeated, and clients are not driven here.</summary>
internal sealed class NativeDungeonRecovery(LocalStore store, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    internal NativeDungeonRecoveryResult RecoverDue(int? accountId = null, int? characterId = null,
        IReadOnlyDictionary<string, string>? includedRoundVersions = null)
    {
        long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
        var recovered = new List<NativeRecoveredDungeonRound>(); var failures = new List<NativeDungeonRecoveryFailure>();
        var cardCommits = new List<NativeDungeonCardCommit>();
        var archives = new Dictionary<string, (NativePvfArchive Archive, IReadOnlyDictionary<byte, CharacterTemplate> Templates)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var scan = store.ScanPendingDungeonRounds(accountId, characterId, includedRoundVersions);
            foreach (var failure in scan.Failures)
                failures.Add(new(failure.RunId ?? Guid.Empty, $"run_id={failure.RawRunId}: {failure.Error}"));
            foreach (var pending in scan.Rounds)
            {
                try
                {
                    if (pending.Phase != 5 && pending.NextDeadlineMilliseconds is { } future && now < future)
                    {
                        recovered.Add(new(pending.RunId, pending.Phase, false, 0, null) { NextDeadlineMilliseconds = future });
                        continue; // a future timer needs no whole-archive/template reload
                    }
                    if (!archives.TryGetValue(pending.ArchiveHash, out var resources))
                    {
                        var archive = store.OpenDungeonArchive(pending.ArchiveHash);
                        try { resources = (archive, CharacterTemplates.Load(archive)); }
                        catch { archive.Dispose(); throw; }
                        archives.Add(pending.ArchiveHash, resources);
                    }
                    var stored = store.LoadDungeonRound(pending.RunId, resources.Archive, pending.BackupVersion); int transitions = 0;
                    for (int step = 0; !stored.Settled && stored.Document.Cards.Phase != 5 && step < 3; step++)
                    {
                        var cards = stored.Document.Cards;
                        long due = (cards.Phase == 4 ? cards.CardDeadlineMilliseconds : cards.StageDeadlineMilliseconds)
                            ?? throw new InvalidDataException("已准备结算缺少可恢复的绝对截止时间。");
                        if (now < due) break;
                        // Catch up at the original due boundary. A long stop
                        // must not grant a fresh30+30+4-second wait on restart.
                        var change = store.AdvanceDungeonCards(pending.RunId, resources.Archive, resources.Templates,
                            NativeDungeonCardOperation.Timeout, 0, 0, due, expectedVersion: stored.BackupVersion);
                        if (change.Stored.Revision == stored.Revision) { stored = change.Stored; break; }
                        transitions++; stored = change.Stored; cardCommits.Add(change);
                    }
                    NativeDungeonClearPaid? payout = null;
                    if (!stored.Settled && stored.Document.Cards.Phase == 5)
                    { payout = store.PayDungeonClear(pending.RunId, resources.Archive, resources.Templates, stored.BackupVersion); stored = payout.Stored; }
                    recovered.Add(new(pending.RunId, stored.Document.Cards.Phase, stored.Settled, transitions, payout)
                    {
                        NextDeadlineMilliseconds = stored.Settled ? null : stored.Document.Cards.Phase == 4
                            ? stored.Document.Cards.CardDeadlineMilliseconds : stored.Document.Cards.StageDeadlineMilliseconds
                    });
                }
                catch (Exception error) when (error is IOException or InvalidDataException or SqliteException or JsonException or ArgumentException or UnauthorizedAccessException)
                { failures.Add(new(pending.RunId, error.Message)); }
            }
        }
        finally { foreach (var resources in archives.Values) resources.Archive.Dispose(); }
        return new(recovered, failures) { CardCommits = cardCommits };
    }
}
