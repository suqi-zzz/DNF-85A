using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Native85Server.Data;

internal sealed record NativePendingDungeonRound(Guid RunId, int DungeonId, string ArchiveHash, long Revision,
    byte Phase, long? NextDeadlineMilliseconds);
internal sealed record NativeRecoveryBackup(int Pending, string? Path);

internal sealed partial class LocalStore
{
    internal string PvfHistoryDirectory => _pvfHistory.DirectoryPath;
    internal NativePvfArchive OpenDungeonArchive(string contentHash) => _pvfHistory.Open(contentHash);

    internal IReadOnlyList<NativePendingDungeonRound> PendingDungeonRounds(int? accountId = null, int? characterId = null)
    {
        if ((accountId == null) != (characterId == null) || accountId is <= 0 || characterId is <= 0)
            throw new InvalidDataException("待恢复结算的角色查询归属不完整。");
        lock (_gate)
        {
            using var db = Open(); using var command = db.CreateCommand();
            command.CommandText = """
                SELECT r.run_id,r.dungeon_id,r.pvf_hash,r.revision,r.format,r.document FROM native_dungeon_rounds r
                WHERE r.settled=0 AND ($account IS NULL OR EXISTS(
                  SELECT 1 FROM native_dungeon_round_members m
                  WHERE m.run_id=r.run_id AND m.account_id=$account AND m.character_id=$character))
                ORDER BY r.created_utc,r.run_id
                """;
            command.Parameters.AddWithValue("$account", (object?)accountId ?? DBNull.Value);
            command.Parameters.AddWithValue("$character", (object?)characterId ?? DBNull.Value);
            var pending = new List<NativePendingDungeonRound>(); using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                if (!Guid.TryParseExact(rows.GetString(0), "N", out var runId))
                    throw new InvalidDataException("待恢复结算的实例标识损坏。");
                if (rows.GetString(4) != DungeonRoundFormat) throw new InvalidDataException("待恢复结算格式不含当前所需的持久期限。");
                using var document = JsonDocument.Parse(rows.GetString(5));
                var cards = document.RootElement.GetProperty("Cards"); byte phase = cards.GetProperty("Phase").GetByte();
                if (phase is < 2 or > 5) throw new InvalidDataException("待恢复结算阶段无效。");
                var rawDeadline = phase == 5 ? default : cards.GetProperty(phase == 4 ? "CardDeadlineMilliseconds" : "StageDeadlineMilliseconds");
                long? deadline = phase == 5 ? null : rawDeadline.GetInt64();
                pending.Add(new(runId, rows.GetInt32(1), rows.GetString(2), rows.GetInt64(3), phase, deadline));
            }
            return pending;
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
        if (Convert.ToInt32(query.ExecuteScalar()) == 0) return new(0, null);
        query.CommandText = "SELECT COUNT(*) FROM native_dungeon_rounds WHERE settled=0";
        int pending = Convert.ToInt32(query.ExecuteScalar()); if (pending == 0) return new(0, null);
        string backups = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "Backups"); Directory.CreateDirectory(backups);
        string destination = System.IO.Path.Combine(backups, "native85-before-clear-recovery-"
            + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmssfff", System.Globalization.CultureInfo.InvariantCulture)
            + "-" + Guid.NewGuid().ToString("N") + ".db");
        using (File.Open(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = destination, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
        { copy.Open(); source.BackupDatabase(copy); }
        return new(pending, destination);
    }
}
