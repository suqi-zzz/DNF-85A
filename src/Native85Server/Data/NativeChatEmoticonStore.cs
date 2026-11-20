using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal byte[] LoadChatEmoticons(int accountId)
    {
        if (accountId <= 0) throw new InvalidDataException("表情配置账号归属无效。");
        lock (_gate)
        {
            using var db = Open();
            return ReadChatEmoticons(db, null, accountId);
        }
    }

    internal byte[] UpdateChatEmoticons(int accountId, NativeChatEmoticonCatalog catalog,
        IReadOnlyList<NativeChatEmoticonChange>? changes = null)
    {
        if (accountId <= 0) throw new InvalidDataException("表情配置账号归属无效。");
        lock (_gate)
        {
            using var db = Open();
            using var transaction = db.BeginTransaction();
            byte[] saved = ReadChatEmoticons(db, transaction, accountId);
            byte[] requested = changes == null ? saved : NativeChatEmoticonPackets.ApplyChange(saved, changes);
            byte[] updated = catalog.Recalculate(requested).Configuration;
            if (!saved.AsSpan().SequenceEqual(updated))
            {
                using var command = db.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "INSERT INTO account_chat_emoticons(account_id,option) VALUES($account,$option) "
                    + "ON CONFLICT(account_id) DO UPDATE SET option=excluded.option";
                command.Parameters.AddWithValue("$account", accountId);
                command.Parameters.AddWithValue("$option", updated);
                if (command.ExecuteNonQuery() != 1) throw new IOException("表情配置写入失败。");
            }
            transaction.Commit();
            return updated;
        }
    }

    private static byte[] ReadChatEmoticons(SqliteConnection db, SqliteTransaction? transaction, int accountId)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT option FROM account_chat_emoticons WHERE account_id=$account";
        command.Parameters.AddWithValue("$account", accountId);
        object? saved = command.ExecuteScalar();
        if (saved == null) return new byte[NativeChatEmoticonPackets.ConfigurationBytes];
        if (saved is not byte[] value) throw new InvalidDataException("持久化表情配置不是 SQLite BLOB。");
        NativeChatEmoticonPackets.ValidateConfiguration(value);
        return value;
    }
}
