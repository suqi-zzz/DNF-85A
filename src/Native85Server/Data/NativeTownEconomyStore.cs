using Microsoft.Data.Sqlite;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeShopBuyResult(LoadedCharacter Loaded, byte Error, short Slot, WorldItem? Purchased,
    int CeraBalance = 0, int MaterialId = -1, int RemainingMaterial = 0);
internal sealed record NativeSellResult(LoadedCharacter Loaded, byte Error, int Price);
internal sealed record NativeRepairResult(LoadedCharacter Loaded, byte Error, ushort RepairedValue, int Price);
internal sealed record NativeEquipmentUpgradeResult(LoadedCharacter Loaded, ushort Error, int Cost = 0,
    int OldUpgrade = 0, int NewUpgrade = 0, int Penalty = 0, short MaterialSlot = -1,
    int RemainingMaterial = 0, short TicketSlot = -1, bool Destroyed = false,
    IReadOnlyList<ItemGrant>? Rewards = null, int? AutomaticTicketSlot = null, bool FixedLevelTicket = false);

internal sealed partial class LocalStore
{
    private readonly NativeMt19937 _nativeEquipmentUpgradeRandom = CreateEquipmentUpgradeRandom();

    private static NativeMt19937 CreateEquipmentUpgradeRandom()
    {
        var random = new NativeMt19937(unchecked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        for (int draw = 0; draw < 100; draw++) _ = random.NextInclusive(100_000);
        return random;
    }

    internal NativeEquipmentUpgradeResult UpgradeEquipment(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, NativeUpgradeRequest request,
        Func<uint, uint>? drawInclusive = null,float channelEffect=0, bool? gmSuccess=null)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            NativeEquipmentUpgradeResult Reject(byte error) => new(loaded, error);
            if (request.Mode > 1 || request.TargetSlot < 0 || request.MaterialSlot < 0) return Reject(19);
            var items = loaded.State.Items;
            var target = items.SingleOrDefault(item => item.Location == "main" && item.Slot == request.TargetSlot);
            var material = items.SingleOrDefault(item => item.Location == "main" && item.Slot == request.MaterialSlot);
            if (target?.UnlockAtUtc != null) return Reject(213);
            var ticket = request.TicketSlot == ushort.MaxValue ? null
                : items.SingleOrDefault(item => item.Location == "main" && item.Slot == request.TicketSlot);
            if (target == null || target.ItemId != request.TargetItemId)
                return Reject(4);
            if (ticket != null && ticket.Slot == request.MaterialSlot) return Reject(9);
            if (material == null) return Reject(22);
            var catalog = NativeItemCatalog.For(archive);
            NativeItemDefinition definition;
            NativeItemDefinition materialDefinition;
            try
            {
                definition = catalog.Get(target.ItemId);
                materialDefinition = catalog.Get(material.ItemId);
            }
            catch (InvalidDataException) { return Reject(4); }
            bool amplified = target.AmplifyType != 0;
            if (!materialDefinition.ReinforceTicket && materialDefinition.AmplificationTicket.HasValue && !amplified)
                return Reject(19);
            var fixedPolicy = materialDefinition.ReinforceTicket
                ? (materialDefinition.ReinforceValue, materialDefinition.ReinforceRate) : materialDefinition.AmplificationTicket;
            int fixedLevel = fixedPolicy is { } fixedValues ? unchecked((short)fixedValues.Item1) : 0;
            bool fixedTicket = fixedLevel is > 0 and < 32;
            if (definition.EquipmentSlot is < 11 or 12 or > 22 || definition.InventoryCategory != 1
                || (request.Mode == 0 ? definition.ImpossibleUpgrade : definition.ImpossibleAmplify)
                || target.Count != 1 || definition.Rarity is < 0 or > 5)
                return Reject(19);
            if (!target.Identified) return Reject(174);
            if (target.Durability != definition.Durability) return Reject(7);
            if (!material.Stackable || material.Count <= 0 || material.Stackable != materialDefinition.Stackable)
                return Reject(22);

            var rules = NativeEquipmentUpgradeRules.For(archive, amplified);
            int oldLevel = target.Attributes & 0x1f;
            if (oldLevel >= rules.Steps.Count || oldLevel > 30) return Reject(13);
            if (oldLevel >= rules.EffectiveMaximum(definition.Rarity)) return Reject(95);
            NativeUpgradeProtectionRule? protection = null;
            if (request.TicketSlot != ushort.MaxValue)
            {
                if (!definition.AllowsKiriProtection) return Reject(234);
                if (ticket == null) return Reject(4);
                if (!rules.ProtectionTickets.TryGetValue(ticket.ItemId, out protection)
                    || !NativeEquipmentUpgradeRules.ProtectionApplies(protection, request.Mode))
                    return Reject(9);
                if (oldLevel < protection.MinimumLevel || oldLevel > protection.MaximumLevel)
                    return Reject(8);
            }
            var step = rules.Steps[oldLevel];
            bool portable = materialDefinition.PortableUpgradeMinimum.HasValue;
            if (materialDefinition.UsableEquipmentLevel is { } range
                && (definition.MinimumLevel < range.Minimum || definition.MinimumLevel > range.Maximum))
                return Reject(19);
            if (portable && (oldLevel < materialDefinition.PortableUpgradeMinimum || oldLevel > materialDefinition.PortableUpgradeMaximum))
                return Reject(19);
            int requiredMaterial = portable || fixedTicket ? 1 : step.MaterialCount;
            if (step.FailureProbability is < 0 or > 100000 || step.FailureDecrease < 0
                || !portable && !fixedTicket && step.MaterialItemId != material.ItemId || requiredMaterial <= 0 || material.Count < requiredMaterial)
                return Reject(22);
            int ordinaryPenalty = rules.FailurePenalty(oldLevel, definition.Rarity, step);
            var title = loaded.State.Items.SingleOrDefault(item => item.Location == "equipment" && item.Slot == 12);
            int bonusChance = 0, baseCost;
            try
            {
                baseCost = portable || fixedTicket ? 0 : rules.Cost(definition, loaded.Character.Level, oldLevel);
                if (title != null && catalog.Contains(title.ItemId))
                {
                    var titleDefinition = catalog.Get(title.ItemId);
                    bonusChance = Math.Max(0, checked((int)titleDefinition.UpgradeProbabilityIncrease));
                    float discount = titleDefinition.UpgradeCostDiscount * (float)baseCost / -100f + baseCost;
                    baseCost = checked((int)discount);
                }
            }
            catch (InvalidDataException) { return Reject(13); }
            catch (OverflowException) { return Reject(13); }
            if (loaded.State.Money < baseCost) return Reject(10);

            if (baseCost < 0) return Reject(13);
            if (ordinaryPenalty == 3)
            {
                if (FreeUpgradeSlots(loaded.State) < rules.RequiredDestroyResultSlots(definition.Rarity) + (amplified ? 1 : 0)) return Reject(21);
            }
            if (!definition.AllowsUpgradeLevel(amplified ? 2 : 1, loaded.Character.Level)) return Reject(19);
            if (amplified != (request.Mode == 1)) return Reject(23);

            uint failureThreshold = checked((uint)step.FailureProbability);
            if(failureThreshold!=0 && channelEffect!=0)
            {
                // _DoProcUpgrade subtracts in the unsigned 32-bit probability field.
                int reduction=checked((int)(100000*(double)channelEffect)-100000);
                failureThreshold=unchecked(failureThreshold-(uint)reduction);
            }
            if (!fixedTicket && failureThreshold!=0)
            {
                long now = _clock.GetUtcNow().ToUnixTimeSeconds();
                if (loaded.State.EffectItems.Any(effect=>effect.ItemId==NativeExpertJobCatalog.ReinforcementPotion && effect.ExpireUtcSecond>now))
                {
                    int permyriad = NativeExpertJobCatalog.For(archive).ReinforcementPotionBonus;
                    // The potion uses a 10,000-point table and the upgrade roll uses a 100,000-point scale.
                    failureThreshold = unchecked(failureThreshold-(uint)(permyriad*10L));
                }
            }
            if(title!=null && failureThreshold!=0)
            {
                failureThreshold=unchecked(failureThreshold-(uint)bonusChance);
                if(failureThreshold>100000) failureThreshold=0;
            }
            var draw = drawInclusive ?? _nativeEquipmentUpgradeRandom.NextInclusive;
            bool succeeded = fixedTicket || (gmSuccess ?? (failureThreshold == 0 || draw(100_000) >= failureThreshold));
            int remaining = material.Count - requiredMaterial;
            var changedItems = items.ToList();
            void Consume(WorldItem stack, int quantity)
            {
                int index = changedItems.IndexOf(stack);
                if (quantity == stack.Count) changedItems.RemoveAt(index);
                else changedItems[index] = stack with { Count = stack.Count - quantity };
            }
            Consume(material, requiredMaterial);
            int penalty = 0;
            int newLevel = oldLevel + 1;
            int? automaticSlot = null;
            if (fixedTicket)
            {
                byte rate = unchecked((byte)fixedPolicy!.Value.Item2);
                if (gmSuccess ?? (draw(99) < (rate <= 100 ? rate : 0))) newLevel = fixedLevel;
                else { newLevel = oldLevel; penalty = 1; }
            }
            if (!succeeded)
            {
                penalty = rules.PenaltyWithProtection(oldLevel, definition.Rarity, step, protection);
                if (penalty == 3)
                {
                    // FindApplicableProtectionTicketSlot scans item IDs in map order.
                    // check_item_exist searches shortcuts first, then the item's inventory page.
                    foreach (var (id, policy) in rules.ProtectionTickets.OrderBy(pair => pair.Key))
                    {
                        if (policy.PenaltyProtection != 0 || !NativeEquipmentUpgradeRules.ProtectionApplies(policy, request.Mode)
                            || oldLevel < policy.MinimumLevel || oldLevel > policy.MaximumLevel) continue;
                        var candidates = changedItems.Where(i => i.Location == "main" && i.ItemId == id && i.Stackable).ToArray();
                        if (candidates.Length == 0) continue;
                        var slots = Enumerable.Range(3, 6).Concat(catalog.Get(id).StorageSlots(loaded.State.InventoryCapacity));
                        var owned = slots.Select(slot => candidates.FirstOrDefault(i => i.Slot == slot)).FirstOrDefault(i => i != null);
                        if (owned == null) continue;
                        Consume(owned, 1);
                        automaticSlot = owned.Slot;
                        break;
                    }
                }
                newLevel = penalty switch
                {
                    1 => oldLevel,
                    2 when step.FailureDecrease >= oldLevel => 0,
                    2 => Math.Max(0, oldLevel - NativeEquipmentUpgradeRules.ProtectionDecrease(protection, step.FailureDecrease)),
                    3 => 0,
                    _ => throw new InvalidDataException($"Unsupported upgrade penalty {penalty}.")
                };
                if (ticket != null) Consume(ticket, 1);
            }

            bool destroyed = penalty == 3 && automaticSlot == null;
            if (destroyed) changedItems.Remove(target);
            else changedItems[changedItems.IndexOf(target)] = target with { Attributes = (byte)((target.Attributes & 0xe0) | newLevel) };
            var after = loaded.State with { Money = loaded.State.Money - baseCost, Items = changedItems.ToArray() };
            IReadOnlyList<ItemGrant> rewardSlots = [];
            if (destroyed)
            {
                var rewards = rules.DisjointRewards(archive, definition, definition.Grade, oldLevel, NativeLibcRandom.Shared.GetRandInt);
                if (amplified)
                    NativeEquipmentUpgradeRules.For(archive).AddFailureBonus(rewards, archive, definition, definition.Grade, oldLevel);
                if (!TryInsertPreparedItems(after, rewards, catalog, out var inserted)) return Reject(21);
                after = inserted.State;
                rewardSlots = inserted.Changed;
            }
            ValidateWorldState(loaded.Character, after);
            SaveWorldAndItems(db, transaction, characterId, after);
            transaction.Commit();
            return new(loaded with { State = after }, automaticSlot.HasValue ? (ushort)216 : (ushort)0,
                baseCost, oldLevel, newLevel, penalty, checked((short)material.Slot), remaining,
                !succeeded && ticket != null ? checked((short)ticket.Slot) : (short)-1, destroyed, rewardSlots, automaticSlot, fixedTicket);
        }
    }

    // The reference monitor chooses one seed at startup and rotates at 06:00 local time.
    private readonly object _craneGate = new();
    private DateOnly? _craneDay;
    private int _craneSeed;

    internal int CraneSeed(long timestamp)
    {
        var local = DateTimeOffset.FromUnixTimeSeconds(timestamp).LocalDateTime;
        var day = DateOnly.FromDateTime(local.AddHours(-6));
        lock (_craneGate)
        {
            if (_craneDay == null || day > _craneDay)
            {
                _craneDay = day;
                _craneSeed = Random.Shared.Next(50);
            }
            return _craneSeed;
        }
    }

    internal byte[] LimitedNpcStock(int? product = null)
    {
        using var db = Open();
        using var query = db.CreateCommand();
        query.CommandText = """
            SELECT item_index, MAX(max_count - sell_count, 0) FROM
              (SELECT * FROM limit_npc_item ORDER BY item_index LIMIT 30)
            WHERE $item IS NULL OR item_index=$item ORDER BY item_index
            """;
        query.Parameters.AddWithValue("$item", (object?)product ?? DBNull.Value);
        using var rows = query.ExecuteReader();
        var stock = new List<(int Item, uint Available)>();
        while (rows.Read()) stock.Add((rows.GetInt32(0), checked((uint)rows.GetInt64(1))));
        using var writer = new PacketWriter();
        if (!product.HasValue) writer.I32(stock.Count);
        foreach (var row in stock) { writer.I32(row.Item); writer.U32(row.Available); }
        return writer.ToArray();
    }

    internal byte[]? DailyNpcShopSelection(NativePvfArchive archive, long now)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction(deferred: true);
        if (!LoadEventParameter(db, transaction, NativeNpcShopCatalog.OneADayEventId, now).HasValue) return null;
        var shops = NativeNpcShopCatalog.For(archive).Shops.Values.Where(shop => shop.OneADay).ToArray();
        if (shops.Length > byte.MaxValue) throw new InvalidDataException("每日商店索引超出客户端计数范围。");
        using var packet = new PacketWriter();
        packet.Byte(checked((byte)shops.Length));
        foreach (var shop in shops)
        {
            packet.I32(shop.Id);
            packet.I32(shop.RotationIndex(now));
        }
        return packet.ToArray();
    }

    internal NativeShopBuyResult BuyNpcItem(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeShopBuyRequest request, uint? equipmentSeed = null, long? timestamp = null,
        bool limited = false)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            NativeShopBuyResult Reject(byte error) => new(loaded, error, -1, null);
            if (request.ItemId is 0 or > int.MaxValue || request.ShopId is 0 or > int.MaxValue)
                return Reject(17);
            var shopCatalog = NativeNpcShopCatalog.For(archive);
            var shops = shopCatalog.Shops;
            long now = timestamp ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (!shops.TryGetValue((int)request.ShopId, out var shop)) return Reject(17);
            if (limited)
            {
                if (Array.BinarySearch(shop.LimitedItems, (int)request.ItemId) < 0) return Reject(17);
            }
            else if (shop.OnlyBuy || !shop.Sells((int)request.ItemId, now)
                || shop.OneADay && !LoadEventParameter(db, transaction, NativeNpcShopCatalog.OneADayEventId, now).HasValue) return Reject(17);

            var catalog = NativeItemCatalog.For(archive);
            if (!catalog.Contains((int)request.ItemId)) return Reject(17);
            var definition = catalog.Get((int)request.ItemId);
            if (definition.InventoryCategory is not (1 or 2 or 3 or 4 or 9 or 10)
                || definition.RandomOption) return Reject(19);
            int count;
            if (limited) count = 1;
            else if (definition.Stackable)
            {
                if (request.CountOrSeed is 0 or > int.MaxValue) return Reject(1);
                count = (int)request.CountOrSeed;
            }
            else
            {
                if (request.CountOrSeed != (equipmentSeed ?? LobbyPackets.EquipmentSeed(DateTimeOffset.UtcNow))) return Reject(1);
                count = 1;
            }

            int materialCount;
            int goldCost;
            int winPointCost;
            int ceraCost;
            int userWarCost;
            var (materialId, unitMaterial) = (definition.NeedMaterialId, definition.NeedMaterialCount);
            // VM 0x859A828 queries the live override map for CMD462. Only the
            // ordinary shop uses the item-script fallback at 0x8372430.
            if (limited && definition.Id != shopCatalog.CraneProduct) return Reject(23);
            if (definition.Id == shopCatalog.CraneProduct)
            {
                var crane = shopCatalog.CranePrice(CraneSeed(now));
                if (limited || crane.Id != -1) (materialId, unitMaterial) = crane;
            }
            if (limited && materialId <= 0) return Reject(23);
            try
            {
                materialCount = checked(unitMaterial * count);
                goldCost = limited ? 0 : checked(definition.Price * count);
                winPointCost = limited ? 0 : checked(definition.WinPointPrice * count);
                ceraCost = limited ? 0 : checked(definition.CashPrice * count);
                userWarCost = limited ? 0 : checked(definition.UserPowerPrice * count);
            }
            catch (OverflowException) { return Reject(10); }
            if (!limited && (definition.Price < 0 || definition.WinPointPrice < 0
                || definition.CashPrice < 0 || definition.FinishPointPrice != 0
                || definition.GuildPowerPrice != 0 || definition.UserPowerPrice < 0
                || materialId < 0 && unitMaterial != 0) || materialCount < 0)
                return Reject(19); // these independent currency owners must exist before their priced items can be granted
            var wallet = ReadCeraWallet(db, transaction, accountId);
            if (loaded.State.Money < goldCost || loaded.State.WinPoints < winPointCost || wallet.Cera < ceraCost ||
                loaded.State.UserWarPoints < userWarCost)
                return Reject(10);

            WorldItem? material = null;
            if (materialId >= 0)
            {
                int[] materialSlots;
                try
                {
                    var materialDefinition = catalog.Get(materialId);
                    if (!materialDefinition.Stackable || HasConflictingItemKind(loaded.State.Items, materialDefinition))
                        return Reject(1);
                    materialSlots = materialDefinition.StorageSlots(loaded.State.InventoryCapacity)
                        .Where(slot => slot >= 9).ToArray();
                }
                catch (Exception error) when (error is InvalidDataException or FileNotFoundException)
                { return Reject(1); }
                material = loaded.State.Items.Where(item => item.Location == "main"
                    && item.ItemId == materialId)
                    .Where(item => materialSlots.Contains(item.Slot) || item.Slot is >= 3 and <= 8)
                    .OrderBy(item => item.Slot < 9).ThenBy(item => item.Slot).FirstOrDefault();
                if (limited && material == null) return Reject(21);
                if (limited && materialCount <= 0) return Reject(22);
                if ((material?.Count ?? 0) < materialCount) return Reject(limited ? (byte)22 : (byte)10);
            }

            int? addInfo = definition.Stackable || limited ? null : checked((int)request.CountOrSeed);
            if (!TryInsertNativeItems(loaded.State, [(definition.Id, count)], catalog,
                    out var insertion, addInfo)) return Reject(4);
            var items = insertion.State.Items.ToList();
            if (limited)
            {
                using var quota = db.CreateCommand();
                quota.Transaction = transaction;
                quota.Parameters.AddWithValue("$item", definition.Id);
                quota.CommandText = """
                    SELECT max_count - sell_count FROM
                      (SELECT * FROM limit_npc_item ORDER BY item_index LIMIT 30) WHERE item_index=$item
                    """;
                if (quota.ExecuteScalar() is not long available) return Reject(17);
                if (available <= 0) return Reject(95);
                quota.CommandText = "UPDATE limit_npc_item SET sell_count=sell_count+1 WHERE item_index=$item AND sell_count<max_count";
                if (quota.ExecuteNonQuery() != 1) return Reject(95);
            }
            int remainingMaterial = 0;
            if (material != null)
            {
                int index = items.FindIndex(item => item.Location == "main" && item.Slot == material.Slot
                    && item.ItemId == material.ItemId);
                if (index < 0 || items[index].Count < materialCount) return Reject(10);
                remainingMaterial = items[index].Count - materialCount;
                if (remainingMaterial == 0) items.RemoveAt(index);
                else items[index] = items[index] with { Count = remainingMaterial };
            }

            var purchased = insertion.Changed.Select(change => insertion.State.Items.Single(item =>
                    item.Location == "main" && item.Slot == change.Slot && item.ItemId == change.ItemId))
                .FirstOrDefault();
            if (purchased == null) throw new InvalidDataException("NPC 店铺事务没有生成购买物品。");
            var updated = loaded.State with
            {
                Items = items.ToArray(),
                Money = loaded.State.Money - goldCost,
                WinPoints = loaded.State.WinPoints - winPointCost,
                UserWarPoints = (ushort)(loaded.State.UserWarPoints - userWarCost)
            };
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated);
            if (ceraCost > 0)
            {
                wallet = wallet with { Cera = wallet.Cera - ceraCost };
                WriteCeraWallet(db, transaction, accountId, wallet);
                AddCeraLedger(db, transaction, accountId, $"npc-shop:{Guid.NewGuid():N}",
                    new(-ceraCost), "npc-shop-buy", now);
            }
            transaction.Commit();
            return new(loaded with { State = updated }, 0, checked((short)purchased.Slot), purchased, wallet.Cera,
                materialId, remainingMaterial);
        }
    }

    internal NativeSellResult SellNpcItem(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeSellRequest request)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            NativeSellResult Reject(byte error) => new(loaded, error, 0);
            // The sell dispatcher rejects the avatar bag and worn avatar slots before looking up the item.
            if (request.Space == 1 || request.Space == 3 && request.Slot is >= 0 and <= 10) return Reject(23);
            if (request.Space is not (0 or 3 or 7) || request.Slot < 0 || request.Count <= 0) return Reject(17);
            string location = request.Space switch { 3 => "equipment", 7 => "creature", _ => "main" };
            var item = loaded.State.Items.SingleOrDefault(value => value.Location == location && value.Slot == request.Slot);
            if (item == null) return Reject(17);
            if (item.UnlockAtUtc.HasValue) return Reject(213);
            var catalog = NativeItemCatalog.For(archive);
            if (!catalog.Contains(item.ItemId)) return Reject(17);
            NativeItemDefinition definition;
            try { definition = catalog.Get(item.ItemId); }
            catch (InvalidDataException error) when (error.InnerException is FileNotFoundException)
            { return Reject(17); }
            if (item.Stackable != definition.Stackable || request.Space == 7 && definition.StackableType != "[feed]"
                || request.Space == 3 && request.Count != 1 || !item.Stackable && request.Count != 1
                || definition.FinishPointPrice != 0 || definition.AttachType == "[trade delete]"
                || definition.EquipmentSlot == 12)
                return Reject(23);
            if (item.Count < request.Count) return Reject(17);

            int price;
            try { price = NativeTownEconomyRules.For(archive).SellPrice(item, definition, request.Count); }
            catch (InvalidDataException) { return Reject(23); }
            catch (OverflowException) { return Reject(23); }
            int moneyLimit = NativeGoldLimits.Load(archive).AtLevel(loaded.Character.Level);
            if (price > moneyLimit - loaded.State.Money) return Reject(22);

            var items = loaded.State.Items.ToList();
            int index = items.FindIndex(value => value.Location == location && value.Slot == request.Slot);
            if (item.Stackable && item.Count > request.Count)
                items[index] = item with { Count = item.Count - request.Count };
            else items.RemoveAt(index);
            var updated = loaded.State with { Items = items.ToArray(), Money = loaded.State.Money + price };
            if (CanRedeemItem(item, definition))
            {
                if (price > int.MaxValue - 1000) return Reject(23);
                var sale = new WorldRedeemItem(Guid.NewGuid(), checked(price + 1000), item with { Count = request.Count });
                updated = updated with { RedeemItems = [..updated.RedeemItems.TakeLast(20), sale] };
            }
            ValidateWorldState(loaded.Character, updated);
            using var sold = db.CreateCommand();
            sold.Transaction = transaction;
            sold.Parameters.AddWithValue("$id",characterId);
            sold.Parameters.AddWithValue("$location",location);
            sold.Parameters.AddWithValue("$slot",item.Slot);
            sold.Parameters.AddWithValue("$item",item.ItemId);
            sold.Parameters.AddWithValue("$count",item.Count);
            sold.Parameters.AddWithValue("$remaining",item.Count-request.Count);
            const string match = " WHERE character_id=$id AND location=$location AND slot=$slot AND item_id=$item AND count=$count";
            sold.CommandText = "SELECT 1 FROM character_items" + match;
            if (sold.ExecuteScalar() == null)
                SaveWorldAndItems(db, transaction, characterId, updated); // Repair stale legacy indexes from the authoritative document.
            else
            {
                sold.CommandText = (item.Count == request.Count ? "DELETE FROM character_items"
                    : "UPDATE character_items SET count=$remaining") + match;
                if (sold.ExecuteNonQuery() != 1) throw new InvalidDataException($"出售物品 {item.ItemId} 在 {location}/{item.Slot} 未写入。");
                SaveWorldDocument(db, transaction, characterId, updated);
            }
            transaction.Commit();
            return new(loaded with { State = updated }, 0, price);
        }
    }

    // VM CRedeemItem::isAddableFilter applies to both NPC sales and town discards.
    private static bool CanRedeemItem(WorldItem item, NativeItemDefinition definition) =>
        item.ItemId is not (>= 6500 and <= 6999 or 3037 or 3313 or 4183 or 4350
            or 4428 or 4439 or 4441 or 7905 or 2680688) && !definition.BanRedeem
        && (item.Stackable || definition.Rarity != 0 || (item.Attributes & 31) != 0);

    internal (LoadedCharacter Owner, byte Error, int Slot) RedeemNpcItem(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, int index, Guid expectedSale)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
        var state = owner.State;
        if ((uint)index >= state.RedeemItems.Length || state.RedeemItems[index].SaleId != expectedSale)
            return (owner, 3, -1);
        var row = state.RedeemItems[index];
        if (state.Money < row.Price) return (owner, 70, -1);
        var catalog = NativeItemCatalog.For(archive);
        if (!catalog.Contains(row.Item.ItemId)) return (owner, 3, -1);
        var definition = catalog.Get(row.Item.ItemId);
        WorldState inserted;
        int slot;
        if (row.Item.Location == "creature")
        {
            if (!TryInsertCreatureSupply(state, row.Item, definition, out inserted, out slot)) return (owner, 4, -1);
        }
        else
        {
            if (!TryInsertPreparedItems(state, [row.Item], catalog, out var result)) return (owner, 4, -1);
            inserted = result.State;
            slot = result.Changed.Single().Slot;
        }
        var moneyLimit = NativeGoldLimits.Load(archive).AtLevel(owner.Character.Level);
        var updated = inserted with { Money = Math.Min(state.Money - row.Price, moneyLimit),
            RedeemItems = state.RedeemItems.Where(r => r.SaleId != expectedSale).ToArray() };
        ValidateWorldState(owner.Character, updated);
        SaveWorldAndItems(db, tx, characterId, updated);
        tx.Commit();
        return (owner with { State = updated }, 0, slot);
    }

    internal NativeRepairResult RepairEquipment(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeRepairRequest request)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            NativeRepairResult Reject(byte error) => new(loaded, error, 0, 0);
            if (request.Space is not (0 or 3) || request.Slot < -1) return Reject(17);
            bool repairAll = request.Slot == -1;
            string location = request.Space == 3 ? "equipment" : "main";
            var catalog = NativeItemCatalog.For(archive);
            var definitions = NativeTownEconomyRules.For(archive);
            var targets = repairAll
                // Store::RepairEquip's all-items branch scans shortcut slots
                // 3..8 and worn ordinary slots 11..22.
                ? loaded.State.Items.Where(item => !item.Stackable
                    && (item.Location == "main" && item.Slot is >= 3 and <= 8
                        || item.Location == "equipment" && item.Slot is >= 11 and <= 22)).ToArray()
                : loaded.State.Items.Where(item => item.Location == location && item.Slot == request.Slot).ToArray();
            if (!repairAll && (targets.Length != 1 || targets[0].Stackable)) return Reject(17);

            int cost = 0;
            ushort repairedValue = 0;
            var updatedItems = loaded.State.Items.ToArray();
            var repairs = new Dictionary<(string Location, int Slot), int>();
            try
            {
                foreach (var item in targets)
                {
                    if (repairAll && !catalog.Contains(item.ItemId)) continue;
                    NativeItemDefinition definition;
                    try { definition = catalog.Get(item.ItemId); }
                    catch (InvalidDataException error) when (repairAll && error.InnerException is FileNotFoundException)
                    { continue; }
                    int maximum = definition.Durability;
                    if (repairAll && maximum == 0) continue;
                    if (maximum <= 0 || definition.EquipmentSlot < 11 || !repairAll && definition.EquipmentSlot == 12)
                        return Reject(17);
                    if (!repairAll) repairedValue = checked((ushort)item.Durability);
                    if (item.Durability == maximum) continue;
                    if (item.Durability < maximum)
                        cost = checked(cost + definitions.RepairPrice(item, definition, loaded.Character.Level));
                    repairs[(item.Location, item.Slot)] = maximum;
                }
            }
            catch (InvalidDataException) { return Reject(17); }
            catch (OverflowException) { return Reject(10); }

            // The native repair ticket belongs only to the single-item
            // branch. Repair-all keeps its aggregate gold charge.
            bool useTicket = !repairAll && request.TicketSlot != ushort.MaxValue;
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
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0, repairedValue, cost);
        }
    }
}
