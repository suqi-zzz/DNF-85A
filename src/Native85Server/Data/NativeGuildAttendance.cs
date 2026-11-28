using System.Globalization;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record GuildAttendanceInfo(int Guild,int Count,int Members,int Phase,int CurrentTarget,
    int CurrentExperience,int NextTarget,int NextExperience,bool Awarded)
{
    internal byte[] Reply(byte kind)
    {
        using var w=new PacketWriter();
        w.Byte(1); w.Byte(kind); w.I32(Count); w.I32(Members); w.I32(Phase);
        w.I32(CurrentTarget); w.I32(CurrentExperience); w.I32(NextTarget); w.I32(NextExperience);
        return w.ToArray();
    }
}

internal sealed partial class LocalStore
{
    private readonly string _guildAttendancePath;
    internal GuildAttendanceInfo? GuildAttendance(int character,bool attend)
    {
        var rows=File.ReadAllLines(_guildAttendancePath).Select(x=>x.Trim()).Where(x=>x.Length>0 && x[0]!='#')
            .Select(x=>x.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)
                .Select(n=>int.Parse(n,CultureInfo.InvariantCulture)).ToArray()).ToArray();
        if (rows.Length!=9 || rows.Any(r=>r.Length!=18 || r[0]<=0 || r.Any(n=>n<0)) ||
            rows.Zip(rows.Skip(1)).Any(p=>p.First[0]>=p.Second[0])) throw new InvalidDataException(_guildAttendancePath);
        using var db=Open(); using var tx=db.BeginTransaction(deferred:!attend);
        using var cmd=db.CreateCommand(); cmd.Transaction=tx;
        cmd.Parameters.AddWithValue("$role",character);
        cmd.CommandText="""
            SELECT m.guild_id,COALESCE(f.level,1),
                (SELECT count(*) FROM native_guild_member t JOIN characters c ON c.id=t.character_id WHERE t.guild_id=m.guild_id AND c.slot>=0)
            FROM native_guild_member m LEFT JOIN native_guild_finance f ON f.guild_id=m.guild_id WHERE m.character_id=$role
            """;
        int guild,level,members;
        using(var r=cmd.ExecuteReader())
        {
            if(!r.Read()) return null;
            guild=r.GetInt32(0); level=r.GetInt32(1); members=r.GetInt32(2);
        }
        if (level is <0 or >16) throw new InvalidDataException("公会等级超出出勤表。");
        cmd.Parameters.AddWithValue("$guild",guild);
        cmd.Parameters.AddWithValue("$day",_eventSchedule.DayStart(_clock.GetUtcNow()));
        bool inserted=false;
        if (attend)
        {
            cmd.CommandText="DELETE FROM native_guild_attendance WHERE guild_id=$guild AND day<$day";
            cmd.ExecuteNonQuery();
            cmd.CommandText="INSERT INTO native_guild_attendance(guild_id,day,character_id) VALUES($guild,$day,$role) ON CONFLICT DO NOTHING";
            inserted=cmd.ExecuteNonQuery()==1;
        }
        cmd.CommandText="SELECT COUNT(*) FROM native_guild_attendance WHERE guild_id=$guild AND day=$day";
        int count=Convert.ToInt32(cmd.ExecuteScalar());
        int phase=Array.FindLastIndex(rows,r=>r[0]<=count);
        int current=phase<0 ? 0 : rows[phase][0], exp=phase<0 ? 0 : rows[phase][level+1];
        bool award=inserted && current==count && exp>0;
        if(award)
        {
            cmd.CommandText="""
                INSERT INTO native_guild_progress(guild_id,experience) VALUES($guild,$xp)
                ON CONFLICT(guild_id) DO UPDATE SET experience=experience+$xp WHERE experience<=4294967295-$xp
                """;
            cmd.Parameters.AddWithValue("$xp",exp); cmd.ExecuteNonQuery();
        }
        var next=count>0 && phase+1<rows.Length ? rows[phase+1] : null;
        tx.Commit();
        return new(guild,count,members,phase,current,exp,next?[0]??0,next?[level+1]??0,award);
    }
}
