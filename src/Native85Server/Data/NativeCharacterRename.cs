using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record CharacterRenameRequest(byte Slot, byte[] Previous, byte[] Next, byte Reason)
{
    internal static CharacterRenameRequest Read(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new CharacterRenameRequest(reader.Byte(), reader.Dstr(29), reader.Dstr(29), reader.Byte());
        reader.EndWithCipherTail();
        return request;
    }
}

internal sealed partial class LocalStore
{
    internal (byte Error, WorldState? Updated) UseCharacterRenameCard(LocalCharacter role, int slot, NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$id", role.Id);
            cmd.CommandText = "SELECT 1 FROM charac_link_bonus WHERE charac_no=$id AND mercenary_area>=0";
            if (cmd.ExecuteScalar() != null) return (18, null);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            var items = owner.State.Items.ToList();
            var card = items.Find(item => item.Location == "main" && item.Slot == slot);
            if (card == null || card.UnlockAtUtc.HasValue) return (1, null);
            if (!card.Stackable || card.Count <= 0 || !NativeItemCatalog.For(resources.Archive).Get(card.ItemId).CharacterRenameCard)
                return (0, null); // Original action mismatch sends an error frame with reason zero.
            cmd.CommandText = "INSERT INTO character_pending_rename(character_id) VALUES($id) ON CONFLICT DO NOTHING";
            if (cmd.ExecuteNonQuery() != 1) return (19, null);
            if (card.Count == 1) items.Remove(card);
            else items[items.IndexOf(card)] = card with { Count = card.Count - 1 };
            var updated = owner.State with { Items = items.ToArray() };
            ValidateWorldState(role, updated);
            SaveWorldAndItems(db, tx, role.Id, updated);
            tx.Commit();
            return (0, updated);
        }
    }

    internal byte RenameCharacter(int account, int displayedId, CharacterRenameRequest request, NativeCharacterNames names)
    {
        if (request.Next.Length is < 4 or > 18) return 1;
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var roster = Characters(db, tx, account);
            if (request.Slot >= roster.Count) return 7;
            var role = roster[request.Slot];
            if (role.Id != displayedId || !role.Name.AsSpan().SequenceEqual(request.Previous)) return 7;
            bool eligible = request.Reason == 2 ? names.HasMergePrefix(role.Name)
                : role.RenamePending || role.NameRestricted || names.HasInvalidByte(role.Name);
            if (!eligible) return 7;
            if (!names.AllowsCreation(request.Next) || HasRestrictedWord(request.Next)) return 159;
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$name", request.Next);
            cmd.CommandText = "SELECT slot FROM characters WHERE name=$name";
            if (cmd.ExecuteScalar() is long slot) return slot < 0 ? (byte)24 : (byte)20;
            cmd.Parameters.AddWithValue("$id", role.Id);
            cmd.CommandText = "UPDATE characters SET name=$name WHERE id=$id";
            if (cmd.ExecuteNonQuery() != 1) return 2;
            cmd.CommandText = "DELETE FROM character_pending_rename WHERE character_id=$id";
            cmd.ExecuteNonQuery();
            tx.Commit();
            return 0;
        }
    }
}
