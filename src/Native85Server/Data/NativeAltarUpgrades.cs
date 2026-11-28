using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record AltarUpgradeRequest(int Ridable,int Type,int Id,short First,short Last)
{
    internal static AltarUpgradeRequest Read(byte[] body)
    {
        var r=new PacketReader(body);
        r.Bytes(16);
        var request=new AltarUpgradeRequest(r.I32(),r.I32(),r.I32(),unchecked((short)r.U16()),unchecked((short)r.U16()));
        r.EndWithCipherTail();
        return request;
    }

    internal byte[] Reply(int error,int balance=0)
    {
        using var w=new PacketWriter();
        w.Byte(1); w.I32(0); w.I32(error); w.I32(Ridable); w.I32(Type); w.I32(Id);
        w.U16(unchecked((ushort)First)); w.U16(unchecked((ushort)Last)); w.I32(balance);
        return w.ToArray();
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter? Owner,byte[] Reply) BuyAltarUpgrade(LocalCharacter role,NativePvfResources settings,
        AltarUpgradeRequest request)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        var data=owner.State.Altar;
        var item=settings.AltarShop.Items.FirstOrDefault(i=>i.Type==request.Type && i.Id==request.Id);
        var existing=data?.Purchases.FirstOrDefault(i=>i.Type==request.Type && i.Id==request.Id);
        if(request.Ridable!=1 || data==null || item==null || existing==null || request.Last<request.First ||
            request.First!=existing.Level+1) return (null,request.Reply(3));
        int price=0;
        for(int level=request.First;level<=request.Last;level++)
        {
            if(!item.Levels.TryGetValue(level,out var row) || row.Price<0) return (null,request.Reply(3));
            price=checked(price+row.Price);
        }
        if(price>data.AvailableStars) return (null,request.Reply(2));
        var next=existing with {Level=request.Last,Price=checked((short)(existing.Price+price))};
        data=data with {AvailableStars=data.AvailableStars-price,
            Purchases=data.Purchases.Select(i=>i==existing ? next : i).ToArray()};
        var state=owner.State with {Altar=data};
        SaveWorldDocument(db,tx,role.Id,state);
        tx.Commit();
        return (owner with {State=state},request.Reply(0,data.AvailableStars));
    }

    internal (LoadedCharacter? Owner,int Error) ResetAltarStars(LocalCharacter role,NativePvfResources settings,int mode)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        if(mode!=0 || owner.State.Altar is not { } data) return (null,2);
        int gold=settings.AltarShop.ResetFee(data.StarResets);
        if(gold>owner.State.Money) return (null,3);
        var defaults=settings.AltarShop.Create(data.FirstStage,data.RefillDay);
        foreach(var stage in data.StageStars.Where(p=>p.Value>=0).OrderBy(p=>p.Key))
            defaults=settings.AltarShop.Unlock(defaults,stage.Key);
        var reset=data with { Purchases=defaults.Purchases,Slots=defaults.Slots,AvailableStars=data.EarnedStars,
            StarResets=unchecked((ushort)(data.StarResets+1)) };
        var updated=owner.State with {Altar=reset,Money=owner.State.Money-gold};
        SaveWorldDocument(db,tx,role.Id,updated);
        tx.Commit();
        return (owner with {State=updated},0);
    }
}
