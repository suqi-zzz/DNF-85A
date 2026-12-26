using Microsoft.Data.Sqlite;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal const int TowerInvitationId=4183;

    internal static WorldItem? FindDailyStack(WorldState state, NativeItemDefinition definition)
    {
        // GetInvenData scans the item category first, then the quick slots.
        var slots=definition.StorageSlots(state.InventoryCapacity).Where(s=>s>8).Concat(Enumerable.Range(3,6));
        return slots.Join(state.Items.Where(i=>i.Location=="main" && i.ItemId==definition.Id),
            s=>s,i=>i.Slot,(_,item)=>item).FirstOrDefault();
    }

    internal static WorldState RefillTowerInvitations(WorldState state,NativeItemCatalog catalog) =>
        RefillDailyStack(state,catalog,TowerInvitationId,3,onlyIncrease:true);

    private static WorldState RefillDailyStack(WorldState state,NativeItemCatalog catalog,int id,int count,bool onlyIncrease)
    {
        if(!catalog.Contains(id)) return state;
        var definition=catalog.Get(id);
        if(!definition.Stackable || HasConflictingItemKind(state.Items,definition))
            throw new InvalidDataException($"每日补给 {id} 需要可堆叠的同类物品，实际类别 {definition.StackableType}。");
        var existing=FindDailyStack(state,definition);
        if(count>definition.StackLimit || existing?.Count>definition.StackLimit ||
            existing!=null && existing.StackLimit!=definition.StackLimit && state.Items.Any(i=>i!=existing && i.Location=="main" && existing.CanStackWith(i)))
        {
            var seed=existing ?? NativeItemFactory.Standalone.CreateDefault(definition,1,0);
            var items=state.Items.ToList();
            var slots=definition.StorageSlots(state.InventoryCapacity).ToArray();
            var owned=items.Where(i=>i.Location=="main" && (slots.Contains(i.Slot) || i.Slot is >=3 and <=8) &&
                (i==existing || seed.CanStackWith(i))).OrderBy(i=>i!=existing).ThenBy(i=>i.Slot).ToArray();
            // Keep other owned stacks. A split refill must not add its overflow again on every day change.
            long ownedCount=owned.Sum(i=>(long)i.Count);
            int firstStackExcess=existing==null || onlyIncrease ? 0 : Math.Max(0,existing.Count-count);
            long remaining=Math.Max(count,ownedCount-firstStackExcess);
            foreach(var stack in owned)
            {
                int quantity=(int)Math.Min(definition.StackLimit,remaining);
                if(quantity==0) items.Remove(stack);
                else items[items.IndexOf(stack)]=stack with {Count=quantity,StackLimit=definition.StackLimit};
                remaining-=quantity;
            }
            foreach(int slot in slots)
            {
                if(remaining==0) break;
                if(items.Any(i=>i.Location=="main" && i.Slot==slot)) continue;
                int quantity=(int)Math.Min(definition.StackLimit,remaining);
                items.Add(seed with {Slot=slot,Count=quantity,StackLimit=definition.StackLimit});
                remaining-=quantity;
            }
            return remaining==0 ? state with {Items=items.ToArray()} : state;
        }
        if(existing!=null)
        {
            int quantity=onlyIncrease ? Math.Max(existing.Count,count) : count;
            return existing.Count==quantity && existing.StackLimit==definition.StackLimit ? state : state with {Items=state.Items.Select(i=>i==existing
                ? i with {Count=quantity,StackLimit=definition.StackLimit} : i).ToArray()};
        }
        var grantItem=NativeItemFactory.Standalone.CreateDefault(definition,count,0);
        return TryInsertPreparedItems(state,[grantItem],catalog,out var grant) ? grant.State : state;
    }
    private static bool IsExpiredDailyItem(WorldItem item,NativeItemCatalog catalog,long now)
    {
        if(!catalog.Contains(item.ItemId)) return false;
        var definition=catalog.Get(item.ItemId);
        if(definition.PeriodDays==0 && definition.ExpirationDate==0 || definition.Avatar!=null ||
            definition.UnsealPeriodDays!=0 && item.SealState!=0) return false;
        // VM _checkTimeoutItem (0x854772C) compares the prototype type, shared by weapons and [etc] stackables.
        bool absolute=definition.Stackable ? definition.StackableType=="[etc]" : definition.EquipmentSlot==11;
        return now >= (absolute ? definition.ExpirationDate : 1151683200L+86400L*item.Durability);
    }
    private static WorldState ApplyDailyItems(SqliteConnection db,SqliteTransaction tx,LocalCharacter role,
        WorldState state,NativePvfArchive archive,long day,long now,out int[] sharedSlots,out int[] updatedSlots,bool offline=false)
    {
        sharedSlots=[];updatedSlots=[];
        if(state.FatigueDayStartUtc is not long previous || previous>=day) return state;
        state=NativeFatigueBattery.For(archive).Charge(db,tx,role,state,offline ? (day-previous)/86400 : 0);
        var catalog=NativeItemCatalog.For(archive);
        if(role.Level>=20) state=RefillTowerInvitations(state,catalog);
        var rules=NativeDailyItemRules.For(archive);
        var refills=rules.ActiveRefills(now).ToArray();
        foreach(var refill in refills)
            if(refill.Count>0) state=RefillDailyStack(state,catalog,refill.Id,refill.Count,onlyIncrease:false);
        var resetItems=rules.ResetItems(now);
        bool Expired(WorldItem item)=>resetItems.Contains(item.ItemId) || IsExpiredDailyItem(item,catalog,now);
        if(ReadAccountCargo(db,tx,role.AccountId) is { } cargo)
        {
            sharedSlots=ReadCargoItems(db,tx,role.AccountId,cargo.Capacity).Where(Expired).Select(i=>i.Slot).ToArray();
            using var remove=db.CreateCommand();remove.Transaction=tx;
            remove.CommandText="DELETE FROM account_cargo_items WHERE m_id=$account AND slot=$slot";
            remove.Parameters.AddWithValue("$account",role.AccountId);
            var slot=remove.Parameters.Add("$slot",SqliteType.Integer);
            foreach(int position in sharedSlots)
            {
                slot.Value=position;
                if(remove.ExecuteNonQuery()!=1) throw new InvalidDataException($"账号仓库过期物品清理失败，槽 {position}。");
            }
        }
        var items=Array.FindAll(state.Items,item=>item switch
        {
            { Location:"main", Slot:>=3 } or { Location:"equipment", Slot:>=11 and <=22 } or { Location:"cargo" } => !Expired(item),
            _ => true
        });
        var titles=Array.FindAll(state.BookTitles,t=>!Expired(t.Item));
        var buyback=Array.FindAll(state.RedeemItems,r=>!Expired(r.Item));
        var result=state with {
            Items=items.Length==state.Items.Length ? state.Items : items,
            BookTitles=titles.Length==state.BookTitles.Length ? state.BookTitles : titles,
            RedeemItems=buyback.Length==state.RedeemItems.Length ? state.RedeemItems : buyback };
        var notify=refills.Where(r=>r.Count>0).Select(r=>r.Id);
        if(role.Level>=20) notify=notify.Prepend(TowerInvitationId);
        var ids=notify.ToHashSet();
        updatedSlots=result.Items.Where(i=>i.Location=="main" && ids.Contains(i.ItemId)).Select(i=>i.Slot).ToArray();
        return result;
    }
}
