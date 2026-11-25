using Microsoft.Data.Sqlite;

namespace Native85Server.Data;

internal sealed record NativeBlacklistEntry(byte[] Name, long RegisteredUtc);
internal readonly record struct NativeBlacklistRules(int PeriodDays, int PointsPerPeriod)
{
    internal static NativeBlacklistRules Load(NativePvfArchive archive)
    {
        const string path = "etc/serverparameter.etc";
        var tokens = archive.Tokens(path);
        NativeBlacklistRules rules = default;
        for (int i = 0; i < tokens.Count; ++i)
        {
            if (tokens[i] is not { Type: 5, Text: "[black list help parameter]" }) continue;
            if (i + 2 >= tokens.Count || tokens[i + 1].Type != 2 || tokens[i + 2].Type != 2
                || tokens[i + 1].Integer < 0 || tokens[i + 2].Integer < 0)
                throw new InvalidDataException($"{path} 的黑名单积分衰减参数无效。");
            rules = new(tokens[i + 1].Integer, tokens[i + 2].Integer);
        }
        return rules;
    }
}

internal sealed partial class LocalStore
{
    private static void RefreshBlacklistPoints(SqliteConnection db, SqliteTransaction tx, int characterId,
        NativeBlacklistRules rules, long now)
    {
        long period = 86400L * rules.PeriodDays;
        if (period == 0) return;
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            SELECT black_point-offset_point,problem_child_time FROM charac_black_info
            WHERE charac_no=$id AND problem_child_time>0 AND black_point>offset_point
            """;
        command.Parameters.AddWithValue("$id", characterId);
        long points, started;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read()) return;
            points = row.GetInt64(0);
            started = row.GetInt64(1);
        }
        long elapsed = now - started;
        if (elapsed <= period) return;
        long periods = elapsed / period;
        long recovered = Math.Min(points, periods * rules.PointsPerPeriod);
        command.CommandText = """
            UPDATE charac_black_info SET offset_point=offset_point+$recovered,problem_child_time=$time WHERE charac_no=$id
            """;
        command.Parameters.AddWithValue("$recovered", recovered);
        command.Parameters.AddWithValue("$time", recovered == points ? 0 : started + periods * period);
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("屏蔽积分衰减未保存。");
    }
    internal IReadOnlyList<NativeBlacklistEntry> ReadBlacklist(int accountId)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT c.name,b.occ_time FROM charac_black_list b JOIN characters c ON c.id=b.charac_no
            WHERE b.m_id=$account ORDER BY b.charac_no LIMIT 10
            """;
        command.Parameters.AddWithValue("$account", accountId);
        using var reader = command.ExecuteReader();
        var rows = new List<NativeBlacklistEntry>();
        while (reader.Read()) rows.Add(new((byte[])reader[0], reader.GetInt64(1)));
        return rows;
    }

    internal byte ChangeBlacklist(LocalCharacter owner, byte[] name, bool register, long now)
    {
        if (register && name.AsSpan().SequenceEqual(owner.Name)) return 76;
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.Parameters.AddWithValue("$account", owner.AccountId);
        if (register)
        {
            command.CommandText = "SELECT count(*) FROM charac_black_list WHERE m_id=$account";
            if (Convert.ToInt32(command.ExecuteScalar()) >= 10) return 78;
        }
        var target = FindMailRecipient(db, tx, name);
        if (target == null) return 76;
        command.Parameters.AddWithValue("$target", target.Character.Id);
        if (register)
        {
            command.Parameters.AddWithValue("$targetAccount", target.Character.AccountId);
            command.CommandText = "SELECT EXISTS(SELECT 1 FROM gm_manifest WHERE m_id=$targetAccount)";
            if (Convert.ToInt32(command.ExecuteScalar()) != 0) return 90;
            command.Parameters.AddWithValue("$now", now);
            command.CommandText = """
                INSERT INTO charac_black_list(m_id,charac_no,occ_time) VALUES($account,$target,$now)
                ON CONFLICT(m_id,charac_no) DO NOTHING
                """;
            if (command.ExecuteNonQuery() == 0)
            {
                command.CommandText = "SELECT count(*) FROM charac_black_list WHERE m_id=$account AND charac_no=$target";
                if (Convert.ToInt32(command.ExecuteScalar()) == 1) return 74;
                throw new InvalidDataException("屏蔽关系写入失败。");
            }
            command.CommandText = """
                INSERT INTO charac_black_info(charac_no,black_point) VALUES($target,1)
                ON CONFLICT(charac_no) DO UPDATE SET black_point=black_point+1,
                    problem_child_time=CASE WHEN problem_child_time=0 AND black_point+1-offset_point>=100
                        THEN $now ELSE problem_child_time END
                """;
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("屏蔽计数写入失败。");
        }
        else
        {
            command.CommandText = "DELETE FROM charac_black_list WHERE m_id=$account AND charac_no=$target";
            if (command.ExecuteNonQuery() == 0) return 75;
            command.CommandText = """
                UPDATE charac_black_info SET black_point=black_point-1
                WHERE charac_no=$target AND black_point>offset_point
                """;
            command.ExecuteNonQuery();
        }
        tx.Commit();
        return 0;
    }
}
