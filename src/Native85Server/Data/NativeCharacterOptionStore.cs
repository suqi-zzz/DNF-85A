using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal byte[] LoadCharacterOption(int accountId, int characterId)
    {
        lock (_gate)
        {
            using var db = Open(); using var command = db.CreateCommand();
            command.CommandText = "SELECT o.option FROM characters c LEFT JOIN character_options o ON o.character_id=c.id "
                + "WHERE c.id=$character AND c.account_id=$account AND c.slot>=0";
            command.Parameters.AddWithValue("$account", accountId);
            command.Parameters.AddWithValue("$character", characterId);
            using var result = command.ExecuteReader();
            if (!result.Read()) throw new InvalidDataException("角色选项归属不存在或角色已删除。");
            if (result.IsDBNull(0)) return NativeCharacterOptionPackets.Defaults();
            if (result.GetValue(0) is not byte[] { Length: NativeCharacterOptionPackets.Capacity } value)
                throw new InvalidDataException("持久化角色选项的 SQLite 类型或长度无效。");
            return value;
        }
    }

    internal bool SaveCharacterOption(int accountId, int characterId, byte[] value)
    {
        if (accountId <= 0 || characterId <= 0 || value.Length != NativeCharacterOptionPackets.Capacity)
            throw new InvalidDataException("角色选项归属或长度无效。");
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT o.option FROM characters c LEFT JOIN character_options o ON o.character_id=c.id "
                + "WHERE c.id=$character AND c.account_id=$account AND c.slot>=0";
            command.Parameters.AddWithValue("$account", accountId);
            command.Parameters.AddWithValue("$character", characterId);
            object previous;
            using (var result = command.ExecuteReader())
            {
                if (!result.Read()) throw new InvalidDataException("角色选项归属不存在或角色已删除。");
                previous = result.GetValue(0);
            }
            if (previous is byte[] saved && saved.AsSpan().SequenceEqual(value))
            { transaction.Commit(); return false; }
            command.Parameters.Clear();
            command.CommandText = "INSERT INTO character_options(character_id,option) VALUES($character,$option) "
                + "ON CONFLICT(character_id) DO UPDATE SET option=excluded.option";
            command.Parameters.AddWithValue("$character", characterId);
            command.Parameters.AddWithValue("$option", value);
            if (command.ExecuteNonQuery() != 1) throw new IOException("角色选项写入失败。");
            transaction.Commit();
            return true;
        }
    }
}
