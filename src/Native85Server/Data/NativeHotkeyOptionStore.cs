using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal bool SaveHotkeyOption(int accountId, byte keyType, byte[] text)
    {
        if (accountId <= 0 || keyType > 1 || text.Length > NativeHotkeyOptionPackets.Capacity
            || text.Length != 0 && !NativeHotkeyOptionPackets.IsValidText(text))
            throw new InvalidDataException("原生热键选项或账号归属无效。");
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            using var read = db.CreateCommand(); read.Transaction = transaction;
            read.CommandText = "SELECT option FROM account_hotkey_options WHERE account_id=$account AND key_type=$type";
            read.Parameters.AddWithValue("$account", accountId); read.Parameters.AddWithValue("$type", keyType);
            if (read.ExecuteScalar() is byte[] existing && existing.AsSpan().SequenceEqual(text))
            { transaction.Commit(); return false; }
            using var save = db.CreateCommand(); save.Transaction = transaction;
            save.CommandText = "INSERT INTO account_hotkey_options(account_id,key_type,option) VALUES($account,$type,$option) "
                + "ON CONFLICT(account_id,key_type) DO UPDATE SET option=excluded.option";
            save.Parameters.AddWithValue("$account", accountId); save.Parameters.AddWithValue("$type", keyType);
            save.Parameters.AddWithValue("$option", text);
            if (save.ExecuteNonQuery() != 1) throw new IOException("热键选项写入失败。");
            transaction.Commit();
            return true;
        }
    }

    internal byte[] LoadHotkeyOption(int accountId, byte keyType)
    {
        if (accountId <= 0 || keyType > 1) throw new InvalidDataException("热键选项归属无效。");
        lock (_gate)
        {
            using var db = Open(); using var command = db.CreateCommand();
            command.CommandText = "SELECT option FROM account_hotkey_options WHERE account_id=$account AND key_type=$type";
            command.Parameters.AddWithValue("$account", accountId); command.Parameters.AddWithValue("$type", keyType);
            object? saved = command.ExecuteScalar();
            if (saved == null) return [];
            if (saved is not byte[] text || text.Length > NativeHotkeyOptionPackets.Capacity
                || text.Length != 0 && !NativeHotkeyOptionPackets.IsValidText(text))
                throw new InvalidDataException("持久化热键选项损坏；拒绝发送客户端。");
            return text;
        }
    }
}
