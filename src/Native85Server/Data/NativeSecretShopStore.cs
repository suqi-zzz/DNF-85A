namespace Native85Server.Data;

using Native85Server.Protocol;

internal sealed partial class LocalStore
{
    internal (LoadedCharacter? Owner, byte[] Reply) BuySecretShop(LocalCharacter role, NativePvfResources resources,
        SecretShopOffer offer, int count, int stockLeft)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            var state = owner.State;
            long cost = (long)count * (offer.Rule == 0 ? offer.Price : offer.MaterialCount);
            if (count <= 0 || cost is < 0 or > int.MaxValue || stockLeft < 0) return (null, [0,95]);
            WorldItem? material = null;
            if (offer.Rule == 0)
            {
                if (cost > state.Money) return (null, [0,10]);
            }
            else
            {
                material = state.Items.Where(i => i.Location == "main" && i.ItemId == offer.Material && i.Stackable)
                    .MinBy(i => i.Slot);
                if (material == null || material.Count < cost) return (null, [0,10]);
                if (material.UnlockAtUtc.HasValue) return (null, [0,213]);
            }
            var catalog = NativeItemCatalog.For(resources.Archive);
            if (!TryInsertNativeItems(state, [(offer.Item,count)], catalog, out var inserted) || inserted.Changed.Count != 1)
                return (null,[0,4]);
            var updated = inserted.State;
            int left = 0;
            if (material == null) updated = updated with { Money = checked(state.Money - (int)cost) };
            else
            {
                var items = updated.Items.ToList();
                int at = items.FindIndex(i => i.Location == "main" && i.Slot == material.Slot);
                left = items[at].Count - (int)cost;
                if (left == 0) items.RemoveAt(at);
                else items[at] = items[at] with { Count = left };
                updated = updated with { Items = items.ToArray() };
            }
            var received = inserted.State.Items.Single(i => i.Location == "main" && i.Slot == inserted.Changed[0].Slot);
            using var w = new PacketWriter();
            w.Byte(1); w.I32(updated.Money); w.U16((ushort)received.Slot); w.I32(received.ItemId);
            w.I32(received.Stackable ? count : received.WireAddInfo); w.Byte(received.DisplayAmplifyType);
            w.U16(received.DisplayAmplifyValue); w.I32(material?.ItemId ?? -1); w.I32(left); w.I32(stockLeft);
            ValidateWorldState(role, updated);
            SaveWorldAndItems(db, tx, role.Id, updated);
            tx.Commit();
            return (owner with { State = updated }, w.ToArray());
        }
    }
}
