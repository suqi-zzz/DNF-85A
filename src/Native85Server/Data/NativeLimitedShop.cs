using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record LimitedShopRow(uint Number,int Item,int Count,int Cera,int Gold,byte Period,int Total,int Sold,
    int Featured,long End,int Npc,int Job,int Minimum,int Maximum,long AccountStart,long AccountEnd,long RoleStart,long RoleEnd)
{
    internal void Write(PacketWriter w,long now)
    {
        w.U32(Number); w.I32(Item); w.I32(Count); w.Byte(Period); w.I32(Cera); w.I32(Gold);
        w.I32(Sold); w.I32(Total); w.I32(Featured); w.I32(checked((int)Math.Max(0,End-now))); w.I32(Npc);
        w.Byte(unchecked((byte)Job)); w.U16(checked((ushort)Minimum)); w.U16(checked((ushort)Maximum));
        w.I32(checked((int)AccountStart)); w.I32(checked((int)AccountEnd)); w.I32(checked((int)RoleStart)); w.I32(checked((int)RoleEnd));
    }
    internal byte Check(LoadedCharacter role,long accountCreated)
    {
        if(Total!=-1 && Sold>=Total) return 95;
        if (Job>=0 && Job<NativeJobIds.Count && Job!=role.Character.Job || role.Character.Level<Minimum ||
            Maximum>0 && role.Character.Level>Maximum || accountCreated<AccountStart || AccountEnd>0 && accountCreated>AccountEnd ||
            role.State.CreatedUtc<RoleStart || RoleEnd>0 && role.State.CreatedUtc>RoleEnd) return 7;
        return 0;
    }
}

internal sealed partial class LocalStore
{
    private static LimitedShopRow[] LimitedShopRows(SqliteConnection db,SqliteTransaction? tx,int group,long now)
    {
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText="""
            SELECT ipg_no,item_no,item_cnt,cera_price,gold_price,avatar_period_type,total_cnt,sell_cnt,restrict_no,
                end_time,npc_idx,cond_charac_job,cond_lev_begin,cond_lev_end,cond_acc_create_time_begin,
                cond_acc_create_time_end,cond_cha_create_time_begin,cond_cha_create_time_end
            FROM limited_shop_manager WHERE server_id=$group AND start_time<$now AND end_time>$now AND status_flag=0
            ORDER BY ipg_no LIMIT 28
            """;
        cmd.Parameters.AddWithValue("$group",group);cmd.Parameters.AddWithValue("$now",now);
        using var r=cmd.ExecuteReader();var rows=new List<LimitedShopRow>();
        while(r.Read())
            rows.Add(new(checked((uint)r.GetInt64(0)),r.GetInt32(1),r.GetInt32(2),r.GetInt32(3),r.GetInt32(4),r.GetByte(5),
                r.GetInt32(6),r.GetInt32(7),r.GetInt32(8),r.GetInt64(9),r.GetInt32(10),r.GetInt32(11),r.GetInt32(12),
                r.GetInt32(13),r.GetInt64(14),r.GetInt64(15),r.GetInt64(16),r.GetInt64(17)));
        return rows.ToArray();
    }
    internal LimitedShopRow[] LimitedShop(int group,long now)
    {
        using var db=Open(); return LimitedShopRows(db,null,group,now);
    }
}
