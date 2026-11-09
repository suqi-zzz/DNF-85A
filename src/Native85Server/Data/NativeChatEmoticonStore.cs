using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal byte[] LoadChatEmoticons(int accountId)
    {
        if (accountId <= 0) throw new InvalidDataException("表情配置账号归属无效。");
        lock (_gate)
        {
            using var db = Open(); using var command = db.CreateCommand();
            command.CommandText = "SELECT option FROM account_chat_emoticons WHERE account_id=$account";
            command.Parameters.AddWithValue("$account", accountId);
            byte[]? value = (byte[]?)command.ExecuteScalar();
            if (value == null) return new byte[NativeChatEmoticonPackets.ConfigurationBytes];
            NativeChatEmoticonPackets.ValidateConfiguration(value);
            return value;
        }
    }

    internal bool SaveChatEmoticons(int accountId, byte[] value)
    {
        if (accountId <= 0) throw new InvalidDataException("表情配置账号归属无效。");
        NativeChatEmoticonPackets.ValidateConfiguration(value);
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT option FROM account_chat_emoticons WHERE account_id=$account";
            command.Parameters.AddWithValue("$account", accountId);
            byte[]? old = (byte[]?)command.ExecuteScalar();
            if (old != null && old.AsSpan().SequenceEqual(value)) { transaction.Commit(); return false; }
            command.Parameters.Clear();
            command.CommandText = "INSERT INTO account_chat_emoticons(account_id,option) VALUES($account,$option) "
                + "ON CONFLICT(account_id) DO UPDATE SET option=excluded.option";
            command.Parameters.AddWithValue("$account", accountId); command.Parameters.AddWithValue("$option", value);
            command.ExecuteNonQuery(); transaction.Commit(); return true;
        }
    }
}
