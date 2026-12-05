using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeCeraPackagePart(int Item, int Count, byte Ability);

internal static class NativeCeraPackage
{
    internal static NativeCeraPackagePart[]? Select(NativePvfArchive archive,NativeItemDefinition package,NativeCeraCartItem selection)
    {
        var tokens=archive.Tokens(package.Resource);
        var fixedItems=new List<(int Item,int Count)>();
        var choices=new List<List<(int Item,int Count)>>();
        for(int at=0;at<tokens.Count;)
        {
            var token=tokens[at++];
            if(token.Type!=5 || token.Text is not ("[package data]" or "[package data selection]")) continue;
            var row=new List<(int,int)>();
            while(at<tokens.Count && tokens[at].Type!=5)
            {
                if (at+1>=tokens.Count) throw new InvalidDataException(package.Resource);
                int id=tokens[at++].ScanInt(package.Resource),count=tokens[at++].ScanInt(package.Resource);
                if (id<=0 || count is <1 or >ushort.MaxValue) throw new InvalidDataException(package.Resource);
                row.Add((id,count));
            }
            if(at>=tokens.Count || tokens[at++].Text!="[/"+token.Text[1..]) throw new InvalidDataException(package.Resource);
            if(token.Text=="[package data]") fixedItems=row; else choices.Add(row);
        }
        var selectedGroups=new Dictionary<int,int>();
        foreach(var option in selection.Additional)
        {
            if(option.ItemId!=package.Id || option.FirstOption>=choices.Count ||
                option.SecondOption>=choices[option.FirstOption].Count || !selectedGroups.TryAdd(option.FirstOption,option.SecondOption))
                return null;
            fixedItems.Add(choices[option.FirstOption][option.SecondOption]);
        }
        if (fixedItems.Count==0) return null;
        var options=selection.Options.ToList();
        var parts=new List<NativeCeraPackagePart>();
        foreach(var (id,count) in fixedItems)
        {
            int index=options.FindIndex(o=>o.ItemId==id);
            byte ability=0;
            if (index>=0) { ability=options[index].Selected; options.RemoveAt(index); }
            parts.Add(new(id,count,ability));
        }
        return options.Count==0 ? parts.ToArray() : null;
    }
}

internal sealed partial class LocalStore
{
    internal BoosterUseResult OpenCeraPackage(LocalCharacter role,NativePvfResources resources,ushort slot,NativeCeraOption[] choices)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var archive=resources.Archive;
        var character=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],archive);
        var state=character.State;
        var source=state.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==slot);
        if (source==null) return new(1);
        if (source.UnlockAtUtc.HasValue) return new(4);
        var items=NativeItemCatalog.For(archive);
        var product=items.Get(source.ItemId);
        if (!source.Stackable || product.StackableType!="[usable cera package]") return new(17);
        var parts=NativeCeraPackage.Select(archive,product,new(0,0,0,choices,[]));
        if (parts==null) return new(17);
        var catalog=NativeCeraCatalog.For(archive);
        var changed=new Dictionary<int,ItemGrant>();
        var contracts = new List<NativePremiumTime>();
        long now=_clock.GetUtcNow().ToUnixTimeSeconds();
        bool mail=false,coins=false;
        foreach(var part in parts)
        {
            if(part.Item!=1 && !items.Contains(part.Item)) return new(17);
            if (catalog.Contracts.TryGetValue(part.Item, out var contract))
            {
                if (part.Ability != 0 || !contract.SupportsCheckout) return new(17);
                ActivatePackageContract(db,tx,role.AccountId,catalog,part.Item,part.Count,now,contracts);
                continue;
            }
            if(part.Item!=1 && items.Get(part.Item) is {Avatar: { } suit} outfit)
            {
                if(part.Ability!=0 && !suit.AbilityKeys.Contains(part.Ability)) return new(17);
                var sockets=suit.Options.FirstOrDefault(o=>o.Sockets.Length>0)?.Sockets ?? [];
                for(int copy=0;copy<part.Count;copy++)
                {
                    int free=Enumerable.Range(0,105).FirstOrDefault(s=>!state.Items.Any(i=>i.Location=="avatar" && i.Slot==s),-1);
                    var avatar=CreateAvatar(db,tx,outfit,role.Id,Math.Max(0,free),part.Ability,new(outfit.PeriodDays,0,0,0,sockets),now);
                    if(free>=0) state=state with {Items=[..state.Items,avatar]};
                    else
                    {
                        InsertMail(db,tx,role.Id,role.Id,role.Name,CashShopMailText(archive),0,avatar,now,0);
                        mail=true;
                    }
                }
            }
            else
            {
                if(part.Ability!=0) return new(17);
                state=DeliverCeraBonus(db,tx,role,state,changed,archive,catalog,new(part.Item,part.Count),now,out bool mailed);
                mail|=mailed; coins|=part.Item==1;
            }
        }
        // Native fills the rewards before vacating the package's own slot.
        var remaining=state.Items.ToList();
        int index=remaining.FindIndex(i=>i.Location=="main" && i.Slot==slot && i.ItemId==source.ItemId);
        if (index<0) throw new InvalidDataException("商城礼包的来源格已变更。");
        if(remaining[index].Count==1) remaining.RemoveAt(index);
        else remaining[index]=remaining[index] with {Count=remaining[index].Count-1};
        state=state with {Items=remaining.ToArray()};
        if (contracts.Count > 0)
        {
            character = ReconcileContractSkills(db,tx,character with { State = state },archive);
            state = character.State;
        }
        ValidateWorldState(role,state); SaveWorldAndItems(db,tx,role.Id,state);
        var slots=changed.Keys.Append((int)slot);
        if(coins) slots=slots.Append(1);
        using var w=new PacketWriter();w.Byte(1);w.U16(slot);
        tx.Commit();
        return new(0,character with {State=state},slots.Distinct().ToArray(),w.ToArray(),mail)
            { ActivatedContracts = contracts };
    }
}
