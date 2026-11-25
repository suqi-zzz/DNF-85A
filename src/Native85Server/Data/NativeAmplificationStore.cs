using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeAmplifyResult(LoadedCharacter Loaded, byte Error, int Remaining = 0, WorldItem? Target = null);

internal sealed partial class LocalStore
{
    internal NativeAmplifyResult ApplyAmplification(int account, int character, CharacterTemplate template,
        NativePvfResources resources, NativeAmplifyRequest request, Func<uint, uint>? draw = null)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var loaded = LoadCharacter(db, tx, account, character, template, resources.Archive);
            var state = loaded.State;
            var target = state.Items.SingleOrDefault(i => i.Location == "main" && i.Slot == request.TargetSlot);
            var material = state.Items.SingleOrDefault(i => i.Location == "main" && i.Slot == request.MaterialSlot);
            if (target?.UnlockAtUtc != null) return new(loaded, 213);
            if (target == null || material == null || target.Stackable || !material.Stackable || target.ItemId != request.TargetId
                || material.ItemId != request.MaterialId || target.Count != 1) return new(loaded, 17);
            var catalog = resources.Amplification;
            int count;
            WorldItem updated;
            if (request.InvestMode is byte mode)
            {
                var definitions = NativeItemCatalog.For(resources.Archive);
                var equipment = definitions.Get(target.ItemId);
                var ingredient = definitions.Get(material.ItemId);
                var rules = NativeEquipmentUpgradeRules.For(resources.Archive, amplified: true);
                if (!catalog.CanInvest(equipment, target, loaded.Character.Level, rules) ||
                    equipment.UsableWorldMask != ingredient.UsableWorldMask) return new(loaded, 8);
                if (!catalog.TryMaterial(mode, material.ItemId, out var recipe)) return new(loaded, 17);
                byte ability = recipe.Ability == 5 ? request.SelectedAbility : recipe.Ability;
                count = recipe.Count;
                if (ability is < 1 or > 4 || recipe.Ability != 5 && request.SelectedAbility != 0 || count > material.Count)
                    return new(loaded, 17);
                if (ability == target.DisplayAmplifyType) return new(loaded, 23);
                int level = target.Attributes & 31;
                if (mode == 0 && target.AmplifyType != 0) return new(loaded, 20);
                if (mode == 1 && target.AmplifyType == 0) return new(loaded, 21);
                if (mode < 2 && level != 0) return new(loaded, 18);
                if (mode == 2)
                {
                    if (level > 30 || level >= rules.Steps.Count) return new(loaded, 13);
                    if (equipment.ImpossibleAmplify) return new(loaded, 19);
                    if (!target.Identified) return new(loaded, 174);
                    if (target.Durability != equipment.Durability) return new(loaded, 7);
                    if (level >= rules.EffectiveMaximum(equipment.Rarity)) return new(loaded, 95);
                    if (rules.FailurePenalty(level, equipment.Rarity, rules.Steps[level]) == 3 &&
                        FreeUpgradeSlots(state) < rules.RequiredDestroyResultSlots(equipment.Rarity) + (target.AmplifyType != 0 ? 1 : 0))
                        return new(loaded, 203);
                    if (!equipment.AllowsUpgradeLevel(target.AmplifyType == 0 ? 1 : 2, loaded.Character.Level)) return new(loaded, 19);
                    var rates = ingredient.RandomAmplifyRates;
                    if (rates == null || rates.Any(pair => pair.Key is < 0 or > 31 || pair.Value is < 1 or > 100)
                        || rates.Sum(pair => (long)pair.Value) != 100) return new(loaded, 4);
                    uint roll = (draw ?? _nativeEquipmentUpgradeRandom.NextInclusive)(100);
                    level = rates.MaxBy(pair => pair.Value).Key;
                    foreach (var pair in rates)
                    {
                        if (roll < pair.Value) { level = pair.Key; break; }
                        roll -= (uint)pair.Value;
                    }
                }
                updated = target with { AmplifyType = ability, AmplifyValue = catalog.Value(ability, equipment.Rarity),
                    Attributes = (byte)((target.Attributes & 0xe0) | level) };
            }
            else
            {
                if (target.Identified || !catalog.TryPurifier(material.ItemId, out var purifier)) return new(loaded, 17);
                count = purifier.Count;
                if (count > material.Count) return new(loaded, 17);
                updated = target with { AmplifyType = purifier.Reveal ? (byte)(target.AmplifyType & 0x7f) : (byte)0,
                    AmplifyValue = purifier.Reveal ? target.AmplifyValue : (ushort)0 };
            }
            int remaining = material.Count - count;
            var items = state.Items.ToList();
            items[items.IndexOf(target)] = updated;
            if (remaining == 0) items.Remove(material);
            else items[items.IndexOf(material)] = material with { Count = remaining };
            state = state with { Items = items.ToArray() };
            ValidateWorldState(loaded.Character, state);
            SaveWorldAndItems(db, tx, character, state);
            tx.Commit();
            return new(loaded with { State = state }, 0, remaining, updated);
        }
    }

    private static int FreeUpgradeSlots(WorldState state)
    {
        var occupied = state.Items.Where(item => item.Location == "main").Select(item => item.Slot).ToHashSet();
        return NativeItemDefinition.StorageSlots(3, state.InventoryCapacity)
            .Concat(Enumerable.Range(3, 6)).Count(slot => !occupied.Contains(slot));
    }
}
