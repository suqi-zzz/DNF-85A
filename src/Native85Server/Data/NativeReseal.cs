using Native85Server.Protocol;

namespace Native85Server.Data;

internal readonly record struct ResealRequest(ushort TargetSlot, uint ItemId, ushort MaterialSlot)
{
    internal static ResealRequest Read(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new ResealRequest(reader.U16(), reader.U32(), reader.U16());
        reader.EndWithCipherTail();
        return request;
    }
}

internal sealed class NativeReseal
{
    private readonly int[] _grades, _rarity, _extra;
    internal NativeReseal(NativePvfArchive archive)
    {
        const string file = "etc/reseal.etc";
        var script = archive.Tokens(file);
        int[] Section(string tag)
        {
            int start = NativePvfSections.FindUnique(script,file,tag) + 1;
            var values = script.Skip(start).TakeWhile(t => t.Type != 5).Select(t => t.ScanInt(file)).ToArray();
            if (values.Length == 0 || tag != "[grade]" && values.Length != 6 || values.Any(v => v < 0))
                throw new InvalidDataException($"{file} {tag} 封装消耗表无效，实际 {values.Length} 项。");
            return values;
        }
        _grades = Section("[grade]");
        _rarity = Section("[rarity weight]");
        _extra = Section("[extended rarity weight]");
    }

    internal int Cost(NativeItemDefinition item, int count)
    {
        int index = Math.Min((item.Grade - 1) / 10, _grades.Length - 1);
        return checked(_grades[index] * _rarity[item.Rarity] + count * _extra[item.Rarity]);
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Owner, byte Error, int Remaining) Reseal(LocalCharacter role,
        NativePvfResources resources, ResealRequest request)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var items = owner.State.Items.ToList();
        var target = items.Find(i => i.Location == "main" && i.Slot == request.TargetSlot);
        if (target == null || target.ItemId != request.ItemId) return (owner,4,0);
        var material = items.Find(i => i.Location == "main" && i.Slot == request.MaterialSlot);
        if (material == null || !material.Stackable) return (owner,17,0);
        if (target.UnlockAtUtc.HasValue || material.UnlockAtUtc.HasValue) return (owner,213,0);
        var catalog = NativeItemCatalog.For(resources.Archive);
        var equipment = catalog.Get(target.ItemId);
        if (target.Stackable || equipment.InventoryCategory != 1 || equipment.EquipmentSlot is <11 or 12 or >22 ||
            equipment.AttachType != "[sealing]" || equipment.Grade is <1 or >99 || equipment.Rarity is <0 or >5)
            return (owner,19,0);
        var wax = catalog.Get(material.ItemId);
        const string ordinary = "stackable/cash/candle_goldwax.stk";
        bool singleUse = wax.Resource.Equals("stackable/cash/candle_goldwax_oneshot.stk",StringComparison.OrdinalIgnoreCase);
        if (!wax.Resource.Equals(ordinary,StringComparison.OrdinalIgnoreCase) && !wax.GoldenWax) return (owner,17,0);
        int seals = target.Attributes >> 5;
        if (!singleUse && seals == 7) return (owner,13,0);
        int cost = singleUse ? 1 : resources.Reseal.Cost(equipment,seals);
        if (material.Count < cost) return (owner,22,0);
        if (target.SealState != 0) return (owner,18,0);
        items[items.IndexOf(target)] = target with { SealState = 1,
            Attributes = singleUse ? target.Attributes : checked((byte)(target.Attributes + 32)) };
        int remaining = material.Count - cost;
        if (remaining == 0) items.Remove(material);
        else items[items.IndexOf(material)] = material with { Count = remaining };
        var state = owner.State with { Items = items.ToArray() };
        SaveWorldAndItems(db,tx,role.Id,state);
        tx.Commit();
        return (owner with { State = state },0,remaining);
    }
}
