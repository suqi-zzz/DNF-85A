using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal const int PersonalCargoSlots = 152; // CCargo::IsOperatorable

    private static InventoryMoveResult MovePersonalCargo(LoadedCharacter owner, NativeItemCatalog catalog, InventoryMoveRequest move)
    {
        InventoryMoveResult Reject(byte error) => new(owner, error, move.DestinationSlot);
        if (move.SourceSpace is not (0 or 2) || move.DestinationSpace is not (0 or 2)) return Reject(1);
        var state = owner.State;
        int capacity = Math.Min((int)state.CargoCapacity, PersonalCargoSlots);
        var items = state.Items.ToList();
        bool fromCargo = move.SourceSpace == 2;
        if (fromCargo && (move.SourceSlot < 0 || move.SourceSlot >= capacity)) return Reject(17);
        string sourceLocation = fromCargo ? "cargo" : "main";
        var source = items.SingleOrDefault(item => item.Location == sourceLocation && item.Slot == move.SourceSlot);
        int slot = move.DestinationSlot;
        if (fromCargo && move.DestinationSpace == 2)
        {
            if (slot < 0 || slot >= capacity) return Reject(17);
            var destination = items.SingleOrDefault(item => item.Location == "cargo" && item.Slot == slot);
            if (source == null && destination == null) return Reject(17);
            if (source != null) items[Array.IndexOf(state.Items, source)] = source with { Slot = slot };
            if (destination != null && move.SourceSlot != slot)
                items[Array.IndexOf(state.Items, destination)] = destination with { Slot = move.SourceSlot };
        }
        else
        {
            if (source == null) return Reject(fromCargo ? (byte)17 : (byte)23);
            var definition = catalog.Get(source.ItemId);
            if (!fromCargo && (definition.CannotStoreInCharacterCargo || source.ItemId is > 0x1963 and <= 0x1b57))
                return Reject(23);
            if (move.SourceCount <= 0 || source.Stackable != definition.Stackable) return Reject(17);
            int count = source.Stackable ? move.SourceCount : 1;
            if (count > source.Count) return Reject(17);
            string targetLocation = fromCargo ? "main" : "cargo";
            var targets = items.Where(item => item.Location == targetLocation).ToDictionary(item => item.Slot);
            if (fromCargo)
            {
                var quick = Enumerable.Range(3, 6);
                var page = definition.StorageSlots(state.InventoryCapacity).Where(index => index >= 9);
                // CInventory checks existing stacks in the quickbar first. Empty slots
                // use the item's page first except for consumables (category 2).
                slot = source.Stackable ? quick.Concat(page).FirstOrDefault(index =>
                    targets.TryGetValue(index, out var current) && current.ItemId == source.ItemId, -1) : -1;
                if (slot < 0)
                {
                    var order = definition.InventoryCategory == 2 ? quick.Concat(page) : page.Concat(quick);
                    slot = order.FirstOrDefault(index => !targets.ContainsKey(index), -1);
                }
            }
            else
            {
                int existing = source.Stackable ? targets.Values.Where(item => item.ItemId == source.ItemId)
                    .Select(item => item.Slot).DefaultIfEmpty(-1).Min() : -1;
                if (existing >= 0) slot = existing;
                else if (slot < 0 || !source.Stackable && (slot >= capacity || targets.ContainsKey(slot)))
                    slot = Enumerable.Range(0, capacity).FirstOrDefault(index => !targets.ContainsKey(index), -1);
            }
            byte full = fromCargo ? (byte)17 : (byte)4;
            if (slot < 0 || !fromCargo && slot >= capacity) return Reject(full);
            var target = targets.GetValueOrDefault(slot);
            if ((target != null && !target.CanStackWith(source)) || count > (long)definition.StackLimit - (target?.Count ?? 0))
                return Reject(full);
            if (target != null)
                items[items.IndexOf(target)] = target with { Count = target.Count + count, StackLimit = definition.StackLimit };
            else
                items.Add(source with { Location = targetLocation, Slot = slot, Count = count, StackLimit = definition.StackLimit });
            if (count == source.Count) items.Remove(source);
            else items[items.IndexOf(source)] = source with { Count = source.Count - count };
        }
        return new(owner with { State = state with { Items = items.ToArray() } }, 0, checked((short)slot));
    }
}
