using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text.Json;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeMailRecipient(LocalCharacter Character, byte Sex);
internal sealed record NativeMailIssue(int PostalId, int ReceiverId, string Code, string Message);
internal sealed record NativeMailRow(int Id, int ReceiverId, int SenderId, byte[] SenderName, byte[] Text,
    int Money, WorldItem? Item, int CreatedUtc, long ExpiresUtc, bool Claimed, ushort LetterState)
{
    internal NativeMailIssue? AttachmentIssue { get; init; }
    internal NativeMailIssue? DisplayIssue { get; init; }
    internal int LetterId { get; init; } = Id;
}
internal sealed record NativeMailPage(IReadOnlyList<NativeMailRow> Rows, int Pending, bool Incremental)
{
    internal IReadOnlyList<NativeMailRow> SavedLetters { get; init; } = [];
    internal IReadOnlyList<NativeMailIssue> Issues { get; init; } = [];
}
internal sealed class NativeMailCursor
{
    internal int LastId { get; set; }
}
internal sealed record NativeMailSendResult(LoadedCharacter Loaded, byte Error, NativeMailRecipient? Receiver = null,
    int PostalId = 0, bool Replayed = false)
{
    internal NativeMailIssue? AttachmentIssue { get; init; }
}
internal sealed record NativeMailClaimResult(LoadedCharacter Loaded, byte Error, IReadOnlyList<int> Slots)
{
    internal NativeMailIssue? AttachmentIssue { get; init; }
    internal int? CreatureSlot { get; init; }
    internal int? AvatarSlot { get; init; }
    internal uint? AvatarCoins { get; init; }
    internal bool SkillStyleActivated { get; init; }
    internal IReadOnlyList<NativePremiumTime> ActivatedContracts {get;init;}=[];
}
internal sealed record NativeMultiMailResult(LoadedCharacter Loaded, byte Error, NativeMailRecipient? Receiver,
    IReadOnlyList<(byte Space, short Slot)> ChangedSlots);

