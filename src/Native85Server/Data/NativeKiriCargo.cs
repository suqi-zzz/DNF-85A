using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed class NativeKiriCargoRules
{
    internal int Price { get; }
    internal int Days { get; }
    internal int Item { get; }
    internal NativeKiriCargoRules(NativePvfArchive archive)
    {
        const string path="etc/kiricargo.evt";
        var tokens=archive.Tokens(path);
        int Setting(string field)
        {
            int index=NativePvfSections.FindUnique(tokens,path,field)+1;
            if(index>=tokens.Count || tokens[index].ScanInt(path) is not (>0 and var value)) throw new InvalidDataException(path);
            return value;
        }
        Price=Setting("[purchase gold]");
        Days=Setting("[day for expiration]");
        Item=Setting("[reward item]");
        if(Days>int.MaxValue/86400 || !NativeItemCatalog.For(archive).Contains(Item)) throw new InvalidDataException(path);
    }
}

internal sealed partial class LocalStore
{
    private static int KiriExpiry(SqliteCommand cmd)
    {
        cmd.CommandText="SELECT history_1 FROM event_ingame_history WHERE m_id=$id AND type=16 AND history_2=1 AND history_1>0";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
    internal static byte[] KiriInfo(int expiry,long now)
    {
        using var w=new PacketWriter();
        w.U32(expiry==0 ? uint.MaxValue : checked((uint)Math.Max(0,expiry-now)));
        return w.ToArray();
    }

    internal byte[] KiriInfo(int account,DateTimeOffset now)
    {
        using var db=Open(); using var cmd=db.CreateCommand();
        cmd.Parameters.AddWithValue("$id",account);
        return KiriInfo(KiriExpiry(cmd),now.ToUnixTimeSeconds());
    }

    internal (byte Error,LoadedCharacter? Owner,byte[]? Info,int Slot) KiriCargo(LocalCharacter role,
        NativePvfResources settings,bool claim,long now)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        using var cmd=db.CreateCommand(); cmd.Transaction=tx;
        cmd.Parameters.AddWithValue("$id",role.AccountId);
        int expiry=KiriExpiry(cmd);
        if(!claim && expiry>0) return (20,null,null,-1);
        if(claim && (expiry==0 || expiry>now)) return (21,null,null,-1);
        cmd.CommandText="SELECT archive FROM native_kiri_purchases WHERE account_id=$id";
        string? hash=claim ? cmd.ExecuteScalar() as string : null;
        using var previous=hash!=null && hash!=settings.Archive.ContentHash ? OpenDungeonArchive(hash) : null;
        var archive=previous ?? settings.Archive;
        var rules=previous==null ? settings.KiriCargo : new NativeKiriCargoRules(archive);
        // Normalize the existing inventory using the active rules, then deliver the previously purchased prototype.
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        var state=owner.State;
        int slot=0;
        if(!claim)
        {
            long deadline=checked(now+rules.Days*86400L);
            if(now<=0 || deadline>int.MaxValue) return (20,null,null,-1);
            if(state.Money<rules.Price) return (10,null,null,-1);
            state=state with {Money=state.Money-rules.Price};
            expiry=checked((int)deadline);
            _pvfHistory.Preserve(archive);
            cmd.CommandText="INSERT INTO native_kiri_purchases(account_id,archive) VALUES($id,$hash) ON CONFLICT(account_id) DO UPDATE SET archive=excluded.archive";
            cmd.Parameters.AddWithValue("$hash",archive.ContentHash);
            cmd.ExecuteNonQuery();
        }
        else
        {
            var oldItem=NativeItemCatalog.For(archive).Get(rules.Item);
            var current=NativeItemCatalog.For(settings.Archive);
            if(!current.Contains(rules.Item) || current.Get(rules.Item).InventoryCategory!=oldItem.InventoryCategory ||
                current.Get(rules.Item).Stackable!=oldItem.Stackable || oldItem.InventoryCategory is 5 or 6 or 7 or 8 || oldItem.RandomOption)
                return (22,null,null,-1);
            var reward=NativeItemFactory.Standalone.CreateDefault(oldItem,1,0);
            if(!TryInsertPreparedItems(state,[reward],current,out var inserted)) return (22,null,null,-1);
            slot=inserted.Changed.Single().Slot;
            state=inserted.State;
            expiry=0;
            cmd.CommandText="DELETE FROM native_kiri_purchases WHERE account_id=$id";
            cmd.ExecuteNonQuery();
        }
        cmd.CommandText="""
            INSERT INTO event_ingame_history(m_id,type,history_1,history_2) VALUES($id,16,$expiry,$active)
            ON CONFLICT(m_id,type) DO UPDATE SET history_1=excluded.history_1,history_2=excluded.history_2
            """;
        cmd.Parameters.AddWithValue("$expiry",expiry); cmd.Parameters.AddWithValue("$active",claim ? 0 : 1);
        cmd.ExecuteNonQuery();
        ValidateWorldState(role,state);
        SaveWorldAndItems(db,tx,role.Id,state);
        tx.Commit();
        return (0,owner with {State=state},KiriInfo(expiry,now),slot);
    }
}
