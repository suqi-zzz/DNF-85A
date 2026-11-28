using Native85Server.Protocol;

namespace Native85Server.Data;

internal readonly record struct BeadRequest(ushort BeadSlot, ushort TargetSlot)
{
    internal static BeadRequest Read(byte[] bytes)
    {
        var reader = new PacketReader(bytes);
        _ = reader.Byte();
        ushort bead = reader.U16();
        _ = reader.Byte();
        ushort target = reader.U16();
        reader.EndWithCipherTail();
        return new(bead, target);
    }
}

internal sealed partial class LocalStore
{
    internal (byte Error, LoadedCharacter? Owner) EnchantWithBead(LocalCharacter role,
        NativePvfResources resources, BeadRequest request)
    {
        lock (_gate)
        {
            using var db = Open();
            using var transaction = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, transaction, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            var items = owner.State.Items.ToList();
            var bead = items.Find(item => item.Location == "main" && item.Slot == request.BeadSlot);
            var target = items.Find(item => item.Location == "main" && item.Slot == request.TargetSlot);
            if (bead is not { Stackable: true, Count: > 0 } || target is not { Stackable: false }) return (17, null);
            var catalog = NativeItemCatalog.For(resources.Archive);
            var source = catalog.Get(bead.ItemId);
            if (source.BeadTargets.Count != 0 && !source.BeadTargets.Contains(target.ItemId)) return (19, null);
            var equipment = catalog.Get(target.ItemId);
            if (source.MonsterCard <= 0 || !catalog.Contains(source.MonsterCard) ||
                equipment.UsableWorldMask != source.UsableWorldMask || resources.RentalEquipment.Contains(target.ItemId))
                return (17, null);
            var card = catalog.Get(source.MonsterCard);
            if (!card.CardEquipmentTypes.Contains(equipment.EquipmentType)) return (23, null);
            items[items.IndexOf(target)] = target with { Enchantment = card.Id };
            if (bead.Count == 1) items.Remove(bead);
            else items[items.IndexOf(bead)] = bead with { Count = bead.Count - 1 };
            var updated = owner.State with { Items = items.ToArray() };
            ValidateWorldState(role, updated);
            SaveWorldAndItems(db, transaction, role.Id, updated);
            transaction.Commit();
            return (0, owner with { State = updated });
        }
    }
}
