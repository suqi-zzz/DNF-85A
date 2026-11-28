using Microsoft.Data.Sqlite;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal IReadOnlyList<NativeFriend> PvpBuddies(int character)
    {
        using var db=Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            SELECT c.id,c.name,c.level,c.job,c.grow_type,a.sex FROM native_pvp_buddies f
            JOIN characters c ON c.id=CASE WHEN f.first_id=$owner THEN f.second_id ELSE f.first_id END
            JOIN accounts a ON a.id=c.account_id
            WHERE (f.first_id=$owner OR f.second_id=$owner) AND c.slot>=0 ORDER BY f.rowid
            """;
        cmd.Parameters.AddWithValue("$owner",character);
        using var rows=cmd.ExecuteReader();
        var result=new List<NativeFriend>();
        while(rows.Read()) result.Add(new(rows.GetInt32(0),(byte[])rows[1],rows.GetByte(2),rows.GetByte(3),
            rows.GetByte(4),rows.GetByte(5),false));
        return result;
    }

    internal byte ChangePvpBuddy(int character,int other,bool add)
    {
        if(character==other) return 3;
        using var db=Open();
        using var tx=db.BeginTransaction(deferred:false);
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.Parameters.AddWithValue("$first",Math.Min(character,other));
        cmd.Parameters.AddWithValue("$second",Math.Max(character,other));
        if (add)
        {
            cmd.CommandText="SELECT COUNT(*) FROM native_pvp_buddies WHERE first_id=$first AND second_id=$second";
            if(Convert.ToInt32(cmd.ExecuteScalar())!=0) return 18;
            cmd.CommandText="""
                SELECT COUNT(*) FROM native_pvp_buddies f JOIN characters c
                ON c.id=CASE WHEN first_id=$owner THEN second_id ELSE first_id END
                WHERE (first_id=$owner OR second_id=$owner) AND c.slot>=0
                """;
            var subject=cmd.Parameters.AddWithValue("$owner",character);
            if(Convert.ToInt32(cmd.ExecuteScalar())>=32) return 4;
            subject.Value=other;
            if(Convert.ToInt32(cmd.ExecuteScalar())>=32) return 21;
            cmd.CommandText="INSERT INTO native_pvp_buddies(first_id,second_id) VALUES($first,$second)";
        }
        else cmd.CommandText="DELETE FROM native_pvp_buddies WHERE first_id=$first AND second_id=$second";
        if(cmd.ExecuteNonQuery()!=1) return 3;
        tx.Commit();
        return 0;
    }
}
