using Microsoft.Data.Sqlite;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeMailSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory, IReadOnlyDictionary<byte, CharacterTemplate> templates)
    {
        Directory.CreateDirectory(directory); string path = Path.Combine(directory, "native85.db");
        var store = new LocalStore(path); var catalog = NativeItemCatalog.For(archive);
        var candidate = NativeCharacterInitialData.Index(archive, "stackable/stackable.lst").Keys.Order()
            .Select(id => { try { return catalog.Get(id); } catch (InvalidDataException) { return null; } })
            .First(item => item is { Stackable: true, StackLimit: > 20, Packagable: true, AttachType: "[free]",
                PeriodDays: 0, ExpirationDate: 0 } && item.InventoryCategory == 2)!;
        var now = new DateTimeOffset(2026, 11, 19, 10, 25, 0, TimeSpan.FromHours(8));
        foreach (byte job in templates.Keys.Order())
        {
            var account = store.Login($"mail-sender-{job}", 20, 1); var target = store.Login($"mail-receiver-{job}", 20, 1);
            var name = Encoding.ASCII.GetBytes($"MailS{job}"); var receiverName = Encoding.ASCII.GetBytes($"MailR{job}");
            Check(store.Create(account, name, templates[job]) == 0 && store.Create(target, receiverName, templates[job]) == 0, "create mail fixture");
            var sender = store.Characters(account.Id).Single(); var receiver = store.Characters(target.Id).Single();
            var initial = store.LoadCharacter(account.Id, sender.Id, templates[job], archive);
            var recv = store.LoadCharacter(target.Id, receiver.Id, templates[job], archive);
            var inserted = LocalStore.InsertNativeItems(initial.State, [(candidate.Id, 10)], catalog).State;
            Set(path, sender.Id, inserted with { Money = 100000 });
            var item = inserted.Items.Single(item => item.ItemId == candidate.Id);
            NativeMailSendRequest request = new(receiverName, 1000, 0, checked((short)item.Slot), (uint)item.ItemId, 3, Encoding.ASCII.GetBytes("mail contents"), 0);
            var stale = request with { ItemId = (uint)item.ItemId + 1 };
            Check(store.SendMail(account.Id, sender.Id, templates[job], archive, stale, now, "stale-item").Error == 17
                && store.SendMail(account.Id, sender.Id, templates[job], archive, stale with { Money = 100000 }, now, "no-postage").Error == 10
                && store.MailPage(target.Id, receiver.Id, now.ToUnixTimeSeconds(), new NativeMailCursor(), false).Rows.Count == 0,
                $"job {job}: insufficient postage takes precedence over a stale attachment and neither sends a package");
            var sent = store.SendMail(account.Id, sender.Id, templates[job], archive, request, now, "send-1");
            Check(sent.Error == 0 && sent.PostalId > 0 && sent.Loaded.State.Money == 97950
                && sent.Loaded.State.Items.Single(x => x.ItemId == candidate.Id).Count == 7, $"job{job} atomic debit");
            var anotherStore = new LocalStore(path);
            var resent = anotherStore.SendMail(account.Id, sender.Id, templates[job], archive, request, now, "send-1");
            Check(resent.Error == 0 && resent.Replayed && resent.PostalId == sent.PostalId
                && JsonSerializer.Serialize(resent.Loaded) == JsonSerializer.Serialize(sent.Loaded), "retry cannot debit again");
            Check(anotherStore.SendMail(account.Id, sender.Id, templates[job], archive,
                request with { Money = 1001 }, now, "send-1").Error == 19, "reused reference cannot send a different mail");
            var ids = new NativeMailCursor(); var page = store.MailPage(target.Id, receiver.Id, now.ToUnixTimeSeconds(), ids, false);
            Check(page.Rows.Count == 1 && page.Pending == 0 && page.Rows[0].Item?.Count == 3
                && page.Rows[0].ExpiresUtc == new DateTimeOffset(2026, 12, 4, 11, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds(), "native next-hour +15days expiry");
            var wire = new PacketReader(NativeMailPackets.List(page, now.ToUnixTimeSeconds()));
            Check(wire.Byte() == 1 && wire.Byte() == 0 && wire.U32() == sent.PostalId
                && wire.Dstr(29).SequenceEqual(name) && wire.I32() == 1000 && wire.I32() == candidate.Id, "NOTI97 current reader prefix");
            var wrong = store.ClaimMail(account.Id, sender.Id, templates[job], archive, (uint)sent.PostalId, now.ToUnixTimeSeconds());
            Check(wrong.Error == 21 && wrong.Loaded.State.Money == 97950, "cannot claim another character's postal");
            var claimed = store.ClaimMail(target.Id, receiver.Id, templates[job], archive, (uint)sent.PostalId, now.ToUnixTimeSeconds());
            Check(claimed.Error == 0 && claimed.Loaded.State.Money == recv.State.Money + 1000
                && claimed.Loaded.State.Items.Where(x => x.ItemId == candidate.Id).Sum(x => x.Count) == 3, "claim actual attachments");
            var repeated = new LocalStore(path).ClaimMail(target.Id, receiver.Id, templates[job], archive,
                (uint)sent.PostalId, now.ToUnixTimeSeconds());
            Check(repeated.Error == 21 && JsonSerializer.Serialize(repeated.Loaded) == JsonSerializer.Serialize(claimed.Loaded), "reconnect/replay cannot duplicate attachments");
            Check(store.ChangeMailLetter(target.Id, receiver.Id, (uint)sent.PostalId, 3, now.ToUnixTimeSeconds()) == 0
                && store.MailPage(target.Id, receiver.Id, now.AddDays(20).ToUnixTimeSeconds(),
                    new NativeMailCursor(), false).SavedLetters.Single().Id == sent.PostalId,
                "saved text survives ordinary expiration");
            long afterExpiry = now.AddDays(20).ToUnixTimeSeconds();
            Check(store.ChangeMailLetter(target.Id, receiver.Id, (uint)sent.PostalId, 0, afterExpiry) == 0
                && store.MailPage(target.Id, receiver.Id, afterExpiry, new NativeMailCursor(), false).SavedLetters.Count == 0,
                "delete saved text after claim");
            var rejected = store.SendMail(account.Id, sender.Id, templates[job], archive, request with { AddInfo = 1000 }, now);
            Check(rejected.Error == 17 && JsonSerializer.Serialize(rejected.Loaded) == JsonSerializer.Serialize(sent.Loaded), "invalid quantity rolls back money and mail");
            var slots = candidate.StorageSlots(claimed.Loaded.State.InventoryCapacity).ToArray();
            var full = claimed.Loaded.State with { Items = [..claimed.Loaded.State.Items.Where(x => x.ItemId != candidate.Id), ..slots.Select(slot =>
                NativeItemFactory.Standalone.CreateDefault(candidate, candidate.StackLimit, slot))] };
            Set(path, receiver.Id, full);
            var fullMail = store.SendMail(account.Id, sender.Id, templates[job], archive, request with { Money = 0, AddInfo = 1 }, now);
            Check(fullMail.Error == 0, "send to full recipient inventory remains valid");
            var fullClaim = store.ClaimMail(target.Id, receiver.Id, templates[job], archive, (uint)fullMail.PostalId, now.ToUnixTimeSeconds());
            Check(fullClaim.Error == 4 && !store.MailPage(target.Id, receiver.Id, now.ToUnixTimeSeconds(), new NativeMailCursor(), false).Rows.Single().Claimed,
                "full inventory leaves postal unclaimed");
            Check(store.ChangeMailLetter(target.Id, receiver.Id, (uint)fullMail.PostalId, 3, now.ToUnixTimeSeconds()) == 0,
                "save a letter before receiving its attachment");
            long expiredAt = now.AddDays(16).ToUnixTimeSeconds();
            var expiredPage = store.MailPage(target.Id, receiver.Id, expiredAt, new NativeMailCursor(), false);
            var expiredWire = new PacketReader(NativeMailPackets.List(expiredPage, expiredAt));
            Check(expiredPage.Rows.Count == 0 && expiredPage.SavedLetters.Single().LetterState == 3 && expiredWire.Byte() == 0
                && expiredWire.Byte() == 0 && expiredWire.U16() == 0 && expiredWire.U16() == 1,
                "expired attachment is absent while saved text remains visible");
            Check(store.ClaimMail(target.Id, receiver.Id, templates[job], archive, (uint)fullMail.PostalId, expiredAt).Error == 21,
                "expired postal cannot be claimed");
            if (job == 0)
            {
                Set(path, receiver.Id, claimed.Loaded.State);
                var first = store.SendMail(account.Id, sender.Id, templates[job], archive,
                    request with { Money = 200, ItemId = 0 }, now, "concurrent-1");
                var second = anotherStore.SendMail(account.Id, sender.Id, templates[job], archive,
                    request with { Money = 300, ItemId = 0 }, now, "concurrent-2");
                Check(first.Error == 0 && second.Error == 0, "create two independent claimable transfers");
                var claims = Task.WhenAll(
                    Task.Run(() => store.ClaimMail(target.Id, receiver.Id, templates[job], archive, (uint)first.PostalId, now.ToUnixTimeSeconds())),
                    Task.Run(() => anotherStore.ClaimMail(target.Id, receiver.Id, templates[job], archive, (uint)second.PostalId, now.ToUnixTimeSeconds())))
                    .GetAwaiter().GetResult();
                var afterClaims = store.LoadCharacter(target.Id, receiver.Id, templates[job], archive);
                Check(claims.All(result => result.Error == 0) && afterClaims.State.Money == claimed.Loaded.State.Money + 500,
                    "claims from separate store instances preserve both credits");
                int overLimit = checked(NativeGoldLimits.Load(archive).AtLevel(receiver.Level) + 1);
                Set(path, receiver.Id, afterClaims.State with { Money = overLimit });
                var pickup = store.PickupMonsterGold(target.Id, receiver.Id, templates[job], archive, 1);
                Check(pickup.Gained == 0 && pickup.Loaded.State.Money == overLimit
                    && anotherStore.LoadCharacter(target.Id, receiver.Id, templates[job], archive).State.Money == overLimit,
                    "a reduced currency cap cannot erase existing money");
                CheckPagedMailbox(store, path, target.Id, receiver.Id, now);
            }
            Console.WriteLine($"PASS profession-{job} native mail atomic send/claim/replay/expiry/capacity");
        }
        VerifyAttachmentMetadata(archive, Path.Combine(directory, "metadata.db"), templates, candidate, now);
        VerifyBlacklistMigration(Path.Combine(directory, "legacy-blacklist.db"), templates[0]);
        VerifyAuctionReturnMail(archive, Path.Combine(directory, "auction-returns.db"), templates[0], now);
        VerifyDamagedAttachments(archive, Path.Combine(directory, "damaged.db"), templates[0], candidate, now);
        VerifyUnavailableAttachmentDefinition(archive, directory, templates[0], candidate, now);
        VerifyLongExpiry(Path.Combine(directory, "long-expiry.db"), templates[0], now.ToUnixTimeSeconds());
        VerifyDamagedDisplay(archive, Path.Combine(directory, "damaged-display.db"), templates[0], now.ToUnixTimeSeconds());
        VerifyCreationTimeBoundary(archive, Path.Combine(directory, "creation-time.db"), templates[0]);
        VerifySendReceiptOwnership(archive, Path.Combine(directory, "send-receipt.db"), templates[0], now);
        VerifySkippedSendReceipt(archive, Path.Combine(directory, "skipped-receipt.db"), templates[0], candidate, now);
        VerifySavedLetterPagination(Path.Combine(directory, "saved-letters.db"), templates[0], now.ToUnixTimeSeconds());
    }

    private static void VerifyBlacklistMigration(string path, CharacterTemplate template)
    {
        var store = new LocalStore(path);
        var owner = store.Login("legacy-list-owner", 20, 1);
        var targets = store.Login("legacy-list-targets", 20, 1);
        foreach (string name in new[] { "OldActive", "OldDeleted" })
            Check(store.Create(targets, Encoding.ASCII.GetBytes(name), template) == 0, "create legacy blacklist target");
        var roles = store.Characters(targets.Id);
        var active = roles[0];
        var deleted = roles[1];
        var tomorrow = DateTimeOffset.UtcNow.AddDays(2);
        Check(store.Delete(targets.Id, deleted.Id, deleted.Name, tomorrow) == 0, "soft-delete legacy blacklist target");
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            ALTER TABLE charac_black_list DROP COLUMN occ_time;
            INSERT INTO charac_black_list VALUES ($owner,$active),($owner,$deleted);
            """;
        cmd.Parameters.AddWithValue("$owner", owner.Id);
        cmd.Parameters.AddWithValue("$active", active.Id);
        cmd.Parameters.AddWithValue("$deleted", deleted.Id);
        cmd.ExecuteNonQuery();
        for (int startup = 0; startup < 2; startup++)
        {
            store = new LocalStore(path);
            var list = store.ReadBlacklist(owner.Id);
            cmd.CommandText = "SELECT sum(black_point) FROM charac_black_info";
            Check(list.Count == 1 && list[0].Name.SequenceEqual(active.Name) && list[0].RegisteredUtc == 0
                && Convert.ToInt32(cmd.ExecuteScalar()) == 1, "legacy list migration preserves only the live target and its point across restart");
        }
        Check(store.Delete(targets.Id, active.Id, active.Name, tomorrow) == 0 && store.ReadBlacklist(owner.Id).Count == 0,
            "deleting the remaining target removes the migrated relationship");
        cmd.CommandText = "SELECT count(*) FROM charac_black_info";
        Check(Convert.ToInt32(cmd.ExecuteScalar()) == 0, "deletion cleans the migrated target's points");
    }

    private static void VerifyAuctionReturnMail(NativePvfArchive archive, string path, CharacterTemplate template, DateTimeOffset now)
    {
        var store = new LocalStore(path);
        var account = store.Login("auction-mail-owner", 20, 1);
        Check(store.Create(account, "AuctionOwner"u8.ToArray(), template) == 0, "create isolated auction recipient");
        var role = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, role.Id, template, archive).State;
        const int bootsId = 100260012;
        var boots = NativeItemCatalog.For(archive).Get(bootsId);
        var itemName = NativeAuctionCatalog.For(archive).Items[bootsId].Name;
        var attachment = NativeItemFactory.Standalone.CreateDefault(boots, 1, 0) with
        {
            Location = "mail", Attributes = 7, Durability = 3, SealState = 1,
            Identity = new NativeItemIdentity(1, checked((int)now.ToUnixTimeSeconds()), 317)
        };
        int[] slots = boots.StorageSlots(initial.InventoryCapacity).Concat(Enumerable.Range(3, 6)).ToArray();
        long created = now.ToUnixTimeSeconds();
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        // Use the VM's twn locale entries 5, 3 and 100 for the expected letters.
        foreach (bool expired in new[] { false, true })
        {
            int credit = expired ? NativeAuctionCatalog.RegistrationDeposit : 0;
            byte[] letter = Encoding.UTF8.GetBytes(expired ? $"[拍賣已到期]\n{itemName}的拍賣期已經結束。"
                : $"[物品已經取消登錄] \n{itemName}的拍賣已經取消。將退還物品. ");
            int id;
            if (expired)
            {
                id = ExpireGoldListing(store, db, account.Id, role.Id, attachment, letter, credit, created);
            }
            else
            {
                using var tx = db.BeginTransaction();
                id = LocalStore.InsertMail(db, tx, role.Id, 0, "拍賣場"u8.ToArray(), letter, credit, attachment, created, 0);
                tx.Commit();
            }
            var page = store.MailPage(account.Id, role.Id, created, new NativeMailCursor(), false);
            var row = page.Rows.Single(r => r.Id == id);
            Check(row.SenderId == 0 && row.SenderName.AsSpan().SequenceEqual("拍賣場"u8) && row.Text.SequenceEqual(letter)
                && row.Item == attachment && row.Money == credit &&
                NativeMailPackets.List(page, created).AsSpan().IndexOf(letter) >= 0, "auction return attachment and native letter");
            var filled = slots.Select(s => NativeItemFactory.Standalone.CreateDefault(boots, 1, s));
            var before = initial with { Money = 500, Items = [..initial.Items.Where(i => i.Location != "main" || !slots.Contains(i.Slot)), ..filled] };
            NativeMailClaimResult Claim() => store.ClaimMail(account.Id, role.Id, template, archive, (uint)id, created);
            Set(path, role.Id, before);
            var full = Claim();
            Check(full.Error == 4 && full.Loaded.State.Money == before.Money && !PostalClaimed(path, id),
                "full inventory leaves both auction attachments available");
            int cap = NativeGoldLimits.Load(archive).AtLevel(role.Level);
            Set(path, role.Id, initial with { Money = cap });
            if (expired)
            {
                var capped = Claim();
                Check(capped.Error == 10 && capped.Loaded.State.Money == cap && !PostalClaimed(path, id)
                    && !capped.Loaded.State.Items.Any(i => i.Identity == attachment.Identity),
                    "gold cap leaves the expired listing's item and deposit together");
                Set(path, role.Id, initial with { Money = cap - credit });
            }
            var claimed = Claim();
            var received = claimed.Loaded.State.Items.Single(i => i.Identity == attachment.Identity);
            Check(claimed.Error == 0 && claimed.Loaded.State.Money == cap && received == (attachment with
                { Location = "main", Slot = received.Slot }), "auction return preserves the complete equipment instance");
            var replay = Claim();
            Check(replay.Error == 21 && JsonSerializer.Serialize(replay.Loaded.State) == JsonSerializer.Serialize(claimed.Loaded.State),
                "replayed auction mail cannot grant the item or deposit twice");
        }
        Console.WriteLine("PASS auction cancellation and expiry mail: item identity, native letter, deposit, cap, full bag and replay");
    }

    private static int ExpireGoldListing(LocalStore store, SqliteConnection db, int accountId, int characterId,
        WorldItem attachment, byte[] letter, int deposit, long now)
    {
        byte[] key = Convert.FromHexString("89674523010000FF");
        byte[] display = new byte[87];
        display[0] = attachment.SealState;
        BinaryPrimitives.WriteInt32LittleEndian(display.AsSpan(1), attachment.ItemId);
        display[5] = attachment.Attributes;
        BinaryPrimitives.WriteInt32LittleEndian(display.AsSpan(6), attachment.WireAddInfo);
        BinaryPrimitives.WriteUInt16LittleEndian(display.AsSpan(10), checked((ushort)attachment.Durability));
        BinaryPrimitives.WriteInt32LittleEndian(display.AsSpan(19), attachment.Identity!.ServerId);
        BinaryPrimitives.WriteInt32LittleEndian(display.AsSpan(23), attachment.Identity.CreatedUtc);
        BinaryPrimitives.WriteUInt16LittleEndian(display.AsSpan(27), attachment.Identity.Sequence);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO native_gold_auction_listings(auction_id,seller_id,price,instant_price,expires_utc,item_data)
              VALUES($key,$owner,-1,1900,$now,$display);
            INSERT INTO native_gold_auction_escrow(auction_id,seller_id,item_document,deposit,sender_name,expiry_text)
              VALUES($key,$owner,$item,$deposit,$sender,$letter);
            CREATE TRIGGER hold_fixture_listing BEFORE DELETE ON native_gold_auction_listings
              BEGIN SELECT RAISE(IGNORE); END;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$owner", characterId);
        cmd.Parameters.AddWithValue("$now", now);
        cmd.Parameters.AddWithValue("$display", display);
        cmd.Parameters.AddWithValue("$item", JsonSerializer.Serialize(attachment));
        cmd.Parameters.AddWithValue("$deposit", deposit);
        cmd.Parameters.AddWithValue("$sender", "拍賣場"u8.ToArray());
        cmd.Parameters.AddWithValue("$letter", letter);
        cmd.ExecuteNonQuery();
        Check(store.DueUnbidGoldAuctions(now).Count == 0 && store.ReturnExpiredGoldAuction(key, now) == null,
            "listing remains open at its exact expiry second");
        long due = now + 1;
        Check(store.DueUnbidGoldAuctions(due).Single().SequenceEqual(key), "unbid escrow becomes due");
        bool rejected = false;
        try { store.ReturnExpiredGoldAuction(key, due); }
        catch (InvalidDataException) { rejected = true; }
        cmd.CommandText = "SELECT (SELECT COUNT(*) FROM native_mail WHERE text=$letter) + (SELECT COUNT(*) FROM native_gold_auction_expirations)";
        Check(rejected && Equals(cmd.ExecuteScalar(), 0L), "failed listing removal rolls back its return letter");
        cmd.CommandText = "DROP TRIGGER hold_fixture_listing";
        cmd.ExecuteNonQuery();
        var delivery = store.ReturnExpiredGoldAuction(key, due);
        Check(delivery?.Account == accountId && delivery?.Character == characterId, "expiry notifies the seller");
        cmd.CommandText = "SELECT COUNT(*) FROM native_gold_auction_escrow WHERE auction_id=$key";
        Check(Equals(cmd.ExecuteScalar(), 0L) && store.DueUnbidGoldAuctions(due).Count == 0
            && store.ReturnExpiredGoldAuction(key, due) == null, "expiry consumes escrow once");
        cmd.CommandText = """
            SELECT seller_postal_id FROM native_gold_auction_expirations WHERE auction_id=$key AND seller_id=$owner
            AND expires_utc=$now AND settled_utc=$now+1 AND final_price=-1 AND item_data=$display
            AND item_document=$item AND deposit=$deposit
            """;
        Check(Equals(cmd.ExecuteScalar(), (long)delivery!.Value.PostalId), "expiry history identifies its original item and return letter");
        return delivery!.Value.PostalId;
    }

    private static void VerifySkippedSendReceipt(NativePvfArchive archive, string path,
        CharacterTemplate template, NativeItemDefinition candidate, DateTimeOffset now)
    {
        var store = new LocalStore(path);
        var senderAccount = store.Login("skipped-receipt-sender", 20, 1);
        var recipientAccount = store.Login("skipped-receipt-recipient", 20, 1);
        byte[] recipientName = "SkippedReceiver"u8.ToArray();
        Check(store.Create(senderAccount, "SkippedSender"u8.ToArray(), template) == 0
            && store.Create(recipientAccount, recipientName, template) == 0, "create skipped-receipt fixture owners");
        int senderId = store.Characters(senderAccount.Id).Single().Id;
        int recipientId = store.Characters(recipientAccount.Id).Single().Id;
        var initial = store.LoadCharacter(senderAccount.Id, senderId, template, archive);
        var stocked = LocalStore.InsertNativeItems(initial.State, [(candidate.Id, 10)], NativeItemCatalog.For(archive)).State;
        Set(path, senderId, stocked with { Money = 100000 });
        var before = store.LoadCharacter(senderAccount.Id, senderId, template, archive).State;
        var item = before.Items.Single(item => item.ItemId == candidate.Id);
        var request = new NativeMailSendRequest(recipientName, 1000, 0, checked((short)item.Slot),
            (uint)item.ItemId, 3, "Skipped receipt"u8.ToArray(), 0);
        const string reference = "same-send-after-skipped-receipt";
        NativeMailSendResult Send() => store.SendMail(senderAccount.Id, senderId, template, archive, request, now, reference);

        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = """
            CREATE TRIGGER fixture_skip_mail_receipt BEFORE INSERT ON native_mail_send_receipts
            BEGIN SELECT RAISE(IGNORE); END
            """;
        sql.ExecuteNonQuery();
        bool rejected = false;
        try { _ = Send(); }
        catch (InvalidDataException) { rejected = true; }
        finally
        {
            sql.CommandText = "DROP TRIGGER fixture_skip_mail_receipt";
            sql.ExecuteNonQuery();
        }
        var after = store.LoadCharacter(senderAccount.Id, senderId, template, archive).State;
        sql.CommandText = "SELECT (SELECT COUNT(*) FROM native_mail) + (SELECT COUNT(*) FROM native_mail_send_receipts)";
        Check(rejected && Equals(sql.ExecuteScalar(), 0L) && JsonSerializer.Serialize(after) == JsonSerializer.Serialize(before),
            "a skipped receipt rolls back the debit, inventory and mail insertion");

        var sent = Send();
        var replay = Send();
        var page = store.MailPage(recipientAccount.Id, recipientId, now.ToUnixTimeSeconds(), new NativeMailCursor(), false);
        Check(sent.Error == 0 && !sent.Replayed && sent.Loaded.State.Money == 97950
            && sent.Loaded.State.Items.Single(entry => entry.ItemId == candidate.Id).Count == 7
            && page.Rows.Single() is { Money: 1000, Item.Count: 3 } mail && mail.Id == sent.PostalId
            && replay.Error == 0 && replay.Replayed && replay.PostalId == sent.PostalId
            && JsonSerializer.Serialize(replay.Loaded.State) == JsonSerializer.Serialize(sent.Loaded.State),
            "the identical retry sends once and a further retry replays its stored receipt");
        Console.WriteLine("PASS mail: a skipped receipt rolls back sender debit, inventory and mail before identical retry");
    }

    private static void VerifySendReceiptOwnership(NativePvfArchive archive, string path,
        CharacterTemplate template, DateTimeOffset now)
    {
        var store = new LocalStore(path);
        var senderAccount = store.Login("mail-receipt-sender", 20, 1);
        var recipientAccount = store.Login("mail-receipt-recipient", 20, 1);
        byte[] recipientName = "ReceiptRecipient"u8.ToArray();
        Check(store.Create(senderAccount, "ReceiptSender"u8.ToArray(), template) == 0
            && store.Create(recipientAccount, recipientName, template) == 0,
            "create isolated mail receipt owners");
        int senderId = store.Characters(senderAccount.Id).Single().Id;
        int recipientId = store.Characters(recipientAccount.Id).Single().Id;
        var initial = store.LoadCharacter(senderAccount.Id, senderId, template, archive);
        Set(path, senderId, initial.State with { Money = 1000 });
        var request = new NativeMailSendRequest(recipientName, 100, 0, 0, 0, 0, "Receipt"u8.ToArray(), 0);
        const string reference = "send-receipt-owner";
        var sent = store.SendMail(senderAccount.Id, senderId, template, archive, request, now, reference);
        Check(sent.Error == 0, "commit the original send and its receipt");

        // Model rows from a damaged import using a connection without foreign-key enforcement.
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = false }.ToString());
        db.Open();
        int otherPostalId;
        using (var tx = db.BeginTransaction())
        {
            otherPostalId = LocalStore.InsertMail(db, tx, recipientId, 0, "System"u8.ToArray(),
                request.Text, 0, null, now.ToUnixTimeSeconds(), 0);
            tx.Commit();
        }
        using var change = db.CreateCommand();
        change.CommandText = "UPDATE native_mail_send_receipts SET postal_id=$postal WHERE sender_id=$sender AND reference=$reference";
        change.Parameters.AddWithValue("$sender", senderId);
        change.Parameters.AddWithValue("$reference", reference);
        var postal = change.Parameters.Add("$postal", SqliteType.Integer);
        using var read = db.CreateCommand();
        read.CommandText = "SELECT postal_id FROM native_mail_send_receipts WHERE sender_id=$sender AND reference=$reference";
        read.Parameters.AddWithValue("$sender", senderId);
        read.Parameters.AddWithValue("$reference", reference);
        var reopened = new LocalStore(path);
        foreach (long damagedId in new long[] { otherPostalId, int.MaxValue, (long)int.MaxValue + 1 })
        {
            postal.Value = damagedId;
            Check(change.ExecuteNonQuery() == 1, "damage the isolated receipt's mail link");
            var rejected = reopened.SendMail(senderAccount.Id, senderId, template, archive, request, now, reference);
            Check(rejected.Error == 19 && !rejected.Replayed && rejected.AttachmentIssue?.Code == "send-receipt"
                && Equals(read.ExecuteScalar(), damagedId)
                && JsonSerializer.Serialize(rejected.Loaded.State) == JsonSerializer.Serialize(sent.Loaded.State)
                && reopened.MailPending(recipientAccount.Id, recipientId, now.ToUnixTimeSeconds()) == 2,
                "reject a missing or unrelated mail link without replacing the receipt or debiting again");
        }
        postal.Value = sent.PostalId;
        Check(change.ExecuteNonQuery() == 1, "restore the original receipt link");
        var replay = reopened.SendMail(senderAccount.Id, senderId, template, archive, request, now, reference);
        Check(replay.Error == 0 && replay.Replayed && replay.PostalId == sent.PostalId
            && replay.Loaded.State.Money == sent.Loaded.State.Money
            && reopened.MailPending(recipientAccount.Id, recipientId, now.ToUnixTimeSeconds()) == 2,
            "restored mail link replays the original successful send");
        Console.WriteLine("PASS mail: send replay verifies the stored mail link and preserves damaged receipts");
    }

    private static void VerifyCreationTimeBoundary(NativePvfArchive archive, string path, CharacterTemplate template)
    {
        var store = new LocalStore(path);
        var senderAccount = store.Login("mail-date-sender", 20, 1);
        var receiverAccount = store.Login("mail-date-receiver", 20, 1);
        byte[] receiverName = "DateReceiver"u8.ToArray();
        Check(store.Create(senderAccount, "DateSender"u8.ToArray(), template) == 0
            && store.Create(receiverAccount, receiverName, template) == 0, "create mail creation-time fixture owners");
        var sender = store.Characters(senderAccount.Id).Single();
        var receiver = store.Characters(receiverAccount.Id).Single();
        var senderBefore = store.LoadCharacter(senderAccount.Id, sender.Id, template, archive).State;
        var receiverBefore = store.LoadCharacter(receiverAccount.Id, receiver.Id, template, archive).State;
        Set(path, sender.Id, senderBefore with { Money = 1000 });

        var lastDisplayable = DateTimeOffset.FromUnixTimeSeconds(int.MaxValue);
        var overflowTime = lastDisplayable.AddSeconds(1);
        long now = overflowTime.ToUnixTimeSeconds();
        long expiry = new DateTimeOffset(2038, 2, 3, 12, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        var request = new NativeMailSendRequest(receiverName, 100, 0, 0, 0, 0, "Mail date"u8.ToArray(), 0);
        var first = store.SendMail(senderAccount.Id, sender.Id, template, archive, request, lastDisplayable, "mail-date-first");
        var second = store.SendMail(senderAccount.Id, sender.Id, template, archive, request, overflowTime, "mail-date-second");
        Check(first.Error == 0 && second.Error == 0 && first.PostalId != second.PostalId
            && second.Loaded.State.Money == 590, "send once on each side of the signed 32-bit date boundary");

        var reopened = new LocalStore(path);
        var replay = reopened.SendMail(senderAccount.Id, sender.Id, template, archive, request,
            overflowTime.AddSeconds(1), "mail-date-second");
        Check(replay.Error == 0 && replay.Replayed && replay.PostalId == second.PostalId
            && replay.Loaded.State.Money == second.Loaded.State.Money, "later send replay preserves the original debit and mail ID");
        var page = reopened.MailPage(receiverAccount.Id, receiver.Id, now, new NativeMailCursor(), false);
        Check(page.Rows.Select(row => row.Id).SequenceEqual(new[] { first.PostalId, second.PostalId })
            && page.Rows.All(row => row.ExpiresUtc == expiry && LocalStore.MailAttachmentAvailable(row, now)),
            "both letters retain the normal expiry and claim eligibility");
        foreach (int id in new[] { first.PostalId, second.PostalId })
            Check(reopened.ClaimMail(receiverAccount.Id, receiver.Id, template, archive, (uint)id, now).Error == 0,
                "claim a valid package on either side of the date boundary");
        var repeatedClaim = store.ClaimMail(receiverAccount.Id, receiver.Id, template, archive, (uint)second.PostalId, now);
        Check(repeatedClaim.Error == 21 && repeatedClaim.Loaded.State.Money == receiverBefore.Money + 200,
            "claim replay does not credit money again");

        var letters = store.MailPage(receiverAccount.Id, receiver.Id, now, new NativeMailCursor(), false);
        var wire = new PacketReader(NativeMailPackets.List(letters, now));
        Check(wire.Byte() == 0 && wire.Byte() == 0 && wire.U16() == 0 && wire.U16() == 2,
            "claimed packages leave only their two letters in the list");
        foreach (var (id, displayedTime) in new[] { (first.PostalId, int.MaxValue), (second.PostalId, 0) })
        {
            Check(wire.I32() == id && wire.I32() == sender.Id, "read the expected letter and sender");
            _ = wire.Dstr(29);
            _ = wire.Dstr(511);
            Check(wire.I32() == displayedTime && wire.U16() == 1, "keep the existing signed date field and fallback");
        }
        Check(wire.Remaining == 0, "creation date handling preserves the existing mail list layout");

        using var db = new SqliteConnection($"Data Source={path}");
        db.Open(); using var read = db.CreateCommand();
        read.CommandText = "SELECT created_utc,expires_utc FROM native_mail WHERE receiver_id=$receiver ORDER BY id";
        read.Parameters.AddWithValue("$receiver", receiver.Id);
        using var rows = read.ExecuteReader();
        Check(rows.Read() && rows.GetInt64(0) == int.MaxValue && rows.GetInt64(1) == expiry
            && rows.Read() && rows.GetInt64(0) == now && rows.GetInt64(1) == expiry && !rows.Read(),
            "SQLite retains the exact two creation times through send and claim replay");
        Console.WriteLine("PASS mail: full SQLite creation times preserve delivery across the signed date boundary");
    }

    private static void VerifyDamagedDisplay(NativePvfArchive archive, string path, CharacterTemplate template, long now)
    {
        var store = new LocalStore(path);
        var account = store.Login("mail-damaged-display", 20, 1);
        Check(store.Create(account, "DamagedDisplay"u8.ToArray(), template) == 0, "create damaged-display fixture owner");
        var receiver = store.Characters(account.Id).Single();
        var before = store.LoadCharacter(account.Id, receiver.Id, template, archive);
        int damagedId, normalId, damagedStateId;
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var tx = db.BeginTransaction();
            int Insert() => LocalStore.InsertMail(db, tx, receiver.Id, 0, "Sender"u8.ToArray(),
                "Valid letter"u8.ToArray(), 50, null, checked((int)now), now + 60);
            damagedId = Insert();
            damagedStateId = Insert();
            normalId = Insert();
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE native_mail SET sender_id=0.5,sender_name='old text',text=zeroblob(512),created_utc=2147483648 WHERE id=$display;
                PRAGMA ignore_check_constraints=ON;
                UPDATE native_mail SET letter_state=65536 WHERE id=$state;
                PRAGMA ignore_check_constraints=OFF;
                """;
            cmd.Parameters.AddWithValue("$display", damagedId);
            cmd.Parameters.AddWithValue("$state", damagedStateId);
            cmd.ExecuteNonQuery(); tx.Commit();
        }

        var page = store.MailPage(account.Id, receiver.Id, now, new NativeMailCursor(), false);
        var broken = page.Rows.Single(mail => mail.Id == damagedId);
        var brokenState = page.Rows.Single(mail => mail.Id == damagedStateId);
        var normal = page.Rows.Single(mail => mail.Id == normalId);
        Check(page.Issues.Count == 2 && page.Issues.All(issue => issue.Code == "mail-display")
            && broken.SenderName.Length == 0 && broken.SenderId == 0 && broken.Text.Length == 0 && broken.CreatedUtc == 0
            && brokenState.LetterState == 0 && normal.Text.AsSpan().SequenceEqual("Valid letter"u8)
            && NativeMailPackets.List(page, now)[0] == 3,
            "malformed display fields do not block neighboring rows or suppress valid packages");
        Check(store.ChangeMailLetter(account.Id, receiver.Id, (uint)damagedStateId, 3, now) == 21,
            "a malformed letter state is preserved without being interpreted as a valid transition");
        foreach (int id in new[] { damagedId, damagedStateId, normalId })
            Check(store.ClaimMail(account.Id, receiver.Id, template, archive, (uint)id, now).Error == 0,
                "display-only damage does not prevent claiming a valid owned package");
        Check(store.LoadCharacter(account.Id, receiver.Id, template, archive).State.Money == before.State.Money + 150,
            "all three valid packages pay their exact amounts");
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT sender_id,sender_name,length(text),created_utc,letter_state FROM native_mail WHERE id IN ($display,$state) ORDER BY id";
            cmd.Parameters.AddWithValue("$display", damagedId);
            cmd.Parameters.AddWithValue("$state", damagedStateId);
            using var rows = cmd.ExecuteReader();
            Check(rows.Read() && Equals(rows.GetValue(0), 0.5) && Equals(rows.GetValue(1), "old text")
                && rows.GetInt64(2) == 512 && rows.GetInt64(3) == 2147483648L
                && rows.Read() && rows.GetInt64(4) == 65536,
                "the raw malformed display fields stay unchanged after listing, rejected transition and successful claim");
        }
        Console.WriteLine("PASS mail: damaged display fields are isolated from neighboring mail and valid claims");
    }

    private static void VerifyLongExpiry(string path, CharacterTemplate template, long now)
    {
        var store = new LocalStore(path);
        var account = store.Login("mail-long-expiry", 20, 1);
        Check(store.Create(account, Encoding.ASCII.GetBytes("LongExpiry"), template) == 0, "create long-expiry fixture owner");
        var receiver = store.Characters(account.Id).Single();
        const long longExpiry = long.MaxValue;
        int longId, nearbyId, unlimitedId;
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var tx = db.BeginTransaction();
            int Insert(long expiry) => LocalStore.InsertMail(db, tx, receiver.Id, 0, Encoding.ASCII.GetBytes("Test"),
                Encoding.ASCII.GetBytes("Expiry fixture"), 50, null, checked((int)now), expiry);
            longId = Insert(longExpiry);
            nearbyId = Insert(now + 60);
            unlimitedId = Insert(0);
            tx.Commit();
        }

        NativeMailPage Page(long time) => store.MailPage(account.Id, receiver.Id, time, new NativeMailCursor(), false);
        void CheckPackage(PacketReader reader, int id, int duration)
        {
            Check(reader.I32() == id, "read each package in mailbox order");
            _ = reader.Dstr(29);
            _ = reader.Bytes(33); // money, item ID and ordinary item detail fields
            Check(reader.I32() == duration && reader.I32() == id, "mail display duration and package ID");
        }

        var page = Page(now);
        Check(page.Rows.Count == 3 && page.Rows[0].ExpiresUtc == longExpiry, "read the full stored long expiry alongside other mail");
        var list = new PacketReader(NativeMailPackets.List(page, now));
        Check(list.Byte() == 3 && list.Byte() == 0, "long expiry leaves later packages encodable");
        CheckPackage(list, longId, int.MaxValue);
        CheckPackage(list, nearbyId, 60);
        CheckPackage(list, unlimitedId, 0);

        var lastSecond = new PacketReader(NativeMailPackets.List(Page(longExpiry - 1), longExpiry - 1));
        Check(lastSecond.Byte() == 2 && lastSecond.Byte() == 0, "long-lived package stays visible until its exact expiry");
        CheckPackage(lastSecond, longId, 1);
        CheckPackage(lastSecond, unlimitedId, 0);
        Check(Page(longExpiry).Rows.Select(row => row.Id).SequenceEqual(new[] { unlimitedId }),
            "only unlimited mail remains at the exact long expiry");
        Console.WriteLine("PASS mail: long expiry preserves exact availability and bounds only its displayed duration");
    }

    private static void VerifyUnavailableAttachmentDefinition(NativePvfArchive archive, string directory,
        CharacterTemplate template, NativeItemDefinition item, DateTimeOffset now)
    {
        string path = Path.Combine(directory, "unavailable-definition.db");
        var store = new LocalStore(path);
        var sender = store.Login("mail-definition-sender", 20, 1);
        var receiver = store.Login("mail-definition-recipient", 20, 1);
        byte[] receiverName = Encoding.ASCII.GetBytes("DefRecipient");
        Check(store.Create(sender, Encoding.ASCII.GetBytes("DefinitionSender"), template) == 0
            && store.Create(receiver, receiverName, template) == 0, "create PVF mail fixture owners");
        var senderRole = store.Characters(sender.Id).Single();
        var receiverRole = store.Characters(receiver.Id).Single();
        var senderState = store.LoadCharacter(sender.Id, senderRole.Id, template, archive).State;
        var receiverState = store.LoadCharacter(receiver.Id, receiverRole.Id, template, archive).State;
        var stocked = LocalStore.InsertNativeItems(senderState, [(item.Id, 10)], NativeItemCatalog.For(archive)).State;
        Set(path, senderRole.Id, stocked with { Money = 10000 });
        var source = stocked.Items.Single(entry => entry.ItemId == item.Id);
        NativeMailSendRequest package = new(receiverName, 100, 0, checked((short)source.Slot),
            checked((uint)item.Id), 3, Encoding.ASCII.GetBytes("definition update"), 0);
        var sent = store.SendMail(sender.Id, senderRole.Id, template, archive, package, now, "before-update");
        Check(sent.Error == 0 && sent.PostalId > 0, "queue a package with a valid PVF attachment");

        string variant = Path.Combine(directory, "mail-attachment-unavailable.pvf");
        NativePvfFixture.Write(archive, variant, new Dictionary<string, byte[]>
        {
            [item.Resource] = NativePvfFixture.SetIntegerTags(archive, item.Resource,
                new Dictionary<string, int> { ["[stack limit]"] = 0 })
        });
        long second = now.ToUnixTimeSeconds();
        using (var unavailable = new NativePvfArchive(variant))
        {
            var deniedSend = store.SendMail(sender.Id, senderRole.Id, template, unavailable, package, now, "after-update");
            Check(deniedSend.Error == 23 && deniedSend.AttachmentIssue is { Code: "attachment-definition" }
                && JsonSerializer.Serialize(deniedSend.Loaded.State) == JsonSerializer.Serialize(sent.Loaded.State)
                && store.MailPending(receiver.Id, receiverRole.Id, second) == 1,
                "unavailable definition rejects sending before debit, removal or insertion");
            var deniedClaim = store.ClaimMail(receiver.Id, receiverRole.Id, template, unavailable, (uint)sent.PostalId, second);
            Check(deniedClaim.Error == 21 && deniedClaim.AttachmentIssue is { Code: "attachment-definition" } issue
                && issue.PostalId == sent.PostalId && !PostalClaimed(path, sent.PostalId)
                && JsonSerializer.Serialize(deniedClaim.Loaded.State) == JsonSerializer.Serialize(receiverState),
                "unavailable definition leaves the complete pending package and receiver balance intact");
            var goldMail = store.SendMail(sender.Id, senderRole.Id, template, unavailable,
                package with { Money = 50, ItemId = 0 }, now, "gold-after-update");
            Check(goldMail.Error == 0 && store.ClaimMail(receiver.Id, receiverRole.Id, template, unavailable,
                (uint)goldMail.PostalId, second).Error == 0, "unrelated gold-only mail still sends and claims");
        }

        string changedStoragePath = Path.Combine(directory, "mail-attachment-changed-storage.pvf");
        byte[] feedScript = NativePvfFixture.AppendCopiedSection(archive, item.Resource, "[stackable type]",
            [new(7, NativePvfFixture.StringIndex(archive, "[feed]"), null), new(2, 0, null)], archive.Read(item.Resource));
        var (table, tagIndex) = NativePvfFixture.AppendTableString(archive, "[packagable]");
        feedScript = NativePvfFixture.AppendNumericSetting(feedScript, tagIndex, 2, 0);
        feedScript = NativePvfFixture.AppendNumericSetting(feedScript, tagIndex, 4, BitConverter.SingleToUInt32Bits(1.75f));
        NativePvfFixture.Write(archive, changedStoragePath, new Dictionary<string, byte[]>
        {
            [item.Resource] = feedScript,
            ["stringtable.bin"] = table
        });
        var storedSender = store.LoadCharacter(sender.Id, senderRole.Id, template, archive).State;
        var storedReceiver = store.LoadCharacter(receiver.Id, receiverRole.Id, template, archive).State;
        int pending = store.MailPending(receiver.Id, receiverRole.Id, second);
        using (var changedStorage = new NativePvfArchive(changedStoragePath))
        {
            var definition = NativeItemCatalog.For(changedStorage).Get(item.Id);
            Check(definition.Packagable && definition.Stackable && definition.InventoryCategory == 7,
                "the updated attachment definition remains valid but requires specialized storage");
            var deniedSend = store.SendMail(sender.Id, senderRole.Id, template, changedStorage, package, now, "after-update");
            Check(deniedSend.Error == 23 && deniedSend.AttachmentIssue is { Code: "attachment-storage" }
                && JsonSerializer.Serialize(deniedSend.Loaded.State) == JsonSerializer.Serialize(storedSender)
                && store.MailPending(receiver.Id, receiverRole.Id, second) == pending,
                "changed storage rejects new ordinary mail before attachment and money are taken");
            var deniedClaim = store.ClaimMail(receiver.Id, receiverRole.Id, template, changedStorage, (uint)sent.PostalId, second);
            Check(deniedClaim.Error == 21 && deniedClaim.AttachmentIssue is { Code: "attachment-storage" } issue
                && issue.PostalId == sent.PostalId && !PostalClaimed(path, sent.PostalId)
                && JsonSerializer.Serialize(deniedClaim.Loaded.State) == JsonSerializer.Serialize(storedReceiver),
                "changed storage preserves the original package and reports a distinct cause from an invalid definition");
            var feedSender = store.Login("feed-sender", 20, 1);
            var feedReceiver = store.Login("feed-receiver", 20, 1);
            var feedName = "FeedReceiver"u8.ToArray();
            Check(store.Create(feedSender, "FeedSender"u8.ToArray(), template) == 0
                && store.Create(feedReceiver, feedName, template) == 0, "create owners of the isolated feed shipment");
            int from = store.Characters(feedSender.Id).Single().Id, to = store.Characters(feedReceiver.Id).Single().Id;
            var bag = store.LoadCharacter(feedSender.Id, from, template, changedStorage).State;
            Check(LocalStore.TryInsertCreatureSupply(bag, source with { Count = 5 }, definition, out bag, out int feedSlot),
                "stage a packagable feed in the creature inventory selected by the new PVF");
            Set(path, from, bag with { Money = 5000 });
            var singleFeed = new NativeMailSendRequest(feedName, 0, 7, checked((short)feedSlot), (uint)item.Id, 2, [], 0);
            var mailed = store.SendMail(feedSender.Id, from, template, changedStorage, singleFeed, now, "partial-feed");
            Check(mailed.Error == 0 && mailed.Loaded.State.Money == 4000 &&
                mailed.Loaded.State.Items.Single(i => i.Location == "creature").Count == 3, "send part of a creature stack");
            var batchFeed = new NativeMultiMailSendRequest(feedName, 0, [new(7, (short)feedSlot, (uint)item.Id, 3)], []);
            var emptied = store.SendMultiMail(feedSender.Id, from, template, changedStorage, batchFeed, now, "remaining-feed");
            Check(emptied.Error == 0 && emptied.ChangedSlots.Single() == ((byte)7, (short)feedSlot)
                && emptied.Loaded.State.Money == 3000 && !emptied.Loaded.State.Items.Any(i => i.Location == "creature"),
                "batch mail debits the remaining stack and retains its source space for the inventory update");
            var packages = store.MailPage(feedReceiver.Id, to, second, new NativeMailCursor(), false)
                .Rows.Where(m => m.Item != null).ToArray();
            Check(packages.Length == 2 && packages.All(m => m.Item!.Location == "creature"), "both feed shipments retain their destination space");
            foreach (var mail in packages)
                Check(store.ClaimMail(feedReceiver.Id, to, template, changedStorage, (uint)mail.Id, second).CreatureSlot == 189,
                    "claim the feed into the native creature inventory");
            Check(store.LoadCharacter(feedReceiver.Id, to, template, changedStorage).State.Items.Single(i => i.Location == "creature").Count == 5,
                "single and batch feed claims merge into the same persisted stack");
            using var resources = new NativePvfResources(changedStoragePath, 1);
            var letters = new NativeAuctionLetters(directory);
            var sellerBag = store.LoadCharacter(feedReceiver.Id, to, template, changedStorage).State;
            Set(path, to, sellerBag with { Money = 22000 });
            NativeGoldListingRequest listing = new(7, 189, item.Id, 4, -1, 200, 50, new byte[9]);
            var wrongSpace = store.RegisterGoldAuction(feedReceiver.Id, to, listing with { Space = 0 }, template,
                resources, letters, second, "wrong-feed-page");
            Check(wrongSpace.Error == 145 && wrongSpace.Loaded.State.Money == 22000,
                "a pet-page lot cannot be listed from the ordinary inventory");
            var posted = store.RegisterGoldAuction(feedReceiver.Id, to, listing, template, resources, letters, second, "feed-lot");
            Check(posted.Error == 0 && posted.Loaded.State.Money == 12000 &&
                posted.Loaded.State.Items.Single(i => i.Location == "creature").Count == 1,
                "the auction takes feed and its deposit atomically");
            var key = store.GoldAuctionListings(feedReceiver.Id, to).Single().AuctionId;
            const string auctionIndex = "etc/iteminfo.dat";
            var removedIndex = changedStorage.Read(auctionIndex);
            foreach (var token in changedStorage.Tokens(auctionIndex).Where((token, index) =>
                         index % 6 == 0 && token.Integer == item.Id))
                removedIndex = NativePvfFixture.ChangeToken(changedStorage, auctionIndex, token, 0, removedIndex);
            var delistedPath = Path.Combine(directory, "feed-delisted.pvf");
            NativePvfFixture.Write(changedStorage, delistedPath, new Dictionary<string, byte[]> { [auctionIndex] = removedIndex });
            using var delisted = new NativePvfResources(delistedPath, 2);
            var reopened = new LocalStore(path);
            var refused = reopened.RegisterGoldAuction(feedReceiver.Id, to, listing with { Count = 1 }, template,
                delisted, letters, second, "delisted-feed");
            Check(!delisted.Auction.Items.ContainsKey(item.Id) && !delisted.Auction.Items.ContainsKey(0) &&
                refused.Error == 145 && refused.Loaded.State.Money == 12000,
                "new registrations immediately respect removal from the auction index");
            NativeGoldPartialRequest oneFeed = new(50, 1, key, feedName);
            var refusedPurchase = reopened.BuyGoldAuctionQuantity(feedSender.Id, from, oneFeed, template,
                delisted, letters, second, "one-feed");
            Check(refusedPurchase.Error == 154 && refusedPurchase.Loaded.State.Money == 3000,
                "a new purchase uses the active item index and takes no money when the item is missing");
            var bought = reopened.BuyGoldAuctionQuantity(feedSender.Id, from, oneFeed, template,
                resources, letters, second, "one-feed");
            Check(bought.Error == 0 && bought.Loaded.State.Money == 2950, "purchase part of the pet-page lot");
            Check(reopened.CancelGoldAuction(feedReceiver.Id, to, key, delisted.Auction, letters, second).Error == 0,
                "the seller can recover the remaining escrow after removal from the auction index and store reopen");
            foreach (var (owner, character, count) in new[] { (feedSender, from, 1), (feedReceiver, to, 4) })
            {
                var parcel = store.MailPage(owner.Id, character, second + 3600, new NativeMailCursor(), false).Rows
                    .Single(m => m.Item != null && !m.Claimed);
                var delivered = store.ClaimMail(owner.Id, character, template, changedStorage, (uint)parcel.Id, second + 3600);
                Check(parcel.Item!.Location == "creature" && delivered.CreatureSlot == 189 &&
                    delivered.Loaded.State.Items.Single(i => i.Location == "creature").Count == count,
                    "the sale and cancellation each deliver their exact quantity to the pet page");
            }
            var bidListing = listing with { Count = 1, Price = 30, InstantPrice = 100 };
            Check(store.RegisterGoldAuction(feedReceiver.Id, to, bidListing, template, resources, letters,
                second, "legacy-feed").Error == 0, "register a lot for migration and timed settlement");
            var bidKey = store.GoldAuctionListings(feedReceiver.Id, to).Single().AuctionId;
            var bid = reopened.BidGoldAuction(feedSender.Id, from, new(40, bidKey, feedName), template,
                resources, letters, second, "legacy-bid");
            Check(bid.Error == 0 && bid.Loaded.State.Money == 2910, "accept and reserve an active bid");
            void RestoreOldEscrowFormat(byte[] lotKey)
            {
                using var db = new SqliteConnection($"Data Source={path}");
                db.Open();
                using var legacy = db.CreateCommand();
                legacy.CommandText = "DELETE FROM native_gold_auction_terms WHERE auction_id=$key";
                legacy.Parameters.AddWithValue("$key", lotKey);
                Check(legacy.ExecuteNonQuery() == 1, "recreate the pre-migration escrow");
            }
            RestoreOldEscrowFormat(bidKey);
            reopened.BindLegacyGoldAuctionTerms(resources, Console.WriteLine);
            reopened.BindLegacyGoldAuctionTerms(delisted, Console.WriteLine);
            var deniedBuyout = reopened.BidGoldAuction(feedSender.Id, from, new(100, bidKey, feedName), template,
                delisted, letters, second, "delisted-buyout");
            long end = second + NativeAuctionCatalog.LifetimeSeconds;
            Check(deniedBuyout.Error == 154 && deniedBuyout.Loaded.State.Money == 2910 &&
                reopened.SettleExpiredGoldBid(bidKey, end, delisted, letters).Count == 0 &&
                reopened.SettleExpiredGoldBid(bidKey, end + 1, delisted, letters).Count == 2 &&
                reopened.SettleExpiredGoldBid(bidKey, end + 1, delisted, letters).Count == 0,
                "migrated terms survive relisting rules changing and deliver the committed sale exactly once");
            var sellerMail = reopened.MailPage(feedReceiver.Id, to, end + 3600, new NativeMailCursor(), false);
            var payment = sellerMail.Rows.Single(mail => mail.Money == 10038);
            string registeredName = resources.Auction.Items[item.Id].Name;
            Check(payment.Text.AsSpan().SequenceEqual(letters.Sold(registeredName, 40, 10000, 2, 10038)) &&
                reopened.ClaimMail(feedReceiver.Id, to, template, changedStorage, (uint)payment.Id, end + 3600).Error == 0,
                "timed settlement returns the original name, proceeds and deposit in the seller's claimable letter");
            Check(reopened.RegisterGoldAuction(feedReceiver.Id, to, bidListing, template, resources, letters,
                end + 3600, "unmigrated-feed").Error == 0, "register a pre-migration cancellation sample");
            byte[] legacyKey = reopened.GoldAuctionListings(feedReceiver.Id, to).Single().AuctionId;
            RestoreOldEscrowFormat(legacyKey);
            reopened.BindLegacyGoldAuctionTerms(delisted, Console.WriteLine);
            Check(reopened.CancelGoldAuction(feedReceiver.Id, to, legacyKey, delisted.Auction, letters, end + 3600).Error == 0 &&
                reopened.MailPage(feedReceiver.Id, to, end + 7200, new NativeMailCursor(), false).Rows.Any(mail =>
                    mail.Item?.ItemId == item.Id && !mail.Claimed && mail.Text.AsSpan().SequenceEqual(letters.ItemLetter(5, registeredName))),
                "a legacy escrow missing from the current catalog retains the cancellation name in its saved expiry letter");
        }

        int oldSlot = Enumerable.Range(9, 40).First(slot => storedReceiver.Items.All(entry => entry.Location != "main" || entry.Slot != slot));
        var oldItem = source with { Slot = oldSlot, Count = 1, Stackable = false, StackLimit = 1 };
        var receiverWithOldItem = storedReceiver with { Items = [..storedReceiver.Items, oldItem] };
        Set(path, receiverRole.Id, receiverWithOldItem);
        var deniedMixedClaim = store.ClaimMail(receiver.Id, receiverRole.Id, template, archive, (uint)sent.PostalId, second);
        var afterMixedClaim = new LocalStore(path).LoadCharacter(receiver.Id, receiverRole.Id, template, archive).State;
        Check(deniedMixedClaim.Error == 21 && deniedMixedClaim.AttachmentIssue is { Code: "attachment-storage" }
            && deniedMixedClaim.Slots.Count == 0 && !PostalClaimed(path, sent.PostalId)
            && JsonSerializer.Serialize(afterMixedClaim) == JsonSerializer.Serialize(receiverWithOldItem),
            "claim preserves legacy inventory and pending money when the receiver owns the same item ID with different stackability");
        Set(path, receiverRole.Id, storedReceiver);
        var recovered = store.ClaimMail(receiver.Id, receiverRole.Id, template, archive, (uint)sent.PostalId, second);
        Check(recovered.Error == 0 && recovered.Loaded.State.Money == receiverState.Money + 150
            && recovered.Loaded.State.Items.Where(entry => entry.ItemId == item.Id).Sum(entry => entry.Count) == 3
            && store.ClaimMail(receiver.Id, receiverRole.Id, template, archive, (uint)sent.PostalId, second).Error == 21,
            "restoring the previous PVF definition makes the entire package claimable exactly once");
        Check(store.SendMail(sender.Id, senderRole.Id, template, archive, package, now, "after-update").Error == 0,
            "failed send does not reserve a receipt reference after the definition is restored");
        Console.WriteLine("PASS mail: unavailable PVF attachment rejects send and claim without affecting neighboring mail");
    }

    private static void VerifyDamagedAttachments(NativePvfArchive archive, string path, CharacterTemplate template,
        NativeItemDefinition candidate, DateTimeOffset now)
    {
        var store = new LocalStore(path); var account = store.Login("damaged-mail", 20, 1);
        Check(store.Create(account, Encoding.ASCII.GetBytes("DamagedMail"), template) == 0, "create damaged-mail fixture owner");
        var receiver = store.Characters(account.Id).Single(); var before = store.LoadCharacter(account.Id, receiver.Id, template, archive);
        var validItem = NativeItemFactory.Standalone.CreateDefault(candidate, 2, 0) with { Location = "mail" };
        string[] malformed = ["invalid active attachment", "null", "{}", JsonSerializer.Serialize(validItem with { Durability = -1 }),
            JsonSerializer.Serialize(validItem with { Count = 0 })];
        var badIds = new List<int>(); int goodId;
        object[] invalidAmounts = [1.5, (long)int.MaxValue + 1, "invalid amount"];
        var invalidAmountIds = new List<int>();
        object[] invalidExpiries = [now.ToUnixTimeSeconds() + 60.5, -1L, "invalid expiry"];
        var invalidExpiryIds = new List<int>();
        object[] invalidClaimStatuses = [0.5, 2L, "invalid claim status"];
        var invalidClaimIds = new List<int>();
        string validItemDocument = JsonSerializer.Serialize(validItem);
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var tx = db.BeginTransaction();
            foreach (string document in malformed)
            {
                using var cmd = db.CreateCommand(); cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO native_mail(receiver_id,sender_id,sender_name,text,money,item,created_utc,expires_utc)
                    VALUES($id,0,X'54657374',X'64616D61676564206C6574746572',137,$item,$now,0);
                    SELECT last_insert_rowid();
                    """;
                cmd.Parameters.AddWithValue("$id", receiver.Id); cmd.Parameters.AddWithValue("$item", document);
                cmd.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds()); badIds.Add(checked((int)(long)cmd.ExecuteScalar()!));
            }
            foreach (var amount in invalidAmounts)
            {
                using var cmd = db.CreateCommand(); cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO native_mail(receiver_id,sender_id,sender_name,text,money,item,created_utc,expires_utc)
                    VALUES($id,0,X'54657374',X'64616D61676564206C6574746572',$amount,$item,$now,0);
                    SELECT last_insert_rowid();
                    """;
                cmd.Parameters.AddWithValue("$id", receiver.Id);
                cmd.Parameters.AddWithValue("$amount", amount);
                cmd.Parameters.AddWithValue("$item", validItemDocument);
                cmd.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
                int id = checked((int)(long)cmd.ExecuteScalar()!);
                invalidAmountIds.Add(id);
                badIds.Add(id);
            }
            foreach (var expiry in invalidExpiries)
            {
                using var cmd = db.CreateCommand(); cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO native_mail(receiver_id,sender_id,sender_name,text,money,item,created_utc,expires_utc)
                    VALUES($id,0,X'54657374',X'64616D61676564206C6574746572',137,$item,$now,$expiry);
                    SELECT last_insert_rowid();
                    """;
                cmd.Parameters.AddWithValue("$id", receiver.Id);
                cmd.Parameters.AddWithValue("$item", validItemDocument);
                cmd.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
                cmd.Parameters.AddWithValue("$expiry", expiry);
                int id = checked((int)(long)cmd.ExecuteScalar()!);
                invalidExpiryIds.Add(id);
                badIds.Add(id);
            }
            foreach (var status in invalidClaimStatuses)
            {
                int id = LocalStore.InsertMail(db, tx, receiver.Id, 0, "Test"u8.ToArray(),
                    "Malformed claim status"u8.ToArray(), 137, validItem, now.ToUnixTimeSeconds(), 0);
                using var cmd = db.CreateCommand(); cmd.Transaction = tx;
                cmd.CommandText = """
                    PRAGMA ignore_check_constraints=ON;
                    UPDATE native_mail SET claimed=$status WHERE id=$id;
                    PRAGMA ignore_check_constraints=OFF;
                    """;
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$status", status);
                cmd.ExecuteNonQuery();
                invalidClaimIds.Add(id);
                badIds.Add(id);
            }
            goodId = LocalStore.InsertMail(db, tx, receiver.Id, 0, Encoding.ASCII.GetBytes("Test"),
                Encoding.ASCII.GetBytes("valid letter"), 211, validItem, checked((int)now.ToUnixTimeSeconds()), 0);
            using var padding = db.CreateCommand(); padding.Transaction = tx;
            padding.CommandText = """
                WITH RECURSIVE sequence(n) AS (SELECT 1 UNION ALL SELECT n+1 FROM sequence WHERE n<$padding)
                INSERT INTO native_mail(receiver_id,sender_id,sender_name,text,money,created_utc,expires_utc)
                SELECT $id,0,X'54657374',X'706167696E67206C6574746572',0,$now,0 FROM sequence;
                """;
            padding.Parameters.AddWithValue("$id", receiver.Id); padding.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
            padding.Parameters.AddWithValue("$padding", 22 - badIds.Count);
            padding.ExecuteNonQuery(); tx.Commit();
        }
        var cursor = new NativeMailCursor();
        Check(store.MailPending(account.Id, receiver.Id, now.ToUnixTimeSeconds()) == 23,
            "pending count keeps mail-row semantics even when an attachment is damaged");
        var page = store.MailPage(account.Id, receiver.Id, now.ToUnixTimeSeconds(), cursor, false);
        Check(page.Rows.Count == 20 && page.Pending == 3 && cursor.LastId == page.Rows[^1].Id
            && page.Issues.Select(issue => issue.PostalId).SequenceEqual(badIds)
            && page.Issues.Where(issue => issue.Code == "attachment-money").Select(issue => issue.PostalId).SequenceEqual(invalidAmountIds)
            && page.Issues.Where(issue => issue.Code == "attachment-expiry").Select(issue => issue.PostalId).SequenceEqual(invalidExpiryIds)
            && page.Issues.Where(issue => issue.Code == "attachment-claimed").Select(issue => issue.PostalId).SequenceEqual(invalidClaimIds)
            && page.Issues.All(issue => issue.ReceiverId == receiver.Id && issue.Message.Length > 0)
            && page.Rows.Where(row => badIds.Contains(row.Id)).All(row => row.Item == null && row.Money == 0
                && row.LetterState != 0 && !LocalStore.MailAttachmentAvailable(row, now.ToUnixTimeSeconds())),
            "bad attachments report their row IDs, preserve letters and suppress the complete money/item package");
        var wire = new PacketReader(NativeMailPackets.List(page, now.ToUnixTimeSeconds()));
        Check(wire.Byte() == 1 && wire.Byte() == 0 && wire.I32() == goodId,
            "one damaged row cannot block reading or encoding a later valid mail package");
        var next = store.MailPage(account.Id, receiver.Id, now.ToUnixTimeSeconds(), cursor, true);
        Check(next.Rows.Count == 3 && next.Pending == 0 && next.Rows[0].Id > page.Rows[^1].Id && next.Issues.Count == 0
            && store.MailPending(account.Id, receiver.Id, now.ToUnixTimeSeconds(), cursor) == 0,
            "keyset paging advances beyond damaged rows without repeating them or miscounting the remaining rows");
        foreach (int badId in badIds)
        {
            var denied = store.ClaimMail(account.Id, receiver.Id, template, archive, checked((uint)badId), now.ToUnixTimeSeconds());
            Check(denied.Error == 21 && denied.Slots.Count == 0
                && (invalidClaimIds.Contains(badId) ? denied.AttachmentIssue?.Code == "attachment-claimed" : !PostalClaimed(path, badId))
                && (!invalidExpiryIds.Contains(badId) || denied.AttachmentIssue?.Code == "attachment-expiry")
                && JsonSerializer.Serialize(denied.Loaded.State) == JsonSerializer.Serialize(before.State),
                "claiming a damaged item cannot independently pay its attached money or consume its claim flag");
        }
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT item,money,claimed FROM native_mail WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", badIds[0]); using var row = cmd.ExecuteReader();
            Check(row.Read() && row.GetString(0) == malformed[0] && row.GetInt32(1) == 137 && !row.GetBoolean(2),
                "damaged attachment data and money remain intact for repair rather than being silently erased");
        }
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT money FROM native_mail WHERE id=$id";
            var id = cmd.Parameters.Add("$id", SqliteType.Integer);
            for (int index = 0; index < invalidAmountIds.Count; index++)
            {
                id.Value = invalidAmountIds[index];
                Check(Equals(cmd.ExecuteScalar(), invalidAmounts[index]), "refusal keeps the original damaged amount on disk");
            }
            cmd.CommandText = "SELECT expires_utc,money,item,claimed FROM native_mail WHERE id=$id";
            for (int index = 0; index < invalidExpiryIds.Count; index++)
            {
                id.Value = invalidExpiryIds[index];
                using var row = cmd.ExecuteReader();
                Check(row.Read() && Equals(row.GetValue(0), invalidExpiries[index]) && row.GetInt32(1) == 137
                    && row.GetString(2) == validItemDocument && !row.GetBoolean(3),
                    "refusal keeps invalid expiry, money and attachment data on disk");
            }
            cmd.CommandText = "SELECT claimed,money,item,text FROM native_mail WHERE id=$id";
            for (int index = 0; index < invalidClaimIds.Count; index++)
            {
                id.Value = invalidClaimIds[index];
                using var row = cmd.ExecuteReader();
                Check(row.Read() && Equals(row.GetValue(0), invalidClaimStatuses[index]) && row.GetInt32(1) == 137
                    && row.GetString(2) == validItemDocument && ((byte[])row.GetValue(3)).AsSpan().SequenceEqual("Malformed claim status"u8),
                    "refusal keeps invalid claim status, letter, money and attachment data on disk");
            }
        }
        var good = store.ClaimMail(account.Id, receiver.Id, template, archive, checked((uint)goodId), now.ToUnixTimeSeconds());
        Check(good.Error == 0 && good.Loaded.State.Money == before.State.Money + 211
            && good.Loaded.State.Items.Where(item => item.ItemId == candidate.Id).Sum(item => item.Count) == 2
            && badIds.Where(id => !invalidClaimIds.Contains(id)).All(id => !PostalClaimed(path, id)),
            "valid neighboring mail still credits its own money and item atomically while damaged rows remain untouched");
        var reloaded = store.MailPage(account.Id, receiver.Id, now.ToUnixTimeSeconds(), new NativeMailCursor(), false);
        Check(reloaded.Issues.Select(issue => issue.PostalId).SequenceEqual(badIds),
            "full reload continues to identify the same preserved damaged records");
        Console.WriteLine("PASS mail: damaged attachment isolation, complete package rejection, diagnostics, stable paging and neighboring claim");
    }

    private static void VerifyAttachmentMetadata(NativePvfArchive archive, string path,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, NativeItemDefinition candidate, DateTimeOffset now)
    {
        var store = new LocalStore(path);
        foreach (byte job in templates.Keys.Order())
        {
            var template = templates[job]; var account = store.Login($"metadata-sender-{job}", 20, 1);
            var target = store.Login($"metadata-recipient-{job}", 20, 1);
            var receiverName = Encoding.ASCII.GetBytes($"MetaReceiver{job}");
            Check(store.Create(account, Encoding.ASCII.GetBytes($"MetaSender{job}"), template) == 0
                && store.Create(target, receiverName, template) == 0, "create isolated attachment-metadata owners");
            var sender = store.Characters(account.Id).Single(); var receiver = store.Characters(target.Id).Single();
            var senderBase = store.LoadCharacter(account.Id, sender.Id, template, archive).State;
            var receiverBase = store.LoadCharacter(target.Id, receiver.Id, template, archive).State;
            int sourceSlot = candidate.StorageSlots(senderBase.InventoryCapacity)
                .First(slot => !senderBase.Items.Any(item => item.Location == "main" && item.Slot == slot));
            int targetSlot = candidate.StorageSlots(receiverBase.InventoryCapacity)
                .First(slot => !receiverBase.Items.Any(item => item.Location == "main" && item.Slot == slot));
            var plain = NativeItemFactory.Standalone.CreateDefault(candidate, 3, sourceSlot);
            (string Name, WorldItem Item)[] variants =
            [
                ("ordinary", plain),
                ("expiry-data", plain with { Durability = 123 }),
                ("additional-data", plain with { AdditionalInfo = 97 }),
                ("identity-data", plain with { Count = 1, Identity = new(7, checked((int)now.ToUnixTimeSeconds()), 19) })
            ];
            foreach (var (name, attachment) in variants)
            {
                int transferred = name == "identity-data" ? 1 : 2;
                var receivingStack = plain with { Slot = targetSlot, Count = 5 };
                var senderBefore = senderBase with { Money = 100000,
                    Items = [..senderBase.Items.Where(item => item.ItemId != candidate.Id), attachment] };
                var receiverBefore = receiverBase with { Money = 10000,
                    Items = [..receiverBase.Items.Where(item => item.ItemId != candidate.Id), receivingStack] };
                Set(path, sender.Id, senderBefore); Set(path, receiver.Id, receiverBefore);
                var request = new NativeMailSendRequest(receiverName, 137, 0, checked((short)sourceSlot),
                    (uint)candidate.Id, transferred, Encoding.ASCII.GetBytes("metadata transfer"), 0);
                var sent = store.SendMail(account.Id, sender.Id, template, archive, request, now, name);
                Check(sent.Error == 0 && sent.Loaded.State.Items.Where(item => item.ItemId == candidate.Id).Sum(item => item.Count)
                    == attachment.Count - transferred,
                    $"job{job}: send {name} metadata without duplicating the sender's quantity");
                var claimed = store.ClaimMail(target.Id, receiver.Id, template, archive, (uint)sent.PostalId, now.ToUnixTimeSeconds());
                var stacks = claimed.Loaded.State.Items.Where(item => item.ItemId == candidate.Id).ToArray();
                Check(claimed.Error == 0 && claimed.Loaded.State.Money == 10137 && stacks.Sum(item => item.Count) == 5 + transferred,
                    $"job{job}: {name} claim conserves item quantity and credits its money once");
                if (name == "ordinary")
                    Check(stacks.Length == 1 && stacks.Single().Slot == targetSlot && stacks.Single().Count == 7,
                        $"job{job}: ordinary equal-metadata attachments still merge into their existing stack");
                else
                {
                    var inserted = stacks.Single(item => item.Slot != targetSlot);
                    Check(stacks.Length == 2 && stacks.Single(item => item.Slot == targetSlot) == receivingStack
                        && inserted.Count == transferred && inserted.Durability == attachment.Durability
                        && inserted.AdditionalInfo == attachment.AdditionalInfo && inserted.Attributes == attachment.Attributes
                        && inserted.SealState == attachment.SealState && inserted.Identity == attachment.Identity,
                        $"job{job}: differing {name} occupies a separate stack and preserves both records' metadata");
                }
                var replay = new LocalStore(path).ClaimMail(target.Id, receiver.Id, template, archive,
                    (uint)sent.PostalId, now.ToUnixTimeSeconds());
                Check(replay.Error == 21 && JsonSerializer.Serialize(replay.Loaded.State) == JsonSerializer.Serialize(claimed.Loaded.State),
                    $"job{job}: {name} replay cannot credit money or duplicate either stack");
            }

            var slots = candidate.StorageSlots(receiverBase.InventoryCapacity).ToArray();
            var outgoing = plain with { Durability = 123 };
            var fullStacks = slots.Select((slot, index) => plain with { Slot = slot,
                Count = index == 0 ? candidate.StackLimit - 1 : 5, Durability = index == 0 ? 123 : 0 }).ToArray();
            var fullBefore = receiverBase with { Money = 10000,
                Items = [..receiverBase.Items.Where(item => item.Location != "main" || !slots.Contains(item.Slot)), ..fullStacks] };
            Set(path, sender.Id, senderBase with { Money = 100000,
                Items = [..senderBase.Items.Where(item => item.ItemId != candidate.Id), outgoing] });
            Set(path, receiver.Id, fullBefore);
            var fullRequest = new NativeMailSendRequest(receiverName, 137, 0, checked((short)sourceSlot),
                (uint)candidate.Id, 2, Encoding.ASCII.GetBytes("full metadata transfer"), 0);
            var fullSent = store.SendMail(account.Id, sender.Id, template, archive, fullRequest, now, "full-metadata");
            Check(fullSent.Error == 0, "send mixed-metadata capacity fixture");
            var fullClaim = store.ClaimMail(target.Id, receiver.Id, template, archive, (uint)fullSent.PostalId, now.ToUnixTimeSeconds());
            Check(fullClaim.Error == 4 && JsonSerializer.Serialize(fullClaim.Loaded.State) == JsonSerializer.Serialize(fullBefore)
                && JsonSerializer.Serialize(new LocalStore(path).LoadCharacter(target.Id, receiver.Id, template, archive).State)
                    == JsonSerializer.Serialize(fullBefore)
                && !PostalClaimed(path, fullSent.PostalId),
                $"job{job}: incompatible full stacks reject after partial preflight without losing metadata, quantity, money or claimability");
            int releasedSlot = slots[^1];
            Set(path, receiver.Id, fullBefore with { Items = fullBefore.Items.Where(item => item.Location != "main" || item.Slot != releasedSlot).ToArray() });
            var firstStackFull = store.ClaimMail(target.Id, receiver.Id, template, archive, (uint)fullSent.PostalId, now.ToUnixTimeSeconds());
            Check(firstStackFull.Error == 4 && !PostalClaimed(path, fullSent.PostalId) && firstStackFull.Loaded.State.Money == 10000,
                $"job{job}: another empty slot cannot split a parcel across a nearly full matching stack");
            var space = firstStackFull.Loaded.State;
            Set(path, receiver.Id, space with { Items = space.Items.Select(item =>
                item.Location == "main" && item.Slot == slots[0] ? item with { Count = candidate.StackLimit - 2 } : item).ToArray() });
            var retried = store.ClaimMail(target.Id, receiver.Id, template, archive, (uint)fullSent.PostalId, now.ToUnixTimeSeconds());
            var retained = retried.Loaded.State.Items.Single(item => item.Location == "main" && item.Slot == slots[0]);
            Check(retried.Error == 0 && retried.Loaded.State.Money == 10137
                && retained.Count == candidate.StackLimit && retained.Durability == 123
                && !retried.Loaded.State.Items.Any(item => item.Location == "main" && item.Slot == releasedSlot)
                && retained.AdditionalInfo == outgoing.AdditionalInfo && retained.Identity == outgoing.Identity
                && retried.Slots.SequenceEqual([0, slots[0]]) && PostalClaimed(path, fullSent.PostalId),
                $"job{job}: freeing room in the matching stack delivers the whole parcel and attached money once");
        }
        Console.WriteLine("PASS all12 jobs: mail preserves differing stack metadata, compatible merges, full-capacity rollback and retry");
    }

    private static bool PostalClaimed(string path, int id)
    {
        using var db = new SqliteConnection($"Data Source={path}"); db.Open(); using var command = db.CreateCommand();
        command.CommandText = "SELECT claimed FROM native_mail WHERE id=$id"; command.Parameters.AddWithValue("$id", id);
        return Convert.ToBoolean(command.ExecuteScalar());
    }

    private static void CheckPagedMailbox(LocalStore store, string path, int accountId, int receiverId, DateTimeOffset now)
    {
        long second = now.ToUnixTimeSeconds();
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO native_mail(receiver_id,sender_id,sender_name,text,money,item,created_utc,expires_utc,claimed,letter_state)
                VALUES ($id,0,X'54657374',X'54657374',0,'invalid discarded data',$now,$expired,1,0);
                WITH RECURSIVE sequence(n) AS (SELECT 1 UNION ALL SELECT n+1 FROM sequence WHERE n<42)
                INSERT INTO native_mail(receiver_id,sender_id,sender_name,text,money,created_utc,expires_utc)
                SELECT $id,0,X'54657374',X'54657374',0,$now,0 FROM sequence;
                """;
            cmd.Parameters.AddWithValue("$id", receiverId);
            cmd.Parameters.AddWithValue("$now", second);
            cmd.Parameters.AddWithValue("$expired", second - 1);
            cmd.ExecuteNonQuery();
        }
        var cursor = new NativeMailCursor();
        int initial = store.MailPending(accountId, receiverId, second);
        Check(initial >= 42, "pending count ignores unreadable expired history");
        var first = store.MailPage(accountId, receiverId, second, cursor, false);
        Check(first.Rows.Count == 20 && first.Pending == initial - 20
            && store.MailPending(accountId, receiverId, second, cursor) == first.Pending,
            "first page and alarm agree without consuming the cursor");
        var next = store.MailPage(accountId, receiverId, second, cursor, true);
        var last = store.MailPage(accountId, receiverId, second, cursor, true);
        Check(next.Rows.Count == 20 && last.Rows.Count == initial - 40 && last.Pending == 0
            && first.Rows[^1].Id < next.Rows[0].Id && next.Rows[^1].Id < last.Rows[0].Id,
            "keyset paging returns ordered, disjoint rows and the final remainder");
        Check(store.MailPage(accountId, receiverId, second, cursor, false).Rows.Select(row => row.Id)
            .SequenceEqual(first.Rows.Select(row => row.Id)), "full reload resets the mailbox cursor");
    }
    private static void VerifySavedLetterPagination(string path, CharacterTemplate template, long now)
    {
        var store = new LocalStore(path);
        var account = store.Login("saved-letter-pagination", 20, 1);
        Check(store.Create(account, "SavedLetterPage"u8.ToArray(), template) == 0, "create saved-letter pagination owner");
        int receiverId = store.Characters(account.Id).Single().Id;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        int Delivery(SqliteTransaction tx, int money, long expiry) => LocalStore.InsertMail(db, tx,
            receiverId, 0, "Fixture"u8.ToArray(), "Mailbox text"u8.ToArray(), money, null, now - 10, expiry);

        var retained = new List<int>();
        var deliveries = new List<int>();
        int linked = 0;
        using (var tx = db.BeginTransaction())
        {
            using var saveLetter = db.CreateCommand();
            saveLetter.Transaction = tx;
            saveLetter.CommandText = "UPDATE native_mail SET letter_state=3 WHERE id=$id";
            var id = saveLetter.Parameters.Add("$id", SqliteType.Integer);
            for (int i = 0; i < 11; i++)
            {
                bool activePackage = i == 4;
                int mail = Delivery(tx, activePackage ? 12 : 0, activePackage ? now + 60 : now - 1);
                id.Value = mail;
                Check(saveLetter.ExecuteNonQuery() == 1, "seed a retained letter");
                retained.Add(mail);
                if (activePackage) linked = mail;
            }
            deliveries.Add(linked);
            for (int i = 0; i < 20; i++) deliveries.Add(Delivery(tx, i == 19 ? 0 : 1, now + 60));
            tx.Commit();
        }

        var cursor = new NativeMailCursor();
        Check(store.MailPending(account.Id, receiverId, now) == 21, "saved-only letters do not enter the pending delivery count");
        var first = store.MailPage(account.Id, receiverId, now, cursor, false);
        Check(first.Rows.Select(row => row.Id).SequenceEqual(deliveries.Take(20))
            && first.SavedLetters.Select(row => row.Id).SequenceEqual(retained.Take(10))
            && first.Rows.Any(row => row.Id == linked && LocalStore.MailAttachmentAvailable(row, now))
            && first.SavedLetters.Any(row => row.Id == linked)
            && cursor.LastId == deliveries[19] && first.Pending == 1,
            "the first page fits 20 delivery identities and a separate capped set of retained letters, with a linked parcel in both");

        int arrived;
        using (var tx = db.BeginTransaction())
        {
            arrived = Delivery(tx, 6, now + 60);
            tx.Commit();
        }
        Check(store.MailPending(account.Id, receiverId, now, cursor) == 2,
            "the ordered pending count includes a new delivery arriving between pages");
        var next = store.MailPage(account.Id, receiverId, now, cursor, true);
        Check(next.Rows.Select(row => row.Id).SequenceEqual(new[] { deliveries[^1], arrived })
            && next.Rows[0].LetterState == 1 && !LocalStore.MailAttachmentAvailable(next.Rows[0], now)
            && next.SavedLetters.Select(row => row.Id).SequenceEqual(retained.Take(10))
            && next.Pending == 0 && cursor.LastId == arrived,
            "the continuation reaches the ordinary text and new package while retained letter identities remain available");
        var empty = store.MailPage(account.Id, receiverId, now, cursor, true);
        Check(empty.Rows.Count == 0 && cursor.LastId == arrived
            && empty.SavedLetters.Select(row => row.Id).SequenceEqual(retained.Take(10)),
            "retained letters by themselves do not change the delivery cursor");
        Console.WriteLine("PASS mail: retained letters are capped and read independently of delivery paging and pending counts");
    }

    private static void Set(string path, int id, WorldState state)
    {
        using var db = new SqliteConnection($"Data Source={path}"); db.Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id", id); cmd.Parameters.AddWithValue("$doc", JsonSerializer.Serialize(state));
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("mail fixture state");
    }
    private static void Check(bool value, string step)
    { if (!value) throw new InvalidDataException("Native mail selftest: " + step); }
}
