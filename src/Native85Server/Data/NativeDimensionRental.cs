using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record RentalPiece(int Item,byte Upgrade);
internal sealed record RentalSelection(byte Type,byte Section,byte Package)
{
    internal static RentalSelection Read(byte[] bytes)
    {
        var r=new PacketReader(bytes);
        byte kind=r.Byte();
        if (r.Byte()!=1) throw new InvalidDataException("租赁请求只接受一个自选包。");
        var request=new RentalSelection(kind,r.Byte(),r.Byte());
        r.EndWithCipherTail(); return request;
    }
}

internal sealed class NativeDimensionRental
{
    private readonly List<(int Key,int Minimum)> _sections=[];
    private readonly Dictionary<(int Job,int Key),List<RentalPiece[]>> _selection=[];
    private readonly Dictionary<(int Job,int Growth),List<RentalPiece[]>> _gifts=[];
    internal readonly HashSet<int> Items=[];
    internal IReadOnlyDictionary<int,(int Limit,bool Charged)> CoinByDifficulty {get;} =
        new Dictionary<int,(int Limit,bool Charged)>();
    internal NativeDimensionRental(NativePvfArchive archive,string path)
    {
        var tokens=archive.Tokens(path); int at=0,job=-1;
        List<RentalPiece[]>? packages=null;
        bool giving=false;
        int Number()=>at<tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        string Word()=>at<tokens.Count && tokens[at++] is {Type:7,Text:{ } word} ? word : throw new InvalidDataException(path);
        void End(string tag)
        { if(at>=tokens.Count || tokens[at++].Text!=tag) throw new InvalidDataException(path+" "+tag); }
        while(at<tokens.Count)
        {
            var t=tokens[at++]; if(t.Type!=5) continue;
            switch(t.Text)
            {
                case "[coin info]":
                    CoinByDifficulty=NativeDungeonCatalog.ReadCoinInfo(tokens,ref at,path);
                    break;
                case "[section]":
                    while(at<tokens.Count && tokens[at].Type!=5)
                    {
                        int key=Number(),minimum=Number(); Number(); int count=Number();
                        if(count<0 || count>tokens.Count-at) throw new InvalidDataException(path);
                        for(int i=0;i<count;i++) Number();
                        _sections.Add((key,minimum));
                    }
                    End("[/section]"); break;
                case "[group]": case "[select group]":
                    giving=false; job=NativeJobIds.FromItemTag(Word());
                    packages=[]; _selection.TryAdd((job,Number()),packages); break;
                case "[give group]": giving=true; job=NativeJobIds.FromItemTag(Word()); break;
                case "[grow type]" when giving:
                    int grow=Growth(Word()); packages=[]; _gifts.TryAdd((job,grow),packages); break;
                case "[package selection]":
                    if(packages==null) throw new InvalidDataException(path);
                    if(giving) Number();
                    var entries=new List<RentalPiece>();
                    while(at<tokens.Count && tokens[at].Type!=5)
                    {
                        int item=Number(),upgrade=Number(); Number();
                        if(!giving) Word(); // Client filters the weapon options by the displayed growth names.
                        if(item<=0 || upgrade is <0 or >31) throw new InvalidDataException(path);
                        entries.Add(new(item,(byte)upgrade)); Items.Add(item);
                    }
                    End("[/package selection]"); packages.Add(entries.ToArray()); break;
                case "[/group]": case "[/select group]": case "[/grow type]": packages=null; break;
                case "[/give group]": packages=null;giving=false;break;
            }
        }
    }

    // getGrowTypeIndex, common/manager/global_tools.cpp.
    private static int Growth(string name)=>name switch {
        "none"=>0,
        "weaponmaster" or "nenmaster" or "ranger" or "elementalmaster" or "crusader" or "rogue" or "elementalbomber"=>1,
        "soulbringer" or "striker" or "launcher" or "summoner" or "infighter" or "necromancer" or "glacialmaster"=>2,
        "berserker" or "streetfighter" or "mechanic" or "battlemage" or "exorcist"=>3,
        "asura" or "grappler" or "spitfire" or "witch" or "avenger"=>4,
        _=>ushort.MaxValue };

