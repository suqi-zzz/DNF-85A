using Microsoft.Data.Sqlite;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    private static byte[] ReadNoticeFlags(SqliteCommand command, int accountId, int? characterId)
    {
        command.Parameters.AddWithValue("$account", accountId);
        if (characterId.HasValue) command.Parameters.AddWithValue("$character", characterId.Value);
        command.CommandText = characterId.HasValue
            ? """
              SELECT n.flags FROM characters c LEFT JOIN character_inform_notice n ON n.character_id=c.id
              WHERE c.id=$character AND c.account_id=$account AND c.slot>=0
              """
            : """
              SELECT n.inform_notice FROM accounts a LEFT JOIN login_common n ON n.m_id=a.id WHERE a.id=$account
              """;
        using var row = command.ExecuteReader();
        if (!row.Read()) throw new InvalidDataException("提示标志的账号或角色归属无效。");
        return row.GetValue(0) switch
        {
            DBNull => new byte[16],
            byte[] { Length: 16 } flags => flags,
            _ => throw new InvalidDataException("提示标志不是 16 字节。")
        };
    }

    internal byte[] NoticeList(int accountId, int? characterId = null)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        var flags = ReadNoticeFlags(command, accountId, characterId);
        var body = new List<byte> { 0 };
        for (int index = 0; index < flags.Length * 8; index++)
            if ((flags[index / 8] & (1 << (index % 8))) != 0) body.Add((byte)index);
        body[0] = (byte)(body.Count - 1);
        return body.ToArray();
    }

    internal void MarkNotice(int accountId, uint index, int? characterId = null)
    {
        if (index >= 128) throw new ArgumentOutOfRangeException(nameof(index));
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        var flags = ReadNoticeFlags(command, accountId, characterId);
        byte mask = (byte)(1 << (int)(index % 8));
        if ((flags[index / 8] & mask) == 0)
        {
            flags[index / 8] |= mask;
            command.CommandText = characterId.HasValue ? """
                INSERT INTO character_inform_notice(character_id,flags) VALUES($character,$flags)
                ON CONFLICT(character_id) DO UPDATE SET flags=excluded.flags
                """ : """
                INSERT INTO login_common(m_id,inform_notice) VALUES($account,$flags)
                ON CONFLICT(m_id) DO UPDATE SET inform_notice=excluded.inform_notice
                """;
            command.Parameters.AddWithValue("$flags", flags);
            if (command.ExecuteNonQuery() != 1) throw new IOException("提示标志写入失败。");
        }
        tx.Commit();
    }
}
