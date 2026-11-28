namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal (byte Error, LoadedCharacter Owner) SwitchEquipmentSet(LocalCharacter role, NativePvfResources resources,
        byte expectedChannelSet, byte expectedExpansionSet, byte requested)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            var state = owner.State;
            if (expectedChannelSet != state.ChannelEquipmentSet || expectedExpansionSet != 0 || requested != 0)
                return (1, owner);
            var items = state.Items.Select(item =>
            {
                if (item.Slot is < 11 or > 22 or 12) return item;
                return item.Location switch
                {
                    "equipment" => item with { Location = "reserve_equipment" },
                    "reserve_equipment" => item with { Location = "equipment" },
                    _ => item
                };
            }).ToArray();
            var updated = state with { Items = items, ChannelEquipmentSet = (byte)(1 - state.ChannelEquipmentSet) };
            ValidateWorldState(role, updated);
            SaveWorldAndItems(db, tx, role.Id, updated);
            tx.Commit();
            return (0, owner with { State = updated });
        }
    }

    internal (byte Result, LoadedCharacter Owner) UpdateEquipmentSetFlag(LocalCharacter role, NativePvfResources resources, byte flag)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            if (owner.Character.Level <= 44) return (0, owner);
            if (flag is not (0 or 2)) return (19, owner);
            byte result = flag == 2 || owner.State.EquipmentSetFlag == 2 ? (byte)2 : (byte)1;
            var updated = owner.State with { EquipmentSetFlag = result };
            SaveWorldDocument(db, tx, role.Id, updated);
            tx.Commit();
            return (result, owner with { State = updated });
        }
    }
}
