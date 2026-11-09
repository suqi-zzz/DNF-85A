namespace Native85Server.Data;

/// <summary>A native money/item pair after make_item. Selection changes only
/// its presentation owner; the member's pair is not drawn again by card ID.</summary>
internal sealed record NativeCardReward(int Gold, WorldItem? Item)
{
    internal NativeCardReward Preview(WorldState state, NativeItemCatalog catalog)
    {
        if (Gold < 0) throw new InvalidDataException("结算金币不能为负数。");
        if (Item == null) return this;
        // CParty::_makeRewardItemInfo clears the item on preflight failure.
        // The returned pair, including that clearing, must be kept by the
        // eventual claim owner. This does not insert an item or credit gold.
        return LocalStore.TryInsertPreparedItems(state, [Item], catalog, out _) ? this : this with { Item = null };
    }
}
