using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record GuildDeparture(byte Error, int Guild = 0, LoadedCharacter? Departed = null, byte[]? Reply = null, byte[]? Notice = null);

internal sealed partial class LocalStore
{
    private bool GuildDepartureCoolingDown(SqliteConnection db, SqliteTransaction tx, int character)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT departed_utc FROM native_guild_departure WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id",character);
        return cmd.ExecuteScalar() is long previous && previous >= _clock.GetUtcNow().AddDays(-3).ToUnixTimeSeconds();
    }

    internal GuildDeparture LeaveGuild(LocalCharacter actor, byte[] target, NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred:false);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$actor",actor.Id);
            cmd.CommandText = """
                SELECT g.id,g.name,g.master,m.grade FROM native_guild g JOIN native_guild_roles m ON m.guild_id=g.id
                WHERE m.character_id=$actor
                """;
            int guild, master, grade;
            byte[] guildName;
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read()) return new(34);
                guild = r.GetInt32(0); guildName = (byte[])r[1]; master = r.GetInt32(2);
                grade = r.GetInt32(3);
            }
            bool voluntary = target.Length == 0;
            var requester = LoadCharacter(db,tx,actor.AccountId,actor.Id,resources.Templates[actor.Job],resources.Archive);
            if (requester.State.Village == 7) return new(19);
            if (!voluntary && grade is not (1 or 2)) return new(36);
            long now = _clock.GetUtcNow().ToUnixTimeSeconds();
            if (!voluntary && LoadEventParameter(db,tx,30,now).HasValue) return new(19);
            cmd.Parameters.AddWithValue("$guild",guild);
            cmd.Parameters.AddWithValue("$name",voluntary ? actor.Name : target);
            cmd.CommandText = """
                SELECT c.id,c.account_id,c.job,m.grade FROM native_guild_roles m JOIN characters c ON c.id=m.character_id
                WHERE m.guild_id=$guild AND c.name=$name AND c.slot>=0
                """;
            int character, account; byte job;
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read()) return new(34);
                character=r.GetInt32(0); account=r.GetInt32(1); job=r.GetByte(2);
                if (!voluntary && grade==2 && r.GetInt32(3)==2) return new(24);
            }
            bool expire = character == master;
            if (expire)
            {
                if (!voluntary) return new(87);
                cmd.CommandText = """
                    SELECT count(*) FROM native_guild_member WHERE guild_id=$guild
                    """;
                if (Convert.ToInt32(cmd.ExecuteScalar()) != 1) return new(4);
            }
            var owner = character == actor.Id ? requester : LoadCharacter(db,tx,account,character,resources.Templates[job],resources.Archive);
            var state = owner.State with { GuildId=0, GuildName=[],
                Items=owner.State.Items.Where(i=>i.ItemId!=1200 || i.Location is not ("main" or "cargo")).ToArray(),
                RedeemItems=owner.State.RedeemItems.Where(r=>r.Item.ItemId!=1200).ToArray() };
            cmd.Parameters.AddWithValue("$target",character); cmd.Parameters.AddWithValue("$now",now);
            cmd.CommandText = """
                DELETE FROM native_guild_member WHERE guild_id=$guild AND character_id=$target;
                INSERT INTO native_guild_departure VALUES($target,$guild,$now)
                    ON CONFLICT(character_id) DO UPDATE SET guild_id=$guild,departed_utc=$now
                """;
            cmd.ExecuteNonQuery();
            if (expire)
            {
                ArchiveGuild(cmd);
            }
            SaveWorldAndItems(db,tx,character,state);
            byte reason = voluntary ? (byte)1 : (byte)2;
            using var ack = new PacketWriter(); ack.Byte(1); ack.Byte(reason); ack.Dstr(guildName); ack.Dstr(owner.Character.Name);
            using var notice = new PacketWriter(); notice.I32(guild); notice.I32(character); notice.Byte(reason);
            notice.Dstr(guildName); notice.Dstr(owner.Character.Name);
            tx.Commit();
            return new(0,guild,owner with {State=state},ack.ToArray(),notice.ToArray());
        }
    }

    private static void ArchiveGuild(SqliteCommand cmd)
    {
        cmd.CommandText = """
            INSERT INTO native_guild_expired
            SELECT g.id,g.name,g.address,g.master,g.created_utc,$now,COALESCE(f.level,1),COALESCE(f.fund,0),
                COALESCE(p.experience,0),COALESCE(p.skill_points,0) FROM native_guild g
            LEFT JOIN native_guild_finance f ON f.guild_id=g.id LEFT JOIN native_guild_progress p ON p.guild_id=g.id WHERE g.id=$guild;
            DELETE FROM native_guild_application WHERE guild_id=$guild;
            DELETE FROM native_guild_memo WHERE guild_id=$guild;
            DELETE FROM native_guild_finance WHERE guild_id=$guild;
            DELETE FROM native_guild_progress WHERE guild_id=$guild;
            DELETE FROM native_guild_member WHERE guild_id=$guild;
            DELETE FROM native_guild_departure WHERE guild_id=$guild;
            DELETE FROM native_guild WHERE id=$guild
            """;
        cmd.ExecuteNonQuery();
    }

    internal IReadOnlyList<GuildDeparture> GmDisbandGuild(LocalCharacter role, NativePvfResources rules)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        using var cmd=db.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="SELECT guild_id FROM native_guild_member WHERE character_id=$actor";
        cmd.Parameters.AddWithValue("$actor",role.Id);
        if(cmd.ExecuteScalar() is not long guild) return [];
        cmd.Parameters.AddWithValue("$guild",guild); cmd.Parameters.AddWithValue("$now",_clock.GetUtcNow().ToUnixTimeSeconds());
        cmd.CommandText="""
            SELECT c.account_id,c.id,c.job FROM native_guild_member m JOIN characters c ON c.id=m.character_id
            WHERE m.guild_id=$guild AND c.slot>=0
            """;
        var roles=new List<(int Account,int Id,byte Job)>();
        using(var roster=cmd.ExecuteReader()) while(roster.Read()) roles.Add((roster.GetInt32(0),roster.GetInt32(1),(byte)roster.GetInt32(2)));
        var departures=new List<GuildDeparture>();
        foreach(var member in roles)
        {
            var owner=LoadCharacter(db,tx,member.Account,member.Id,rules.Templates[member.Job],rules.Archive);
            var state=owner.State with {GuildId=0,GuildName=[],GuildLevel=0,
                Items=owner.State.Items.Where(item=>item.ItemId!=1200 || item.Location is not ("main" or "cargo")).ToArray(),
                RedeemItems=owner.State.RedeemItems.Where(row=>row.Item.ItemId!=1200).ToArray()};
            using var notice=new PacketWriter();
            notice.I32((int)guild); notice.I32(member.Id); notice.Byte(1); notice.Dstr(owner.State.GuildName); notice.Dstr(owner.Character.Name);
            SaveWorldAndItems(db,tx,member.Id,state);
            departures.Add(new(0,(int)guild,owner with {State=state},null,notice.ToArray()));
        }
        ArchiveGuild(cmd); tx.Commit(); return departures;
    }
}
