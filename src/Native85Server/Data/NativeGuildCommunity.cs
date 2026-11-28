using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal (int Guild,byte Error) WriteGuildMessage(int character,byte[] message,bool announcement,NativeCharacterNames names)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        using var cmd=db.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="SELECT guild_id,grade FROM native_guild_roles WHERE character_id=$character";
        cmd.Parameters.AddWithValue("$character",character);
        int guild;
        using(var r=cmd.ExecuteReader())
        {
            if(!r.Read()) return (0,34);
            guild=r.GetInt32(0);
            if(announcement && r.GetInt32(1) is not (1 or 2)) return (guild,36);
        }
        if(message.Length>(announcement ? 100 : 20) || message.Contains((byte)0) || names.HasInvalidBoardByte(message) ||
            HasRestrictedPartyTitle(message)) return (guild,108);
        cmd.CommandText=announcement ? """
            INSERT INTO native_guild_profile(guild_id,message) VALUES($guild,$message)
            ON CONFLICT(guild_id) DO UPDATE SET message=excluded.message
            """ : """
            INSERT INTO native_guild_member_memo(character_id,memo) VALUES($character,$message)
            ON CONFLICT(character_id) DO UPDATE SET memo=excluded.memo
            """;
        cmd.Parameters.AddWithValue("$guild",guild);
        cmd.Parameters.AddWithValue("$message",message);
        cmd.ExecuteNonQuery();tx.Commit();return(guild,0);
    }
    internal (byte Error, LoadedCharacter? Owner) DonateGuildFund(LocalCharacter role, int amount, NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            int guild = owner.State.GuildId;
            if (guild <= 0) return (100, null);
            if (amount <= 0 || owner.State.Money < amount) return (10, null);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$g", guild); cmd.Parameters.AddWithValue("$id", role.Id);
            cmd.CommandText = "SELECT 1 FROM native_guild_member WHERE character_id=$id AND guild_id=$g";
            if (cmd.ExecuteScalar() == null) return (100, null);
            cmd.CommandText = "INSERT INTO native_guild_finance(guild_id) VALUES($g) ON CONFLICT DO NOTHING";
            cmd.ExecuteNonQuery();
            // CUser::IsAddableGuildFund applies the lower cap above guild level 15.
            cmd.CommandText = """
                UPDATE native_guild_finance SET fund=fund+$amount WHERE guild_id=$g AND
                    fund+$amount<=CASE WHEN level<=15 THEN 20000000 ELSE 10000000 END
                """;
            cmd.Parameters.AddWithValue("$amount", amount);
            if (cmd.ExecuteNonQuery() != 1) return (95, null);
            var updated = owner.State with { Money = owner.State.Money - amount };
            ValidateWorldState(role, updated);
            SaveWorldDocument(db, tx, role.Id, updated);
            tx.Commit();
            return (0, owner with { State = updated });
        }
    }

    internal IReadOnlyList<byte[]> GuildBoard(LocalCharacter role, byte[]? text, int? delete, NativeCharacterNames names)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: text == null && delete == null);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$role", role.Id);
            cmd.CommandText = """
                SELECT g.id,g.master FROM native_guild g JOIN native_guild_member m ON m.guild_id=g.id
                WHERE m.character_id=$role
                """;
            int guild, master;
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read()) return [[0, 100, 0]];
                guild = r.GetInt32(0); master = r.GetInt32(1);
            }
            cmd.Parameters.AddWithValue("$guild", guild);
            if (delete.HasValue)
            {
                cmd.CommandText = "DELETE FROM native_guild_memo WHERE guild_id=$guild AND id=$entry AND (author=$role OR $role=$master)";
                cmd.Parameters.AddWithValue("$entry", delete.Value);
                cmd.Parameters.AddWithValue("$master", master);
                if (cmd.ExecuteNonQuery() != 1) return [[0, 1, 0]];
                tx.Commit();
                return [[1]];
            }
            long now = _clock.GetUtcNow().ToUnixTimeSeconds();
            if (text != null)
            {
                if (text.Length is 0 or > 119 || text.Contains((byte)0) || names.HasInvalidBoardByte(text) ||
                    HasRestrictedPartyTitle(text)) return [[0, 1]];
                cmd.CommandText = """
                    INSERT INTO native_guild_memo(guild_id,author,name,job,text,created_utc)
                    SELECT $guild,id,name,job,$text,$now FROM characters WHERE id=$role AND account_id=$account AND slot>=0
                    """;
                cmd.Parameters.AddWithValue("$text", text); cmd.Parameters.AddWithValue("$now", now);
                cmd.Parameters.AddWithValue("$account", role.AccountId);
                if (cmd.ExecuteNonQuery() != 1) return [[0, 1]];
            }
            cmd.CommandText = """
                SELECT id,author,name,job,text,created_utc FROM native_guild_memo
                WHERE guild_id=$guild ORDER BY id DESC LIMIT 50
                """;
            var rows = new List<byte[]>();
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    using var entry = new PacketWriter();
                    int author = r.GetInt32(1);
                    entry.Byte((byte)(author == master ? 1 : 0)); entry.Byte(r.GetByte(3));
                    entry.Byte((byte)(author == role.Id ? 1 : 0)); entry.Dstr((byte[])r[2]);
                    entry.I32(r.GetInt32(0)); entry.I32((int)Math.Clamp(now-r.GetInt64(5), 0, int.MaxValue));
                    entry.Dstr((byte[])r[4]); rows.Add(entry.ToArray());
                }
            }
            tx.Commit();
            if (rows.Count == 0) return [[1, 0, 0]];
            var pages = new List<byte[]>();
            foreach (var page in rows.Chunk(10))
            {
                using var w = new PacketWriter();
                w.Byte(1); w.Byte((byte)rows.Count); w.Byte((byte)page.Length);
                foreach (var entry in page) w.Bytes(entry);
                pages.Add(w.ToArray());
            }
            return pages;
        }
    }
}
