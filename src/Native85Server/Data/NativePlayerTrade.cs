using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeOfferedItem(short TradeSlot, WorldItem Source, int Quantity);
internal sealed class NativeTradeOffer(LocalCharacter character)
{
    internal LocalCharacter Character { get; } = character;
    internal int Gold { get; set; }
    internal List<NativeOfferedItem> Items { get; } = [];
    internal byte State { get; set; }
}

internal sealed record NativeTradeReceipt(LoadedCharacter Loaded, IReadOnlyList<(short Trade, int Main)> Slots);
internal sealed partial class LocalStore
{
    // Offers are reservations for the two clients. The committed inventory is
    // authoritative until both confirm. A lost connection leaves both owners whole.
    internal byte ExchangeOffers(NativeTradeOffer[] offers, NativePvfResources settings, long dayStart,
        bool commit, out NativeTradeReceipt[] receipts)
    {
        receipts = [];
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var catalog = NativeItemCatalog.For(settings.Archive);
        var owners = new LoadedCharacter[2];
        var results = new NativeTradeReceipt[2];
        for (int i = 0; i < 2; i++)
        {
            var offer = offers[i];
            var role = offer.Character;
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, settings.Templates[role.Job], settings.Archive);
            var state = owner.State;
            if (offer.Gold < 0 || state.Money < offer.Gold) return 10;
            int today = state.PlayerTradeDay == dayStart ? state.PlayerTradeGold : 0;
            if ((long)today + offer.Gold > 10000L * owner.Character.Level * owner.Character.Level)
                return i == 0 ? (byte)70 : (byte)71;
            long money = (long)state.Money - offer.Gold + offers[1-i].Gold;
            if (money > settings.QuestRewards.MoneyLimit(role.Level)) return 94;
            var left = state.Items.ToList();
            foreach (var row in offer.Items)
            {
                var source = left.Find(item => item.Location == "main" && item.Slot == row.Source.Slot);
                if (source == null || source != row.Source || row.Quantity <= 0 || row.Quantity > source.Count
                    || !CanOfferItem(source, catalog.Get(source.ItemId))) return 17;
                if (row.Quantity == source.Count) left.Remove(source);
                else left[left.IndexOf(source)] = source with { Count = source.Count - row.Quantity };
            }
            owners[i] = owner with { State = state with { Money = checked((int)money), Items = left.ToArray(),
                PlayerTradeDay = dayStart, PlayerTradeGold = checked(today + offer.Gold) } };
        }
        for (int i = 0; i < 2; i++)
        {
            var owner = owners[i];
            var state = owner.State;
            var slots = new List<(short, int)>();
            if (offers[1-i].Gold > 0) slots.Add((0, 0));
            foreach (var row in offers[1-i].Items.OrderBy(row => row.TradeSlot))
            {
                var item = row.Source with { Count = row.Quantity };
                if (item.Stackable && catalog.Get(item.ItemId).AttachType == "[trade limit]")
                    item = item with { Attributes = (byte)(item.Attributes - 32) };
                if (!TryInsertPreparedItems(state, [item], catalog, out var inserted)) return 4;
                state = inserted.State;
                slots.Add((row.TradeSlot, inserted.Changed.Single().Slot));
            }
            ValidateWorldState(owner.Character, state);
            results[i] = new(owner with { State = state }, slots);
        }
        if (commit)
        {
            foreach (var result in results)
                SaveWorldAndItems(db, tx, result.Loaded.Character.Id, result.Loaded.State);
            tx.Commit();
            receipts = results;
        }
        return 0;
    }

    internal static bool CanOfferItem(WorldItem item, NativeItemDefinition definition) =>
        item.UnlockAtUtc == null && item.Stackable == definition.Stackable
        && definition.InventoryCategory is not (5 or 6 or 7 or 8)
        && definition.AttachType is not ("[trade]" or "[trade delete]" or "[sealing trade]" or "[account]")
        && (definition.AttachType != "[sealing]" || item.SealState == 1)
        && (!item.Stackable || definition.AttachType != "[trade limit]" || item.Attributes >> 5 != 0);
}
