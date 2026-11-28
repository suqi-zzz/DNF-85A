using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeDisassembly(LoadedCharacter Loaded, byte Error, IReadOnlyList<ItemGrant> Output);

internal sealed partial class LocalStore
{
    internal NativeDisassembly Disassemble(int account, int character, CharacterTemplate template,
        NativePvfResources resources, NativeDisassemblyRequest request, bool pvp)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var loaded = LoadCharacter(db, tx, account, character, template, resources.Archive);
        NativeDisassembly Reject(byte error) => new(loaded, error, []);
        var state = loaded.State;
        var location = request.Space switch { 0 => "main", 3 => "equipment", _ => null };
        var source = state.Items.FirstOrDefault(row => row.Location == location && row.Slot == request.Slot);
        if (source?.UnlockAtUtc != null) return Reject(213);
        if (source == null || source.Stackable || source.Count != 1) return Reject(17);
        var catalog = NativeItemCatalog.For(resources.Archive);
        var equipment = catalog.Get(source.ItemId);
        if (equipment.InventoryCategory != 1) return Reject(17);
        bool portable = request.MaterialSlot != ushort.MaxValue;
        if (portable && pvp) return Reject(96);
        if (!source.Identified) return Reject(174);
        if (equipment.ImpossibleDisjoint) return Reject(19);
        if (equipment.AttachType == "[trade delete]") return Reject(17);
        var items = state.Items.ToList();
        if (portable)
        {
            var tool = items.Find(item => item.Location == "main" && item.Slot == request.MaterialSlot);
            if (tool == null || tool.Count < 1) return Reject(22);
            if (!tool.Stackable) return Reject(21);
            int maximum = resources.ExpertJobs.PortableDisjointLevel(catalog.Get(tool.ItemId).PortableDisjointIndex);
            if (maximum < 0) return Reject(1);
            if ((equipment.MinimumLevel == 0 ? equipment.Grade : equipment.MinimumLevel) > maximum) return Reject(13);
            if (tool.Count == 1) items.Remove(tool);
            else items[items.IndexOf(tool)] = tool with { Count = tool.Count - 1 };
        }
        var rules = resources.EquipmentUpgrade;
        if (!HasDisassemblySpace(state, catalog, rules, equipment.Rarity)) return Reject(4);
        var rewards = rules.DisassembleEquipment(resources.Archive, equipment, equipment.Grade, NativeLibcRandom.Shared.GetRandInt);
        items.Remove(source);
        if (!TryInsertPreparedItems(state with { Items = items.ToArray() }, rewards, catalog, out var inserted))
            return Reject(4);
        ValidateWorldState(loaded.Character, inserted.State);
        SaveWorldAndItems(db, tx, character, inserted.State); tx.Commit();
        return new(loaded with { State = inserted.State }, 0, inserted.Changed);
    }

    private static bool HasDisassemblySpace(WorldState state, NativeItemCatalog catalog,
        NativeEquipmentUpgradeRules rules, int rarity)
    {
        var main = state.Items.Where(i => i.Location == "main").ToDictionary(i => i.Slot);
        var needed = new Dictionary<int, int>();
        var predictions = rules.AdditionalResultItems[rarity].Prepend(rules.MainCubeByElement[4]);
        foreach (int id in predictions.Where(id => id > 0))
        {
            var definition = catalog.Get(id);
            if (definition.Stackable && main.Values.Any(i => i.ItemId == id && (i.Slot is >= 3 and <= 8 ||
                definition.StorageSlots(state.InventoryCapacity).Contains(i.Slot)))) continue;
            needed[definition.InventoryCategory] = needed.GetValueOrDefault(definition.InventoryCategory) + 1;
        }
        int overflow = needed.Sum(pair => Math.Max(0, pair.Value - NativeItemDefinition.StorageSlots(pair.Key,
            state.InventoryCapacity).Count(slot => slot >= 9 && !main.ContainsKey(slot))));
        return overflow <= Enumerable.Range(3, 6).Count(slot => !main.ContainsKey(slot));
    }
}
