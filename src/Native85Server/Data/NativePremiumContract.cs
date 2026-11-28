using Microsoft.Data.Sqlite;

namespace Native85Server.Data;

internal sealed record NativePremiumTime(byte Type, int Seconds);

internal sealed partial class LocalStore
{
    internal IReadOnlyList<NativePremiumTime> ActiveContracts(int account, long now)
    {
        using var db = Open();
        return ActiveContracts(db, null, account, now);
    }

    private static List<NativePremiumTime> ActiveContracts(SqliteConnection db, SqliteTransaction? tx, int account, long now)
    {
        using var query = db.CreateCommand();
        query.Transaction = tx;
        query.CommandText = """
            SELECT type,MAX(end_utc)-$now FROM native_account_contracts
            WHERE account_id=$account AND realm IN (0,$realm) AND start_utc<=$now AND end_utc>$now
            GROUP BY type ORDER BY type
            """;
        query.Parameters.AddWithValue("$account", account);
        query.Parameters.AddWithValue("$realm", ChannelCatalog.ActiveServerGroup);
        query.Parameters.AddWithValue("$now", now);
        using var rows = query.ExecuteReader();
        var result = new List<NativePremiumTime>();
        while (rows.Read()) result.Add(new(checked((byte)rows.GetInt32(0)), checked((int)rows.GetInt64(1))));
        return result;
    }

    private static NativePremiumTime ActivateContract(SqliteConnection db, SqliteTransaction tx, int account,
        NativePremiumProduct contract, long now, int count, int restrictCode)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$account", account);
        cmd.Parameters.AddWithValue("$realm", contract.LocalRealm ? ChannelCatalog.ActiveServerGroup : 0);
        cmd.Parameters.AddWithValue("$type", contract.Type);
        cmd.Parameters.AddWithValue("$now", now);
        cmd.CommandText = """
            SELECT start_utc,end_utc FROM native_account_contracts
            WHERE account_id=$account AND realm=$realm AND type=$type AND start_utc<=$now AND end_utc>$now
            """;
        long start = now, previousEnd = now;
        using (var row = cmd.ExecuteReader())
            if (row.Read()) { start = row.GetInt64(0); previousEnd = row.GetInt64(1); }
        long end = contract.FixedExpiry > start ? contract.FixedExpiry : checked(previousEnd + count * 86400L * contract.Days);
        var remaining = new NativePremiumTime(checked((byte)contract.Type), checked((int)(end - now)));
        cmd.CommandText = """
            INSERT INTO native_account_contracts(account_id,realm,type,start_utc,end_utc,restrict_code)
            VALUES($account,$realm,$type,$start,$end,$code)
            ON CONFLICT(account_id,realm,type) DO UPDATE SET start_utc=excluded.start_utc,
                end_utc=excluded.end_utc, restrict_code=excluded.restrict_code
            """;
        cmd.Parameters.AddWithValue("$start", start);
        cmd.Parameters.AddWithValue("$end", end);
        cmd.Parameters.AddWithValue("$code", restrictCode);
        RequireCeraWrite(cmd, "account contract");
        return remaining;
    }

    internal bool SetContractCube(int account, int character, bool enabled, byte cube, long now)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        if (!ActiveContracts(db, tx, account, now).Any(row => row.Type == 92)) return false;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO native_character_contract_cube(character_id,enabled,cube)
            SELECT id,$enabled,$cube FROM characters WHERE id=$character AND account_id=$account
            ON CONFLICT(character_id) DO UPDATE SET enabled=excluded.enabled,cube=excluded.cube
            """;
        cmd.Parameters.AddWithValue("$character", character);
        cmd.Parameters.AddWithValue("$account", account);
        cmd.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$cube", (int)cube);
        if (cmd.ExecuteNonQuery() != 1) return false;
        tx.Commit();
        return true;
    }

    internal byte[] ContractCubeSelection(int character)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT enabled,cube FROM native_character_contract_cube WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id", character);
        using var row = cmd.ExecuteReader();
        return row.Read() ? [checked((byte)row.GetInt32(0)),checked((byte)row.GetInt32(1))] : [0,0];
    }
}
