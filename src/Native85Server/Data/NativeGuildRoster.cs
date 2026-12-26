using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal byte[] GuildFeaturedMember(int guild,bool redraw)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        long today=_eventSchedule.DayStart(_clock.GetUtcNow());
        cmd.Parameters.AddWithValue("$guild",guild);cmd.Parameters.AddWithValue("$day",today);
        cmd.CommandText="""
            SELECT c.id,c.name,c.job,c.grow_type,c.level,a.sex,m.grade,
                COALESCE(json_extract(w.document,'$.GuildFeaturedDay')=$day AND json_extract(w.document,'$.FeaturedGuild')=$guild,0)
            FROM native_guild_roles m JOIN characters c ON c.id=m.character_id JOIN accounts a ON a.id=c.account_id
            JOIN character_world_state w ON w.character_id=c.id WHERE m.guild_id=$guild AND c.slot>=0 ORDER BY c.id
            """;
        var members=new List<(int Id,byte[] Name,byte Job,byte Growth,byte Level,byte Sex,byte Grade,bool Selected)>();
        using(var r=cmd.ExecuteReader())
            while(r.Read()) members.Add((r.GetInt32(0),(byte[])r[1],r.GetByte(2),r.GetByte(3),r.GetByte(4),r.GetByte(5),r.GetByte(6),r.GetBoolean(7)));
        if(members.Count==0) return [0];
        int current=members.FindIndex(m=>m.Selected);
        int index=current;
        if(current<0 || redraw)
        {
            index=current<0 ? Random.Shared.Next(members.Count) : (current+1)%members.Count;
            cmd.CommandText="""
                UPDATE character_world_state SET document=json_remove(document,'$.GuildFeaturedDay','$.FeaturedGuild')
                    WHERE character_id IN (SELECT character_id FROM native_guild_roles WHERE guild_id=$guild)
                    AND json_extract(document,'$.FeaturedGuild')=$guild;
                UPDATE character_world_state SET document=json_set(document,'$.GuildFeaturedDay',$day,'$.FeaturedGuild',$guild)
                    WHERE character_id=$chosen
                """;
            cmd.Parameters.AddWithValue("$chosen",members[index].Id);cmd.ExecuteNonQuery();
        }
        tx.Commit();
        var selected=members[index];using var w=new PacketWriter();w.Byte(1);w.Dstr(selected.Name);
        w.Byte(selected.Job);w.Byte(selected.Growth);w.Byte(selected.Level);w.Byte(selected.Sex);w.Byte(selected.Grade);
        return w.ToArray();
    }
    internal byte[] GuildSummaries(int[] keys)
    {
        if(keys.Contains(0)) return [0,34];
        using var db=Open();
        using var tx=db.BeginTransaction(deferred:true);
        using var cmd=db.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="""
            SELECT g.name,COALESCE(f.level,1) FROM native_guild g
            LEFT JOIN native_guild_finance f ON f.guild_id=g.id WHERE g.id=$guild
            """;
        var key=cmd.Parameters.Add("$guild",Microsoft.Data.Sqlite.SqliteType.Integer);
        using var rows=new PacketWriter();
        byte count=0;
        foreach(int guild in keys)
        {
            key.Value=guild;
            using var row=cmd.ExecuteReader();
            if(!row.Read()) continue;
            byte level=row.GetByte(1);
            rows.I32(guild);rows.Byte(level);rows.Byte(level>=1 ? (byte)3 : (byte)1);
            rows.Dstr((byte[])row[0]);count++;
        }
        return [1,count,..rows.ToArray()];
    }

    internal (byte Grade,byte[] Body)? GuildInfo(int characterId)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.Parameters.AddWithValue("$viewer", characterId);
        command.CommandText = """
            SELECT g.id,g.name,g.master,master.name,me.grade,COALESCE(f.level,1),COALESCE(f.fund,0),
                   COALESCE(p.experience,0),COALESCE(p.skill_points,0),COALESCE(s.guild_points,0),
                   COALESCE(s.rank,0),COALESCE(s.message,X''),COALESCE(s.power_side,0),COALESCE(s.power_join_count,0),
                   (SELECT count(*) FROM native_guild_roles m JOIN characters c ON c.id=m.character_id
                     WHERE m.guild_id=g.id AND c.slot>=0)
              FROM native_guild_roles me JOIN native_guild g ON me.guild_id=g.id
              JOIN characters master ON master.id=g.master
              LEFT JOIN native_guild_finance f ON f.guild_id=g.id
              LEFT JOIN native_guild_progress p ON p.guild_id=g.id
              LEFT JOIN native_guild_profile s ON s.guild_id=g.id
             WHERE me.character_id=$viewer
            """;
        using var packet = new PacketWriter();
        int guild, grade, fund;
        byte side, joins;
        byte[] message, master;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read()) return null;
            guild = row.GetInt32(0);
            master = (byte[])row[3];
            grade = row.GetInt32(4);
            byte level = row.GetByte(5);
            fund = row.GetInt32(6);
            message = (byte[])row[11];
            side = row.GetByte(12);
            joins = row.GetByte(13);
            packet.Dstr((byte[])row[1]);
            packet.Byte(row.GetInt32(2) == characterId ? (byte)1 : (byte)0);
            packet.Byte(level);
            packet.Byte(level >= 1 ? (byte)1 : (byte)0);
            packet.U16(checked((ushort)row.GetInt32(14)));
            packet.Byte(0); // Guild creation clears the temporary creation right.
            packet.I32(row.GetInt32(9));
            packet.Byte(row.GetByte(10));
            packet.I32(row.GetInt32(7));
            packet.U16(checked((ushort)row.GetInt32(8)));
        }
        var skills = new List<(int Id, byte Level)>();
        if (grade != 0)
        {
            command.CommandText = "SELECT skill_id,level FROM native_guild_skill WHERE guild_id=$guild AND skill_id>199 ORDER BY skill_id";
            command.Parameters.AddWithValue("$guild", guild);
            using var rows = command.ExecuteReader();
            while (rows.Read()) skills.Add((rows.GetInt32(0), rows.GetByte(1)));
        }
        packet.Byte(checked((byte)skills.Count));
        foreach (var skill in skills) { packet.I32(skill.Id); packet.Byte(skill.Level); }
        packet.Dstr(message);
        packet.Byte(side);
        packet.Byte(joins);
        packet.I32(fund);
        packet.Dstr(master);
        return (checked((byte)grade),packet.ToArray());
    }

    internal IReadOnlyList<(CommandType Type, byte[] Body)> GuildRoster(LocalCharacter viewer,
        IReadOnlyDictionary<int, byte> channels, bool includeOffline)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT g.id,g.name,c.id,c.name,c.job,c.grow_type,c.level,a.sex,
                   m.grade,COALESCE(p.logout_utc,0),
                   EXISTS(SELECT 1 FROM charac_black_list b WHERE b.m_id=c.account_id AND b.charac_no=$viewer),
                   COALESCE(profile.guild_points,0),COALESCE(memo.memo,X'')
              FROM native_guild_member me JOIN native_guild g ON me.guild_id=g.id
              JOIN native_guild_roles m ON m.guild_id=g.id JOIN characters c ON c.id=m.character_id
              JOIN accounts a ON a.id=c.account_id
              LEFT JOIN native_guild_last_play p ON p.character_id=c.id
              LEFT JOIN native_guild_profile profile ON profile.guild_id=g.id
              LEFT JOIN native_guild_member_memo memo ON memo.character_id=c.id
             WHERE me.character_id=$viewer AND c.slot>=0
             ORDER BY c.id
            """;
        command.Parameters.AddWithValue("$viewer", viewer.Id);
        using var reader = command.ExecuteReader();
        var rows = new List<byte[]>();
        int guildId = 0, total = 0, guildPoints = 0;
        byte[] guildName = [];
        long now = _clock.GetUtcNow().ToUnixTimeSeconds();
        while (reader.Read())
        {
            guildId = reader.GetInt32(0);
            guildName = (byte[])reader[1];
            guildPoints = reader.GetInt32(11);
            total++;
            bool online = channels.TryGetValue(reader.GetInt32(2), out byte channel);
            if (!online && !includeOffline) continue;
            using var member = new PacketWriter();
            member.Dstr((byte[])reader[3]);
            member.Dstr((byte[])reader[12]);
            member.U16(checked((ushort)reader.GetInt32(6)));
            member.Byte(reader.GetByte(4));
            member.Byte(reader.GetByte(5));
            member.Byte(online ? channel : byte.MaxValue);
            member.Byte(reader.GetByte(7));
            member.Byte((byte)(online && reader.GetBoolean(10) ? 1 : 0));
            member.Byte(reader.GetByte(8));
            long lastPlayed = reader.GetInt64(9);
            member.I32(includeOffline && lastPlayed > 0 ? (int)Math.Clamp(now - lastPlayed, 0, int.MaxValue) : 0);
            rows.Add(member.ToArray());
        }
        var output = new List<(CommandType, byte[])>();
        foreach (var page in rows.Chunk(96))
        {
            bool first = output.Count == 0;
            using var w = new PacketWriter();
            w.Byte(1);
            w.I32(guildId);
            if (first)
            {
                w.Dstr(guildName);
                w.I32(guildPoints);
                w.U16(checked((ushort)total));
            }
            w.Byte(checked((byte)page.Length));
            foreach (var row in page) w.Bytes(row);
            var type = includeOffline
                ? first ? CommandType.ENUM_CMDPACKET_GUILD_ALL_MEMBER_LIST : CommandType.ENUM_CMDPACKET_GUILD_ALL_MEMBER_LIST_NEXT
                : first ? CommandType.ENUM_CMDPACKET_GUILD_MEMER_LIST : CommandType.ENUM_CMDPACKET_GUILD_MEMER_LIST_NEXT;
            output.Add((type,w.ToArray()));
        }
        return output;
    }

    internal void RecordGuildLogout(int characterId)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO native_guild_last_play(character_id,logout_utc)
            SELECT character_id,$now FROM native_guild_member WHERE character_id=$role
            ON CONFLICT(character_id) DO UPDATE SET logout_utc=excluded.logout_utc
            """;
        command.Parameters.AddWithValue("$role", characterId);
        command.Parameters.AddWithValue("$now", _clock.GetUtcNow().ToUnixTimeSeconds());
        command.ExecuteNonQuery();
    }
}
