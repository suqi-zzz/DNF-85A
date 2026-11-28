using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record AltarSlotData(int Type,byte Number,byte[] Padding,int Item)
{
    internal static AltarSlotData Read(PacketReader reader) =>
        new(reader.I32(),reader.Byte(),reader.Bytes(3),reader.I32());

    internal void Write(PacketWriter writer)
    {
        writer.I32(Type); writer.Byte(Number); writer.Bytes(Padding); writer.I32(Item);
    }
}

internal sealed record AltarSlotEdit(int Context,byte Install,AltarSlotData Source,AltarSlotData? Destination)
{
    internal static AltarSlotEdit Read(byte[] bytes,bool exchange)
    {
        var reader=new PacketReader(bytes);
        reader.Bytes(16);
        int context=reader.I32();
        byte install=reader.Byte();
        reader.Bytes(3);
        var source=AltarSlotData.Read(reader);
        var request=new AltarSlotEdit(context,install,source,exchange ? AltarSlotData.Read(reader) : null);
        reader.EndWithCipherTail();
        return request;
    }
    internal byte[] Reply(int error)
    {
        using var w=new PacketWriter();
        w.Byte(1); w.I32(0); w.I32(error); w.I32(Context);
        if(Destination==null) { w.Byte(Install); w.Zeros(3); }
        if(Destination!=null && error==1) w.Zeros(24);
        else { Source.Write(w); Destination?.Write(w); }
        return w.ToArray();
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter? Owner,int Error) EditAltarSlots(LocalCharacter role,NativePvfResources settings,AltarSlotEdit edit)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        if(owner.State.Altar is not { } data) return (null,edit.Destination==null ? 2 : 3);
        var slots=data.Slots.ToArray();
        int Index(AltarSlotData which) => Array.FindIndex(slots,s=>s.Type==which.Type && s.Number==which.Number);
        var from=edit.Source;
        int source=Index(from);
        if(edit.Destination is { } to)
        {
            if(from.Type!=to.Type) return (null,2);
            if(from.Type is not (1 or 2)) return (null,4);
            int dest=Index(to);
            if(source<0 || dest<0 || slots[source].Locked || slots[dest].Locked || slots[source].Item!=from.Item || slots[dest].Item!=to.Item)
                return (null,3);
            slots[source]=slots[source] with {Item=to.Item};
            slots[dest]=slots[dest] with {Item=from.Item};
        }
        else
        {
            if(from.Type is not (1 or 2) || from.Number>5) return (null,2);
            var good=settings.AltarShop.Items.FirstOrDefault(item=>item.Type==from.Type-1 && item.Id==from.Item);
            if(good?.Settable!=true) return (null,3);
            if(edit.Install!=0)
            {
                if(!data.Purchases.Any(p=>p.Type==good.Type && p.Id==good.Id)) return (null,3);
                if(slots.Any(s=>s.Type==from.Type && s.Item==from.Item)) return (null,4);
            }
            if(source<0 || slots[source].Locked) return (null,2);
            slots[source]=slots[source] with {Item=edit.Install==0 ? 0 : from.Item};
        }
        var state=owner.State with {Altar=data with {Slots=slots}};
        SaveWorldDocument(db,tx,role.Id,state); tx.Commit();
        return (owner with {State=state},0);
    }
}
