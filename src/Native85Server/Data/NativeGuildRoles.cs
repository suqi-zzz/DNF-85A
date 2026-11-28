using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record GuildRoleChange(byte Error, int Guild = 0, int Target = 0, byte[]? TargetName = null);

internal sealed partial class LocalStore
{
    internal GuildRoleChange ChangeGuildRole(int actor,byte[] name,byte grade,bool delegateMaster)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$actor",actor);
            cmd.CommandText="SELECT guild_id,grade FROM native_guild_roles WHERE character_id=$actor";
            int guild, rank;
            using (var row=cmd.ExecuteReader())
            {
                if (!row.Read()) return new(delegateMaster ? (byte)34 : (byte)100);
                guild=row.GetInt32(0); rank=row.GetInt32(1);
            }
            if (delegateMaster && rank!=1) return new(36);
            if (!delegateMaster && rank is not (1 or 2)) return new(86);
            if (!delegateMaster && grade==1) return new(88);
            cmd.Parameters.AddWithValue("$guild",guild); cmd.Parameters.AddWithValue("$name",name);
            cmd.CommandText="""
                SELECT r.character_id,r.grade FROM native_guild_roles r JOIN characters c ON c.id=r.character_id
                WHERE r.guild_id=$guild AND c.name=$name AND c.slot>=0
                """;
            int target, old;
            using (var row=cmd.ExecuteReader())
            {
                if (!row.Read()) return new(3);
                target=row.GetInt32(0); old=row.GetInt32(1);
            }
            cmd.Parameters.AddWithValue("$target",target);
            if (delegateMaster)
            {
                if (old!=2) return new(86);
                cmd.CommandText="""
                    UPDATE native_guild SET master=$target WHERE id=$guild AND master=$actor;
                    DELETE FROM native_guild_grade WHERE character_id=$target;
                    INSERT INTO native_guild_grade VALUES($actor,3)
                        ON CONFLICT(character_id) DO UPDATE SET grade=3
                    """;
            }
            else
            {
                if (old==1) return new(87);
                if (actor==target) return new(85);
                if (old==grade) return new(101);
                if (rank!=1 && (old==2 || grade==2)) return new(102);
                if (grade==2)
                {
                    cmd.CommandText="SELECT count(*) FROM native_guild_roles WHERE guild_id=$guild AND grade=2";
                    if (Convert.ToInt32(cmd.ExecuteScalar())>=5) return new(89);
                }
                cmd.Parameters.AddWithValue("$grade",grade);
                cmd.CommandText="""
                    INSERT INTO native_guild_grade VALUES($target,$grade)
                    ON CONFLICT(character_id) DO UPDATE SET grade=$grade
                    """;
            }
            cmd.ExecuteNonQuery(); tx.Commit(); return new(0,guild,target,name);
        }
    }
}
