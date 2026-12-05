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
        if(!definition.Stackable || count>definition.StackLimit || HasConflictingItemKind(state.Items,definition))
            throw new InvalidDataException($"每日补给 {id} 应支持每格 {count} 份，实际类别 {definition.StackableType}、上限 {definition.StackLimit}。");
        var existing=FindDailyStack(state,definition);
        if(existing!=null)
            return existing.Count==count || onlyIncrease && existing.Count>count ? state : state with {Items=state.Items.Select(i=>i==existing
                ? i with {Count=count,StackLimit=definition.StackLimit} : i).ToArray()};
        var item=NativeItemFactory.Standalone.CreateDefault(definition,count,0);
        return TryInsertPreparedItems(state,[item],catalog,out var grant) ? grant.State : state;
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
        WorldState state,NativePvfArchive archive,long day,long now,out int[] sharedSlots,out int[] updatedSlots)
    {
        sharedSlots=[];updatedSlots=[];
        if(state.FatigueDayStartUtc is not long previous || previous>=day) return state;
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
        updatedSlots=notify.Distinct().Where(catalog.Contains).Select(id=>FindDailyStack(result,catalog.Get(id)))
            .OfType<WorldItem>().Select(i=>i.Slot).ToArray();
        return result;
    }
}