    internal RentalPiece[]? Resolve(LocalCharacter role,RentalSelection selection,int grade)
    {
        int row=_sections.FindLastIndex(s=>s.Minimum<=grade);
        if(row<0) return null;
        int key=_sections[row].Key;
        if(!_selection.TryGetValue((role.Job,key),out var groups) || selection.Section>=groups.Count ||
            selection.Package>=groups[selection.Section].Length) return null;
        var selected=groups[selection.Section][selection.Package];
        return _gifts.TryGetValue((role.Job,role.FirstGrowType),out var gifts) && (uint)key<gifts.Count
            ? [selected,..gifts[key]] : [selected];
    }
}

internal sealed record RentalReceipt(byte Error,LoadedCharacter? Owner=null,byte[]? Reply=null,byte[]? Update=null,bool Equipment=false,bool Reserve=false);

internal sealed partial class LocalStore
{
    // Keep the local account counter outside the unsigned PVF attendance record IDs.
    private const int PcScrollHistory=-(int)CommandType.ENUM_CMDPACKET_REQUEST_PCROOM_DAYILY_REWARD;
    private const byte DailyPcScrolls=4; // DBSelectPcroomDailyReward::dispatch, shared across characters.

    private static byte ReadPcScrolls(Microsoft.Data.Sqlite.SqliteCommand cmd,int account,long day)
    {
        cmd.Parameters.AddWithValue("$account",account);
        cmd.Parameters.AddWithValue("$type",PcScrollHistory);
        cmd.Parameters.AddWithValue("$day",day);
        cmd.CommandText="SELECT history_2 FROM event_ingame_history WHERE m_id=$account AND type=$type AND history_1=$day";
        return cmd.ExecuteScalar() switch
        {
            null=>DailyPcScrolls,
            long count when count is >=0 and <=DailyPcScrolls=>(byte)count,
            _=>throw new InvalidDataException($"网吧每日卷轴日 {day} 剩余次数不在 0 至 {DailyPcScrolls} 范围内")
        };
    }

    internal byte PcScrollsLeft(int account)
    {
        using var db=Open();using var cmd=db.CreateCommand();
        return ReadPcScrolls(cmd,account,_eventSchedule.DayStart(_clock.GetUtcNow()));
    }

