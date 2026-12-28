namespace Native85Server.Data;

/// <summary>A native money/item pair after make_item. Selection changes only
/// its presentation owner; the member's pair is not drawn again by card ID.</summary>
internal sealed record NativeCardReward(int Gold, WorldItem? Item)
{
    internal NativeCardReward Preview(WorldState state, NativeItemCatalog catalog)
    {
        if (Gold < 0) throw new InvalidDataException("结算金币不能为负数。");
        if (Item == null) return this;
        // Preserve stack overflows for mail delivery at settlement, including the paid row.
        if (Item.OverflowsStack(state,catalog)) return this;
        return LocalStore.TryInsertCardItem(state,Item,catalog,out _) ? this : this with { Item = null };
    }

}

internal sealed partial class LocalStore
{
    internal static bool TryInsertCardItem(WorldState state,WorldItem reward,NativeItemCatalog catalog,
        out (WorldState State,IReadOnlyList<ItemGrant> Changed) result)
    {
        var definition=catalog.Get(reward.ItemId);
        WorldState updated;
        int slot;
        if(definition.IsCreatureArtifact)
        {
            if(reward.Stackable || reward.Count!=1 || !reward.HasGroundEquipmentLayout(definition))
                throw new InvalidDataException($"翻牌宠物装备 {reward.ItemId} 的数量或属性无效");
            slot=InsertCreatureArtifact(state,reward,out updated);
        }
        else if(definition.IsSupportedCreatureSupply)
        {
            if(!TryInsertCreatureSupply(state,reward,definition,out updated,out slot)) slot=-1;
        }
        else return TryInsertPreparedItems(state,[reward],catalog,out result);
        result=(updated,slot<0 ? [] : [new(slot,reward.ItemId,reward.Count)]);
        return slot>=0;
    }
}
