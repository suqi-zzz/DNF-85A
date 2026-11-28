namespace Native85Server.Data;

internal sealed record NativeFriend(int CharacterId, byte[] Name, byte Level, byte Job, byte GrowType, byte Sex, bool Blocked);

internal sealed partial class LocalStore
{
    internal bool BlocksCharacter(int account, int character)
    {
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM charac_black_list WHERE m_id=$account AND charac_no=$id)";
        cmd.Parameters.AddWithValue("$account", account); cmd.Parameters.AddWithValue("$id", character);
        return Convert.ToBoolean(cmd.ExecuteScalar());
    }
    internal List<(int Character, bool Blocked)> FriendObservers(LocalCharacter subject)
    {
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT f.charac_no, EXISTS(SELECT 1 FROM charac_black_list b WHERE b.m_id=$account AND b.charac_no=f.charac_no)
            FROM charac_friends f WHERE f.friend_no=$target
            """;
        cmd.Parameters.AddWithValue("$account", subject.AccountId);
        cmd.Parameters.AddWithValue("$target", subject.Id);
        using var reader = cmd.ExecuteReader();
        var observers = new List<(int, bool)>();
        while (reader.Read()) observers.Add((reader.GetInt32(0), reader.GetBoolean(1)));
        return observers;
    }

    internal IReadOnlyList<NativeFriend> Friends(int character)
    {
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT c.id,c.name,c.level,c.job,c.grow_type,a.sex,
                   EXISTS(SELECT 1 FROM charac_black_list b WHERE b.m_id=c.account_id AND b.charac_no=$owner)
            FROM charac_friends f JOIN characters c ON c.id=f.friend_no JOIN accounts a ON a.id=c.account_id
            WHERE f.charac_no=$owner AND c.slot>=0 ORDER BY c.name LIMIT 32
            """;
        cmd.Parameters.AddWithValue("$owner", character);
        using var reader = cmd.ExecuteReader();
        var rows = new List<NativeFriend>();
        while (reader.Read()) rows.Add(new(reader.GetInt32(0), (byte[])reader[1], reader.GetByte(2),
            reader.GetByte(3), reader.GetByte(4), reader.GetByte(5), reader.GetBoolean(6)));
        return rows;
    }

    internal (byte Error, NativeMailRecipient? Target) ChangeFriend(LocalCharacter owner, byte[] name, bool add)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        var target = FindMailRecipient(db, tx, name, includeDeleted: !add);
        if (target == null) return (add ? (byte)1 : (byte)21, null);
        cmd.Parameters.AddWithValue("$owner", owner.Id);
        cmd.Parameters.AddWithValue("$target", target.Character.Id);
        if (add)
        {
            if (owner.Id == target.Character.Id) return (1, null);
            cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM gm_manifest WHERE m_id=$account)";
            cmd.Parameters.AddWithValue("$account", target.Character.AccountId);
            if (Convert.ToInt32(cmd.ExecuteScalar()) != 0) return (90, null);
            cmd.CommandText = "SELECT COUNT(*) FROM charac_friends f JOIN characters c ON c.id=f.friend_no WHERE charac_no=$owner AND c.slot>=0";
            if (Convert.ToInt32(cmd.ExecuteScalar()) >= 32) return (4, null);
            cmd.CommandText = "INSERT INTO charac_friends(charac_no,friend_no) VALUES($owner,$target) ON CONFLICT DO NOTHING";
        }
        else cmd.CommandText = "DELETE FROM charac_friends WHERE charac_no=$owner AND friend_no=$target";
        if (cmd.ExecuteNonQuery() != 1) return (add ? (byte)18 : (byte)21, null);
        tx.Commit();
        return (0, target);
    }
}
