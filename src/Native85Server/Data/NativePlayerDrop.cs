using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record PlayerDropResult(byte Error, LoadedCharacter? Owner = null, byte[]? Notification = null);

internal sealed partial class LocalStore
{
    // The caller owns the solo room or holds the shared party-room lock through publication.
    internal PlayerDropResult DropDungeonItem(LocalCharacter character, NativePvfResources resources,
        TutorialRun run, ushort actor, PlayerDropRequest request)
    {
        if (!run.Current.Loaded || !run.Scene.OrdinaryDungeon || run.Scene.TowerFloor != 0 ||
            resources.Dungeons.Get(run.Scene.DungeonId).BloodDungeonType != 0) return new(19);
        if (request.Count <= 0) return new(17);
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, character.AccountId, character.Id, resources.Templates[character.Job], resources.Archive);
            WorldState state = owner.State;
            WorldItem dropped;
            if (request.Space == 0 && request.Slot == 0)
            {
                if (request.Count <= 1000) return new(70);
                if (request.Count > state.Money) return new(17);
                state = state with { Money = state.Money - request.Count };
                dropped = new("ground", 0, 0, request.Count, 0, true, int.MaxValue);
            }
            else
            {
                string? location = request.Space switch { 0 => "main", 2 => "cargo", 3 => "equipment", 7 => "creature", _ => null };
                if (location == null || request.Space == 3 && request.Slot <= 10) return new(23);
                var item = state.Items.SingleOrDefault(i => i.Location == location && i.Slot == request.Slot);
                if (item == null) return new(17);
                if (item.UnlockAtUtc.HasValue) return new(213);
                var definition = NativeItemCatalog.For(resources.Archive).Get(item.ItemId);
                if (definition.AttachType is "[trade]" or "[trade delete]" or "[account]" ||
                    definition.AttachType == "[sealing]" && item.SealState != 1 ||
                    definition.InventoryCategory is 5 or 6 or 8 ||
                    definition.InventoryCategory == 7 && !definition.IsSupportedCreatureSupply) return new(23);
                if (definition.Rarity > 2) return new(13);
                if (!definition.Stackable && definition.EquipmentSlot <= 12 && definition.EquipmentSlot != 11) return new(23);
                if (request.Count > item.Count || request.Space is 3 or 7 && request.Count != 1 ||
                    item.Stackable != definition.Stackable || !item.Stackable && request.Count != 1) return new(17);
                dropped = item with { Count = request.Count };
                state = state with { Items = state.Items.Where(i => i != item || i.Count > request.Count)
                    .Select(i => i == item ? i with { Count = i.Count - request.Count } : i).ToArray() };
            }
            var ground = run.Current.GroundItems;
            if (!ground.HasAvailableUid || ground.Count >= byte.MaxValue) return new(22);
            var drop = ground.Prepare([dropped], 0, amplifierResolved: true)[0] with { PlayerDropped = true };
            byte[] notification = request.Notification(actor, drop);
            ValidateWorldState(character, state);
            SaveWorldAndItems(db, tx, character.Id, state);
            tx.Commit();
            if (!ground.CommitPrepared([drop])) throw new InvalidOperationException("Player drop lost its reserved room UID.");
            return new(0, owner with { State = state }, notification);
        }
    }

    internal MonsterStackablePickupResult PickupPlayerItem(LocalCharacter role, NativePvfResources resources, WorldItem item)
    {
        if (NativeItemCatalog.For(resources.Archive).Get(item.ItemId).IsCreatureArtifact)
        {
            var pickup = PickupMonsterEquipment(role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive, item);
            return new(pickup.Loaded, pickup.Error, pickup.DestinationSlot, pickup.NotificationCategory);
        }
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            var catalog = NativeItemCatalog.For(resources.Archive);
            var definition = catalog.Get(item.ItemId);
            int slot;
            WorldState state;
            if (definition.InventoryCategory == 7)
            {
                if (!TryInsertCreatureSupply(owner.State, item, definition, out state, out slot)) return new(owner, 4, -1, 0);
            }
            else
            {
                if (!TryInsertPreparedItems(owner.State, [item], catalog, out var inserted)) return new(owner, 4, -1, 0);
                state = inserted.State;
                slot = inserted.Changed.Single().Slot;
            }
            ValidateWorldState(role, state);
            SaveWorldAndItems(db, tx, role.Id, state);
            tx.Commit();
            return new(owner with { State = state }, 0, checked((short)slot), definition.StackableType == "[creature]" ? (byte)7 : (byte)0);
        }
    }
}
