using System.Text;
using Microsoft.Data.Sqlite;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record MercenaryRow(int Character,byte[] Name,byte Level,long Start,long End,int Area,int Period,byte Avatar);
internal sealed record MercenaryReturn(bool Applied,int Base=0,int Extra=0,bool Item=false);

internal sealed partial class LocalStore
{
    private readonly NativeMt19937 _mercenaryRandom = new(unchecked((uint)Random.Shared.NextInt64()));

    private static List<MercenaryRow> ReadMercenaries(SqliteConnection db,SqliteTransaction? tx,int account,int minimum)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText = """
            SELECT c.id,c.name,c.level,coalesce(m.mercenary_start_time,0),coalesce(m.mercenary_finish_time,0),
                   coalesce(m.mercenary_area,-1),coalesce(m.mercenary_period,-1),coalesce(s.avatar,0)
            FROM characters c LEFT JOIN charac_link_bonus m ON m.charac_no=c.id
            LEFT JOIN native_mercenary_snapshot s ON s.charac_no=c.id
            WHERE c.account_id=$account AND c.slot>=0 AND (c.level>=$minimum OR m.mercenary_area>=0)
            ORDER BY c.slot
            """;
        cmd.Parameters.AddWithValue("$account",account);
        cmd.Parameters.AddWithValue("$minimum",minimum);
        using var r=cmd.ExecuteReader();
        List<MercenaryRow> rows=[];
        while (r.Read()) rows.Add(new(r.GetInt32(0),(byte[])r[1],r.GetByte(2),r.GetInt64(3),r.GetInt64(4),r.GetInt32(5),r.GetInt32(6),r.GetByte(7)));
        return rows;
    }

    internal List<MercenaryRow> MercenaryRoster(int account,int minimum)
    {
        using var db=Open();
        return ReadMercenaries(db,null,account,minimum);
    }

    internal (bool Accepted,MercenaryReturn Return) ChangeMercenary(int account,int character,NativePvfResources resources,
        (byte Area,byte Period)? dispatch)
    {
        lock (_gate)
        {
            using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
            var row=ReadMercenaries(db,tx,account,resources.PvpChannels.MinimumMercenaryLevel).Find(r=>r.Character==character);
            if(row==null) return (false,new(false));
            var now=_clock.GetUtcNow();
            using var cmd=db.CreateCommand(); cmd.Transaction=tx;
            cmd.Parameters.AddWithValue("$id",character);
            var previous=new MercenaryReturn(false);
            if(row.Area>=0 && row.Period>=0)
            {
                cmd.CommandText="SELECT pvf_hash,level FROM native_mercenary_snapshot WHERE charac_no=$id";
                string? hash=null; int level=row.Level;
                using (var reader=cmd.ExecuteReader())
                    if(reader.Read()) { hash=reader.GetString(0); level=reader.GetInt32(1); }
                using var historical=hash!=null && hash!=resources.Archive.ContentHash ? _pvfHistory.Open(hash) : null;
                var archive=historical??resources.Archive;
                var rules=historical==null ? resources.Mercenaries : new NativeMercenaryRules(historical);
                var result=rules.Reward(archive,row.Area,row.Period,level,row.Avatar,now.ToUnixTimeSeconds()-row.Start,_mercenaryRandom);
                if(result.Base+result.Extra>0)
                {
                    var strings=NativeScriptStrings.For(archive);
                    WorldItem? item=null;
                    if(result.Item>0)
                    {
                        var definition=NativeItemCatalog.For(archive).Get(result.Item);
                        item=NativeItemFactory.Standalone.CreateDefault(definition,1,0,addInfo:1);
                    }
                    InsertMail(db,tx,character,0,strings.Lookup(4,"game_server_msg_225"u8,true).ToArray(),
                        strings.Lookup(4,Encoding.ASCII.GetBytes(result.Message),true).ToArray(),checked(result.Base+result.Extra),item,
                        now.ToUnixTimeSeconds(),now.AddDays(30).ToUnixTimeSeconds());
                }
                previous=new(true,result.Base,result.Extra,result.Item>0);
                cmd.CommandText="UPDATE charac_link_bonus SET mercenary_area=-1,mercenary_period=-1,mercenary_start_time=0,mercenary_finish_time=0 WHERE charac_no=$id; DELETE FROM native_mercenary_snapshot WHERE charac_no=$id";
                cmd.ExecuteNonQuery();
            }
            bool accepted=previous.Applied;
            if(dispatch is { } offer)
            {
                var plan=resources.Mercenaries.Select(offer.Area,offer.Period,row.Level,_mercenaryRandom);
                accepted=plan!=null && row.Level>=resources.PvpChannels.MinimumMercenaryLevel;
                if(accepted)
                {
                    _pvfHistory.Preserve(resources.Archive);
                    cmd.CommandText="""
                        INSERT INTO charac_link_bonus(charac_no,mercenary_start_time,mercenary_finish_time,mercenary_area,mercenary_period)
                        VALUES($id,$start,$end,$area,$period) ON CONFLICT(charac_no) DO UPDATE SET
                        mercenary_start_time=excluded.mercenary_start_time,mercenary_finish_time=excluded.mercenary_finish_time,
                        mercenary_area=excluded.mercenary_area,mercenary_period=excluded.mercenary_period;
                        INSERT INTO native_mercenary_snapshot VALUES($id,$hash,$level,$avatar)
                        ON CONFLICT(charac_no) DO UPDATE SET pvf_hash=excluded.pvf_hash,level=excluded.level,avatar=excluded.avatar
                        """;
                    long start=now.ToUnixTimeSeconds();
                    cmd.Parameters.AddWithValue("$start",start);cmd.Parameters.AddWithValue("$end",checked(start+plan!.Value.Duration));
                    cmd.Parameters.AddWithValue("$area",plan.Value.Area);cmd.Parameters.AddWithValue("$period",offer.Period);
                    cmd.Parameters.AddWithValue("$hash",resources.Archive.ContentHash);cmd.Parameters.AddWithValue("$level",row.Level);
                    cmd.Parameters.AddWithValue("$avatar",row.Avatar);
                    cmd.ExecuteNonQuery();
                }
            }
            tx.Commit();
            if(previous.Base+previous.Extra>0) QuestMailDelivered?.Invoke(account,character);
            return (accepted,previous);
        }
    }
}
