using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeMultiBox
{
    private readonly List<int[]> _pools = [];
    private readonly int[] _defaults;
    internal int Key { get; }
    internal int Cost { get; }

    internal NativeMultiBox(NativePvfArchive archive, string path)
    {
        var tokens=archive.Tokens(path);
        int start=NativePvfSections.FindUnique(tokens,path,"[random]");
        int end=NativePvfSections.FindUnique(tokens,path,"[/random]");
        int[] Read(int at,string tag)
        {
            var row=tokens.Skip(at+1).TakeWhile(t=>t.Type!=5).Select(t=>t.ScanInt(path)).ToArray();
            if (at<=start || at+1+row.Length>=end || tokens[at+1+row.Length].Text!="[/"+tag[1..])
                throw new InvalidDataException($"{path} 的 {tag} 未正确闭合。");
            return row;
        }
        int[] Pool(int at,string tag)
        {
            int[] row=Read(at,tag);
            if (row.Length<4 || row.Length%4!=0 || row[0]<=0 || row[1]<=0 || row[2]<=0)
                throw new InvalidDataException($"{path} 的 {tag} 头部或奖项列数无效。");
            for (int i=4;i<row.Length;i+=4)
                if (row[i]<=0 || row[i+1]<0 || row[i+2]<=0)
                    throw new InvalidDataException($"{path} 的 {tag} 第 {i/4} 项无效。");
            return row;
        }
        const string keyTag="[sealing removal item]", defaultTag="[default list]";
        int[] key=Read(NativePvfSections.FindUnique(tokens,path,keyTag),keyTag);
        if (key is not [>0,>0]) throw new InvalidDataException($"{path} 解封材料无效。");
        Key=key[0]; Cost=key[1];
        _defaults=Pool(NativePvfSections.FindUnique(tokens,path,defaultTag),defaultTag);
        for (int i=start+1;i<end;i++)
            if (tokens[i] is {Type:5, Text:"[random list]"}) _pools.Add(Pool(i,"[random list]"));
        if (_pools.Count==0 || _pools.Sum(p=>(long)p[0])*_defaults[0]>ushort.MaxValue)
            throw new InvalidDataException($"{path} 随机奖池数量无效。");
    }

    internal IEnumerable<NativeCeraOutput> Draw(bool replacement)
    {
        foreach (int[] pool in replacement ? new[]{_defaults} : _pools.AsEnumerable())
        for (int n=0;n<pool[0];n++)
        {
            int roll=NativeLibcRandom.Shared.GetRandInt(1000000);
            var reward=new NativeCeraOutput(pool[1],pool[2]);
            for (int i=4;i<pool.Length;i+=4)
            {
                roll-=pool[i+1];
                if (roll>=0) continue;
                reward=new(pool[i],pool[i+2]);
                break;
            }
            yield return reward;
        }
    }
}