internal sealed partial class LocalStore
{
    private static void CreateMailSchema(SqliteConnection db, SqliteTransaction migration)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = migration;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS native_mail(id INTEGER PRIMARY KEY AUTOINCREMENT,
              receiver_id INTEGER NOT NULL REFERENCES characters(id), sender_id INTEGER NOT NULL,
              sender_name BLOB NOT NULL, text BLOB NOT NULL, money INTEGER NOT NULL CHECK(money>=0),
              item TEXT, created_utc INTEGER NOT NULL, expires_utc INTEGER NOT NULL,
              claimed INTEGER NOT NULL DEFAULT 0 CHECK(claimed IN (0,1)),
              letter_state INTEGER NOT NULL DEFAULT 1 CHECK(letter_state IN (0,1,2,3)));
            CREATE TABLE IF NOT EXISTS native_mail_package_letters(
              postal_id INTEGER PRIMARY KEY REFERENCES native_mail(id), letter_id INTEGER NOT NULL REFERENCES native_mail(id));
            CREATE TABLE IF NOT EXISTS charac_black_list(m_id INTEGER NOT NULL REFERENCES accounts(id),
              charac_no INTEGER NOT NULL REFERENCES characters(id), PRIMARY KEY(m_id,charac_no)) STRICT;
            CREATE TABLE IF NOT EXISTS charac_black_info(charac_no INTEGER PRIMARY KEY REFERENCES characters(id),
              black_point INTEGER NOT NULL DEFAULT 0,offset_point INTEGER NOT NULL DEFAULT 0,
              problem_child_time INTEGER NOT NULL DEFAULT 0) STRICT;
            CREATE TABLE IF NOT EXISTS native_multi_mail_receipts(
              sender_id INTEGER NOT NULL REFERENCES characters(id), reference TEXT NOT NULL, request_hash TEXT NOT NULL,
              letter_id INTEGER NOT NULL REFERENCES native_mail(id), error INTEGER NOT NULL, PRIMARY KEY(sender_id,reference));
            CREATE INDEX IF NOT EXISTS native_mail_receiver ON native_mail(receiver_id,id);
            CREATE TABLE IF NOT EXISTS native_mail_send_receipts(sender_id INTEGER NOT NULL REFERENCES characters(id),
              reference TEXT NOT NULL, request_hash TEXT NOT NULL, postal_id INTEGER NOT NULL REFERENCES native_mail(id),
              PRIMARY KEY(sender_id,reference));
            """; cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT count(*) FROM pragma_table_info('charac_black_list') WHERE name='occ_time'";
        if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
        {
            cmd.CommandText = """
                ALTER TABLE charac_black_list ADD COLUMN occ_time INTEGER NOT NULL DEFAULT 0 CHECK(occ_time>=0);
                DELETE FROM charac_black_list WHERE charac_no IN (SELECT id FROM characters WHERE slot<0);
                INSERT OR IGNORE INTO charac_black_info(charac_no,black_point)
                    SELECT charac_no,count(*) FROM charac_black_list GROUP BY charac_no;
                """;
            cmd.ExecuteNonQuery();
        }
    }
    internal NativeMailRecipient? FindMailRecipient(byte[] name)
    {
        using var db = Open(); return FindMailRecipient(db, null, name);
    }
    private static NativeMailRecipient? FindMailRecipient(SqliteConnection db, SqliteTransaction? tx, byte[] name, bool includeDeleted = false)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT c.id,c.account_id,c.slot,c.name,c.job,c.grow_type,c.level,a.sex FROM characters c JOIN accounts a ON a.id=c.account_id WHERE c.name=$name";
        if (!includeDeleted) cmd.CommandText += " AND c.slot>=0";
        cmd.Parameters.AddWithValue("$name", name); using var r = cmd.ExecuteReader();
        return r.Read() ? new(new(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), (byte[])r[3], r.GetByte(4), r.GetByte(5), r.GetByte(6)), r.GetByte(7)) : null;
    }
    private static byte CheckMailRecipient(SqliteConnection db, SqliteTransaction tx, int sender, byte[] name,
        out NativeMailRecipient? receiver, int? giftAccount = null)
    {
        receiver = FindMailRecipient(db, tx, name, includeDeleted: true);
        if (receiver == null) return 3;
        if (receiver.Character.Id == sender) return 7;
        if (receiver.Character.Slot < 0) return 24;
        using var check = db.CreateCommand();
        check.Transaction = tx;
        check.CommandText = """
            SELECT CASE WHEN $ownGift=0 AND EXISTS(SELECT 1 FROM gm_manifest WHERE m_id=$receiver) THEN 90
                WHEN EXISTS(SELECT 1 FROM charac_black_list WHERE m_id=$receiver AND charac_no=$sender) THEN 77
                ELSE 0 END
            """;
        check.Parameters.AddWithValue("$receiver", receiver.Character.AccountId);
        check.Parameters.AddWithValue("$ownGift", giftAccount == receiver.Character.AccountId);
        check.Parameters.AddWithValue("$sender", sender);
        return Convert.ToByte(check.ExecuteScalar());
    }
    private const string ValidMailExpiry = "typeof(expires_utc)='integer' AND expires_utc>=0";
    private const string UnexpiredMail = $"({ValidMailExpiry}) AND (expires_utc=0 OR expires_utc>$now)";
    private const string ValidMailClaimStatus = "typeof(claimed)='integer' AND claimed IN (0,1)";
    private const string HasMailAttachment = "(item IS NOT NULL OR money>0)";
    private const string UnclaimedMailAttachment = $"({ValidMailClaimStatus}) AND claimed=0 AND {HasMailAttachment}";
    private const string AvailableMailAttachment = $"{UnclaimedMailAttachment} AND {UnexpiredMail}";
    private const string SavedMailLetter = "typeof(letter_state)='integer' AND letter_state=3";
    private const string VisibleMail = $"""
        (letter_state=3 OR (letter_state<>0 AND (({UnexpiredMail}) OR NOT ({ValidMailExpiry}))) OR ({AvailableMailAttachment}))
        """;
    private const string VisibleMailDelivery = $"({VisibleMail}) AND (NOT ({SavedMailLetter}) OR ({AvailableMailAttachment}))";
    private const string MailLetterId = "COALESCE((SELECT letter_id FROM native_mail_package_letters WHERE postal_id=native_mail.id), native_mail.id)";
    private const string InspectableMailAttachment = $"""
        {HasMailAttachment} AND (NOT ({ValidMailClaimStatus})
          OR (claimed=0 AND (({UnexpiredMail}) OR NOT ({ValidMailExpiry}))))
        """;
    private const string MailProjection = $"""
        id,receiver_id,sender_id,
        CASE WHEN typeof(sender_name)='blob' AND length(sender_name)<=29 THEN sender_name END,
        CASE WHEN typeof(text)='blob' AND length(text)<=511 THEN text END,money,
        CASE WHEN {AvailableMailAttachment} THEN item END,created_utc,expires_utc,claimed,letter_state,
        {MailLetterId}
        """;

    private static NativeMailRow ReadMailRow(SqliteDataReader row)
    {
        int postalId = row.GetInt32(0), receiverId = row.GetInt32(1), money = 0;
        WorldItem? item = null;
        NativeMailIssue? issue = null;
        object claimStatus = row.GetValue(9);
        if (claimStatus is not (long and (0 or 1)))
            issue = new(postalId, receiverId, "attachment-claimed", "邮件领取状态无效。");
        long expiry = -1;
        if (row.GetValue(8) is long savedExpiry and >= 0)
            expiry = savedExpiry;
        else
            issue ??= new(postalId, receiverId, "attachment-expiry", "邮件到期时间无效。");
        // SQLite integer affinity can retain REAL or TEXT in older rows.
        // A typed conversion would silently round or coerce those values.
        if (issue == null)
        {
            if (row.GetValue(5) is long amount and >= 0 and <= int.MaxValue)
                money = (int)amount;
            else
                issue = new(postalId, receiverId, "attachment-money", "附件金额无效或超出保存范围。");
        }
        if (issue == null && !row.IsDBNull(6))
        {
            try
            {
                item = JsonSerializer.Deserialize<WorldItem>(row.GetString(6));
                if (item == null || item.ItemId <= 0 || item.Count <= 0 || item.StackLimit <= 0
                    || (item.Location == "cashshop" ? item.Count > ushort.MaxValue || item.Slot != 0 : item.Count > item.StackLimit)
                    || !item.Stackable && item.Count != 1 || item.Durability is < 0 or > ushort.MaxValue
                    || item.Slot < 0 || item.Location is not ("mail" or "main" or "equipment" or "creature" or "cashshop" or "avatar")
                    || (item.Avatar != null) != (item.Location == "avatar")
                    || item.Location == "avatar" && (item.Stackable || item.AdditionalInfo <= 0 || item.Avatar?.Sockets is not { Length: 30 })
                    || item.Location == "creature" && (!item.Stackable || item.Identity != null)
                    || item.Identity is { Sequence: > 0xEA5F })
                    throw new InvalidDataException("附件物品字段不完整或无效。");
            }
            catch (Exception error) when (error is JsonException or InvalidDataException)
            {
                // Keep the original row untouched for diagnosis and recovery.
                // A malformed item blocks the complete package, including its
                // money; otherwise a null replacement would become gold-only.
                issue = new(postalId, receiverId, error is JsonException ? "attachment-json" : "attachment-data", error.Message);
                item = null; money = 0;
            }
        }
        bool validSender = row.GetValue(2) is long and >= 0 and <= int.MaxValue;
        byte[]? senderName = row.GetValue(3) as byte[];
        byte[]? text = row.GetValue(4) as byte[];
        bool validCreated = row.GetValue(7) is long and >= 0 and <= int.MaxValue;
        bool validLetterState = row.GetValue(10) is long and >= 0 and <= 3;
        NativeMailIssue? displayIssue = validSender && senderName != null && text != null && validCreated && validLetterState
            ? null : new(postalId, receiverId, "mail-display", "邮件显示字段无效或超出保存范围。");
        return new(postalId, receiverId, validSender ? row.GetInt32(2) : 0, senderName ?? [], text ?? [], money,
            item, validCreated ? row.GetInt32(7) : 0, expiry, claimStatus is long and 1, validLetterState ? (ushort)row.GetInt32(10) : (ushort)0)
            { AttachmentIssue = issue, DisplayIssue = displayIssue, LetterId = row.GetInt32(11) };
    }

    private static void CheckMailOwner(SqliteConnection db, SqliteTransaction tx, int accountId, int characterId)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT 1 FROM characters WHERE id=$id AND account_id=$account AND slot>=0";
        cmd.Parameters.AddWithValue("$id", characterId);
        cmd.Parameters.AddWithValue("$account", accountId);
        if (cmd.ExecuteScalar() == null) throw new InvalidDataException("邮件收件人归属不符。");
    }

    internal NativeMailPage MailPage(int accountId, int characterId, long now, NativeMailCursor cursor, bool incremental)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: true);
            CheckMailOwner(db, tx, accountId, characterId);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            int after = incremental ? cursor.LastId : 0;
            cmd.CommandText = $"""
                WITH page_letters(letter_id) AS (
                    SELECT DISTINCT {MailLetterId} FROM native_mail
                    WHERE receiver_id=$id AND {MailLetterId}>$after AND {VisibleMailDelivery} ORDER BY 1 LIMIT 20
                )
                SELECT {MailProjection} FROM native_mail WHERE receiver_id=$id AND {VisibleMailDelivery}
                AND {MailLetterId} IN (SELECT letter_id FROM page_letters) ORDER BY id
                """;
            cmd.Parameters.AddWithValue("$id", characterId);
            cmd.Parameters.AddWithValue("$after", after);
            cmd.Parameters.AddWithValue("$now", now);
            var page = ReadMailPageRows(cmd);
            cmd.CommandText = $"SELECT {MailProjection} FROM native_mail WHERE receiver_id=$id AND {SavedMailLetter} ORDER BY id LIMIT 10";
            cmd.Parameters.RemoveAt("$after");
            var saved = ReadMailPageRows(cmd);
            var issues = new List<NativeMailIssue>();
            foreach (var mail in page.Concat(saved).DistinctBy(mail => mail.Id))
            {
                if (mail.AttachmentIssue != null) issues.Add(mail.AttachmentIssue);
                if (mail.DisplayIssue != null) issues.Add(mail.DisplayIssue);
            }
            int lastId = page.Count == 0 ? after : page.Max(row => row.LetterId);
            int pending = CountPendingMail(db, tx, characterId, now, lastId);
            tx.Commit();
            cursor.LastId = lastId;
            return new(page, pending, incremental) { SavedLetters = saved, Issues = issues };
        }
    }

    private static int[] RetireExpiredItemMail(SqliteConnection db,SqliteTransaction tx,int character,
        IReadOnlySet<int> loadedPackages,NativePvfArchive archive,long now)
    {
        if(loadedPackages.Count==0) return [];
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText=$"SELECT {MailProjection} FROM native_mail WHERE receiver_id=$id AND id IN (SELECT value FROM json_each($packages)) AND {AvailableMailAttachment} ORDER BY id";
        cmd.Parameters.AddWithValue("$id",character);cmd.Parameters.AddWithValue("$now",now);
        cmd.Parameters.AddWithValue("$packages",JsonSerializer.Serialize(loadedPackages));
        var catalog=NativeItemCatalog.For(archive);
        var resetItems=NativeDailyItemRules.For(archive).ResetItems(now);
        var expired=ReadMailPageRows(cmd).Where(r=>r.Item is { } item && (resetItems.Contains(item.ItemId) ||
            IsExpiredDailyItem(item,catalog,now))).Select(r=>r.Id).ToArray();
        // ReqDBRemoveMail(...,false) retires the package just as extraction does; its letter remains accessible.
        if(expired.Length!=0)
        {
            cmd.CommandText="UPDATE native_mail SET claimed=1 WHERE receiver_id=$id AND claimed=0 AND id IN (SELECT value FROM json_each($packages))";
            cmd.Parameters.RemoveAt("$now");cmd.Parameters["$packages"].Value=JsonSerializer.Serialize(expired);
            int changed=cmd.ExecuteNonQuery();
            if(changed!=expired.Length) throw new InvalidDataException($"过期附件清理数量应为 {expired.Length}，实际为 {changed}。");
        }
        return expired;
    }

    private static List<NativeMailRow> ReadMailPageRows(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var rows = new List<NativeMailRow>();
        while (reader.Read()) rows.Add(ReadMailRow(reader));
        return rows;
    }

    internal static bool MailAttachmentAvailable(NativeMailRow row, long now) =>
        row.AttachmentIssue == null && !row.Claimed && (row.Item != null || row.Money != 0)
        && (row.ExpiresUtc == 0 || row.ExpiresUtc > now);

    internal int MailPending(int accountId, int characterId, long now, NativeMailCursor? cursor = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        CheckMailOwner(db, tx, accountId, characterId);
        int count = CountPendingMail(db, tx, characterId, now, cursor?.LastId ?? 0);
        tx.Commit();
        return count;
    }

    private static int CountPendingMail(SqliteConnection db, SqliteTransaction tx, int characterId, long now, int after)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT COUNT(DISTINCT {MailLetterId}) FROM native_mail WHERE receiver_id=$id AND {MailLetterId}>$after AND {VisibleMailDelivery}";
        cmd.Parameters.AddWithValue("$id", characterId);
        cmd.Parameters.AddWithValue("$after", after);
        cmd.Parameters.AddWithValue("$now", now);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
    internal NativeMailSendResult SendMail(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeMailSendRequest request, DateTimeOffset now, string? reference = null)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var loaded = LoadCharacter(db, tx, accountId, characterId, template, archive);
            NativeMailSendResult Reject(byte error) => new(loaded, error);
            string? fingerprint = null;
            if (reference != null)
            {
                if (string.IsNullOrWhiteSpace(reference) || reference.Length > 160) return Reject(19);
                fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
                using var receipt = db.CreateCommand(); receipt.Transaction = tx;
                receipt.CommandText = """
                    SELECT receipt.request_hash,receipt.postal_id,mail.sender_id
                    FROM native_mail_send_receipts receipt
                    LEFT JOIN native_mail mail ON mail.id=receipt.postal_id
                    WHERE receipt.sender_id=$sender AND receipt.reference=$ref
                    """;
                receipt.Parameters.AddWithValue("$sender", characterId); receipt.Parameters.AddWithValue("$ref", reference);
                using var row = receipt.ExecuteReader();
                if (row.Read())
                {
                    if (row.GetValue(0) is not string savedHash || savedHash != fingerprint) return Reject(19);
                    if (row.GetValue(1) is not long savedId || savedId is <= 0 or > int.MaxValue
                        || row.GetValue(2) is not long savedSender || savedSender != characterId)
                        return Reject(19) with { AttachmentIssue = new(0, 0, "send-receipt", "寄送回执引用的邮件缺失或寄件人不符。") };
                    return new(loaded, 0, PostalId: (int)savedId, Replayed: true);
                }
            }
            if (request.Name.Length is 0 or > 29 || request.Name.Contains((byte)0)
                || request.Text.Length > 170 || request.Text.Contains((byte)0)) return Reject(19);
            if (HasRestrictedWord(request.Text, _mailWords)) return Reject(159);
            if (request.Guild != 0) return Reject(34); // requires the real guild owner
            if (request.Money > int.MaxValue || request.AddInfo < 0) return Reject(17);
            if (request.ItemId == 0 && request.Money == 0 && request.Text.Length == 0) return Reject(22);
            byte recipientError = CheckMailRecipient(db, tx, characterId, request.Name, out var receiver);
            if (recipientError != 0 || receiver == null) return Reject(recipientError);
            var sent = SendMailPackage(db, tx, loaded, archive, request, now, receiver);
            if (sent.Error != 0) return sent;
            SaveWorldAndItems(db, tx, characterId, sent.Loaded.State);
            int postalId = sent.PostalId;
            if (reference != null)
            {
                using var receipt = db.CreateCommand(); receipt.Transaction = tx;
                receipt.CommandText = "INSERT INTO native_mail_send_receipts(sender_id,reference,request_hash,postal_id) VALUES($sender,$ref,$hash,$postal)";
                receipt.Parameters.AddWithValue("$sender", characterId); receipt.Parameters.AddWithValue("$ref", reference);
                receipt.Parameters.AddWithValue("$hash", fingerprint!); receipt.Parameters.AddWithValue("$postal", postalId);
                if (receipt.ExecuteNonQuery() != 1) throw new InvalidDataException("寄信回执写入失败。");
            }
            tx.Commit(); return sent;
        }
    }
    private static long MailExpiration(DateTimeOffset now)
    {
        var local = now.ToOffset(TimeSpan.FromHours(8));
        var hour = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, 0, 0, local.Offset);
        return hour.AddHours(1).AddDays(15).ToUnixTimeSeconds();
    }

    internal NativeMultiMailResult SendMultiMail(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeMultiMailSendRequest request, DateTimeOffset now, string reference)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var loaded = LoadCharacter(db, tx, accountId, characterId, template, archive);
        NativeMultiMailResult Reject(byte error) => new(loaded, error, null, []);
        if (request.Name.Length is 0 or > 29 || request.Name.Contains((byte)0) || request.Text.Contains((byte)0)
            || request.Text.Length > 170 || request.Items.Count > 10) return Reject(19);
        if (HasRestrictedWord(request.Text, _mailWords)) return Reject(159);
        if (request.Money > int.MaxValue || request.Items.Any(item => item.ItemId == 0)) return Reject(17);
        string hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT r.request_hash,r.error,m.sender_id FROM native_multi_mail_receipts r
            LEFT JOIN native_mail m ON m.id=r.letter_id WHERE r.sender_id=$sender AND r.reference=$ref
            """;
        cmd.Parameters.AddWithValue("$sender", characterId);
        cmd.Parameters.AddWithValue("$ref", reference);
        using (var row = cmd.ExecuteReader())
            if (row.Read()) return Reject(row.GetValue(0) is string saved && saved == hash
                && row.GetValue(2) is long owner && owner == characterId ? row.GetByte(1) : (byte)19);

