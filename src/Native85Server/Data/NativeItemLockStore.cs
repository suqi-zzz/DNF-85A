using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal const int UnlockWaitSeconds = 3 * 24 * 60 * 60; // item_lock::CItemLock, 0x854231A

    internal (LoadedCharacter Loaded, byte Error) ChangeItemLock(int account, int character, CharacterTemplate template,
        NativePvfArchive archive, byte space, ushort slot, CommandType action, long now)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var loaded = LoadCharacter(db, tx, account, character, template, archive);
            string? location = space switch { 0 => "main", 2 => "cargo", 3 => "equipment", 7 => "creature", _ => null };
            var item = loaded.State.Items.SingleOrDefault(i => i.Location == location && i.Slot == slot);
            if (item == null) return (loaded, 21);
            long? next;
            switch (action)
            {
                case CommandType.ENUM_CMDPACKET_REQUEST_ITEM_LOCK:
                    if (item.Stackable || item.UnlockAtUtc.HasValue) return (loaded, 19);
                    var def = NativeItemCatalog.For(archive).Get(item.ItemId);
                    if (def.EquipmentSlot == 12 && def.AttachType == "[trade delete]") return (loaded, 17);
                    if (loaded.State.Items.Count(i => i.UnlockAtUtc.HasValue) >= 100) return (loaded, 22);
                    next = 0;
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_ITEM_UNLOCK:
                    if (item.UnlockAtUtc != 0) return (loaded, 19);
                    next = checked(now + UnlockWaitSeconds);
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_ITEM_UNLOCK_CANCEL:
                    if (item.UnlockAtUtc is not > 0 || item.UnlockAtUtc <= now) return (loaded, 19);
                    next = 0;
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(action));
            }
            var state = loaded.State with { Items = loaded.State.Items.Select(i =>
                i == item ? i with { UnlockAtUtc = next } : i).ToArray() };
            SaveWorldAndItems(db, tx, character, state);
            tx.Commit();
            return (loaded with { State = state }, 0);
        }
    }

    internal (LoadedCharacter Loaded, WorldItem[] Released) ReleaseDueItemLocks(int account, LoadedCharacter snapshot,
        CharacterTemplate template, NativePvfArchive archive, long now)
    {
        bool Due(WorldItem i) => i.UnlockAtUtc is > 0 && i.UnlockAtUtc <= now;
        if (!snapshot.State.Items.Any(Due)) return (snapshot, []);
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var loaded = LoadCharacter(db, tx, account, snapshot.Character.Id, template, archive);
            var due = loaded.State.Items.Where(Due).ToArray();
            if (due.Length == 0) return (loaded, due);
            var state = loaded.State with { Items = loaded.State.Items.Select(i =>
                Due(i) ? i with { UnlockAtUtc = null } : i).ToArray() };
            SaveWorldAndItems(db, tx, loaded.Character.Id, state);
            tx.Commit();
            return (loaded with { State = state }, due);
        }
    }
}
