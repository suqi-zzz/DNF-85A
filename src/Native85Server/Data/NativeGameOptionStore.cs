using System.Buffers.Binary;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal byte[] LoadQuickChatOptions(int accountId)
    {
        if (accountId <= 0) throw new InvalidDataException("快捷聊天账号归属无效。");
        lock (_gate)
        {
            using var db = Open(); using var command = db.CreateCommand();
            command.CommandText = "SELECT option FROM account_quick_chat_options WHERE account_id=$account";
            command.Parameters.AddWithValue("$account", accountId);
            object? saved = command.ExecuteScalar();
            if (saved == null) return new byte[NativeGameOptionPackets.QuickChatBytes * 2];
            if (saved is not byte[] value || value.Length != NativeGameOptionPackets.QuickChatBytes * 2)
                throw new InvalidDataException("持久化快捷聊天类型或长度无效。");
            return value;
        }
    }

    internal bool SaveQuickChatOptions(int accountId, byte[] value)
    {
        if (accountId <= 0 || value.Length != NativeGameOptionPackets.QuickChatBytes * 2)
            throw new InvalidDataException("快捷聊天账号归属或长度无效。");
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT option FROM account_quick_chat_options WHERE account_id=$account";
            command.Parameters.AddWithValue("$account", accountId);
            if (command.ExecuteScalar() is byte[] old && old.AsSpan().SequenceEqual(value))
            { transaction.Commit(); return false; }
            command.Parameters.Clear();
            command.CommandText = "INSERT INTO account_quick_chat_options(account_id,option) VALUES($account,$option) "
                + "ON CONFLICT(account_id) DO UPDATE SET option=excluded.option";
            command.Parameters.AddWithValue("$account", accountId); command.Parameters.AddWithValue("$option", value);
            if (command.ExecuteNonQuery() != 1) throw new IOException("快捷聊天写入失败。");
            transaction.Commit();
            return true;
        }
    }

    internal byte[] SaveQuickChatSegments(int accountId, byte[] stagedOptions, byte dirtySegments)
    {
        if (accountId <= 0 || stagedOptions.Length != NativeGameOptionPackets.QuickChatBytes * 2
            || dirtySegments == 0 || (dirtySegments & ~3) != 0)
            throw new InvalidDataException("快捷聊天账号、长度或待保存分段掩码无效。");
        byte[] staged = stagedOptions.ToArray();
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT option FROM account_quick_chat_options WHERE account_id=$account";
            command.Parameters.AddWithValue("$account", accountId);
            object? saved = command.ExecuteScalar();
            byte[]? previous = saved is byte[] blob && blob.Length == staged.Length ? blob : null;
            if (saved != null && previous == null && dirtySegments != 3)
                throw new InvalidDataException("持久化快捷聊天类型或长度无效，无法合并单个分段。");
            byte[] merged = previous?.ToArray() ?? new byte[staged.Length];
            for (int segment = 0; segment < 2; segment++)
                if ((dirtySegments & (1 << segment)) != 0)
                    staged.AsSpan(segment * NativeGameOptionPackets.QuickChatBytes, NativeGameOptionPackets.QuickChatBytes)
                        .CopyTo(merged.AsSpan(segment * NativeGameOptionPackets.QuickChatBytes));
            if (previous == null || !previous.AsSpan().SequenceEqual(merged))
            {
                command.Parameters.Clear();
                command.CommandText = "INSERT INTO account_quick_chat_options(account_id,option) VALUES($account,$option) "
                    + "ON CONFLICT(account_id) DO UPDATE SET option=excluded.option";
                command.Parameters.AddWithValue("$account", accountId); command.Parameters.AddWithValue("$option", merged);
                if (command.ExecuteNonQuery() != 1) throw new IOException("快捷聊天分段写入失败。");
            }
            transaction.Commit(); return merged;
        }
    }

    internal short[] LoadGameEtcOptions(int accountId)
    {
        if (accountId <= 0) throw new InvalidDataException("游戏设置账号归属无效。");
        lock (_gate)
        {
            using var db = Open(); using var command = db.CreateCommand();
            command.CommandText = "SELECT option FROM account_game_etc_options WHERE account_id=$account";
            command.Parameters.AddWithValue("$account", accountId);
            object? saved = command.ExecuteScalar();
            if (saved == null) return NativeGameOptionPackets.Defaults();
            if (saved is not byte[] blob || blob.Length != NativeGameOptionPackets.PayloadBytes)
                throw new InvalidDataException("持久化账号游戏设置类型或长度无效。");
            var values = new short[NativeGameOptionPackets.Count];
            for (int index = 0; index < values.Length; index++)
                values[index] = BinaryPrimitives.ReadInt16LittleEndian(blob.AsSpan(index * 2));
            return values;
        }
    }

    internal bool SaveGameEtcOptions(int accountId, short[] values, int? selectedCharacter = null)
    {
        if (accountId <= 0 || values.Length != NativeGameOptionPackets.Count)
            throw new InvalidDataException("账号游戏设置归属或数量无效。");
        byte[] blob = new byte[NativeGameOptionPackets.PayloadBytes];
        for (int index = 0; index < values.Length; index++)
            BinaryPrimitives.WriteInt16LittleEndian(blob.AsSpan(index * 2), values[index]);
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            if (selectedCharacter is int characterId)
            {
                command.CommandText = """
                    INSERT INTO character_view_options(character_id,grow_avatar_visible)
                    SELECT id,$visible FROM characters WHERE id=$character AND account_id=$account AND slot>=0
                    ON CONFLICT(character_id) DO UPDATE SET grow_avatar_visible=excluded.grow_avatar_visible
                    """;
                command.Parameters.AddWithValue("$account", accountId);
                command.Parameters.AddWithValue("$character", characterId);
                command.Parameters.AddWithValue("$visible", NativeGameOptionPackets.GrowAvatarVisible(values));
                if (command.ExecuteNonQuery() != 1) throw new IOException("角色外观设置写入失败。");
                command.Parameters.Clear();
            }
            command.CommandText = "SELECT option FROM account_game_etc_options WHERE account_id=$account";
            command.Parameters.AddWithValue("$account", accountId);
            object? saved = command.ExecuteScalar();
            if (saved is byte[] previous && previous.AsSpan().SequenceEqual(blob)
                || saved == null && values.AsSpan().SequenceEqual(NativeGameOptionPackets.Defaults()))
            {
                transaction.Commit();
                return false;
            }
            command.CommandText = "INSERT INTO account_game_etc_options(account_id,option) VALUES($account,$option) "
                + "ON CONFLICT(account_id) DO UPDATE SET option=excluded.option";
            command.Parameters.AddWithValue("$option", blob);
            if (command.ExecuteNonQuery() != 1) throw new IOException("账号游戏设置写入失败。");
            transaction.Commit();
            return true;
        }
    }
}