internal sealed partial class LocalStore
{
    internal LotteryOutcome OpenMultiBox(LocalCharacter role, NativePvfResources resources,ushort boxSlot,ushort keySlot)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var state=owner.State;
        var catalog=NativeItemCatalog.For(resources.Archive);
        var box=state.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==boxSlot);
        var key=state.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==keySlot);
        if (box==null || key==null || boxSlot==keySlot || !box.Stackable || !key.Stackable) return new(17);
        if (box.UnlockAtUtc.HasValue || key.UnlockAtUtc.HasValue) return new(213);
        var definition=catalog.Get(box.ItemId);
        if (definition.StackableType!="[multi upgradable legacy]") return new(17);
        var table=new NativeMultiBox(resources.Archive,definition.Resource);
        if (key.ItemId!=table.Key || key.Count<table.Cost) return new(17);
        foreach (int page in new[]{1,2,3,10})
            if (NativeItemDefinition.StorageSlots(page,state.InventoryCapacity).Where(s=>s>8)
                .Count(slot=>!state.Items.Any(i=>i.Location=="main" && i.Slot==slot))<2) return new(19);
        if (state.Items.Count(i=>i.Location=="creature" && i.Slot<140)>138) return new(19);
        var rows=new List<WorldItem>();
        var contracts=new List<NativePremiumTime>();
        long purchasedAt=_clock.GetUtcNow().ToUnixTimeSeconds();
        var mailResults=new List<byte[]>();
        bool Grant(NativeCeraOutput prize)
        {
            if (prize.ItemId==1)
            {
                state=state.CreditEventCoins(prize.Count);
                rows.Add(new("main",-1,1,prize.Count,0,true,int.MaxValue));
                return true;
            }
            var item=catalog.Get(prize.ItemId);
            if(item.Stackable && ActivateContractReward(db,tx,role,resources.Archive,item,prize.Count,purchasedAt,contracts))
            {
                rows.Add(new("contract",-1,item.Id,prize.Count,0,true,item.StackLimit));
                return true;
            }
            if (item.EquipmentSlot==23 && item.CreatureSubtype!=0)
            {
                var (next,destination)=InsertRewardCreature(db,tx,state,item,role.Id,resources);
                if (destination<0) return false;
                state=next;
                rows.Add(state.Items.Single(i=>i.Location=="creature" && i.Slot==destination));
                return true;
            }
            if (!item.Stackable || item.InventoryCategory is 5 or 6 or 7 or 8)
                throw new InvalidDataException($"多重礼盒奖品 {item.Id} 需要专用发放流程。");
            var reward=NativeItemFactory.Standalone.CreateDefaultForInventoryAttempt(item,prize.Count);
            if (!TryInsertPreparedItems(state,[reward],catalog,out var result))
            {
                if(!reward.OverflowsStack(state,catalog)) return false;
                var now=_clock.GetUtcNow();
                InsertMail(db,tx,role.Id,0,"游戏管理员"u8.ToArray(),CashShopMailText(resources.Archive),
                    0,reward with {Location="mail",Slot=0},now.ToUnixTimeSeconds(),MailExpiration(now));
                mailResults.Add(MailedPrizeResult(resources.Archive,item,reward.Count));
                return true;
            }
            state=result.State;
            rows.Add(reward with {Slot=result.Changed.Single().Slot});
            return true;
        }
        foreach (var prize in table.Draw(false))
            if (!Grant(prize))
                foreach (var substitute in table.Draw(true))
                    if (!Grant(substitute)) return new(4);
        var items=state.Items.ToList();
        void Consume(int slot,int count)
        {
            int index=items.FindIndex(i=>i.Location=="main" && i.Slot==slot);
            var item=items[index];
            if (item.Count==count) items.RemoveAt(index);
            else items[index]=item with {Count=item.Count-count};
        }
        Consume(boxSlot,1); Consume(keySlot,table.Cost);
        state=state with {Items=items.ToArray()};
        if(contracts.Count>0)
        {
            owner=ReconcileContractSkills(db,tx,owner with {State=state},resources.Archive);
            state=owner.State;
        }
        using var w=new PacketWriter();
        w.Byte(1); w.U16(boxSlot); w.U16(keySlot); w.U16(checked((ushort)rows.Count));
        foreach (var row in rows)
        {
            w.U16(unchecked((ushort)row.Slot)); w.I32(row.ItemId); w.I32(row.WireAddInfo);
            w.U16((ushort)row.Durability); w.Byte(row.Attributes); WorldPackets.ItemTail(w,row);
        }
        w.Byte(0);
        ValidateWorldState(role,state);
        SaveWorldAndItems(db,tx,role.Id,state);
        tx.Commit();
        if(mailResults.Count!=0) QuestMailDelivered?.Invoke(role.AccountId,role.Id);
        var changed=rows.Where(row=>row.Location!="contract").Select(row=>(row.Location,row.Slot))
            .Append(("main",(int)boxSlot)).Append(("main",(int)keySlot)).Distinct().ToArray();
        return new(0,owner with {State=state},w.ToArray()) { BoxChanges=changed,ActivatedContracts=contracts,MailResults=mailResults };
    }
}