        byte recipientError = CheckMailRecipient(db, tx, characterId, request.Name, out var receiver);
        if (recipientError != 0 || receiver == null) return Reject(recipientError);
        var catalog = NativeItemCatalog.For(archive);
        if (receiver.Character.AccountId != accountId && request.Items.Any(item =>
            item.ItemId <= int.MaxValue && catalog.Contains((int)item.ItemId)
            && catalog.Get((int)item.ItemId).AttachType == "[account]")) return Reject(216);
        if (request.Money > NativeGoldLimits.Load(archive).AtLevel(receiver.Character.Level)) return Reject(14);
        int letterId = InsertMail(db, tx, receiver.Character.Id, characterId, loaded.Character.Name, request.Text,
            0, null, now.ToUnixTimeSeconds(), MailExpiration(now));
        byte error = 0;
        var slots = new List<(byte Space, short Slot)>();
        foreach (var item in request.Items)
        {
            var single = new NativeMailSendRequest(request.Name, slots.Count == 0 ? request.Money : 0,
                item.Space, item.Slot, item.ItemId, item.AddInfo, [], 0);
            if (item.AddInfo < 0) { error = 17; break; }
            var sent = SendMailPackage(db, tx, loaded, archive, single, now, receiver, letterId);
            if (sent.Error != 0) { error = sent.Error; break; }
            loaded = sent.Loaded;
            slots.Add((item.Space, item.Slot));
        }
        if (slots.Count > 0) SaveWorldAndItems(db, tx, characterId, loaded.State);
        cmd.CommandText = """
            INSERT INTO native_multi_mail_receipts(sender_id,reference,request_hash,letter_id,error)
            VALUES($sender,$ref,$hash,$letter,$error)
            """;
        cmd.Parameters.AddWithValue("$hash", hash);
        cmd.Parameters.AddWithValue("$letter", letterId);
        cmd.Parameters.AddWithValue("$error", error);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("批量邮件回执写入失败。");
        tx.Commit();
        return new(loaded, error, receiver, slots);
    }

    private static NativeMailSendResult SendMailPackage(SqliteConnection db, SqliteTransaction tx,
        LoadedCharacter loaded, NativePvfArchive archive, NativeMailSendRequest request, DateTimeOffset now,
        NativeMailRecipient receiver, int? sharedLetter = null)
    {
        int accountId = loaded.Character.AccountId, characterId = loaded.Character.Id;
        NativeMailSendResult Reject(byte error) => new(loaded, error);
        bool hasItem = request.ItemId != 0;
        int postage = Math.Min(hasItem ? 11000 : 10100,
            checked((hasItem ? 1000 : 100) + (int)(request.Money * 5L / 100)));
        long debit = request.Money + (long)postage;
        if (debit > loaded.State.Money) return Reject(10);
        WorldItem? attachment = null;
        var items = loaded.State.Items.ToList();
        if (hasItem)
        {
            if (request.Space is not (0 or 1 or 7)) return Reject(23);
            bool creature = request.Space == 7;
            bool avatar = request.Space == 1;
            string location = avatar ? "avatar" : creature ? "creature" : "main";
            var source = items.SingleOrDefault(item => item.Location == location && item.Slot == request.Slot);
            if (source == null || source.ItemId != request.ItemId) return Reject(17);
            if (source.UnlockAtUtc.HasValue) return Reject(213);
            var definition = ResolveMailAttachmentDefinition(archive, source.ItemId, 0, receiver.Character.Id, out var issue);
            if (definition == null) return Reject(23) with { AttachmentIssue = issue };
            if (definition.AttachType == "[account]" && receiver.Character.AccountId != accountId) return Reject(216);
            if (!definition.Packagable || definition.PeriodDays != 0 || definition.ExpirationDate != 0
                || definition.AttachType is "[trade delete]" or "[trade]" or "[trade limit]"
                || definition.AttachType == "[sealing]" && source.SealState != 1
                || source.Attributes == 4) return Reject(23);
            int count = source.Stackable ? request.AddInfo : 1;
            if (count <= 0 || count > source.Count || source.Identity != null && count != source.Count)
                return Reject(17);
            if (creature && (!definition.IsSupportedCreatureSupply || !source.Stackable || source.Identity != null ||
                count > definition.StackLimit)) return Reject(23);
            if (avatar && (definition.Avatar == null || source.Avatar is not { ExpiresUtc: 0, Sockets.Length: 30 } ||
                source.AdditionalInfo <= 0)) return Reject(17);
            attachment = source with { Count = count, Location = avatar || creature ? location : "mail", Slot = 0 };
            if (!avatar && !creature && !CanStoreMailAttachment(attachment, definition, loaded.State.InventoryCapacity, out var reason))
                return Reject(23) with { AttachmentIssue = new(0, receiver.Character.Id, "attachment-storage", reason) };
            items.Remove(source); if (source.Count > count) items.Add(source with { Count = source.Count - count });
        }
        if (request.Money > NativeGoldLimits.Load(archive).AtLevel(receiver.Character.Level)) return Reject(14);
        if (attachment?.Avatar != null)
        {
            using var transfer = db.CreateCommand();
            transfer.Transaction = tx;
            transfer.CommandText = "UPDATE avatar_item_ids SET character_id=$to WHERE ui_id=$item AND character_id=$from";
            transfer.Parameters.AddWithValue("$to", receiver.Character.Id);
            transfer.Parameters.AddWithValue("$item", attachment.AdditionalInfo);
            transfer.Parameters.AddWithValue("$from", characterId);
            if (transfer.ExecuteNonQuery() != 1) return Reject(17);
        }
        var updated = loaded.State with { Money = checked((int)(loaded.State.Money - debit)), Items = items.ToArray() };
        ValidateWorldState(loaded.Character, updated);
        int postalId = InsertMail(db, tx, receiver.Character.Id, characterId, loaded.Character.Name,
            request.Text, checked((int)request.Money), attachment, now.ToUnixTimeSeconds(), MailExpiration(now));
        if (sharedLetter is int letter)
        {
            using var link = db.CreateCommand();
            link.Transaction = tx;
            link.CommandText = "INSERT INTO native_mail_package_letters(postal_id,letter_id) VALUES($id,$letter)";
            link.Parameters.AddWithValue("$id", postalId);
            link.Parameters.AddWithValue("$letter", letter);
            if (link.ExecuteNonQuery() != 1) throw new InvalidDataException("邮件包裹关联写入失败。");
            link.CommandText = "UPDATE native_mail SET letter_state=0 WHERE id=$id";
            if (link.ExecuteNonQuery() != 1) throw new InvalidDataException("邮件包裹状态写入失败。");
        }
        return new(loaded with { State = updated }, 0, receiver, postalId);
    }

    internal static int InsertMail(SqliteConnection db, SqliteTransaction tx, int receiver, int sender,
        byte[] name, byte[] text, int money, WorldItem? item, long created, long expiry)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO native_mail(receiver_id,sender_id,sender_name,text,money,item,created_utc,expires_utc)
            VALUES($r,$s,$n,$t,$m,$i,$c,$e) RETURNING id
            """;
        cmd.Parameters.AddWithValue("$r", receiver); cmd.Parameters.AddWithValue("$s", sender); cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$t", text); cmd.Parameters.AddWithValue("$m", money);
        cmd.Parameters.AddWithValue("$i", item == null ? DBNull.Value : JsonSerializer.Serialize(item));
        cmd.Parameters.AddWithValue("$c", created); cmd.Parameters.AddWithValue("$e", expiry);
        if (cmd.ExecuteScalar() is not long id || id is <= 0 or > int.MaxValue)
            throw new InvalidDataException("邮件写入未返回有效邮件编号。");
        return (int)id;
    }
    internal NativeMailClaimResult ClaimMail(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, uint id, long now)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var loaded = LoadCharacter(db, tx, accountId, characterId, template, archive);
            NativeMailClaimResult Reject(byte error) => new(loaded, error, []);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"SELECT {MailProjection} FROM native_mail WHERE receiver_id=$r AND id=$id AND {InspectableMailAttachment}";
            cmd.Parameters.AddWithValue("$r", characterId);
            cmd.Parameters.AddWithValue("$id", (long)id);
            cmd.Parameters.AddWithValue("$now", now);
            NativeMailRow row;
            using (var reader = cmd.ExecuteReader())
            {
                if (!reader.Read()) return Reject(21);
                row = ReadMailRow(reader);
            }
            if (row.AttachmentIssue != null) return Reject(21) with { AttachmentIssue = row.AttachmentIssue };
            if (row.Money != 0 && row.Money > NativeGoldLimits.Load(archive).AtLevel(loaded.Character.Level) - loaded.State.Money) return Reject(10);
            var updated = loaded.State with { Money = checked(loaded.State.Money + row.Money) }; var slots = new List<int>();
            int? creatureSlot = null, avatarSlot = null;
            bool skillStyleActivated = false;
            var contracts=new List<NativePremiumTime>();
            uint? avatarCoins = null;
            if (row.Item is { ItemId: 1 } coin)
            {
                if (coin is not { Location: "mail", Durability: 2, Stackable: true, Slot: 0,
                    Attributes: 0, SealState: 0, Identity: null } || coin.Count > ushort.MaxValue)
                    return Reject(21) with { AttachmentIssue = new(row.Id, characterId, "attachment-storage", "付费复活币附件格式无效。") };
                // _DoGetPackageCoin compares the pre-claim total, including at equality.
                if (updated.Coins > 100000) return Reject(79);
                updated = updated.CreditPaidCoins(coin.Count);
                slots.Add(1);
            }
            else if (row.Item is { } pottery && pottery.ItemId == NativeCeraCatalog.For(archive).AvatarCoinItem)
            {
                avatarCoins = AddAvatarCoins(db, tx, accountId, pottery.WireAddInfo);
            }
            else if (row.Item is { } attachment)
            {
                var definition = ResolveMailAttachmentDefinition(archive, attachment.ItemId, row.Id, characterId, out var issue);
                if (definition == null) return Reject(21) with { AttachmentIssue = issue };
                if (attachment.ItemId == 821 && attachment.Location != "creature"
                    && definition.StackableType is not ("[booster random]" or "[booster selection]"))
                {
                    if (!attachment.Stackable || !definition.Stackable || NativeCeraCatalog.For(archive).PremiumItems.Contains(attachment.ItemId))
                        return Reject(21);
                    updated = NativeCharacterSkillGrants.For(archive).ActivateSkillStyle(loaded with { State = updated }, template);
                    skillStyleActivated = true;
                }
                else if (attachment.Location == "avatar")
                {
                    if (definition.Avatar == null || attachment.Avatar == null ||
                        updated.Items.Any(i => i.Avatar != null && i.AdditionalInfo == attachment.AdditionalInfo)) return Reject(21);
                    using var ownerCheck = db.CreateCommand();
                    ownerCheck.Transaction = tx;
                    ownerCheck.CommandText = "SELECT 1 FROM avatar_item_ids WHERE ui_id=$key AND character_id=$owner";
                    ownerCheck.Parameters.AddWithValue("$key", attachment.AdditionalInfo);
                    ownerCheck.Parameters.AddWithValue("$owner", characterId);
                    if (ownerCheck.ExecuteScalar() == null) return Reject(21);
                    int slot = Enumerable.Range(0,105).FirstOrDefault(s => !updated.Items.Any(i => i.Location == "avatar" && i.Slot == s), -1);
                    if (slot < 0) return Reject(4);
                    updated = updated with { Items = [..updated.Items, attachment with { Slot = slot }] };
                    avatarSlot = slot;
                }
                else if(attachment.Location=="mail" && definition.IsCreatureArtifact)
                {
                    if(attachment.Stackable || !attachment.HasGroundEquipmentLayout(definition) || HasConflictingItemKind(updated.Items,definition))
                        return Reject(21) with { AttachmentIssue=new(row.Id,characterId,"attachment-storage",$"宠物装备 {attachment.ItemId} 附件与当前原型不符。") };
                    int slot=InsertCreatureArtifact(updated,attachment,out updated);
                    if(slot<0) return Reject(4);
                    creatureSlot=slot;
                }
                else if (attachment.Location == "creature")
                {
                    if (!definition.IsSupportedCreatureSupply || HasConflictingItemKind(updated.Items, definition))
                        return Reject(21) with { AttachmentIssue = new(row.Id, characterId, "attachment-storage",
                            $"宠物邮件物品 {attachment.ItemId} 与当前物品类型不符。") };
                    if (!TryInsertCreatureSupply(updated, attachment, definition, out updated, out int slot)) return Reject(4);
                    creatureSlot = slot;
                }
                else
                {
                    if (!CanStoreMailAttachment(attachment, definition, updated.InventoryCapacity, out var reason))
                        return Reject(21) with { AttachmentIssue = new(row.Id, characterId, "attachment-storage", reason) };
                    if (HasConflictingItemKind(updated.Items, definition))
                        return Reject(21) with { AttachmentIssue = new(row.Id, characterId, "attachment-storage",
                            $"背包中已存物品 {attachment.ItemId} 的堆叠类型与当前 PVF 冲突。") };
                    if(attachment.Stackable && ActivateContractReward(db,tx,loaded.Character,archive,definition,attachment.Count,now,contracts))
                    {
                        loaded=ReconcileContractSkills(db,tx,loaded with {State=updated},archive);
                        updated=loaded.State;
                    }
                    else
                    {
                        if (!TryInsertPreparedItems(updated, [attachment], NativeItemCatalog.For(archive), out var inserted)) return Reject(4);
                        updated = inserted.State;
                        slots.AddRange(inserted.Changed.Select(change => change.Slot));
                    }
                }
            }
            ValidateWorldState(loaded.Character, updated); SaveWorldAndItems(db, tx, characterId, updated);
            cmd.CommandText = "UPDATE native_mail SET claimed=1 WHERE id=$id AND receiver_id=$r AND claimed=0";
            cmd.Parameters.RemoveAt("$now");
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("邮件领取事务发生并发冲突。");
            tx.Commit(); if (row.Money != 0) slots.Insert(0, 0);
            return new(loaded with { State = updated }, 0, slots)
                { CreatureSlot = creatureSlot, AvatarSlot = avatarSlot, SkillStyleActivated = skillStyleActivated,
                    AvatarCoins = avatarCoins, ActivatedContracts=contracts };
        }
    }
    private static NativeItemDefinition? ResolveMailAttachmentDefinition(NativePvfArchive archive, int itemId,
        int postalId, int receiverId, out NativeMailIssue? issue)
    {
        try
        {
            issue = null;
            return NativeItemCatalog.For(archive).Get(itemId);
        }
        catch (Exception error) when (error is InvalidDataException or FileNotFoundException)
        {
            issue = new(postalId, receiverId, "attachment-definition", $"物品 {itemId}：{error.Message}");
            return null;
        }
    }
    private static bool CanStoreMailAttachment(WorldItem attachment, NativeItemDefinition definition,
        ushort inventoryCapacity, out string reason)
    {
        if (attachment.Stackable != definition.Stackable || attachment.RandomOptions != null && !definition.RandomOption
            || definition.RandomOption && (definition.InventoryCategory != 1 || attachment.Stackable || attachment.Count != 1)
            || attachment.Identity != null && attachment.Count > definition.StackLimit)
        {
            reason = $"物品 {attachment.ItemId} 的附件类型或实例数量与当前 PVF 冲突。";
            return false;
        }
        try
        {
            reason = "";
            _ = definition.StorageSlots(inventoryCapacity);
            return true;
        }
        catch (InvalidDataException error)
        {
            reason = error.Message;
            return false;
        }
    }
    internal byte ChangeMailLetter(int accountId, int characterId, uint id, ushort stat, long now)
    {
        if (stat is not (0 or 2 or 3)) return 19;
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            CheckMailOwner(db, tx, accountId, characterId);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"SELECT letter_state FROM native_mail WHERE id=$id AND receiver_id=$r AND letter_state<>0 AND {VisibleMail}";
            cmd.Parameters.AddWithValue("$id", (long)id);
            cmd.Parameters.AddWithValue("$r", characterId);
            cmd.Parameters.AddWithValue("$now", now);
            if (cmd.ExecuteScalar() is not long current || current is < 1 or > 3) return 21;
            cmd.Parameters.RemoveAt("$now");
            if (stat == 3 && current != 3)
            {
                cmd.CommandText = "SELECT COUNT(*) FROM native_mail WHERE receiver_id=$r AND letter_state=3";
                cmd.Parameters.RemoveAt("$id");
                if (Convert.ToInt32(cmd.ExecuteScalar()) >= 10) return 22;
                cmd.Parameters.AddWithValue("$id", (long)id);
            }
            cmd.CommandText = "UPDATE native_mail SET letter_state=$s WHERE id=$id AND receiver_id=$r";
            cmd.Parameters.AddWithValue("$s", stat);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("邮件信件状态写入失败。");
            tx.Commit(); return 0;
        }
    }
}
