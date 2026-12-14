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
    private static WorldState ReturnExpiredPcGear(LocalCharacter role,WorldState state,bool realmPcRoom)
    {
        if(realmPcRoom || role.PcRoomUntil!=0 || !state.Items.Any(i=>i.RentalType==1)) return state;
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
        int grade=owner.Character.PvpRecord.Grade;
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
