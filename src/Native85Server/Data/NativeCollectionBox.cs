using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record CollectionBoxState(byte Id, long Expiry, bool Unlimited, int[] Beads);
internal sealed class NativeCollectionBox
{
    internal byte Id { get; }
    internal long BaseExpiry { get; }
    internal long MaximumExpiry { get; }
    internal Dictionary<int,int> ExtensionDays { get; } = [];
    internal Dictionary<int,int> BeadTypes { get; } = [];
    internal NativeCollectionBox(NativePvfArchive archive)
    {
        const string path="localization/collectbox/collectboxinfo.etc", buffs="localization/collectbox/collectboxbuffinfo.etc";
        var tokens=archive.Tokens(path);
        int at=0, capacity=0;
        int Number()=>at<tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        bool Data()=>at<tokens.Count && tokens[at].Type!=5;
        while(at<tokens.Count)
        {
            var tag=tokens[at++];
            if (tag.Type!=5) continue;
            switch(tag.Text?.ToLowerInvariant())
            {
                case "[index]": Id=checked((byte)Number());break;
                case "[base expiration date]": BaseExpiry=unchecked((uint)Number());break;
                case "[max expiration date]": MaximumExpiry=unchecked((uint)Number());break;
                case "[extend item]":
                    while(Data())
                    {
                        int item=Number(), days=Number();
                        if(item<=0 || days<0 || !ExtensionDays.TryAdd(item,days)) throw new InvalidDataException(path);
                    }
                    break;
                case "[item position info]":
                    int columns=Number(), rows=Number();
                    if(columns is <1 or >15 || rows is <1 or >15 || columns*rows>15) throw new InvalidDataException(path);
                    capacity=columns*rows;
                    while(Data())
                    {
                        int item=Number(), enchant=Number();
                        if(item<=0 || enchant<=0 || !BeadTypes.TryAdd(item,enchant)) throw new InvalidDataException(path);
                    }
                    break;
            }
        }
        var effects=new HashSet<int>();
        var buffTokens=archive.Tokens(buffs);
        for(int i=0;i<buffTokens.Count;i++)
            if(string.Equals(buffTokens[i].Text,"[enchant info]",StringComparison.OrdinalIgnoreCase))
            {
                if(++i>=buffTokens.Count || !effects.Add(buffTokens[i].ScanInt(buffs))) throw new InvalidDataException(buffs);
            }
        if(Id==0 || BaseExpiry==0 || MaximumExpiry<=BaseExpiry || capacity==0 || capacity!=BeadTypes.Count ||
            ExtensionDays.Count==0 || BeadTypes.Values.Any(t=>!effects.Contains(t))) throw new InvalidDataException(path);
    }
    internal CollectionBoxState Default => new(Id,BaseExpiry,false,[]);
    internal byte[] Packet(CollectionBoxState state, long now)
    {
        using var w=new PacketWriter();w.Byte(state.Id);w.Byte(1);
        long expiry=Math.Clamp(state.Expiry,BaseExpiry,MaximumExpiry);
        w.U32(state.Unlimited ? 0 : checked((uint)Math.Max(0,expiry-now)));w.Byte((byte)(state.Unlimited?1:0));
        w.Byte(checked((byte)state.Beads.Length));foreach(int item in state.Beads) w.I32(item);
        return w.ToArray();
    }
}
internal readonly record struct CollectionBoxRequest(byte Box,byte Space,ushort Slot,int Item)
{
    internal static CollectionBoxRequest Read(byte[] body,CommandType command)
    {
        var r=new PacketReader(body);
        byte box=r.Byte(), space=0; ushort slot=0;int item=0;
        if(command is CommandType.ENUM_CMDPACKET_ADD_COLLECTBOX_ITEM or CommandType.ENUM_CMDPACKET_EXTEND_COLLECTBOX_EXPIRY_DATE)
        { space=r.Byte(); slot=r.U16(); }
        if(command!=CommandType.ENUM_CMDPACKET_SELECT_COLLECTBOX) item=r.I32();
        r.EndWithCipherTail();return new(box,space,slot,item);
    }
}
internal sealed partial class LocalStore
{
    internal (byte Error,LoadedCharacter? Owner,int Slot) ChangeCollectionBox(LocalCharacter role, NativePvfResources resources,
        CommandType command, CollectionBoxRequest request, long now)
    {
        var rules=resources.CollectionBox;
        if(request.Box!=rules.Id) return (95,null,-1);
        if(request.Space!=0) return (21,null,-1);
        lock (_gate)
        {
            using var db=Open();using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var state=owner.State;
            var box=state.CollectionBoxes.GetValueOrDefault(request.Box)??rules.Default;
            if(command==CommandType.ENUM_CMDPACKET_SELECT_COLLECTBOX) { tx.Commit();return (0,owner,-1); }
            var catalog=NativeItemCatalog.For(resources.Archive);
            int slot=request.Slot;
            switch(command)
            {
                case CommandType.ENUM_CMDPACKET_REMOVE_COLLECTBOX_ITEM:
                    if(!box.Beads.Contains(request.Item)) return (21,null,-1);
                    if(!TryInsertNativeItems(state,[(request.Item,1)],catalog,out var inserted)) return (4,null,-1);
                    state=inserted.State;slot=inserted.Changed.Single().Slot;
                    box=box with { Beads=box.Beads.Where(i=>i!=request.Item).ToArray() };
                    break;
                case CommandType.ENUM_CMDPACKET_ADD_COLLECTBOX_ITEM:
                case CommandType.ENUM_CMDPACKET_EXTEND_COLLECTBOX_EXPIRY_DATE:
                    bool add=command==CommandType.ENUM_CMDPACKET_ADD_COLLECTBOX_ITEM;
                    if(add ? !rules.BeadTypes.ContainsKey(request.Item) : !rules.ExtensionDays.ContainsKey(request.Item)) return (23,null,-1);
                    var items=state.Items.ToList();
                    var source=items.Find(i=>i.Location=="main" && i.Slot==slot && i.ItemId==request.Item);
                    if(source is not { Stackable:true, Count:>0 } || source.UnlockAtUtc.HasValue) return (21,null,-1);
                    var definition=catalog.Get(source.ItemId);
                    if(!definition.Stackable || (definition.PeriodDays!=0 || definition.ExpirationDate!=0) &&
                        1151683200L+86400L*source.Durability<=now) return (21,null,-1);
                    if(add)
                    {
                        if(box.Beads.Contains(request.Item)) return (18,null,-1);
                        if(box.Beads.Length>=15) return (23,null,-1);
                        box=box with { Beads=[..box.Beads,request.Item] };
                    }
                    else
                    {
                        int days=rules.ExtensionDays[request.Item];
                        long expiry=Math.Clamp(box.Expiry,rules.BaseExpiry,rules.MaximumExpiry);
                        if(box.Unlimited || days!=0 && expiry>=rules.MaximumExpiry) return (18,null,-1);
                        box=days==0 ? box with { Unlimited=true } :
                            box with { Expiry=Math.Min(rules.MaximumExpiry,expiry+86400L*days) };
                    }
                    if(source.Count==1) items.Remove(source);
                    else items[items.IndexOf(source)]=source with { Count=source.Count-1 };
                    state=state with { Items=items.ToArray() };
                    break;
                default: return (1,null,-1);
            }
            var boxes=new Dictionary<byte,CollectionBoxState>(state.CollectionBoxes) { [box.Id]=box };
            state=state with { CollectionBoxes=boxes };
            ValidateWorldState(role,state);SaveWorldAndItems(db,tx,role.Id,state);tx.Commit();
            return (0,owner with { State=state },slot);
        }
    }
}
