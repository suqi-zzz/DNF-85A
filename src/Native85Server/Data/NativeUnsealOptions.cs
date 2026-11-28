namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal (byte Error,LoadedCharacter? Owner) UnsealOptions(LocalCharacter role,NativePvfResources settings,ushort slot,ushort scrollSlot)
    {
        using var db=Open();
        using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        var items=owner.State.Items.ToList();
        var target=items.FirstOrDefault(i=>i.Location=="main" && i.Slot==slot);
        if(target==null || target.Stackable) return (17,null);
        if(target.UnlockAtUtc.HasValue) return (213,null);
        if(target.RandomOptions is { First.Index: not 0 }) return (19,null);
        var catalog=NativeItemCatalog.For(settings.Archive);
        var definition=catalog.Get(target.ItemId);
        if(!definition.RandomOption) return (17,null);
        var cost=settings.OptionGive.Price(definition);
        if(!cost.HasValue) return (17,null);
        int money=owner.State.Money;
        if(scrollSlot==ushort.MaxValue)
        {
            if(money<cost.Value) return (10,null);
            money-=cost.Value;
        }
        else
        {
            var scroll=items.FirstOrDefault(i=>i.Location=="main" && i.Slot==scrollSlot);
            if(scroll==null) return (21,null);
            if(!scroll.Stackable) return (17,null);
            if(scroll.UnlockAtUtc.HasValue) return (213,null);
            var index=catalog.Get(scroll.ItemId).UnsealScroll;
            int maximum=settings.ExpertJobs.UnsealLevel(unchecked((byte)index));
            if(index==-1 || maximum==-1) return (1,null);
            if(maximum<definition.MinimumLevel) return (17,null);
            if(scroll.Count==1) items.Remove(scroll);
            else items[items.IndexOf(scroll)]=scroll with {Count=scroll.Count-1};
        }
        var generated=settings.OptionGive.Generate(definition);
        if(generated==null) return (19,null);
        items[items.IndexOf(target)]=target with {RandomOptions=generated};
        var next=owner.State with {Items=items.ToArray(),Money=money};
        ValidateWorldState(role,next);
        SaveWorldAndItems(db,tx,role.Id,next);
        tx.Commit();
        return (0,owner with {State=next});
    }
}
