using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record MarbleTile(string Type,int Value,bool Dungeon);
internal sealed class NativeMarbleBoard
{
    internal int Players { get; }
    internal int MinimumLevel { get; }
    internal int MaximumLevel { get; }
    internal int EntryLimit { get; }
    internal int DiceMinimum { get; }
    internal int DiceRange { get; }
    private readonly int _difficulty;
    private readonly Dictionary<int,int> _difficulties=[];
    internal byte Difficulty(int dungeon)=>checked((byte)_difficulties.GetValueOrDefault(dungeon,_difficulty));
    internal (int Item,int Count)[] Rewards { get; }
    internal Dictionary<int,MarbleTile[]> Maps { get; }=[];
    private readonly Dictionary<string,int[][]> _dungeons=[];
    private readonly int[][] _items;

    internal NativeMarbleBoard(NativePvfArchive archive)
    {
        const string dir="event/bluemarble/", file=dir+"bluemarble.blu";
        var t=archive.Tokens(file);
        int[] Section(string tag)=>t.Skip(NativePvfSections.FindUnique(t,file,tag)+1)
            .TakeWhile(v=>v.Type!=5).Select(v=>v.ScanInt(file)).ToArray();
        Players=Section("[player max]").Single(); MinimumLevel=Section("[enter level]").Single();
        MaximumLevel=Section("[enter max level]").Single(); EntryLimit=Section("[enter count]").Single();
        _difficulty=Section("[dungeon difficulty]").Single();
        foreach(var pair in Section("[dungeon difficulty list]").Chunk(2))
        {
            if(pair.Length!=2 || pair[1] is <0 or >4) throw new InvalidDataException(file);
            _difficulties.TryAdd(pair[0],pair[1]);
        }
        Rewards=Section("[reward item]").Chunk(2).Select(pair=>pair.Length==2 && pair[0]>0 && pair[1]>0
            ? (pair[0],pair[1]) : throw new InvalidDataException(file)).ToArray();
        var dice=Section("[dice value]"); (DiceMinimum,DiceRange)=(dice[0],dice[1]);
        if(Players is <=0 or >255 || EntryLimit is <0 or >255 || DiceRange<=0 || DiceMinimum<0 || DiceMinimum+DiceRange-1>255)
            throw new InvalidDataException(file);
        foreach(string name in new[]{"[dungeon list]","[boss dungeon list]","[unique dungeon list]"})
        {
            var rows=Section(name).Chunk(3).ToArray();
            if(rows.Any(r=>r.Length!=3 || r[1]<r[0] || r[2]<=0 || r[2]>65535)) throw new InvalidDataException(file+" "+name);
            _dungeons.Add(name,rows);
        }
        _items=Section("[item list]").Chunk(2).ToArray();
        if (_items.Any(r=>r.Length!=2 || r[1]<0)) throw new InvalidDataException(file);
        var types=new Dictionary<int,MarbleTile>();
        foreach(var (id,rel) in NativeCharacterInitialData.Index(archive,dir+"bluemarbletile.lst"))
        {
            string tileFile=dir+rel; var tile=archive.Tokens(tileFile);
            var name=tile[NativePvfSections.FindUnique(tile,tileFile,"[type]")+1].Text ?? throw new InvalidDataException(tileFile);
            int enter=Enumerable.Range(0,tile.Count).FirstOrDefault(i=>tile[i].Text=="[enter dungeon]",-1);
            types.Add(id,new(name,0,enter>=0 && tile[enter+1].ScanInt(tileFile)==1));
        }
        foreach(var (id,rel) in NativeCharacterInitialData.Index(archive,dir+"bluemarblemap.lst"))
        {
            string mapFile=dir+rel; var map=archive.Tokens(mapFile);
            var tiles=map.Skip(NativePvfSections.FindUnique(map,mapFile,"[tile]")+1).TakeWhile(v=>v.Type!=5)
                .Select(v=>v.ScanInt(mapFile)).Chunk(2).Select(pair=>pair.Length==2 && types.TryGetValue(pair[0],out var tile)
                    ? tile with { Value=pair[1] } : throw new InvalidDataException(mapFile)).ToArray();
            if(tiles.Length==0 || id is <=0 or >255) throw new InvalidDataException(mapFile);
            Maps.Add(id,tiles);
        }
        if(Maps.Count==0 || Enumerable.Range(1,Maps.Count).Any(i=>!Maps.ContainsKey(i))) throw new InvalidDataException(dir+"bluemarblemap.lst");
    }
    internal int Dungeon(string type,int level,NativeMt19937 random)
    {
        string key=type switch {"unique item"=>"[unique dungeon list]","end" or "boss unique"=>"[boss dungeon list]",_=>"[dungeon list]"};
        var matches=_dungeons[key].Where(r=>r[0]<=level && r[1]>=level).ToArray();
        return matches.Length==0 ? 0 : matches[random.NextUInt32()%(uint)matches.Length][2];
    }
    internal int Item(NativeMt19937 random)
    {
        int total=_items.Sum(r=>r[1]); if(total==0) return 0;
        long roll=random.NextInclusive((uint)total);
        foreach(var row in _items) { roll-=row[1]; if(roll<=0) return row[0]; }
        return 0;
    }
}

