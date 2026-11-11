using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeShopBuyResult(LoadedCharacter Loaded, byte Error, short Slot, WorldItem? Purchased);
internal sealed record NativeSellResult(LoadedCharacter Loaded, byte Error, int Price);
internal sealed record NativeRepairResult(LoadedCharacter Loaded, byte Error, ushort RepairedValue, int Price);

internal sealed partial class LocalStore
{
    internal NativeShopBuyResult BuyNpcItem(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeShopBuyRequest request)
    {
        lock (_gate)
        {
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            NativeShopBuyResult Reject(byte error) => new(loaded, error, -1, null);
            if (request.ItemId is 0 or > int.MaxValue || request.ShopId is 0 or > int.MaxValue)
                return Reject(17);
            var shops = NativeNpcShopCatalog.For(archive).Shops;
            if (!shops.TryGetValue((int)request.ShopId, out var shop) || shop.OnlyBuy
                || !shop.Sells((int)request.ItemId)) return Reject(17);

            var catalog = NativeItemCatalog.For(archive);
            if (!catalog.Contains((int)request.ItemId)) return Reject(17);
            var definition = catalog.Get((int)request.ItemId);
            if (definition.InventoryCategory is not (1 or 2 or 3 or 4 or 9 or 10)
                || definition.RandomOption) return Reject(19);
            int count;
            if (definition.Stackable)
            {
                if (request.CountOrSeed is 0 or > int.MaxValue) return Reject(1);
                count = (int)request.CountOrSeed;
            }
            else
            {
                if (request.CountOrSeed != NativeSeedFromDate(DateTime.Now)) return Reject(1);
                count = 1;
            }

            int materialCount;
            int goldCost;
            int winPointCost;
            try
            {
                materialCount = checked(definition.NeedMaterialCount * count);
                goldCost = checked(definition.Price * count);
                winPointCost = checked(definition.WinPointPrice * count);
            }
            catch (OverflowException) { return Reject(10); }
            if (definition.Price < 0 || definition.CashPrice != 0 || definition.FinishPointPrice != 0
                || definition.NeedMaterialId < 0 && definition.NeedMaterialCount != 0)
                return Reject(19); // the account CERA/finish-point/material-bundle owners are external or unsupported
            if (loaded.State.Money < goldCost || loaded.State.WinPoints < winPointCost) return Reject(10);

            var items = loaded.State.Items.ToList();
            int materialIndex = -1;
            if (definition.NeedMaterialId >= 0 && materialCount > 0)
            {
                materialIndex = items.FindIndex(item => item.Location == "main" && item.Stackable
                    && item.ItemId == definition.NeedMaterialId && item.Count >= materialCount);
                if (materialIndex < 0) return Reject(10);
            }

            int? addInfo = definition.Stackable ? null : checked((int)request.CountOrSeed);
            if (!TryInsertNativeItems(loaded.State, [(definition.Id, count)], catalog,
                    out var insertion, addInfo)) return Reject(4);
            items = insertion.State.Items.ToList();
            if (materialIndex >= 0)
            {
                var material = loaded.State.Items[materialIndex];
                int index = items.FindIndex(item => item.Location == "main" && item.Slot == material.Slot
                    && item.ItemId == material.ItemId);
                if (index < 0 || items[index].Count < materialCount) return Reject(10);
                if (items[index].Count == materialCount) items.RemoveAt(index);
                else items[index] = items[index] with { Count = items[index].Count - materialCount };
            }

            var purchased = insertion.Changed.Select(change => items.Single(item =>
                    item.Location == "main" && item.Slot == change.Slot && item.ItemId == change.ItemId))
                .FirstOrDefault();
            if (purchased == null) throw new InvalidDataException("NPC 店铺事务没有生成购买物品。");
            var updated = loaded.State with
            {
                Items = items.ToArray(),
                Money = loaded.State.Money - goldCost,
                WinPoints = loaded.State.WinPoints - winPointCost
            };
            ValidateWorldState(loaded.Character, updated);
            using var db = Open(); using var transaction = db.BeginTransaction();
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, checked((short)purchased.Slot), purchased);
        }
    }

    internal NativeSellResult SellNpcItem(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeSellRequest request)
    {
        lock (_gate)
        {
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            NativeSellResult Reject(byte error) => new(loaded, error, 0);
            if (request.Space is not (0 or 3) || request.Slot < 0 || request.Count <= 0) return Reject(17);
            string location = request.Space == 3 ? "equipment" : "main";
            var item = loaded.State.Items.SingleOrDefault(value => value.Location == location && value.Slot == request.Slot);
            if (item == null) return Reject(17);
            var catalog = NativeItemCatalog.For(archive);
            var definition = catalog.Get(item.ItemId);
            if (request.Space == 3 && request.Count != 1 || !item.Stackable && request.Count != 1
                || definition.FinishPointPrice != 0 || definition.AttachType == "[account]"
                || definition.AttachType == "[character]" || definition.EquipmentSlot == 12)
                return Reject(23);
            if (item.Count < request.Count) return Reject(17);

            int price;
            try { price = NativeTownEconomyRules.For(archive).SellPrice(item, definition, request.Count); }
            catch (InvalidDataException) { return Reject(23); }
            int moneyLimit = NativeGoldLimits.Load(archive).AtLevel(loaded.Character.Level);
            if (price > moneyLimit - loaded.State.Money) return Reject(22);

            var items = loaded.State.Items.ToList();
            int index = items.FindIndex(value => value.Location == location && value.Slot == request.Slot);
            if (item.Stackable && item.Count > request.Count)
                items[index] = item with { Count = item.Count - request.Count };
            else items.RemoveAt(index);
            var updated = loaded.State with { Items = items.ToArray(), Money = loaded.State.Money + price };
            ValidateWorldState(loaded.Character, updated);
            using var db = Open(); using var transaction = db.BeginTransaction();
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, price);
        }
    }

    internal NativeRepairResult RepairEquipment(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeRepairRequest request)
    {
        lock (_gate)
        {
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            NativeRepairResult Reject(byte error) => new(loaded, error, 0, 0);
            if (request.Space is not (0 or 3) || request.Slot < -1) return Reject(17);
            string location = request.Space == 3 ? "equipment" : "main";
            var catalog = NativeItemCatalog.For(archive);
            var definitions = NativeTownEconomyRules.For(archive);
            var targets = request.Slot == -1
                ? loaded.State.Items.Where(item => !item.Stackable && item.Location is "main" or "equipment").ToArray()
                : loaded.State.Items.Where(item => item.Location == location && item.Slot == request.Slot).ToArray();
            if (request.Slot != -1 && targets.Length != 1) return Reject(17);
            if (targets.Any(item => item.Stackable || catalog.Get(item.ItemId).EquipmentSlot is 12 or < 11))
                return Reject(17);

            int cost = 0;
            ushort repairedValue = 0;
            var updatedItems = loaded.State.Items.ToArray();
            var repairs = new Dictionary<(string Location, int Slot), int>();
            try
            {
                foreach (var item in targets)
                {
                    var definition = catalog.Get(item.ItemId);
                    int current = Math.Min(item.Durability, definition.Durability);
                    if (request.Slot != -1) repairedValue = checked((ushort)current);
                    if (current == definition.Durability) continue;
                    cost = checked(cost + definitions.RepairPrice(item, definition));
                    repairs[(item.Location, item.Slot)] = definition.Durability;
                }
            }
            catch (InvalidDataException) { return Reject(17); }
            catch (OverflowException) { return Reject(10); }

            bool useTicket = request.TicketSlot != ushort.MaxValue;
            if (useTicket)
            {
                var ticket = loaded.State.Items.SingleOrDefault(item => item.Location == "main"
                    && item.Slot == request.TicketSlot);
                if (ticket == null || !ticket.Stackable || ticket.Count <= 0 || ticket.ItemId is not (8055 or 8223))
                    return Reject(21);
                var ticketIndex = Array.FindIndex(updatedItems, item => item.Location == "main" && item.Slot == request.TicketSlot);
                if (ticket.Count == 1) updatedItems = updatedItems.Where((_, index) => index != ticketIndex).ToArray();
                else updatedItems[ticketIndex] = ticket with { Count = ticket.Count - 1 };
                cost = 0;
            }
            if (loaded.State.Money < cost) return Reject(10);
            updatedItems = updatedItems.Select(item => repairs.TryGetValue((item.Location, item.Slot), out int durability)
                ? item with { Durability = durability } : item).ToArray();
            var updated = loaded.State with { Items = updatedItems, Money = loaded.State.Money - cost };
            ValidateWorldState(loaded.Character, updated);
            using var db = Open(); using var transaction = db.BeginTransaction();
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, repairedValue, cost);
        }
    }

    private static uint NativeSeedFromDate(DateTime localTime) =>
        unchecked((uint)(30 * (localTime.Month - 1) + 365 * (localTime.Year - 1900) + localTime.Day));
}
