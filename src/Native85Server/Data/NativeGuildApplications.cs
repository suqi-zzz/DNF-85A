using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    private sealed record GuildSummary(int Id, byte[] Name, byte[] MasterName, int Level, int Members)
    {
        internal byte[] Packet(bool includeId)
        {
            using var w = new PacketWriter();
            w.Byte(1);
            if (includeId) w.I32(Id);
            w.Dstr(Name); w.Dstr(MasterName); w.I32(Level); w.I32(Members);
            return w.ToArray();
        }
    }

    private static GuildSummary? ReadGuildSummary(SqliteCommand cmd, byte[]? name, int applicant)
    {
        cmd.Parameters.Clear();
        cmd.Parameters.AddWithValue("$applicant", applicant);
        cmd.Parameters.AddWithValue("$name", (object?)name ?? DBNull.Value);
        cmd.CommandText = """
            SELECT g.id,g.name,c.name,COALESCE(f.level,1),
              (SELECT count(*) FROM native_guild_member m JOIN characters r ON r.id=m.character_id WHERE m.guild_id=g.id AND r.slot>=0)
            FROM native_guild g JOIN characters c ON c.id=g.master LEFT JOIN native_guild_finance f ON f.guild_id=g.id
            WHERE ($name IS NOT NULL AND g.name=$name) OR ($name IS NULL AND
              g.id=(SELECT guild_id FROM native_guild_application WHERE character_id=$applicant))
            """;
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? new(reader.GetInt32(0),(byte[])reader[1],(byte[])reader[2],reader.GetInt32(3),reader.GetInt32(4)) : null;
    }

    internal byte[]? ApplyToGuild(LocalCharacter actor, byte[]? name, byte[]? memo,
        out (int Guild,HashSet<int> Officers)? notification)
    {
        notification=null;
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: memo == null);
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$actor",actor.Id);
            cmd.CommandText = "SELECT 1 FROM native_guild_member WHERE character_id=$actor";
            if (cmd.ExecuteScalar() != null) return name == null ? null : [0,18];
            if (memo != null)
            {
                cmd.CommandText = "SELECT 1 FROM native_guild_application WHERE character_id=$actor";
                if (cmd.ExecuteScalar() != null) return [0,18];
            }
            var guild = ReadGuildSummary(cmd,name,actor.Id);
            if (guild == null) return name == null ? [0] : [0,21];
            if (memo != null)
            {
                cmd.Parameters.AddWithValue("$guild",guild.Id);
                cmd.CommandText = """
                    SELECT count(*) FROM native_guild_application p JOIN characters c ON c.id=p.character_id
                    WHERE p.guild_id=$guild AND c.slot>=0
                    """;
                if (Convert.ToInt32(cmd.ExecuteScalar()) >= 50) return [0,95];
                cmd.Parameters.AddWithValue("$memo",memo);
                cmd.Parameters.AddWithValue("$now",_clock.GetUtcNow().ToUnixTimeSeconds());
                cmd.CommandText = "INSERT INTO native_guild_application VALUES($applicant,$guild,$memo,$now)";
                cmd.ExecuteNonQuery();
                cmd.CommandText = "SELECT character_id FROM native_guild_roles WHERE guild_id=$guild AND grade IN (1,2)";
                var officers=new HashSet<int>();
                using var rows=cmd.ExecuteReader();
                while(rows.Read()) officers.Add(rows.GetInt32(0));
                notification=(guild.Id,officers);
            }
            tx.Commit();
            return guild.Packet(name == null || memo != null);
        }
    }

    internal byte[] GuildApplicants(LocalCharacter actor)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:true);
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$role",actor.Id);
        cmd.CommandText = "SELECT guild_id FROM native_guild_roles WHERE character_id=$role AND grade IN (1,2)";
        if (cmd.ExecuteScalar() is not long guild) return [0,36];
        cmd.Parameters.AddWithValue("$guild",guild);
        cmd.CommandText = """
            SELECT c.id,c.name,c.job,c.grow_type,c.level,a.sex,p.memo,p.created_utc FROM native_guild_application p
            JOIN characters c ON c.id=p.character_id JOIN accounts a ON a.id=c.account_id
            WHERE guild_id=$guild AND c.slot>=0 ORDER BY p.created_utc,p.character_id LIMIT 50
            """;
        using var rows = new PacketWriter();
        int count = 0;
        long now = _clock.GetUtcNow().ToUnixTimeSeconds();
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                count++;
                rows.I32(r.GetInt32(0)); rows.Dstr((byte[])r[1]); rows.Byte(r.GetByte(2)); rows.Byte(r.GetByte(3));
                rows.Byte(r.GetByte(4)); rows.Byte(r.GetByte(5)); rows.Dstr((byte[])r[6]);
                rows.I32((int)Math.Clamp(now - r.GetInt64(7),0,int.MaxValue));
            }
        using var w = new PacketWriter(); w.Byte(1); w.I32(count); w.Bytes(rows.ToArray());
        return w.ToArray();
    }
    internal int PendingGuildApplications(int character)
    {
        using var db=Open();using var cmd=db.CreateCommand();
        cmd.CommandText="""
            SELECT COUNT(*) FROM native_guild_application p JOIN characters c ON c.id=p.character_id
            JOIN native_guild_roles r ON r.guild_id=p.guild_id
            WHERE r.character_id=$role AND r.grade IN (1,2) AND c.slot>=0
            """;
        cmd.Parameters.AddWithValue("$role",character);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    internal (byte[]? Reply, LoadedCharacter? Joined) ResolveGuildApplication(LocalCharacter actor, int target,
        CommandType action, NativePvfResources settings)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$actor",actor.Id);
            bool cancel = action == CommandType.ENUM_CMDPACKET_CANCEL_JOIN_GUILD;
            bool approve = action == CommandType.ENUM_CMDPACKET_APPROVE_JOIN_GUILD;
            int applicant = cancel ? actor.Id : target;
            int guild = target;
            if (cancel)
            {
                cmd.CommandText = "SELECT 1 FROM native_guild_member WHERE character_id=$actor";
                if (cmd.ExecuteScalar() != null) return (null,null);
            }
            else
            {
                cmd.CommandText = "SELECT guild_id FROM native_guild_roles WHERE character_id=$actor AND grade IN (1,2)";
                if (cmd.ExecuteScalar() is not long id) return (null,null);
                guild = checked((int)id);
            }
            cmd.Parameters.AddWithValue("$guild",guild); cmd.Parameters.AddWithValue("$applicant",applicant);
            cmd.CommandText = "DELETE FROM native_guild_application WHERE guild_id=$guild AND character_id=$applicant";
            bool removed = cmd.ExecuteNonQuery() != 0;
            if (!approve) { tx.Commit(); return ([1],null); }
            using var reply = new PacketWriter();
            if (!removed) { reply.Byte(0); reply.Byte(21); reply.I32(applicant); return (reply.ToArray(),null); }
            cmd.CommandText = "SELECT account_id,job FROM characters WHERE id=$applicant AND slot>=0";
            int account, job;
            using (var row = cmd.ExecuteReader())
            {
                if (!row.Read()) { reply.Byte(0); reply.Byte(3); reply.I32(applicant); return (reply.ToArray(),null); }
                account = row.GetInt32(0); job = row.GetInt32(1);
            }
            var owner = LoadCharacter(db,tx,account,applicant,settings.Templates[checked((byte)job)],settings.Archive);
            if (owner.State.GuildId != 0) { reply.Byte(0); reply.Byte(39); reply.I32(applicant); return (reply.ToArray(),null); }
            if (GuildDepartureCoolingDown(db,tx,applicant)) { reply.Byte(0); reply.Byte(104); reply.I32(applicant); tx.Commit(); return (reply.ToArray(),null); }
            cmd.CommandText = "SELECT name FROM native_guild WHERE id=$guild";
            var state = owner.State with { GuildId = guild, GuildName = (byte[])cmd.ExecuteScalar()! };
            cmd.Parameters.AddWithValue("$now",_clock.GetUtcNow().ToUnixTimeSeconds());
            cmd.CommandText = "INSERT INTO native_guild_member VALUES($applicant,$guild,$now)";
            cmd.ExecuteNonQuery();
            SaveWorldDocument(db,tx,applicant,state);
            tx.Commit(); reply.Byte(1); reply.I32(applicant);
            return (reply.ToArray(),owner with { State = state });
        }
    }
}