    internal (byte Error,LoadedCharacter? Owner,int Slot,byte Remaining) ClaimPcScroll(
        LocalCharacter role,NativePvfResources settings,uint item,bool realmPcRoom)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var now=_clock.GetUtcNow();
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        if(!realmPcRoom && owner.Character.PcRoomUntil<=now.ToUnixTimeSeconds()) return (7,null,-1,0);
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        byte left=ReadPcScrolls(cmd,role.AccountId,_eventSchedule.DayStart(now));
        if(left==0) return (22,null,-1,0);
        // Client 0x876C95 and paired dispatcher 0x84B9A20 offer precisely these two item IDs.
        if(item is not (8495 or 8496)) return (1,null,-1,left);
        var catalog=NativeItemCatalog.For(settings.Archive);
        if(!catalog.Get((int)item).Stackable) throw new InvalidDataException($"网吧卷轴 {item} 必须是消耗品");
        if(owner.State.Items.Any(i=>i.Location=="main" && i.ItemId==item) ||
            !TryInsertNativeItems(owner.State,[((int)item,1)],catalog,out var inserted)) return (4,null,-1,left);
        SaveWorldAndItems(db,tx,role.Id,inserted.State);
        cmd.CommandText="""
            INSERT INTO event_ingame_history(m_id,type,history_1,history_2) VALUES($account,$type,$day,$left)
            ON CONFLICT(m_id,type) DO UPDATE SET history_1=excluded.history_1,history_2=excluded.history_2
            """;
        cmd.Parameters.AddWithValue("$left",--left);cmd.ExecuteNonQuery();
        tx.Commit();
        return (0,owner with {State=inserted.State},inserted.Changed.Single().Slot,left);
    }

    private static WorldState ReturnPcGear(WorldState state)
    {
        if(!state.Items.Any(i=>i.RentalType==1)) return state;
        return state with {Items=state.Items.Where(i=>i.RentalType!=1).ToArray()};
    }

    internal RentalReceipt RentItems(LocalCharacter role,NativePvfResources settings,RentalSelection selection,int channelType,bool realmPcRoom)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        long now=_clock.GetUtcNow().ToUnixTimeSeconds();
        if(selection.Type is not (1 or 2) || selection.Type==2 && !LoadEventParameter(db,tx,94,now).HasValue) return new(8);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        if(selection.Type==1 && !realmPcRoom && owner.Character.PcRoomUntil<=now) return new(8);
        if(channelType is 15 or 16) return new(7);
        if(selection.Type==2 && owner.Character.Level<=64) return new(14);
        if(selection.Type==2 && owner.Character.FirstGrowType==0) return new(254);
        // PC room sections in pcbangrentalservice.etc are character-level brackets.
        int grade=selection.Type==1 ? owner.Character.Level : owner.Character.PvpRecord.Grade;
        if(selection.Type==1 && ActiveContracts(db,tx,role.AccountId,now).Any(c=>c.Type==22)) grade+=5;
        var table=selection.Type==1 ? settings.PcRoomRental : settings.DimensionRental;
        var pieces=table.Resolve(owner.Character,selection,grade);
        if(pieces==null || pieces.Length>11) return new(1);
        var catalog=NativeItemCatalog.For(settings.Archive);
        var rewards=new List<WorldItem>();
        foreach(var piece in pieces)
        {
            if(!catalog.Contains(piece.Item)) return new(1);
            var item=catalog.Get(piece.Item);
            if(item.Stackable || item.InventoryCategory!=1) return new(1);
            var made=NativeItemFactory.Standalone.CreateDefault(item,1,0);
            rewards.Add(made with { Attributes=(byte)((made.Attributes&0xe0)|piece.Upgrade),RentalType=selection.Type });
        }
        if(!TryInsertPreparedItems(owner.State,rewards,catalog,out _)) return new(203);
        var previous=owner.State.Items.Where(i=>i.RentalType==selection.Type && i.Location is "main" or "equipment" or "reserve_equipment").ToArray();
        var state=owner.State with { Items=owner.State.Items.Except(previous).ToArray() };
        if(!TryInsertPreparedItems(state,rewards,catalog,out var inserted)) return new(203);
        // CMD491 identifies only bag and worn slots. The second set has its own NOTI339 list.
        var visible=previous.Where(i=>i.Location!="reserve_equipment").ToArray();
        using var reply=new PacketWriter(); reply.Byte(1); reply.Byte(checked((byte)visible.Length));
        foreach(var old in visible)
        { reply.Byte(old.Location=="equipment" ? (byte)3 : (byte)0); reply.U16(checked((ushort)old.Slot)); }
        using var update=new PacketWriter(); update.Byte(0); update.U16(checked((ushort)inserted.Changed.Count));
        foreach(var change in inserted.Changed)
            update.Bytes(InventoryPackets.UpdatedSlot(inserted.State,new(0,checked((short)change.Slot),0))[3..]);
        ValidateWorldState(role,inserted.State); SaveWorldAndItems(db,tx,role.Id,inserted.State);
        tx.Commit();
        return new(0,owner with {State=inserted.State},reply.ToArray(),update.ToArray(),visible.Any(i=>i.Location=="equipment"),visible.Length!=previous.Length);
    }
}
