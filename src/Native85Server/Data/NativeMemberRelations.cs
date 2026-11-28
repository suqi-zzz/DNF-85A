using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal byte CheckMemberRelation(LocalCharacter sender, LocalCharacter recipient, NativeMemberRules rules, bool accept)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: !accept);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$from", sender.Id);
        cmd.Parameters.AddWithValue("$to", recipient.Id);
        cmd.CommandText = "SELECT id,level FROM characters WHERE id IN ($from,$to) AND slot>=0";
        var levels = new Dictionary<int,int>();
        using (var r = cmd.ExecuteReader()) while (r.Read()) levels.Add(r.GetInt32(0),r.GetInt32(1));
        if (sender.Id == recipient.Id) return 44;
        if (levels.Count != 2) return 49;
        int first = levels[sender.Id], second = levels[recipient.Id];
        if (first == second) return 44;
        int upper = first > second ? sender.Id : recipient.Id;
        int lower = first > second ? recipient.Id : sender.Id;
        cmd.Parameters.AddWithValue("$upper", upper);
        cmd.Parameters.AddWithValue("$lower", lower);
        cmd.CommandText = "SELECT 1 FROM member_relations WHERE (upper_id=$upper AND lower_id=$lower) OR (upper_id=$lower AND lower_id=$upper)";
        if (cmd.ExecuteScalar() != null) return 50;
        DateTimeOffset now = _clock.GetUtcNow();
        long day = new NativeChannelSchedule(6).DayStart(now);
        cmd.Parameters.AddWithValue("$day", day);
        cmd.CommandText = "SELECT 1 FROM member_relation_dates WHERE character_id IN ($from,$to) AND (joined >= $day OR departed >= $day-172800)";
        if (cmd.ExecuteScalar() != null) return 55;
        if (Math.Max(first, second) < 18) return 46;
        cmd.CommandText = "SELECT 1 FROM member_relations WHERE lower_id=$lower";
        if (cmd.ExecuteScalar() != null) return first < second ? (byte)53 : (byte)43;
        cmd.CommandText = "SELECT COUNT(*) FROM member_relations WHERE upper_id=$upper";
        int count = Convert.ToInt32(cmd.ExecuteScalar());
        if (count >= rules.Capacity(levels[upper])) return first < second ? (byte)42 : (byte)52;
        // Levels can cross after registration. Never make an ancestor a descendant.
        cmd.CommandText = """
            WITH RECURSIVE parents(id) AS (SELECT $upper UNION SELECT r.upper_id FROM member_relations r
                JOIN parents p ON r.lower_id=p.id) SELECT 1 FROM parents WHERE id=$lower
            """;
        if (cmd.ExecuteScalar() != null) return 50;
        if (!accept) return 0;
        cmd.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$lowerLevel", levels[lower]);
        cmd.CommandText = "INSERT INTO member_relations(upper_id,lower_id,lower_level,joined_utc) VALUES($upper,$lower,$lowerLevel,$now)";
        cmd.ExecuteNonQuery();
        cmd.CommandText = """
            INSERT INTO member_relation_dates(character_id,joined) VALUES($from,$now),($to,$now)
            ON CONFLICT(character_id) DO UPDATE SET joined=excluded.joined
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
        return 0;
    }

    internal (int Other, byte Reason) LeaveMemberRelation(int viewer, byte[] name)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$id",viewer);
        cmd.Parameters.AddWithValue("$name",name);
        cmd.CommandText = """
            DELETE FROM member_relations WHERE
                (upper_id=$id AND lower_id=(SELECT id FROM characters WHERE name=$name AND slot>=0)) OR
                (lower_id=$id AND upper_id=(SELECT id FROM characters WHERE name=$name AND slot>=0))
            RETURNING upper_id,lower_id
            """;
        int upper, lower;
        using (var reader = cmd.ExecuteReader())
        {
            if (!reader.Read()) return (0,49);
            upper = reader.GetInt32(0); lower = reader.GetInt32(1);
        }
        cmd.CommandText = """
            INSERT INTO member_relation_dates(character_id,departed) VALUES($id,$now)
            ON CONFLICT(character_id) DO UPDATE SET departed=excluded.departed
            """;
        cmd.Parameters.AddWithValue("$now",_clock.GetUtcNow().ToUnixTimeSeconds());
        cmd.ExecuteNonQuery();
        tx.Commit();
        return viewer == upper ? (lower,(byte)2) : (upper,(byte)1);
    }

    internal byte[]? MemberList(int viewer, IReadOnlyDictionary<int,byte> channels, NativeMemberRules rules)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT r.lower_id=$id,c.id,c.level,c.name,r.experience,
                   EXISTS(SELECT 1 FROM charac_black_list b WHERE b.m_id=c.account_id AND b.charac_no=$id)
            FROM member_relations r JOIN characters c ON c.id=CASE WHEN r.upper_id=$id THEN r.lower_id ELSE r.upper_id END
            WHERE (r.upper_id=$id OR r.lower_id=$id) AND c.slot>=0 ORDER BY r.rowid
            """;
        cmd.Parameters.AddWithValue("$id",viewer);
        int[] thresholds = rules.ExperienceThresholds();
        byte[] Row(byte channel, byte level, byte[] name, bool blocked, uint experience)
        {
            var progress = NativeMemberRules.Progress(thresholds,experience);
            using var w = new PacketWriter();
            w.Byte(channel); w.Byte(level); w.Dstr(name); w.Byte(blocked ? (byte)1 : (byte)0);
            w.Byte(progress.Level); w.U32(progress.Current); w.U32(progress.Next);
            return w.ToArray();
        }
        byte[]? upper = null;
        var lowers = new List<byte[]>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            byte channel = channels.GetValueOrDefault(reader.GetInt32(1),byte.MaxValue);
            var row = Row(channel, reader.GetByte(2), (byte[])reader[3], channel != byte.MaxValue && reader.GetBoolean(5), checked((uint)reader.GetInt64(4)));
            if (reader.GetBoolean(0)) upper = row;
            else lowers.Add(row);
        }
        if (upper == null && lowers.Count == 0) return null;
        using var packet = new PacketWriter();
        packet.Byte(1); packet.Bytes(upper ?? Row(255,0,[],false,0)); packet.Byte(checked((byte)lowers.Count));
        foreach (var row in lowers) packet.Bytes(row);
        return packet.ToArray();
    }
}
