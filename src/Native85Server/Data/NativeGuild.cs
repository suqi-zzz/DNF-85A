using Microsoft.Data.Sqlite;
using System.Text;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal bool CanInviteGuildMember(int character, int guild)
    {
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM native_guild_roles WHERE guild_id=$guild AND character_id=$role AND grade IN (1,2)";
        cmd.Parameters.AddWithValue("$guild", guild); cmd.Parameters.AddWithValue("$role", character);
        return cmd.ExecuteScalar() != null;
    }

    internal (byte Error, LoadedCharacter? Owner) AcceptGuildInvite(LocalCharacter role, int guildId, int inviter,
        NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            if (owner.State.GuildId != 0) return (39,null);
            if (GuildDepartureCoolingDown(db,tx,role.Id)) return (104,null);
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "SELECT g.name FROM native_guild g JOIN native_guild_roles r ON r.guild_id=g.id WHERE g.id=$guild AND r.character_id=$inviter AND r.grade IN (1,2)";
            cmd.Parameters.AddWithValue("$guild",guildId); cmd.Parameters.AddWithValue("$inviter",inviter);
            if (cmd.ExecuteScalar() is not byte[] name) return (36,null);
            cmd.CommandText = "INSERT INTO native_guild_member VALUES($role,$guild,$now)";
            cmd.Parameters.AddWithValue("$role",role.Id); cmd.Parameters.AddWithValue("$now",_clock.GetUtcNow().ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
            var state = owner.State with { GuildId = guildId, GuildName = name };
            SaveWorldDocument(db,tx,role.Id,state);
            tx.Commit();
            return (0,owner with { State = state });
        }
    }

    internal byte CheckGuildIdentity(byte[] value, bool address, NativeCharacterNames names)
    {
        if (address)
        {
            if (value.FirstOrDefault() == '_' || value.Any(b => !(b is >= 0x61 and <= 0x7a or >= 0x30 and <= 0x57 or 0x5f)))
                return 112;
        }
        else if (value.Length == 0 || value.Contains((byte)0) || names.HasInvalidByte(value) || HasRestrictedWord(value)
            || HasRestrictedPartyTitle(value)) return 108;
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = address ? "SELECT 1 FROM native_guild WHERE address<>'' AND address=$key COLLATE NOCASE"
            : "SELECT 1 FROM native_guild WHERE name=$key";
        cmd.Parameters.AddWithValue("$key", address ? Encoding.ASCII.GetString(value) : value);
        return cmd.ExecuteScalar() == null ? (byte)0 : address ? (byte)111 : (byte)107;
    }

    internal (byte Error, LoadedCharacter? Owner) CreateGuild(LocalCharacter role, byte[] name, byte[] address, NativePvfResources resources)
    {
        if (!resources.CharacterNames.InAllowedRange(name) || resources.CharacterNames.HasInvalidByte(name)
            || HasRestrictedWord(name) || HasRestrictedPartyTitle(name)) return (159, null);
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            if (owner.State.GuildId != 0) return (32,null);
            if (GuildDepartureCoolingDown(db,tx,role.Id)) return (104,null);
            if (owner.State.Money < resources.GuildCreateCost) return (31,null);
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "SELECT id FROM native_guild WHERE name=$name";
            cmd.Parameters.AddWithValue("$name",name);
            if (cmd.ExecuteScalar() != null) return (107,null);
            cmd.CommandText = "SELECT id FROM native_guild WHERE address<>'' AND address=$addr COLLATE NOCASE";
            cmd.Parameters.AddWithValue("$addr", Encoding.ASCII.GetString(address));
            if (cmd.ExecuteScalar() != null) return (111,null);
            cmd.CommandText = """
                INSERT INTO native_guild(id,name,address,master,created_utc)
                SELECT 1+MAX(COALESCE((SELECT max(id) FROM native_guild),0),COALESCE((SELECT max(id) FROM native_guild_expired),0)),
                    $name,$addr,$role,$now RETURNING id
                """;
            cmd.Parameters.AddWithValue("$role",role.Id); cmd.Parameters.AddWithValue("$now",_clock.GetUtcNow().ToUnixTimeSeconds());
            int id = checked((int)(long)cmd.ExecuteScalar()!);
            cmd.CommandText = "INSERT INTO native_guild_member VALUES($role,$guild,$now)";
            cmd.Parameters.AddWithValue("$guild",id); cmd.ExecuteNonQuery();
            cmd.CommandText = "INSERT INTO native_guild_finance(guild_id,level) VALUES($guild,0)";
            cmd.ExecuteNonQuery();
            var state = owner.State with { Money = owner.State.Money - resources.GuildCreateCost, GuildId = id, GuildName = name };
            ValidateWorldState(role,state);
            SaveWorldDocument(db,tx,role.Id,state);
            tx.Commit();
            return (0,owner with { State = state });
        }
    }
}
