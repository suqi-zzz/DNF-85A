using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

/// <summary>Exercise client-shaped empty-main-slot unequip and ACK-only skill moves.</summary>
internal static class NativeTownSlotWireSelfTest
{
    private sealed class FixedShopTime(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class MailboxAlarmLog : StringWriter
    {
        private readonly TaskCompletionSource<string> _failure = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task<string> WaitForFailure(CancellationToken token) =>
            _failure.Task.WaitAsync(TimeSpan.FromSeconds(10), token);

        public override void WriteLine(string? value)
        {
            base.WriteLine(value);
            if (value != null && value.Contains("MAIL_ALARM unavailable ", StringComparison.Ordinal))
                _failure.TrySetResult(value);
        }
    }

    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        var database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var skillCatalog = NativeSkillCatalog.For(archive);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        using var log = new MailboxAlarmLog();
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        foreach (byte job in templates.Keys.Order())
        {
            string login = $"town-slots-{job}";
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"Slots{job}"), templates[job]) == 0,
                $"job {job}: create native slot fixture");
            var character = store.Characters(account.Id).Single();
            LoadedCharacter Load() => new LocalStore(database).LoadCharacter(account.Id, character.Id, templates[job], archive);
            var initial = Load();
            var weapon = initial.State.Items.Single(item => item.Location == "equipment" && item.Slot == 11);
            var active = initial.State.Skills.First(skill => skillCatalog.Get(job, skill.Id).Active);
            byte extension = checked((byte)Enumerable.Range(198, 6).First(slot => !initial.State.Skills.Any(skill => skill.Slot == slot)));
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            try
            {
                await client.Login(login); await client.Select(); await Barrier(client);
                // Client 570B70 applies ordinary wear/unwear through 0 -> 3.
                // An empty MAIN slot exchanges with the currently worn item.
                var remove = new InventoryMoveRequest(0, 9, 0, 0, 3, 11, checked((uint)weapon.ItemId), 0, 0, 0);
                for (int repeat = 0; repeat < 2; repeat++)
                {
                    await Move(remove, true);
                    var removed = Load();
                    var stored = removed.State.Items.Single(item => item.ItemId == weapon.ItemId);
                    Check(stored == weapon with { Location = "main", Slot = 9 }
                        && !removed.State.Items.Any(item => item.Location == "equipment" && item.Slot == 11),
                        $"job {job}: empty source removes the actual equipped item without changing GUID/grade/durability");
                    string snapshot = JsonSerializer.Serialize(removed);
                    await Move(remove, false);
                    Check(JsonSerializer.Serialize(Load()) == snapshot, $"job {job}: stale remove cannot duplicate an item");
                    await Move(remove with { SourceItem = checked((uint)weapon.ItemId), DestinationItem = 0 }, true);
                    var equippedSnapshot = JsonSerializer.Serialize(Load());
                    await Move(remove with { SourceSlot = 49 }, false);
                    Check(JsonSerializer.Serialize(Load()) == equippedSnapshot, $"job {job}: a worn item cannot be moved to a locked slot");
                    Check(Load().State.Items.Single(item => item.ItemId == weapon.ItemId) == weapon,
                        $"job {job}: the same native shape wears the item again and survives reopening SQLite");
                }

                for (int repeat = 0; repeat < 3; repeat++)
                {
                    byte from = repeat % 2 == 0 ? active.Slot : extension;
                    byte to = repeat % 2 == 0 ? extension : active.Slot;
                    if (job == 11 && repeat == 0)
                    {
                        string savedBefore = JsonSerializer.Serialize(Load());
                        using var failureDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
                        failureDb.Open();
                        using var trigger = failureDb.CreateCommand();
                        trigger.CommandText = FormattableString.Invariant($"""
                            CREATE TRIGGER town_slot_save_failure BEFORE UPDATE ON character_world_state
                            WHEN OLD.character_id = {character.Id}
                            BEGIN SELECT RAISE(ABORT,'isolated skill slot write failure'); END
                            """);
                        trigger.ExecuteNonQuery();
                        try
                        {
                            await client.Send(28, [0, from, to]);
                            var failed = await client.ReadUntil(1, 28);
                            await Barrier(client);
                            Check(failed.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 1 })
                                && JsonSerializer.Serialize(Load()) == savedBefore,
                                "a failed skill slot write returns the existing error and preserves all saved state");
                        }
                        finally
                        {
                            trigger.CommandText = "DROP TRIGGER town_slot_save_failure";
                            trigger.ExecuteNonQuery();
                        }
                    }
                    int first = client.Seen.Count;
                    await client.Send(28, [0, from, to]);
                    var ack = await client.ReadUntil(1, 28); await Barrier(client);
                    Check(ack.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 1, unchecked((byte)initial.State.SkillTreeIndex), from, to }),
                        $"job {job}: native CMD28 ACK carries exactly the skill swap");
                    Check(!client.Seen.Skip(first).Any(packet => packet.Class == 0
                        && packet.Id is (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO
                            or (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST
                            or (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO),
                        $"job {job}: moving a skill does not rebuild all skills, inventory or actor");
                    var current = Load();
                    Check(current.State.Skills.Single(skill => skill.Id == active.Id) == active with { Slot = to }
                        && current.State.Sp == initial.State.Sp && current.State.Sfp == initial.State.Sfp
                        && current.State.Items.OrderBy(item => item.Slot).SequenceEqual(initial.State.Items.OrderBy(item => item.Slot)),
                        $"job {job}: repeated real encrypted skill moves preserve points, levels and inventory");
                }

                async Task Move(InventoryMoveRequest request, bool success)
                {
                    int first = client.Seen.Count;
                    await client.Send(19, Encode(request));
                    var ack = await client.ReadUntil(1, 19); await Barrier(client);
                    Check(success
                        ? ack.Body.AsSpan(0, 11).SequenceEqual(InventoryPackets.MoveResult(request, 0, request.DestinationSlot))
                        : ack.Body[0] == 0,
                        $"job {job}: actual CMD19 {(success ? "success" : "rejection")} preserves its native ACK");
                    Check(!client.Seen.Skip(first).Any(packet => packet.Class == 0
                        && (packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST
                            || packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO
                            || packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO && packet.Body[0] == 1)),
                        $"job {job}: native equipment swap emits no full inventory/Detail/skills replacement");
                    if (success)
                    {
                        var packets = client.Seen.Skip(first).ToArray();
                        int minimum = Array.FindIndex(packets, packet => packet.Class == 0
                            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO && packet.Body[0] == 0);
                        int response = Array.FindIndex(packets, packet => packet.Class == 1 && packet.Id == 19);
                        Check(minimum >= 0 && minimum < response,
                            $"job {job}: original town send_equip publishes appearance before its command ACK");
                    }
                }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
            {
                throw new InvalidDataException($"Town slot wire regression failed job={job}; log={log}", error);
            }
        }
        Console.WriteLine("PASS all 12 jobs: encrypted empty-main-slot unequip/wear, stale identity and locked-slot rejection, native appearance/ACK order and repeated skill swaps without full refresh or point changes");
        await VerifyMissingShopDefinition(archive, Path.Combine(directory, "missing-shop-definition"), templates[11], channel, timeout.Token);
        await VerifyMailboxWriteFailures(archive, database, store, host, log, templates[11], channel, timeout.Token);
    }

    private static async Task VerifyMailboxWriteFailures(NativePvfArchive archive, string database,
        LocalStore store, ServerHost host, MailboxAlarmLog log, CharacterTemplate template, ChannelDefinition channel, CancellationToken token)
    {
        const ushort sendCommand = (ushort)CommandType.ENUM_CMDPACKET_MAILBOX_SEND;
        const ushort claimCommand = (ushort)CommandType.ENUM_CMDPACKET_MAILBOX_EXTRACT_ITEM;
        const ushort inventoryNotification = (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST;
        const int attachedMoney = 100, attachedCount = 2, senderBalance = 10000;
        var sender = store.Login("mail-wire-sender", 20, 1);
        var recipient = store.Login("mail-wire-recipient", 20, 1);
        byte[] recipientName = "MailWireRecipient"u8.ToArray();
        Check(store.Create(sender, "MailWireSender"u8.ToArray(), template) == 0
            && store.Create(recipient, recipientName, template) == 0, "create isolated mailbox failure fixtures");
        int senderId = store.Characters(sender.Id).Single().Id;
        int recipientId = store.Characters(recipient.Id).Single().Id;
        WorldState Load(LocalAccount account, int characterId) => store.LoadCharacter(account.Id, characterId, template, archive).State;
        var catalog = NativeItemCatalog.For(archive);
        var item = NativeCharacterInitialData.Index(archive, "stackable/stackable.lst").Keys.Order()
            .Select(id => { try { return catalog.Get(id); } catch (InvalidDataException) { return null; } })
            .First(definition => definition is { Stackable: true, StackLimit: > 20, Packagable: true,
                AttachType: "[free]", PeriodDays: 0, ExpirationDate: 0 } && definition.InventoryCategory == 2)!;
        var stocked = LocalStore.InsertNativeItems(Load(sender, senderId), [(item.Id, 3)], catalog).State
            with { Money = senderBalance };
        short attachmentSlot = checked((short)stocked.Items.Single(entry => entry.ItemId == item.Id).Slot);
        using var fixture = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        fixture.Open();
        using (var command = fixture.CreateCommand())
        {
            command.CommandText = "UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            command.Parameters.AddWithValue("$doc", JsonSerializer.Serialize(stocked));
            command.Parameters.AddWithValue("$id", senderId);
            Check(command.ExecuteNonQuery() == 1, "seed the isolated sender balance and attachment");
        }
        void FixtureSql(string sql)
        {
            using var command = fixture.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        long ReceiptCount()
        {
            using var command = fixture.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM native_mail_send_receipts WHERE sender_id=$id";
            command.Parameters.AddWithValue("$id", senderId);
            return (long)command.ExecuteScalar()!;
        }
        NativeMailPage RecipientPage() => store.MailPage(recipient.Id, recipientId,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(), new NativeMailCursor(), false);

        await using var sendingClient = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await sendingClient.Login(sender.Login);
        await sendingClient.Select(); await Barrier(sendingClient);
        string beforeSend = JsonSerializer.Serialize(Load(sender, senderId));
        using var sendBody = new PacketWriter();
        sendBody.Dstr(recipientName); sendBody.U32(attachedMoney);
        sendBody.Byte(0); sendBody.U16(checked((ushort)attachmentSlot)); sendBody.U32((uint)item.Id);
        sendBody.I32(attachedCount); sendBody.Ascii("Mailbox failure fixture"); sendBody.U32(0);
        byte[] sendRequest = sendingClient.Encode(sendCommand, sendBody.ToArray());
        FixtureSql("CREATE TRIGGER mail_wire_abort_receipt BEFORE INSERT ON native_mail_send_receipts BEGIN SELECT RAISE(ABORT,'isolated mail receipt failure'); END");
        try
        {
            int first = sendingClient.Seen.Count;
            await sendingClient.Write(sendRequest);
            var refusal = await sendingClient.ReadUntil(1, sendCommand);
            await Barrier(sendingClient);
            Check(refusal.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 19 })
                && !sendingClient.Seen.Skip(first).Any(packet => packet.Class == 0 && packet.Id == inventoryNotification)
                && JsonSerializer.Serialize(Load(sender, senderId)) == beforeSend
                && ReceiptCount() == 0 && RecipientPage().Rows.Count == 0,
                "failed receipt write rolls back the debit, attachment, and delivered mail on the live connection");
        }
        finally { FixtureSql("DROP TRIGGER mail_wire_abort_receipt"); }
        await sendingClient.Write(sendRequest);
        Check((await sendingClient.ReadUntil(1, sendCommand)).Body[0] == 1, "retry the same send after the write failure clears");
        var mail = RecipientPage().Rows.Single();
        var afterSend = Load(sender, senderId);
        Check(afterSend.Money == senderBalance - attachedMoney - 1005
            && afterSend.Items.Single(entry => entry.ItemId == item.Id).Count == 1
            && mail.Money == attachedMoney && mail.Item is { Count: attachedCount } && ReceiptCount() == 1,
            "successful send retry debits once and persists its exact attachment and receipt");
        await sendingClient.Write(sendRequest);
        Check((await sendingClient.ReadUntil(1, sendCommand)).Body[0] == 1
            && JsonSerializer.Serialize(Load(sender, senderId)) == JsonSerializer.Serialize(afterSend)
            && ReceiptCount() == 1 && RecipientPage().Rows.Count == 1,
            "replaying the committed send leaves the original debit and mail intact");

        await using var receivingClient = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await receivingClient.Login(recipient.Login);
        await receivingClient.Select(); await Barrier(receivingClient);
        var beforeClaim = Load(recipient, recipientId);
        using var claimBody = new PacketWriter(); claimBody.U32(checked((uint)mail.Id));
        byte[] claimRequest = receivingClient.Encode(claimCommand, claimBody.ToArray());
        FixtureSql("CREATE TRIGGER mail_wire_abort_claim BEFORE UPDATE OF claimed ON native_mail BEGIN SELECT RAISE(ABORT,'isolated mail claim failure'); END");
        try
        {
            int first = receivingClient.Seen.Count;
            await receivingClient.Write(claimRequest);
            var refusal = await receivingClient.ReadUntil(1, claimCommand);
            await Barrier(receivingClient);
            var unchangedMail = RecipientPage().Rows.Single();
            Check(refusal.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 19 })
                && !receivingClient.Seen.Skip(first).Any(packet => packet.Class == 0 && packet.Id == inventoryNotification)
                && JsonSerializer.Serialize(Load(recipient, recipientId)) == JsonSerializer.Serialize(beforeClaim)
                && !unchangedMail.Claimed && unchangedMail.Item == mail.Item && unchangedMail.Money == attachedMoney,
                "failed claim marker write rolls back staged credits and leaves the same attachment available");
        }
        finally { FixtureSql("DROP TRIGGER mail_wire_abort_claim"); }
        await receivingClient.Write(claimRequest);
        Check((await receivingClient.ReadUntil(1, claimCommand)).Body[0] == 1, "retry the same claim after the write failure clears");
        var afterClaim = Load(recipient, recipientId);
        Check(RecipientPage().Rows.Single().Claimed && afterClaim.Money == beforeClaim.Money + attachedMoney
            && afterClaim.Items.Single(entry => entry.ItemId == item.Id).Count == attachedCount,
            "successful claim retry credits the balance and attachment exactly once");
        await receivingClient.Write(claimRequest);
        Check((await receivingClient.ReadUntil(1, claimCommand)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 })
            && JsonSerializer.Serialize(Load(recipient, recipientId)) == JsonSerializer.Serialize(afterClaim),
            "replaying the committed claim cannot credit the attachment again");
        await VerifyMailboxPageAndLetterFailures(receivingClient, fixture, store, recipient.Id, recipientId, mail.Id);
        Console.WriteLine("PASS mail: failed receipt and claim-marker writes roll back and retry on the same connections");

        const ushort alarmNotification = (ushort)NotificationType.ENUM_NOTIPACKET_MAILBOX_ALARM;
        const string duringReadFailure = "Letter during count failure";
        const string afterReadFailure = "Letter after count recovery";
        async Task SendLetter(string text)
        {
            using var letter = new PacketWriter();
            letter.Dstr(recipientName); letter.U32(0); letter.Byte(0); letter.U16(0);
            letter.U32(0); letter.I32(0); letter.Ascii(text); letter.U32(0);
            await sendingClient.Send(sendCommand, letter.ToArray());
            Check((await sendingClient.ReadUntil(1, sendCommand)).Body[0] == 1, "the sender commits a letter independently of its recipient's alarm");
        }

        int beforeAlarm = receivingClient.Seen.Count;
        // Mail insertion uses the column default while the count query names the column.
        FixtureSql("ALTER TABLE native_mail RENAME COLUMN letter_state TO fixture_letter_state");
        try
        {
            await SendLetter(duringReadFailure);
            string failure = await log.WaitForFailure(token);
            Check(failure.Contains($"MAIL_ALARM unavailable account={recipient.Id} character={recipientId} reason=", StringComparison.Ordinal)
                && failure.Contains("no such column: letter_state", StringComparison.Ordinal),
                "the recipient's asynchronous alarm encounters the isolated SQLite read failure");
            await Barrier(receivingClient);
            Check(!receivingClient.Seen.Skip(beforeAlarm).Any(packet => packet.Class == 0 && packet.Id == alarmNotification)
                && ReceiptCount() == 2, "an unavailable alarm leaves the connection open and the sender's receipt intact");
        }
        finally { FixtureSql("ALTER TABLE native_mail RENAME COLUMN fixture_letter_state TO letter_state"); }

        await SendLetter(afterReadFailure);
        var alarm = await receivingClient.ReadUntil(0, alarmNotification);
        var alarmCount = new PacketReader(alarm.Body);
        Check(alarmCount.U16() == 2 && ReceiptCount() == 3
            && RecipientPage().Rows.TakeLast(2).Select(row => System.Text.Encoding.ASCII.GetString(row.Text))
                .SequenceEqual(new[] { duringReadFailure, afterReadFailure }),
            "the same connection receives the pending count for both committed letters after recovery, preserving its cursor");
        Console.WriteLine("PASS mail: asynchronous count failure preserves the connection, cursor and committed letters");
    }

    private static async Task VerifyMailboxPageAndLetterFailures(NativeNetworkRecoverySelfTest.Client client,
        SqliteConnection fixture, LocalStore store, int accountId, int recipientId, int originalMailId)
    {
        const ushort openCommand = (ushort)CommandType.ENUM_CMDPACKET_MAILBOX_OPEN;
        const ushort listNotification = (ushort)NotificationType.ENUM_NOTIPACKET_MAILBOX_MAIL_LIST;
        const ushort letterCommand = (ushort)CommandType.ENUM_CMDPACKET_CHANGE_LETTER_STAT;
        const long invalidPostalId = (long)int.MaxValue + 1;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        async Task<NativePacket> OpenPage()
        {
            await client.Send(openCommand, []);
            return await client.ReadUntil(1, openCommand);
        }
        using var letter = new PacketWriter();
        letter.U32(checked((uint)originalMailId)); letter.U16(3);
        byte[] saveLetter = letter.ToArray();
        using (var sql = fixture.CreateCommand())
        {
            sql.CommandText = "CREATE TRIGGER mail_wire_abort_letter BEFORE UPDATE OF letter_state ON native_mail BEGIN SELECT RAISE(ABORT,'isolated mail letter failure'); END";
            sql.ExecuteNonQuery();
            try
            {
                await client.Send(letterCommand, saveLetter);
                var reply = await client.ReadUntil(1, letterCommand);
                Check(reply.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 19 })
                    && store.MailPage(accountId, recipientId, now, new NativeMailCursor(), false).Rows.Single().LetterState == 1,
                    "a failed letter write keeps the original state and returns a normal error");
            }
            finally
            {
                sql.CommandText = "DROP TRIGGER mail_wire_abort_letter";
                sql.ExecuteNonQuery();
            }
        }
        await client.Send(letterCommand, saveLetter);
        Check((await client.ReadUntil(1, letterCommand)).Body[0] == 1
            && store.MailPage(accountId, recipientId, now, new NativeMailCursor(), false).SavedLetters.Single().LetterState == 3,
            "the same connection can save the letter after storage recovers");
        int beforeInitial = client.Seen.Count;
        Check((await OpenPage()).Body[0] == 1, "open the first page and establish its cursor");
        var initial = new PacketReader(client.Seen.Skip(beforeInitial)
            .Single(packet => packet.Class == 0 && packet.Id == listNotification).Body);
        Check(initial.Byte() == 0 && initial.Byte() == 0 && initial.U16() == 0 && initial.U16() == 1
            && initial.I32() == originalMailId,
            "the first list transmits a retained letter even when no ordinary package or pending mail exists");

        int nextMailId;
        using (var tx = fixture.BeginTransaction())
        {
            nextMailId = LocalStore.InsertMail(fixture, tx, recipientId, 0, "Fixture"u8.ToArray(),
                "Next page"u8.ToArray(), 1, null, now, 0);
            tx.Commit();
        }
        using var move = fixture.CreateCommand();
        move.CommandText = "UPDATE native_mail SET id=$destination WHERE id=$source AND receiver_id=$recipient";
        var source = move.Parameters.AddWithValue("$source", nextMailId);
        var destination = move.Parameters.AddWithValue("$destination", invalidPostalId);
        move.Parameters.AddWithValue("$recipient", recipientId);
        Check(move.ExecuteNonQuery() == 1, "install a page row outside the supported display ID range");
        try
        {
            int beforeFailure = client.Seen.Count;
            var refusal = await OpenPage();
            Check(refusal.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 19 })
                && !client.Seen.Skip(beforeFailure).Any(packet => packet.Class == 0 && packet.Id == listNotification),
                "an unreadable next page publishes a normal error with no partial list");
        }
        finally
        {
            source.Value = invalidPostalId;
            destination.Value = nextMailId;
            Check(move.ExecuteNonQuery() == 1, "restore the isolated mailbox row's original ID");
        }
        int beforeRetry = client.Seen.Count;
        Check((await OpenPage()).Body[0] == 1, "the same connection can read the next page after the row is restored");
        var page = new PacketReader(client.Seen.Skip(beforeRetry)
            .Single(packet => packet.Class == 0 && packet.Id == listNotification).Body);
        Check(page.Byte() == 1 && page.Byte() == 1 && page.I32() == nextMailId,
            "page retry preserves the previous cursor and returns the restored row in incremental mode");
        Console.WriteLine("PASS mail: failed letter and page operations preserve saved state and paging position");
    }

    private static async Task VerifyMissingShopDefinition(NativePvfArchive archive, string directory,
        CharacterTemplate template, ChannelDefinition channel, CancellationToken token)
    {
        const int productId = 27601, shopId = 2;
        const string indexPath = "equipment/equipment.lst", missingPath = "equipment/[initial value]";
        Check(NativeNpcShopCatalog.For(archive).Shops[shopId].Sells(productId) && !archive.Entries.ContainsKey(missingPath),
            "missing-script fixture uses an existing shop offer and an absent optional equipment path");
        var index = archive.Tokens(indexPath);
        int entry = Enumerable.Range(0, index.Count - 1).Single(at => index[at].Type == 2 && index[at].Integer == productId);
        var missingName = archive.Tokens(template.Resource).First(t => t.Type == 5 && t.Text == "[initial value]");
        Directory.CreateDirectory(directory);
        string variantPath = Path.Combine(directory, "missing-item.pvf");
        NativePvfFixture.Write(archive, variantPath, new Dictionary<string, byte[]>
        {
            [indexPath] = NativePvfFixture.ChangeToken(archive, indexPath, index[entry + 1], missingName.Raw)
        });
        using var variant = new NativePvfArchive(variantPath);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("missing-npc-item", 20, 1);
        Check(store.Create(account, "MissingNpcItem"u8.ToArray(), template) == 0, "create isolated shop error fixture");
        var character = store.Characters(account.Id).Single();
        string SavedCharacter() => JsonSerializer.Serialize(store.LoadCharacter(account.Id, character.Id, template, variant));
        string before = SavedCharacter();
        using var log = new StringWriter();
        var time = new FixedShopTime(new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero));
        await using var host = new ServerHost(variant, directory, log, time,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        try
        {
            await client.Login(account.Login);
            await client.Select();
            using var request = new PacketWriter();
            request.U32(productId); request.U32(LobbyPackets.EquipmentSeed(time.GetUtcNow())); request.U32(shopId);
            await client.Send(21, request.ToArray());
            var refusal = await client.ReadUntil(1, 21);
            await Barrier(client);
            Check(refusal.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 1 }) && before == SavedCharacter(),
                "optional equipment script failure rejects the transaction without changing the saved character and keeps the session open");
            lock (log)
                Check(log.ToString().Contains($"物品 {productId}", StringComparison.Ordinal)
                    && log.ToString().Contains(missingPath, StringComparison.Ordinal),
                    "shop diagnostics identify the item and missing PVF path");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
        {
            throw new InvalidDataException($"Missing optional shop definition regression failed: {error.Message}\n{log}", error);
        }
        Console.WriteLine("PASS NPC shop rejects a missing indexed item definition while the same connection stays open");
    }

    private static byte[] Encode(InventoryMoveRequest request)
    {
        using var writer = new PacketWriter();
        writer.Byte(request.SourceSpace); writer.U16(unchecked((ushort)request.SourceSlot));
        writer.U32(request.SourceItem); writer.I32(request.SourceCount);
        writer.Byte(request.DestinationSpace); writer.U16(unchecked((ushort)request.DestinationSlot));
        writer.U32(request.DestinationItem); writer.I32(request.TargetAddInfo);
        writer.Byte(request.ChannelSwitch); writer.Byte(request.ExpansionSwitch); return writer.ToArray();
    }
    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
    { await client.Send(439, []); Check((await client.ReadUntil(1, 439)).Body[0] == 1, "ordered same-session barrier"); }
    private static void Check(bool value, string message)
    { if (!value) throw new InvalidDataException("Native town slot wire selftest failed: " + message); }
}