internal sealed partial class LocalStore
{
    internal (int Role,int Slot,byte[]? Update,bool Mail)[] GrantMarbleRewards(NativePvfResources settings,
        IReadOnlyList<(LocalCharacter Role,int Item,int Count)> orders)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var result=new List<(int,int,byte[]?,bool)>();
        var catalog=NativeItemCatalog.For(settings.Archive);
        var now=_clock.GetUtcNow();
        foreach(var (role,id,count) in orders)
        {
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var def=catalog.Get(id);
            var prize=NativeItemFactory.Standalone.CreateDefaultForInventoryAttempt(def,def.Stackable ? count : 1,count);
            if(TryInsertPreparedItems(owner.State,[prize],catalog,out var inserted))
            {
                SaveWorldAndItems(db,tx,role.Id,inserted.State);
                foreach(var row in inserted.Changed)
                    result.Add((role.Id,row.Slot,Native85Server.Protocol.InventoryPackets.UpdatedSlot(inserted.State,new(0,checked((short)row.Slot),0)),false));
            }
            else
            {
                var strings=NativeScriptStrings.For(settings.Archive);
                var sender=strings.Lookup(4,"game_server_msg_268"u8,false);var text=strings.Lookup(4,"game_server_msg_269"u8,false);
                InsertMail(db,tx,role.Id,0,sender[..Math.Min(29,sender.Length)].ToArray(),text[..Math.Min(255,text.Length)].ToArray(),
                    0,prize with { Location="mail" },now.ToUnixTimeSeconds(),MailExpiration(now));
                result.Add((role.Id,-1,null,true));
            }
        }
        tx.Commit();return result.ToArray();
    }
    internal byte[] BeginMarble(IReadOnlyList<int> roles,int limit)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.Parameters.AddWithValue("$day",_eventSchedule.DayStart(_clock.GetUtcNow()));
        cmd.Parameters.AddWithValue("$limit",limit);
        var id=cmd.Parameters.Add("$id",Microsoft.Data.Sqlite.SqliteType.Integer);
        var result=new List<byte>();
        foreach(int role in roles)
        {
            id.Value=role;
            cmd.CommandText="""
                INSERT INTO native_marble_entry(character_id,day,used) VALUES($id,$day,1)
                ON CONFLICT(character_id) DO UPDATE SET day=$day,used=CASE WHEN day=$day THEN used+1 ELSE 1 END
                WHERE day<>$day OR used<$limit RETURNING used
                """;
            if(limit==0 || cmd.ExecuteScalar() is not long used) return [];
            result.Add(checked((byte)used));
        }
        tx.Commit(); return result.ToArray();
    }
    internal int MarbleEntries(int character)
    {
        using var db=Open(); using var cmd=db.CreateCommand();
        cmd.CommandText="SELECT used FROM native_marble_entry WHERE character_id=$id AND day=$day";
        cmd.Parameters.AddWithValue("$id",character); cmd.Parameters.AddWithValue("$day",_eventSchedule.DayStart(_clock.GetUtcNow()));
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
}
