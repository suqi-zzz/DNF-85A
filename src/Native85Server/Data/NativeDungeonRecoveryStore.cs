using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Native85Server.Data;

internal sealed record NativePendingDungeonRound(Guid RunId, int DungeonId, string ArchiveHash, long Revision,
    byte Phase, long? NextDeadlineMilliseconds, string? BackupVersion);
internal sealed record NativePendingDungeonFailure(string RawRunId, string Error, Guid? RunId = null);
internal sealed record NativePendingDungeonScan(IReadOnlyList<NativePendingDungeonRound> Rounds,
    IReadOnlyList<NativePendingDungeonFailure> Failures);
internal sealed record NativeRecoveryBackup(string? Path, IReadOnlyDictionary<string, string> PendingRoundVersions)
{
    internal int Pending => PendingRoundVersions.Count;
}

internal sealed partial class LocalStore
{
    private const string MalformedSettlementStatus = "NOT (typeof(settled)='integer' AND settled IN (0,1))";
    private const string InspectSettlementStatus = $"(settled=0 OR {MalformedSettlementStatus})";

    private static string DescribeDungeonRunId(object value) => value switch
    {
        string text => text,
        byte[] blob => "BLOB:" + Convert.ToHexString(blob),
        DBNull => "NULL",
        _ => value.GetType().Name + ":" + Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)
    };

    private static string DungeonRunIdKey(object value) => value is string text
        ? "TEXT:" + text : DescribeDungeonRunId(value);

    private static string DungeonRoundVersion(SqliteDataReader row)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        for (int column = 0; column < row.FieldCount; column++)
        {
            writer.Write(row.GetName(column));
            switch (row.GetValue(column))
            {
                case DBNull: writer.Write((byte)0); break;
                case long integer: writer.Write((byte)1); writer.Write(integer); break;
                case double real: writer.Write((byte)2); writer.Write(real); break;
                case string text: writer.Write((byte)3); writer.Write(text); break;
                case byte[] blob: writer.Write((byte)4); writer.Write(blob.Length); writer.Write(blob); break;
                default: throw new InvalidDataException($"结算字段 {row.GetName(column)} 的 SQLite 类型无效。");
            }
        }
        writer.Flush();
        return Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length))));
    }

    private static void CheckDungeonBackupVersion(string expectedVersion, SqliteDataReader row)
    {
        if (DungeonRoundVersion(row) != expectedVersion)
            throw new InvalidDataException("结算记录已在备份后变更，须重新备份后再执行维护恢复。");
    }

    internal string PvfHistoryDirectory => _pvfHistory.DirectoryPath;
    internal NativePvfArchive OpenDungeonArchive(string contentHash) => _pvfHistory.Open(contentHash);

    internal IReadOnlyList<NativePendingDungeonRound> PendingDungeonRounds(int? accountId = null, int? characterId = null)
        => ScanPendingDungeonRounds(accountId, characterId).Rounds;

    internal NativePendingDungeonScan ScanPendingDungeonRounds(int? accountId = null, int? characterId = null,
        IReadOnlyDictionary<string, string>? includedRoundVersions = null)
    {
        if ((accountId == null) != (characterId == null) || accountId is <= 0 || characterId is <= 0)
            throw new InvalidDataException("待恢复结算的角色查询归属不完整。");
        lock (_gate)
        {
            using var db = Open(); using var command = db.CreateCommand();
            command.CommandText = $"""
                SELECT r.* FROM native_dungeon_rounds r
                WHERE {InspectSettlementStatus} AND ($account IS NULL OR EXISTS(
                  SELECT 1 FROM native_dungeon_round_members m
                  WHERE m.run_id=r.run_id AND m.account_id=$account AND m.character_id=$character))
                ORDER BY r.created_utc,r.run_id
                """;
            command.Parameters.AddWithValue("$account", (object?)accountId ?? DBNull.Value);
            command.Parameters.AddWithValue("$character", (object?)characterId ?? DBNull.Value);
            var pending = new List<NativePendingDungeonRound>();
            var failures = new List<NativePendingDungeonFailure>();
            using var rows = command.ExecuteReader();
            int runIdColumn = rows.GetOrdinal("run_id"), dungeonIdColumn = rows.GetOrdinal("dungeon_id");
            int hashColumn = rows.GetOrdinal("pvf_hash"), revisionColumn = rows.GetOrdinal("revision");
            int formatColumn = rows.GetOrdinal("format"), documentColumn = rows.GetOrdinal("document"), settledColumn = rows.GetOrdinal("settled");
            while (rows.Read())
            {
                object runIdValue = rows.GetValue(runIdColumn);
                string rawRunId = DescribeDungeonRunId(runIdValue);
                string? backupVersion = null;
                if (includedRoundVersions != null
                    && !includedRoundVersions.TryGetValue(DungeonRunIdKey(runIdValue), out backupVersion)) continue;
                Guid? parsedRunId = null;
                try
                {
                    if (runIdValue is not string)
                        throw new InvalidDataException("结算字段 run_id 不是 SQLite 文本。");
                    if (!Guid.TryParseExact(rawRunId, "N", out var runId) || runId == Guid.Empty)
                        throw new InvalidDataException("实例标识不是N格式GUID。");
                    parsedRunId = runId;
                    if (backupVersion != null) CheckDungeonBackupVersion(backupVersion, rows);
                    _ = ReadDungeonInteger(rows, settledColumn, "settled", 0, 1);
                    int dungeonId = (int)ReadDungeonInteger(rows, dungeonIdColumn, "dungeon_id", 1, int.MaxValue);
                    long revision = ReadDungeonRevision(rows, revisionColumn, settled: false);
                    if (ReadDungeonText(rows, formatColumn, "format") != DungeonRoundFormat)
                        throw new InvalidDataException("持久化格式不是当前结算版本。");
                    using var document = JsonDocument.Parse(ReadDungeonText(rows, documentColumn, "document"));
                    if (document.RootElement.ValueKind != JsonValueKind.Object
                        || !document.RootElement.TryGetProperty("Cards", out var cards)
                        || cards.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("结算文档缺少Cards对象。");
                    if (!cards.TryGetProperty("Phase", out var phaseValue)
                        || phaseValue.ValueKind != JsonValueKind.Number || !phaseValue.TryGetByte(out byte phase))
                        throw new InvalidDataException("结算文档缺少有效Phase。");
                    if (phase is < 2 or > 5) throw new InvalidDataException("结算阶段必须是2到5。");
                    long? deadline = null;
                    if (phase != 5)
                    {
                        string deadlineName = phase == 4 ? "CardDeadlineMilliseconds" : "StageDeadlineMilliseconds";
                        if (!cards.TryGetProperty(deadlineName, out var deadlineValue)
                            || deadlineValue.ValueKind != JsonValueKind.Number || !deadlineValue.TryGetInt64(out long absoluteDeadline))
                            throw new InvalidDataException($"结算文档缺少有效{deadlineName}。");
                        deadline = absoluteDeadline;
                    }
                    pending.Add(new(runId, dungeonId, ReadDungeonText(rows, hashColumn, "pvf_hash"), revision, phase, deadline, backupVersion));
                }
                catch (Exception error) when (error is InvalidDataException or JsonException or FormatException or OverflowException
                    or InvalidOperationException or KeyNotFoundException)
                { failures.Add(new(rawRunId, error.Message, parsedRunId)); }
            }
            return new(pending, failures);
        }
    }

    // The maintenance entry point backs up existing data before LocalStore's
    // schema initialization or any recovery write. A no-work inspection does
    // not instantiate LocalStore or alter an older native database.
    internal static NativeRecoveryBackup BackupBeforeDungeonRecovery(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException("结算恢复只接受已有85A数据库，不创建空运行库。", path);
        using var source = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        source.Open(); using var query = source.CreateCommand();
        query.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='native_metadata'";
        if (Convert.ToInt32(query.ExecuteScalar()) != 1) throw new InvalidDataException("结算恢复拒绝其他版本数据库。");
        query.CommandText = "SELECT baseline FROM native_metadata WHERE id=1";
        if (!Equals(query.ExecuteScalar(), "native85-local-v1")) throw new InvalidDataException("结算恢复数据库基线不符。");
        query.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='native_dungeon_rounds'";
        if (Convert.ToInt32(query.ExecuteScalar()) == 0) return new(null, new Dictionary<string, string>());
        query.CommandText = $"SELECT 1 FROM native_dungeon_rounds WHERE {InspectSettlementStatus} LIMIT 1";
        if (query.ExecuteScalar() == null) return new(null, new Dictionary<string, string>());
        string backups = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "Backups"); Directory.CreateDirectory(backups);
        string destination = System.IO.Path.Combine(backups, "native85-before-clear-recovery-"
            + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmssfff", System.Globalization.CultureInfo.InvariantCulture)
            + "-" + Guid.NewGuid().ToString("N") + ".db");
        string staging = System.IO.Path.Combine(backups, ".native85-clear-backup-" + Guid.NewGuid().ToString("N") + ".partial");
        bool ownsStaging = false;
        Exception? backupError = null;
        var pendingRoundVersions = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            // Only the completed copy is published with a .db extension. A
            // failed CreateNew never authorizes cleanup of somebody else's
            // file at this name.
            using (File.Open(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                ownsStaging = true;
            using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = staging, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
            {
                copy.Open(); source.BackupDatabase(copy);
                using var validate = copy.CreateCommand();
                // The published backup must be self-contained, including when
                // its source currently uses WAL. Close/checkpoint the copy's
                // journal before validating and moving its single main file.
                validate.CommandText = "PRAGMA journal_mode=DELETE";
                if (!string.Equals(Convert.ToString(validate.ExecuteScalar()), "delete", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"结算恢复备份不能转换为独立SQLite文件：{staging}");
                validate.CommandText = "PRAGMA integrity_check";
                bool integrityOk;
                using (var rows = validate.ExecuteReader())
                    integrityOk = rows.Read() && string.Equals(rows.GetString(0), "ok", StringComparison.OrdinalIgnoreCase) && !rows.Read();
                if (!integrityOk)
                {
                    validate.CommandText = $"SELECT run_id FROM native_dungeon_rounds WHERE {MalformedSettlementStatus} ORDER BY run_id LIMIT 10";
                    var invalidIds = new List<string>();
                    using (var invalid = validate.ExecuteReader())
                        while (invalid.Read()) invalidIds.Add(DescribeDungeonRunId(invalid.GetValue(0)));
                    string detail = invalidIds.Count == 0 ? "" : $" settled 无效的记录（最多列出10条）：{string.Join(", ", invalidIds)}。";
                    throw new InvalidDataException($"结算恢复备份SQLite完整性校验失败：{staging}。{detail}");
                }
                validate.CommandText = $"SELECT * FROM native_dungeon_rounds WHERE {InspectSettlementStatus}";
                using var pendingRows = validate.ExecuteReader();
                int runIdColumn = pendingRows.GetOrdinal("run_id");
                while (pendingRows.Read())
                    pendingRoundVersions[DungeonRunIdKey(pendingRows.GetValue(runIdColumn))] = DungeonRoundVersion(pendingRows);
            }
            if (pendingRoundVersions.Count == 0) return new(null, pendingRoundVersions);
            using (var completed = new FileStream(staging, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                completed.Flush(true);
            File.Move(staging, destination, false);
            ownsStaging = false;
            return new(destination, pendingRoundVersions);
        }
        catch (Exception error)
        {
            backupError = error;
            throw;
        }
        finally
        {
            if (ownsStaging)
            {
                try { File.Delete(staging); }
                catch (Exception cleanupError) when (backupError != null
                    && cleanupError is IOException or UnauthorizedAccessException)
                {
                    backupError.Data["DungeonRecoveryBackupCleanupError"] = $"{staging}: {cleanupError.Message}";
                }
            }
        }
    }
}
