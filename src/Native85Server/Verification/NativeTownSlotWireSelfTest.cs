using System.Buffers.Binary;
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
        private long _ticks = utcNow.UtcTicks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        internal void AdvanceDay() => Interlocked.Add(ref _ticks, TimeSpan.TicksPerDay);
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
            byte commandSkill = initial.State.Skills.First(skill => skillCatalog.Get(job, skill.Id).CanCustomizeCommand).Id;
            byte[] customKeys = [4, 8];
            byte[] request = [1, commandSkill, 0, 2, ..customKeys];
            await using (var editor = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
            {
                await editor.Login(login); await editor.Select();
                await editor.Send(328, request);
                Check((await editor.ReadUntil(1, 328)).Body[0] == 1
                    && Load().State.SkillCommands[commandSkill].SequenceEqual(new byte[] { 4, 7 }),
                    $"job {job}: saved command stores the extended key in its native form");
            }
            await using (var reset = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
            {
                await reset.Login(login); await reset.Select(); await Barrier(reset);
                var skillInfo = reset.Seen.Last(packet => packet.Class == 0 && packet.Id == 19);
                CheckCommandInBothTrees(skillInfo.Body, commandSkill, customKeys);
                await reset.Send(329, []);
                Check((await reset.ReadUntil(1, 329)).Body[0] == 1 && Load().State.SkillCommands.Count == 0,
                    $"job {job}: restoring all default commands clears the character overrides");
            }
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            try
            {
                await client.Login(login); await client.Select(); await Barrier(client);
                var restored = client.Seen.Last(packet => packet.Class == 0 && packet.Id == 19);
                byte[] expectedDefault = skillCatalog.Get(job, commandSkill).DefaultCommand
                    .Select(key => key == 7 ? (byte)8 : key).ToArray();
                CheckCommandInBothTrees(restored.Body, commandSkill, expectedDefault);
                await client.Send(329, []);
                Check((await client.ReadUntil(1, 329)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 0, 252, 0 }),
                    $"job {job}: resetting an empty command map returns the native error");
                await VerifySaleRefusals(client, database, character, Load, archive);
                await client.Send(195, []);
                Check((await client.ReadUntil(1,195)).Body.AsSpan(0,6).SequenceEqual(new byte[] {1,0,0,0,0,0}),
                    $"job {job}: ordinary selected character receives native school-free PvP channel reply");
                if (job == 0)
                {
                    var beforeAuction = JsonSerializer.Serialize(Load().State);
                    await VerifyGoldSellerRows(client, host, store, database, channel, character, templates[0], timeout.Token);
                    await VerifyGoldRegistration(host, store, database, archive, channel, templates[0], timeout.Token);
                    foreach (ushort id in new ushort[] { 182, 183, 184, 185, 186, 187, 188, 189 })
                    {
                        ushort response = id == 187 ? (ushort)186 : id;
                        foreach (byte mode in id == 189 ? new byte[] { 0 } : new byte[] { 0, 1 })
                        {
                            if (mode == 0) continue; // all ordinary gold queries and registrations above use the local service
                            await client.Send(id, [mode]);
                            byte error = (id, mode) switch { (183, 1) => 117, (185, 1) => 116, _ => 140 };
                            Check((await client.ReadUntil(1, response)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 0, error, mode }),
                                $"auction unavailable: request {id} receives {response} with payment {mode}");
                        }
                    }
                    int beforeSilent = client.Seen.Count;
                    await client.Send(190, []); await client.Send(189, [1]); await client.Send(183, [2]); await Barrier(client);
                    Check(!client.Seen.Skip(beforeSilent).Any(p => p.Class == 1 && p.Id is >= 182 and <= 190)
                        && JsonSerializer.Serialize(Load().State) == beforeAuction,
                        "offline auction history and invalid payment are silent and no inventory or wallet is changed");
                    Console.WriteLine("PASS encrypted offline auction queries, registration, bidding, partial purchase and silent history");
                }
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
                    if (repeat == 0)
                    {
                        var deposit = new InventoryMoveRequest(0, 9, (uint)weapon.ItemId, 1, 2, -1, 0, 0, 0, 0);
                        await client.Send(19, Encode(deposit));
                        Check((await client.ReadUntil(1, 19)).Body.AsSpan(0, 11).SequenceEqual(InventoryPackets.MoveResult(deposit, 0, 0))
                            && Load().State.Items.Single(item => item.ItemId == weapon.ItemId) == weapon with { Location = "cargo", Slot = 0 },
                            $"job {job}: deposit equipment in the first personal cargo slot");
                        byte[] cargo = WorldPackets.Cargo(Load().State);
                        Check(cargo[0] == 2 && BinaryPrimitives.ReadUInt16LittleEndian(cargo.AsSpan(1)) == removed.State.CargoCapacity
                            && BinaryPrimitives.ReadUInt16LittleEndian(cargo.AsSpan(3)) == 1
                            && BinaryPrimitives.ReadInt32LittleEndian(cargo.AsSpan(7)) == weapon.ItemId,
                            $"job {job}: the stored item is present in the login cargo list");
                        var within = new InventoryMoveRequest(2, 0, (uint)weapon.ItemId, 1, 2, 7, 0, 0, 0, 0);
                        await client.Send(19, Encode(within));
                        Check((await client.ReadUntil(1, 19)).Body.AsSpan(0, 11).SequenceEqual(InventoryPackets.MoveResult(within, 0, 7)),
                            $"job {job}: move equipment to the last available cargo slot");
                        if (job == 0)
                        {
                            await client.Send(7, []);
                            Check((await client.ReadUntil(1, 7)).Body[0] == 1, "return to selection with equipment in cargo");
                            int entering = client.Seen.Count;
                            await client.Select(); await Barrier(client);
                            byte[] payload = client.Seen.Skip(entering).Single(p => p.Class == 0 && p.Id == 13 && p.Body[0] == 2).Body;
                            Check(BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(3)) == 1
                                && BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(5)) == 7
                                && BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(7)) == weapon.ItemId
                                && BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(11)) == weapon.AdditionalInfo,
                                "reselection publishes the stored weapon at its current cargo slot with its instance data");
                        }
                        await client.Send(20, [2]);
                        Check((await client.ReadUntil(1, 20)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 1, 2 }),
                            $"job {job}: the personal cargo sort acknowledges the correct space");
                        var sortedCargo = (await client.ReadUntil(0, 13)).Body;
                        Check(sortedCargo[0] == 2 && BinaryPrimitives.ReadUInt16LittleEndian(sortedCargo.AsSpan(5)) == 0
                            && BinaryPrimitives.ReadInt32LittleEndian(sortedCargo.AsSpan(7)) == weapon.ItemId
                            && BinaryPrimitives.ReadUInt16LittleEndian((await client.ReadUntil(0, 251)).Body) == 0,
                            $"job {job}: sort publishes the compacted cargo before its lock list");
                        var withdraw = new InventoryMoveRequest(2, 0, (uint)weapon.ItemId, 1, 0, -1, 0, 0, 0, 0);
                        await client.Send(19, Encode(withdraw));
                        Check((await client.ReadUntil(1, 19)).Body.AsSpan(0, 11).SequenceEqual(InventoryPackets.MoveResult(withdraw, 0, 9))
                            && Load().State.Items.Single(item => item.ItemId == weapon.ItemId) == stored,
                            $"job {job}: withdrawing restores the same equipment instance in its inventory page");
                    }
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
        await VerifySkillStyle(archive, database, store, host, templates[11], channel, timeout.Token);
        await VerifyMissingShopDefinition(archive, Path.Combine(directory, "missing-shop-definition"), templates[11], channel, timeout.Token);
        await VerifyPvpSchoolAndMercenary(archive, store, database, host, templates[0], channel, timeout.Token);
        await VerifyMatchingQueue(archive, host, database, timeout.Token, reportDeath: false);
        await VerifyMatchingQueue(archive, host, database, timeout.Token, reportDeath: true);
        await VerifyDuelTimeouts(archive, host, timeout.Token);
        await VerifyMultiMailSend(archive, store, database, host, templates, channel, timeout.Token);
        await VerifyMailboxWriteFailures(archive, database, store, host, log, templates[11], channel, timeout.Token);
        await VerifyReportedShopCart(archive, database, store, host, templates[0], channel, timeout.Token);
        await VerifyNpcRedeem(archive, database, store, host, templates, channel, timeout.Token);
        await VerifyCharacterSlotExpansion(archive, Path.Combine(directory, "account-slot"), templates[0], channel, timeout.Token);
    }

    private static void CheckCommandInBothTrees(byte[] payload, byte target, byte[] expected)
    {
        var reader = new PacketReader(payload);
        for (int tree = 0; tree < 2; tree++)
        {
            _ = reader.U16();
            int count = reader.Byte();
            bool found = false;
            for (int index = 0; index < count; index++)
            {
                _ = reader.Byte();
                byte id = reader.Byte();
                _ = reader.Byte();
                byte[] keys = reader.Bytes(reader.Byte());
                if (id == target) found = keys.SequenceEqual(expected);
            }
            Check(found, $"tree {tree}: selected character receives the persisted skill command");
        }
    }

    private static async Task VerifyMultiMailSend(NativePvfArchive archive, LocalStore store, string database,
        ServerHost host, IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel, CancellationToken token)
    {
        foreach (byte job in templates.Keys.Order())
        {
            var template = templates[job];
            var sender = store.Login($"multi-s{job}", 20, 1);
            var receiver = store.Login($"multi-r{job}", 20, 1);
            byte[] receiverName = System.Text.Encoding.ASCII.GetBytes($"MultiMailR{job}");
            Check(store.Create(sender, System.Text.Encoding.ASCII.GetBytes($"MultiMailS{job}"), template) == 0
                && store.Create(receiver, receiverName, template) == 0, $"job {job}: create multi-mail wire accounts");
            int senderId = store.Characters(sender.Id).Single().Id;
            int receiverId = store.Characters(receiver.Id).Single().Id;
            var initial = store.LoadCharacter(sender.Id, senderId, template, archive).State;
            var catalog = NativeItemCatalog.For(archive);
            var definition = NativeCharacterInitialData.Index(archive, "stackable/stackable.lst").Keys.Order()
                .Select(id => { try { return catalog.Get(id); } catch (InvalidDataException) { return null; } })
                .First(item => item is { Stackable: true, StackLimit: >= 4, Packagable: true, AttachType: "[free]",
                    PeriodDays: 0, ExpirationDate: 0, InventoryCategory: 2 }
                    && !initial.Items.Any(existing => existing.ItemId == item.Id))!;
            var stocked = LocalStore.InsertNativeItems(initial, [(definition.Id, 4)], catalog).State with { Money = 30000 };
            int slot = stocked.Items.Single(item => item.ItemId == definition.Id).Slot;
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
            {
                db.Open(); using var seed = db.CreateCommand();
                seed.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
                seed.Parameters.AddWithValue("$state", JsonSerializer.Serialize(stocked));
                seed.Parameters.AddWithValue("$id", senderId);
                Check(seed.ExecuteNonQuery() == 1, "seed the multi-mail source stack and postage");
            }

            using var fields = new PacketWriter();
            fields.Dstr(receiverName); fields.U32(1000); fields.Byte(2);
            for (int item = 0; item < 2; item++)
            {
                fields.Byte(0); fields.U16(checked((ushort)slot)); fields.U32(checked((uint)definition.Id)); fields.I32(2);
            }
            fields.Dstr("multi mail"u8.ToArray());
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
            await client.Login(sender.Login); await client.Select();
            byte[] request = client.Encode(312, fields.ToArray());
            await client.Write(request);
            byte[] multiAck = (await client.ReadUntil(1, 312)).Body;
            Check(multiAck.Length >= 1 && multiAck[0] == 1,
                $"CMD312 returns one success for the complete native multi-item mail request ack={Convert.ToHexString(multiAck)}");
            var sent = store.LoadCharacter(sender.Id, senderId, template, archive).State;
            var recipientPage = store.MailPage(receiver.Id, receiverId, DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                new NativeMailCursor(), false);
            Check(sent.Money == 26950 && !sent.Items.Any(item => item.ItemId == definition.Id)
                && recipientPage.Rows.Count == 3 && recipientPage.Rows[0].Text.AsSpan().SequenceEqual("multi mail"u8)
                && recipientPage.Rows[1].Money == 1000 && recipientPage.Rows[2].Money == 0
                && recipientPage.Rows.Skip(1).All(row => row.LetterState == 0 && row.LetterId == recipientPage.Rows[0].Id
                    && row.Item?.ItemId == definition.Id && row.Item.Count == 2),
                "CMD312 links both packages to one letter, transfers gold once and charges per package");
            await client.Write(request);
            var replayAck = await client.ReadUntil(1, 312);
            Check(replayAck.Body.Length >= 1 && replayAck.Body[0] == 1
                && store.MailPage(receiver.Id, receiverId, DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    new NativeMailCursor(), false).Rows.Count == 3
                && store.LoadCharacter(sender.Id, senderId, template, archive).State.Money == 26950,
                "replaying the identical CMD312 frame cannot resend letters, remove items or charge again");
            await using var mailbox = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
            await mailbox.Login(receiver.Login);
            await mailbox.Select();
            await mailbox.Send(96, []);
            var page = new PacketReader((await mailbox.ReadUntil(0, 97)).Body);
            Check(page.Byte() == 2 && page.Byte() == 0, "two packages in the recipient's initial mailbox");
            int letterId = recipientPage.Rows[0].Id;
            for (int index = 1; index <= 2; index++)
            {
                Check(page.I32() == recipientPage.Rows[index].Id, "each attachment has its own claimable postal ID");
                _ = page.Dstr(29);
                _ = page.Bytes(33);
                _ = page.I32();
                Check(page.I32() == letterId, "both encrypted package records refer to the same letter");
            }
            Check(page.U16() == 0 && page.U16() == 1 && page.I32() == letterId && page.I32() == senderId
                && page.Dstr(29).Length > 0 && page.Dstr(255).AsSpan().SequenceEqual("multi mail"u8),
                "recipient reads exactly one shared letter with the requested text");
            await mailbox.ReadUntil(1, 96);
            foreach (var package in recipientPage.Rows.Skip(1))
            {
                using var claim = new PacketWriter();
                claim.I32(package.Id);
                await mailbox.Send(95, claim.ToArray());
                var ack = await mailbox.ReadUntil(1, 95);
                Check(ack.Body[0] == 1 && BitConverter.ToInt32(ack.Body, 1) == package.Id,
                    "each package can be claimed separately through its postal ID");
                await mailbox.Send(95, claim.ToArray());
                Check((await mailbox.ReadUntil(1, 95)).Body[0] == 0, "a claimed package cannot be collected again");
            }
            var collected = store.LoadCharacter(receiver.Id, receiverId, template, archive).State;
            Check(collected.Money == mailbox.InitialMoney + 1000
                && collected.Items.Where(item => item.ItemId == definition.Id).Sum(item => item.Count) == 4,
                "claiming both packages credits each item and credits the shared letter's money once");
            using var lookup = new PacketWriter();
            lookup.Dstr(receiverName);
            async Task<byte> GiftCount()
            {
                await client.Send(136, lookup.ToArray());
                var reply = new PacketReader((await client.ReadUntil(1, 136)).Body);
                Check(reply.Byte() == 1 && reply.Dstr(29).AsSpan().SequenceEqual(receiverName)
                    && reply.U16() == 1 && reply.Byte() == job && reply.Byte() == 0,
                    "cash shop recipient lookup reads the actual character");
                _ = reply.Byte(); // sex
                return reply.Byte();
            }
            Check(await GiftCount() == 0, "new recipient has received no gifts");
            using var block = new PacketWriter();
            byte[] senderName = store.Characters(sender.Id).Single().Name;
            block.Dstr(senderName);
            await mailbox.Send(118, block.ToArray());
            var registered = new PacketReader((await mailbox.ReadUntil(1, 118)).Body);
            Check(registered.Byte() == 1 && registered.Dstr(29).AsSpan().SequenceEqual(senderName),
                "recipient blocks the sender through the register command");
            await mailbox.Send(118, block.ToArray());
            var duplicateBlock = new PacketReader((await mailbox.ReadUntil(1, 118)).Body);
            Check(duplicateBlock.Byte() == 0 && duplicateBlock.I32() == 74, "duplicate block returns native error 74");
            await mailbox.Send(120, []);
            var blockList = new PacketReader((await mailbox.ReadUntil(1, 120)).Body);
            Check(blockList.Byte() == 1 && blockList.Byte() == 1 && blockList.Dstr(29).AsSpan().SequenceEqual(senderName)
                && blockList.Byte() >= 100 && blockList.Byte() < 12 && blockList.Byte() is >= 1 and <= 31,
                "account block list carries the name and calendar date");
            using var gift = new PacketWriter();
            gift.U16(0); gift.Byte(1); gift.Dstr(receiverName); gift.Byte(1);
            gift.Byte(0); gift.Byte(0); gift.U32(10012); gift.Byte(0); gift.Byte(0);
            await client.Send(64, gift.ToArray());
            var blockedGift = new PacketReader((await client.ReadUntil(1, 64)).Body);
            Check(blockedGift.Byte() == 0 && blockedGift.Byte() == 0 && blockedGift.U16() == 77,
                "a blocked sender's shop gift is rejected");
            await mailbox.Send(119, block.ToArray());
            var removedBlock = new PacketReader((await mailbox.ReadUntil(1, 119)).Body);
            Check(removedBlock.Byte() == 1 && removedBlock.Dstr(29).AsSpan().SequenceEqual(senderName),
                "remove command clears the same account relation before the gift is retried");
            byte[] giftFrame = client.Encode(64, gift.ToArray());
            await client.Write(giftFrame);
            var giftAck = await client.ReadUntil(1, 64);
            Check(giftAck.Body.AsSpan(0, 2).SequenceEqual(new byte[] {1, 1}) && await GiftCount() == 1,
                "ordinary gift succeeds through the shop purchase command and updates the recipient counter");
            await client.Write(giftFrame);
            await client.ReadUntil(1, 64);
            Check(await GiftCount() == 1, "replayed encrypted gift retains the original counter");
            Console.WriteLine($"PASS job {job}: encrypted CMD312 multi-item mailbox, shared letter, first-package gold, postage and replay");
        }
    }

    private static async Task VerifyMatchingQueue(NativePvfArchive archive, ServerHost host, string database, CancellationToken token, bool reportDeath)
    {
        byte[] roomInfo = NativePvpRoomPackets.Room(7, 2, 9, 1);
        Check(roomInfo.Length == 47 && roomInfo.AsSpan(0, 10).SequenceEqual(new byte[] {1,0,7,0,1,1,0,0,0,2})
            && roomInfo.AsSpan(10, 4).SequenceEqual(new byte[] {1,9,0,0})
            && roomInfo.AsSpan(42).SequenceEqual(new byte[] {0,0,0,0,0}),
            "NOTI41 contains one room count before make_room_info's native field order and size");
        var channel = ChannelCatalog.Enabled(archive).First(c => c.Environment == 8);
        await using var first = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await first.Login(reportDeath ? "town-slots-1" : "town-slots-0"); await first.Select();
        async Task RegisterEndpoint(NativeNetworkRecoverySelfTest.Client client, ushort port)
        {
            using var udp = new PacketWriter();
            udp.Byte(1); udp.U32(0x0100007F); udp.U32(0x7F000001);
            udp.U16(port); udp.U32(1400); udp.Ascii("");
            await client.Send(2, udp.ToArray());
            Check((await client.ReadUntil(1,2)).Body[0] == 1, "register the local duel participant's UDP endpoint");
        }
        await RegisterEndpoint(first, 43101);
        async Task<int> Count()
        {
            await first.Send(566, []);
            var reader = new PacketReader((await first.ReadUntil(0,506)).Body);
            Check(reader.U32() == 0 && reader.Byte() == 4 && reader.U32() == 0, "matching counts header");
            return reader.I32();
        }
        Check(await Count() == 0, "fresh channel queue is empty");
        for (int i = 0; i < 2; i++)
        {
            int before = first.Seen.Count;
            await first.Send(518, [1,0,0]);
            Check((await first.ReadUntil(1,518)).Body.AsSpan(0,4).SequenceEqual(new byte[]{1,1,0,0})
                && await Count() == 1 && !first.Seen.Skip(before).Any(p => p.Class == 0 && p.Id == 503),
                "matching retry keeps one waiting player without reporting a matching failure");
        }
        await first.Send(519,[1,0,0]);
        Check((await first.ReadUntil(1,519)).Body[0] == 1 && (await first.ReadUntil(0,503)).Body[0] == 2
            && await Count() == 0, "cancel removes the waiting selection");
        await using (var second = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token))
        {
            await second.Login(reportDeath ? "town-slots-2" : "town-slots-11"); await second.Select();
            await RegisterEndpoint(second, 43102);
            await second.Send(518,[1,0,0]);
            await second.ReadUntil(1,518);
            Check(await Count() == 1, "other account contributes one waiting player");
            await first.Send(518,[1,0,0]); await first.ReadUntil(1,518);
            var roster = new PacketReader((await first.ReadUntil(0,501)).Body);
            var peer = new PacketReader((await second.ReadUntil(0,501)).Body);
            uint match = roster.U32();
            Check(match != 0 && peer.U32() == match && peer.Byte() == 2 && roster.Byte() == 2,
                "both clients receive the same match token and real roster");
            ushort one = roster.U16(); byte side = roster.Byte(); ushort two = roster.U16();
            Check(one != two && side == 2 && roster.Byte() == 1 && await Count() == 0, "paired players leave the waiting list");
            static bool SawMinimum(NativeNetworkRecoverySelfTest.Client observer, ushort uid) =>
                observer.Seen.Any(p => p.Class == 0 && p.Id == 2 && p.Body.Length >= 5 && p.Body[0] == 0 &&
                    BitConverter.ToUInt16(p.Body, 3) == uid);
            Check(SawMinimum(first, one) && SawMinimum(second, two),
                "both clients register their visible opponent by world UID before the room is created");
            var confirm = BitConverter.GetBytes(match);
            int beforeConfirm = first.Seen.Count;
            await first.Send(117, new byte[8]);
            await first.Send(564, confirm); await first.Send(564, confirm);
            await Barrier(first);
            Check(!first.Seen.Skip(beforeConfirm).Any(p => p.Class == 0 && p.Id is 41 or 45 or 115 or 502),
                "repeated confirmation by one member cannot start a room");
            await second.Send(564, confirm);
            var createdRoom = (await first.ReadUntil(0,41)).Body;
            var joinedRoom = (await second.ReadUntil(0,41)).Body;
            var list = new PacketReader(createdRoom);
            Check(list.U16() == 1, "the client reads one room from the decrypted NOTI41 list");
            ushort allocatedRoom = list.U16();
            Check(list.Byte() == 1 && list.Byte() == 1 && list.Byte() == 0 && list.U16() == 0 && list.Byte() == 2,
                "the list entry describes the waiting room before the game selects its map");
            for (int seat = 0; seat < 8; seat++)
            {
                bool creator = seat == 0;
                Check(list.Byte() == (creator ? 1 : byte.MaxValue)
                    && list.U16() == (creator ? one : ushort.MaxValue) && list.Byte() == 0,
                    $"initial room seat {seat} matches the roster");
            }
            Check(list.Byte() == 0 && list.I32() == 0 && joinedRoom.AsSpan(0,47).SequenceEqual(createdRoom.AsSpan(0,47)),
                "both queued clients receive the same complete initial room entry");
            foreach (var endpoint in new[] { (Uid: one, Port: 43102), (Uid: two, Port: 43101) })
            {
                var info = new PacketReader((await first.ReadUntil(0,11)).Body);
                Check(info.Byte() == 1 && info.U16() == endpoint.Uid && info.U32() == 0x0100007F &&
                    info.U32() == 0x0100007F && info.U16() == endpoint.Port && info.I32() > 0 &&
                    info.Byte() == 1 && info.U32() == 1400, "NOTI11 retains the registered addresses, UDP port, NAT and MTU");
            }
            byte[] firstStart = (await first.ReadUntil(0,45)).Body;
            byte[] secondStart = (await second.ReadUntil(0,45)).Body;
            Check(firstStart[0] is >= 1 and <= 5 && firstStart[1] == 2 &&
                firstStart.AsSpan(0, 2).SequenceEqual(secondStart.AsSpan(0, 2)) &&
                new[] { first, second }.All(c => c.Seen.Where(p => p.Class == 0 && p.Id is 501 or 502)
                    .Select(p => (int)p.Id).SequenceEqual(new[] { 502, 501 })),
                "confirmed duel members receive a common exposed map and team battle mode after room handoff");
            var startedRoom = new PacketReader((await first.ReadUntil(0,42)).Body);
            Check(startedRoom.U16() == allocatedRoom && startedRoom.Byte() == 2,
                "the fighting room state uses the index advertised in the room list");
            await second.ReadUntil(0,42);
            await using (var visitor = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token))
            {
                await visitor.Login("town-slots-3"); await visitor.Select();
                var roomList = new PacketReader(visitor.Seen.Single(p => p.Class == 0 && p.Id == 41).Body);
                Check(roomList.U16() == 1 && roomList.U16() == allocatedRoom && roomList.Byte() == 1 &&
                    roomList.Byte() == 2 && roomList.Byte() == 0 && roomList.U16() == 0 && roomList.Byte() == 2,
                    "a new arrival sees the currently fighting room, manager and battle mode");
                Check(roomList.Byte() == 1 && roomList.U16() == one && roomList.Byte() == 0 &&
                    roomList.Byte() == 2 && roomList.U16() == two && roomList.Byte() == 0,
                    "the visitor sees both real players in their assigned seats");
            }
            if (reportDeath)
            {
                await first.Send(117, new byte[8]);
                Check((await first.ReadUntil(0, 115)).Body.AsSpan().StartsWith(new byte[] { 0, 8 }),
                    "a PvP room has no dungeon party for a stale boss check");
                async Task<uint[]> Score(NativeNetworkRecoverySelfTest.Client client, ushort uid)
                {
                    await client.Send(371, BitConverter.GetBytes(uid));
                    var reader = new PacketReader((await client.ReadUntil(1, 371)).Body);
                    Check(reader.Byte() == 1 && reader.U16() == uid, "score lookup identifies the online target");
                    var counters = Enumerable.Range(0, 13).Select(_ => reader.U32()).ToArray();
                    reader.EndWithCipherTail();
                    return counters;
                }
                byte[] Report(short kills)
                {
                    using var writer = new PacketWriter();
                    writer.U16(unchecked((ushort)kills));
                    for (short i = 1; i <= 10; i++) writer.U16(unchecked((ushort)-i));
                    for (int i = 1; i <= 10; i++) writer.I32(i * 100);
                    writer.U16(23); writer.U16(24);
                    return writer.ToArray();
                }
                byte[]? Stored(string login)
                {
                    using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
                    db.Open(); using var sql = db.CreateCommand();
                    sql.CommandText = """
                        SELECT r.result FROM character_pvp_result r JOIN characters c ON r.character_id=c.id
                        JOIN accounts a ON c.account_id=a.id WHERE a.login=$login
                        """;
                    sql.Parameters.AddWithValue("$login", login);
                    return (byte[]?)sql.ExecuteScalar();
                }
                int WinPoints(string login)
                {
                    using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
                    db.Open(); using var sql = db.CreateCommand();
                    sql.CommandText = """
                        SELECT json_extract(w.document,'$.WinPoints') FROM character_world_state w
                        JOIN characters c ON w.character_id=c.id JOIN accounts a ON c.account_id=a.id WHERE a.login=$login
                        """;
                    sql.Parameters.AddWithValue("$login", login);
                    return Convert.ToInt32(sql.ExecuteScalar());
                }
                int firstPoints = WinPoints("town-slots-1"), secondPoints = WinPoints("town-slots-2");
                await first.Send(58, Report(15));
                await Barrier(first);
                Check(Stored("town-slots-1") == null, "a report before the ranking request cannot alter stored statistics");
                byte[] killerUid = BitConverter.GetBytes(two);
                await second.Send(55, killerUid);
                foreach (var observer in new[] { first, second })
                {
                    var death = await observer.ReadUntil(0, 46);
                    Check(death.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 1 }),
                        "each player sees the defeated creator and surviving killer in their actual seats");
                    await observer.ReadUntil(0, 49);
                }
                await second.Send(55, killerUid);
                Check((await second.ReadUntil(1, 55)).Body is [0, 18, ..], "repeated defeat returns the native error");
                await Barrier(second);
                Check(second.Seen.Count(p => p.Class == 0 && p.Id == 46) == 1 &&
                    second.Seen.Count(p => p.Class == 0 && p.Id == 49) == 1, "defeat triggers one rank request");
                await second.Send(58, Report(0)); await Barrier(second);
                Check(Stored("town-slots-1") == null && Stored("town-slots-2") != null,
                    "one participant's report belongs only to that character");
                Check((await Score(second, two)).All(n => n == 0), "a pending match cannot award the survivor a win");
                await first.Send(371, [255,255]);
                Check((await first.ReadUntil(1,371)).Body is [0,3,..], "a missing world UID receives the native target error");
                using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
                {
                    db.Open(); using var sql = db.CreateCommand();
                    sql.CommandText = """
                        CREATE TRIGGER fail_pvp_rank BEFORE INSERT ON character_pvp_result
                        BEGIN SELECT RAISE(ABORT,'test failed rank write'); END
                        """;
                    sql.ExecuteNonQuery();
                    try
                    {
                        await first.Send(58, Report(45)); await Barrier(first);
                        Check(Stored("town-slots-1") == null, "a failed report write leaves the character and seat eligible to retry");
                    }
                    finally
                    {
                        sql.CommandText = "DROP TRIGGER fail_pvp_rank";
                        sql.ExecuteNonQuery();
                    }
                    sql.CommandText = """
                        CREATE TRIGGER fail_duel_wallet BEFORE UPDATE OF document ON character_world_state
                        WHEN NEW.character_id=(SELECT c.id FROM characters c JOIN accounts a ON c.account_id=a.id WHERE a.login='town-slots-1')
                        BEGIN SELECT RAISE(ABORT,'test second participant wallet failed'); END
                        """;
                    sql.ExecuteNonQuery();
                    try
                    {
                        await first.Send(58, Report(1)); await Barrier(first);
                        Check(Stored("town-slots-1") == null && WinPoints("town-slots-2") == secondPoints &&
                            (await Score(first, two))[0] == 0, "a failed final wallet update rolls back the whole settlement");
                    }
                    finally
                    {
                        sql.CommandText = "DROP TRIGGER fail_duel_wallet";
                        sql.ExecuteNonQuery();
                    }
                }
                await first.Send(58, Report(1)); await first.Send(58, Report(99)); await Barrier(first);
                uint[] winner = await Score(second, two), loser = await Score(first, one);
                Check(winner[0] == 1 && winner[1] == 1 && winner.Skip(2).All(n => n == 0) && loser.All(n => n == 0),
                    "completed 1v1 credits one win, one best streak and no unverified perfect win");
                Check(WinPoints("town-slots-1") == firstPoints + 4 && WinPoints("town-slots-2") == secondPoints + 1,
                    "the two native 1v1 awards update both spendable wallets once after the successful retry");
                var saved = Stored("town-slots-1")!;
                int Field(int i) => BitConverter.ToInt32(saved, i * sizeof(int));
                Check(Field(2) == 700 && Field(3) == 0 && Field(5) == 1 &&
                    BitConverter.ToInt32(Stored("town-slots-2")!, 2 * sizeof(int)) == 0,
                    "channel 53 applies the 70 percent novice rating and protects the defeated novice's experience");
                var recordAfterWin = first.Seen.Last(p => p.Class == 0 && p.Id == 48);
                Check(BitConverter.ToInt32(recordAfterWin.Body, 8) == 700 && recordAfterWin.Body[20] == 1,
                    "the winner sees the committed rating and new grade on the same connection");
                foreach (var (peerClient, points, grade, delta) in new[] { (first, firstPoints + 4, 1, 700), (second, secondPoints + 1, 0, 0) })
                {
                    var end = peerClient.Seen.Single(p => p.Class == 0 && p.Id == 47);
                    var packet = new PacketReader(end.Body);
                    Check(packet.Byte() == 1 && packet.I32() == points && packet.Byte() == grade &&
                        packet.I32() == delta && packet.Byte() == 2, "each player receives their own committed duel result");
                    var firstGrade = new NativePvpGrades(archive).Range(1);
                    foreach (var (uid, rankGrade, experience, nextGrade) in new[] { (one, 0, 0, 0), (two, 1, 700, firstGrade.Next) })
                        Check(packet.U16() == uid && packet.I32() == 3600 && packet.Byte() == rankGrade &&
                            packet.I32() == experience && packet.I32() == 0 && packet.I32() == nextGrade &&
                            packet.I32() == 0 && packet.I32() == 0, "equal scores retain seat order and both entries have PVF thresholds");
                    Check(packet.U16() == two && packet.U16() == ushort.MaxValue && packet.I32() == 0 &&
                        packet.Byte() == 0 && packet.Byte() == 0 && packet.Byte() == 255 && packet.Remaining == 4,
                        "the native normal-mode ending contains the ace, relay sentinel, reward, draw and promotion flags before the integrity trailer");
                }
                Check(Field(6) == 1 && Field(14) == -4 && Field(10) == -8 && Field(16) == -10 &&
                    Field(17) == 100 && Field(28) == 300 && Field(18) == 600 &&
                    Field(31) == 900 && Field(32) == 1000 && Field(21) == 1,
                    "signed rank statistics survive reload and a repeated report is counted only once");
                var anotherReport = NativePvpResult.ReadReport(Report(4));
                byte[] average = anotherReport.Accumulate(saved);
                Check(anotherReport.Kills == 4 && anotherReport.BattleScore == 3600 &&
                    BitConverter.ToInt32(average, 6 * sizeof(int)) == 2 &&
                    BitConverter.ToInt32(average, 21 * sizeof(int)) == 2,
                    "the native score totals eight score fields and subsequent results average only the statistics");
                await using var spectator = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
                await spectator.Login("town-slots-4"); await spectator.Select();
                int cursor = first.Seen.Count;
                await first.Send(57, []); await first.Send(57, []); await Barrier(first);
                Check(!first.Seen.Skip(cursor).Any(p => p.Class == 0 && p.Id == 42),
                    "one player's repeated end confirmation cannot close the opponent's results");
                await second.Send(57, []);
                foreach (var observer in new[] { first, second, spectator })
                {
                    var idle = new PacketReader((await observer.ReadUntil(0, 42)).Body);
                    Check(idle.U16() == allocatedRoom && idle.Byte() == 1 && idle.Byte() == 1 &&
                        idle.U16() == 0 && idle.Byte() == 2, "closing both results returns the room to waiting under the winner");
                }
                await first.Send(58, Report(88)); await Barrier(first);
                Check(WinPoints("town-slots-1") == firstPoints + 4 && (await Score(first, two))[0] == 1,
                    "a late report during the waiting phase cannot grant the completed round again");
            }
        }
        Check((await first.ReadUntil(0,10)).Body.AsSpan(0,2).SequenceEqual(new byte[] {0,3}),
            "the disconnected room creator leaves seat zero with the native disconnect reason");
        if (!reportDeath) await first.ReadUntil(0,49);
        var emptySeat = new PacketReader((await first.ReadUntil(0,43)).Body);
        ushort roomId = emptySeat.U16();
        Check(emptySeat.Byte() == 2 && emptySeat.Byte() == 1 && emptySeat.Byte() == 0 &&
            emptySeat.Byte() == byte.MaxValue && emptySeat.U16() == ushort.MaxValue, "the departed player's seat is empty");
        if (!reportDeath)
        {
            var roomState = new PacketReader((await first.ReadUntil(0,42)).Body);
            Check(roomState.U16() == roomId && roomState.Byte() == 2 && roomState.Byte() == 1,
                "the remaining player inherits the room before rank collection");
        }
        Check(first.Seen.Count(p => p.Class == 0 && p.Id == 49) == 1 &&
            first.Seen.Count(p => p.Class == 0 && p.Id == 46) == (reportDeath ? 1 : 0),
            "disconnect after a decisive death cannot replay the death or rank request");
        await Barrier(first);
        Check(first.Seen.Any(p => p.Class == 0 && p.Id == 6),
            "a connected peer receives the native world departure notification");
        Console.WriteLine("PASS encrypted PvP queue, real pair formation, per-mode counts, retry, cancel and disconnect");
    }

    private static async Task VerifyDuelTimeouts(NativePvfArchive archive, ServerHost host, CancellationToken token)
    {
        var channel = ChannelCatalog.Enabled(archive).First(c => c.Environment == 8);
        foreach (bool missingReport in new[] { true, false })
        {
            await using var creator = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
            await using var winner = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
            await creator.Login(missingReport ? "town-slots-5" : "town-slots-7"); await creator.Select();
            await winner.Login(missingReport ? "town-slots-6" : "town-slots-8"); await winner.Select();
            await creator.Send(518,[1,0,0]); await creator.ReadUntil(1,518);
            await winner.Send(518,[1,0,0]); await winner.ReadUntil(1,518);
            var pair = new PacketReader((await winner.ReadUntil(0,501)).Body);
            byte[] ticket = BitConverter.GetBytes(pair.U32());
            Check(pair.Byte() == 2, "timeout test has two independently connected participants");
            pair.U16(); pair.Byte(); ushort survivingUid = pair.U16();
            await creator.Send(564, ticket); await winner.Send(564, ticket);
            await creator.ReadUntil(0,45); await winner.ReadUntil(0,45);
            await creator.Send(55, BitConverter.GetBytes(survivingUid));
            await creator.ReadUntil(0,49); await winner.ReadUntil(0,49);
            await winner.Send(58, new byte[66]);
            if (!missingReport) await creator.Send(58, new byte[66]);
            var result = await winner.ReadUntil(0,47);
            Check(result.Body[0] == 1 && result.Body[10] == (missingReport ? 1 : 2),
                "ranking timeout settles only participants who actually submitted a report");
            if (missingReport)
            {
                await creator.Send(518,[1,0,0]);
                Check((await creator.ReadUntil(1,518)).Body[0] == 1 && !creator.Seen.Any(p => p.Class == 0 && p.Id == 47),
                    "the unchecked player can requeue on the same connection and receives no payout");
                await creator.Send(519,[1,0,0]); await creator.ReadUntil(1,519);
            }
            else await creator.ReadUntil(0,47);
            await winner.Send(57, []);
            var state = new PacketReader((await winner.ReadUntil(0,42)).Body);
            state.U16();
            Check(state.Byte() == 1 && state.Byte() == 1, "the room returns to waiting despite a missing result confirmation");
            await winner.Send(53, [1]);
            var refused = await winner.ReadUntil(1, 53);
            Check(refused.Body is [0, var reason, ..] && reason == (missingReport ? 14 : 22),
                "the manager cannot start with unequal teams or a player who is not ready");
            if (!missingReport)
            {
                await creator.Send(53, [1]);
                Check((await winner.ReadUntil(0,44)).Body is [0,1,..], "the manager sees seat zero become ready");
                await creator.Send(53, [0]);
                Check((await winner.ReadUntil(0,44)).Body is [0,0,..], "cancelling ready is visible without leaving the room");
                await creator.Send(53, [1]); await winner.ReadUntil(0,44);
                await winner.Send(53, [1]);
                var nextStart = await creator.ReadUntil(0,45);
                Check((await winner.ReadUntil(0,45)).Body.AsSpan(0,2).SequenceEqual(nextStart.Body.AsSpan(0,2)),
                    "both players start the next round from their existing seats");
                using var timeScores = new PacketWriter();
                foreach (int score in new[] { 10, -1, 0, 0, 0, 0, 0, 0 }) timeScores.I32(score);
                await creator.Send(56, timeScores.ToArray());
                await winner.Send(56, timeScores.ToArray());
                await winner.ReadUntil(0,49); await creator.ReadUntil(0,49);
                await creator.Send(58, new byte[66]); await winner.Send(58, new byte[66]);
                Check((await winner.ReadUntil(0,47)).Body[0] == 1, "the second round makes its own ranking request and settlement");
                await winner.Send(371, BitConverter.GetBytes(survivingUid));
                var history = new PacketReader((await winner.ReadUntil(1,371)).Body);
                Check(history.Byte() == 1 && history.U16() == survivingUid && history.U32() == 2 && history.U32() == 2,
                    "two consecutive wins in the same room give two wins and a highest streak of two");
                await creator.ReadUntil(0,47);
                int limit = new NativePvpGrades(archive).RematchLimit;
                Check(BitConverter.ToInt32(winner.Seen.Last(p => p.Class == 0 && p.Id == 316).Body) == limit - 2,
                    "the remaining rematch count follows the match's PVF and two settled rounds");
                await creator.Send(364,[2]); await winner.ReadUntil(0,311);
                await winner.Send(364,[2]); await winner.ReadUntil(0,314); await creator.ReadUntil(0,314);
                await creator.Send(57,[]); await winner.Send(57,[]);
                await winner.ReadUntil(0,45); await creator.ReadUntil(0,45);
                await creator.Send(56, new byte[32]); await winner.ReadUntil(0,49); await creator.ReadUntil(0,49);
                await creator.Send(58, new byte[66]); await winner.Send(58, new byte[66]);
                var draw = await winner.ReadUntil(0,47);
                Check(draw.Body[0] == byte.MaxValue && draw.Body[^7] == 1 &&
                    winner.Seen.Count(p => p.Class == 0 && p.Id == 49) == 3,
                    "identical timeout scores produce a draw, and duplicate reports produce only one rank request per round");
                Check(BitConverter.ToInt32(winner.Seen.Last(p => p.Class == 0 && p.Id == 316).Body) == limit - 3,
                    "the rematch consumes one more round allowance");
                await creator.ReadUntil(0,47);
                await creator.Send(364, [0]);
                await creator.ReadUntil(0,314);
                Check((await winner.ReadUntil(0,311)).Body is [0,0,0,..],
                    "the opponent sees the creator's choice to enter the lobby");
                await winner.Send(364, [1]); await winner.ReadUntil(0,314);
                await creator.Send(57, []); await winner.Send(57, []);
                foreach (var client in new[] { creator, winner })
                {
                    await client.ReadUntil(0,24);
                    Check((await client.ReadUntil(0,3)).Body[3] == 0, "returning fighters receive their town area and lobby state");
                }
                await winner.ReadUntil(0,315);
                await creator.Send(518, [1,0,0]);
                Check((await creator.ReadUntil(1,518)).Body[0] == 1, "a fighter choosing lobby can later enter a fresh search");
            }
        }
        Console.WriteLine("PASS ordinary PvP rank and result timers across two live sessions");
    }

    private static async Task VerifyPvpSchoolAndMercenary(NativePvfArchive archive, LocalStore store, string database,
        ServerHost host, CharacterTemplate template, ChannelDefinition channel, CancellationToken token)
    {
        var account = store.Login("school-pvp-test",20,1);
        Check(store.Create(account,"SchoolPvP"u8.ToArray(),template)==0,"create school PvP role");
        int character = store.Characters(account.Id).Single().Id;
        _ = store.LoadCharacter(account.Id,character,template,archive);
        int minimum = new NativePvpChannelRules(archive).MinimumMercenaryLevel;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString());
        db.Open();
        using var sql = db.CreateCommand();
        sql.Parameters.AddWithValue("$account",account.Id); sql.Parameters.AddWithValue("$character",character);
        sql.Parameters.AddWithValue("$level",minimum);
        sql.CommandText = """
            INSERT INTO member_login(m_id,school_id) VALUES($account,238);
            UPDATE characters SET level=$level WHERE id=$character;
            INSERT INTO charac_link_bonus(charac_no,mercenary_finish_time) VALUES($character,unixepoch()+86400)
            """;
        sql.ExecuteNonQuery();
        async Task<byte[]> Request()
        {
            await using var connection = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
            await connection.Login(account.Login);
            await connection.Send(195,[]); await Barrier(connection);
            Check(!connection.Seen.Any(packet => packet.Class==1 && packet.Id==195), "lobby cannot request PvP channels before selection");
            await connection.Select(); await connection.Send(195,[]);
            return (await connection.ReadUntil(1,195)).Body;
        }
        Check((await Request()).AsSpan(0,2).SequenceEqual(new byte[]{0,21}),"deployed mercenary receives native PvP rejection");
        sql.CommandText="UPDATE charac_link_bonus SET mercenary_finish_time=unixepoch()-1 WHERE charac_no=$character";
        sql.ExecuteNonQuery();
        Check((await Request()).AsSpan(0,6).SequenceEqual(new byte[]{1,238,0,0,0,0}),
            "finished mercenary restores the account school and empty school channel list");
        sql.CommandText = "UPDATE characters SET level=50 WHERE id=$character";
        sql.ExecuteNonQuery();
        byte[] savedRank = new byte[33 * sizeof(int)];
        foreach (var (index, value) in new[] { (0, 8), (1, 3), (2, 200), (5, 2), (23, 1) })
            BitConverter.GetBytes(value).CopyTo(savedRank, index * sizeof(int));
        sql.CommandText = "INSERT INTO character_pvp_result(character_id,result) VALUES($character,$result)";
        sql.Parameters.AddWithValue("$result", savedRank);
        sql.ExecuteNonQuery();
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await client.Login(account.Login);
        await client.Send(8, [0, 0, 2]);
        var rosterBody = (await client.ReadUntil(0, 2)).Body;
        Check(rosterBody[3] == 1 && BitConverter.ToInt32(rosterBody, 4) == 1375,
            "level 50 character gives the account its first adventure rank in the roster");
        await client.Select();
        var entry = client.Seen.ToList();
        int recordAt = entry.FindIndex(p => p.Class == 0 && p.Id == 48);
        var range = new NativePvpGrades(archive).Range(2);
        Check(recordAt >= 0 && recordAt < entry.FindIndex(p => p.Class == 0 && p.Id == 124),
            "world entry sends the saved fighting record before the world-complete marker");
        var record = new PacketReader(entry[recordAt].Body);
        Check(record.I32() == 8 && record.I32() == 3 && record.I32() == 200 &&
            record.I32() == range.Current && record.I32() == range.Next && record.Byte() == 2 && record.Byte() == 1,
            "relogin carries the persisted record and the active PVF grade interval");
        var detail = client.Seen.Last(p => p.Class == 0 && p.Id == 2 && p.Body[0] == 1);
        // This new role has never saved a role-specific grow-avatar flag.
        Check(detail.Body.AsSpan(detail.Body.Length - 7, 3).SequenceEqual(new byte[] { 0, 0, 1 }),
            "short entry detail carries the quest-shop count, saved grow visibility and account rank before its integrity trailer");
        await client.Send(439, []);
        var mercenary = (await client.ReadUntil(1, 439)).Body;
        Check(mercenary[1] == 1 && BitConverter.ToInt32(mercenary, 2) == 1375,
            "mercenary query reports the same account points");
        Console.WriteLine("PASS account adventure level and points across roster, character entry and mercenary query");
        Console.WriteLine("PASS encrypted PvP request before selection, active mercenary rejection and school account after expiry");
    }

    private static async Task VerifySaleRefusals(NativeNetworkRecoverySelfTest.Client client, string database,
        LocalCharacter character, Func<LoadedCharacter> load, NativePvfArchive archive)
    {
        async Task Sell(byte space, ushort slot, byte expectedError)
        {
            using var fields = new PacketWriter();
            fields.Byte(space); fields.U16(slot); fields.U16(1); fields.U32((uint)(space + slot + 1));
            await client.Send(22, fields.ToArray());
            Check((await client.ReadUntil(1, 22)).Body is [0, var error, ..] && error == expectedError,
                $"job {character.Job}: sale space {space}, slot {slot} returns native error {expectedError}");
        }

        var before = load().State;
        var catalog = NativeItemCatalog.For(archive);
        var seeded = LocalStore.InsertNativeItems(before, [(1055, 1)], catalog).State;
        var item = seeded.Items.First(i => i.ItemId == 1055 && i.Location == "main");
        Check(NativeTownEconomyRules.For(archive).SellPrice(item, catalog.Get(1055), 1) > 0,
            "sale fixture has a positive PVF price");
        var capped = seeded with { Money = NativeGoldLimits.Load(archive).AtLevel(character.Level) };
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id", character.Id);
        var doc = cmd.Parameters.Add("$document", SqliteType.Text);
        doc.Value = JsonSerializer.Serialize(capped); cmd.ExecuteNonQuery();
        await Sell(1, 0, 23); await Sell(3, 10, 23);
        await Sell(0, checked((ushort)item.Slot), 22);
        var full = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_MONEY_FULL);
        Check(full.Body.AsSpan(0, 9).SequenceEqual(new byte[] {3,0,0,0,0,0,0,0,0})
            && JsonSerializer.Serialize(load().State) == JsonSerializer.Serialize(capped),
            "rejected sale sends reason 3 and preserves both gold and the item");
        doc.Value = JsonSerializer.Serialize(before); cmd.ExecuteNonQuery();
    }

    private static async Task VerifyNpcRedeem(NativePvfArchive archive, string database, LocalStore store,
        ServerHost host, IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel, CancellationToken token)
    {
        foreach (var (job, template) in templates)
        {
            var account = store.Login($"redeem-{job}", 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"Redeem{job}"), template) == 0, "create buyback role");
            var role = store.Characters(account.Id).Single();
            WorldState Load() => store.LoadCharacter(account.Id, role.Id, template, archive).State;
            var initial = Load();
            var weapon = initial.Items.Single(i => i.Location == "equipment" && i.Slot == 11) with
                { Attributes = 9, Identity = new NativeItemIdentity(3, 100, 42) };
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id", role.Id);
            cmd.Parameters.AddWithValue("$state", JsonSerializer.Serialize(initial with { Money = 1500,
                Items = initial.Items.Select(i => i.Location == "equipment" && i.Slot == 11 ? weapon : i).ToArray() }));
            cmd.ExecuteNonQuery();
            var expectedPrice = NativeTownEconomyRules.For(archive).SellPrice(weapon, NativeItemCatalog.For(archive).Get(weapon.ItemId), 1);
            await using (var seller = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token))
            {
                await seller.Login(account.Login); await seller.Select(); await Barrier(seller);
                using var sell = new PacketWriter();
                sell.Byte(3); sell.U16(11); sell.U16(1); sell.U32(15);
                byte[] saleFrame = seller.Encode(22, sell.ToArray());
                await seller.Write(saleFrame);
                Check((await seller.ReadUntil(1, 22)).Body[0] == 1, "sell upgraded weapon");
                var list = (await seller.ReadUntil(0, 289)).Body;
                Check(list[0] == 1 && BitConverter.ToInt32(list, 1) == expectedPrice + 1000
                    && BitConverter.ToInt32(list, 5) == weapon.ItemId && list[13] == 9,
                    "list shows the recorded sale price plus 1000, item and upgrade");
                await seller.Write(saleFrame); Check((await seller.ReadUntil(1, 22)).Body[0] == 0, "duplicate sale is refused");
                Check(Load().RedeemItems.Single().Item == weapon, "buyback stores the sold instance exactly once");
            }
            await using var buyer = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
            await buyer.Login(account.Login); await buyer.Select(); await Barrier(buyer);
            Check(buyer.Seen.Any(p => p.Class == 0 && p.Id == 289 && p.Body[0] == 1), "entry restores the saved buyback list");
            await buyer.Send(306, []); Check((await buyer.ReadUntil(0, 289)).Body[0] == 1, "open buyback panel after reconnect");
            if (job == 0)
            {
                var saved = Load();
                async Task Refusal(WorldState fixture, byte error)
                {
                    cmd.Parameters["$state"].Value = JsonSerializer.Serialize(fixture);
                    cmd.ExecuteNonQuery();
                    await buyer.Send(307, [0]);
                    Check((await buyer.ReadUntil(1, 307)).Body is [0, var actual, ..] && actual == error
                        && JsonSerializer.Serialize(Load()) == JsonSerializer.Serialize(fixture),
                        $"buyback refusal {error} preserves the quoted item, bag, and money");
                }
                await Refusal(saved with { Money = saved.RedeemItems[0].Price - 1 }, 70);
                var occupied = Enumerable.Range(3, 46).Select(slot => weapon with
                    { Location = "main", Slot = slot, Identity = null });
                await Refusal(saved with { Items = [..saved.Items.Where(i => i.Location != "main"), ..occupied] }, 4);
                cmd.Parameters["$state"].Value = JsonSerializer.Serialize(saved);
                cmd.ExecuteNonQuery();
            }
            byte[] redeemFrame = buyer.Encode(307, [0]);
            await buyer.Write(redeemFrame);
            var ack = (await buyer.ReadUntil(1, 307)).Body;
            int slot = BitConverter.ToUInt16(ack, 1);
            var refresh = await buyer.ReadUntil(0, 13);
            Check(refresh.Body[0] == 0 && BitConverter.ToInt32(refresh.Body, 11) == 500,
                "inventory reconciliation follows the client's local buyback debit");
            Check(ack[0] == 1 && (await buyer.ReadUntil(0, 289)).Body[0] == 0, "successful buyback reports inventory slot and removes the row");
            var restored = Load();
            Check(restored.Money == 500 && restored.Items.Single(i => i.Location == "main" && i.Slot == slot)
                == (weapon with { Location = "main", Slot = slot }) && restored.RedeemItems.Length == 0,
                "buyback charges once and preserves the original equipment identity");
            await buyer.Write(redeemFrame);
            Check((await buyer.ReadUntil(1, 307)).Body is [0, 3, ..] && Load().Money == 500, "replayed buyback cannot deliver twice");
            if (job == 0)
            {
                var stock = LocalStore.InsertNativeItems(restored, [(1055, 22)], NativeItemCatalog.For(archive)).State;
                cmd.Parameters["$state"].Value = JsonSerializer.Serialize(stock);
                cmd.ExecuteNonQuery();
                int stackSlot = stock.Items.Single(i => i.ItemId == 1055 && i.Location == "main").Slot;
                var ids = new List<Guid>();
                for (int i = 0; i < 22; i++)
                {
                    var sale = store.SellNpcItem(account.Id, role.Id, template, archive, new(0, checked((short)stackSlot), 1, 0));
                    Check(sale.Error == 0, "sell one unit of the capacity fixture");
                    ids.Add(sale.Loaded.State.RedeemItems[^1].SaleId);
                }
                var retained = Load();
                Check(retained.RedeemItems.Select(row => row.SaleId).SequenceEqual(ids.Skip(1))
                    && retained.RedeemItems.All(row => row.Item.Count == 1),
                    "the 22nd sale drops only the oldest quote and stores each sold quantity");
                var stale = store.RedeemNpcItem(account.Id, role.Id, template, archive, 0, ids[0]);
                Check(stale.Error == 3 && Load().Money == retained.Money && Load().RedeemItems.Length == 21,
                    "a stale first-row identity cannot redeem its successor");
            }
        }
        Console.WriteLine("PASS encrypted NPC sale and buyback across reconnect for all 12 jobs: actual slot, price, equipment identity and replay");
    }

    private static async Task VerifyGoldSellerRows(NativeNetworkRecoverySelfTest.Client seller, ServerHost host,
        LocalStore store, string database, ChannelDefinition channel, LocalCharacter character,
        CharacterTemplate template, CancellationToken token)
    {
        var account = store.Login("other-auction-owner", 20, 1);
        Check(store.Create(account, "OtherAuctionOwner"u8.ToArray(), template) == 0, "create separate auction owner");
        var other = store.Characters(account.Id).Single();
        await using var peer = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await peer.Login(account.Login); await peer.Select(); await Barrier(peer);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open();
        byte[] first = Convert.FromHexString("89674523010000FF"), second = Convert.FromHexString("89674523020000FF");
        byte[] firstItem = new byte[87], secondItem = new byte[87];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(firstItem.AsSpan(1), 100260012);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(secondItem.AsSpan(1), 8474);
        firstItem[5] = 7; firstItem[10] = 3; firstItem[19] = 1; firstItem[27] = 19;
        secondItem[6] = 4;
        void Insert(int owner, byte[] key, int bid, int buyNow, int? buyer, int seconds, byte[] item)
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO native_gold_auction_listings(auction_id,seller_id,buyer_id,price,instant_price,expires_utc,item_data)
                VALUES($key,$owner,$buyer,$bid,$buy,unixepoch()+$seconds,$item)
                """;
            cmd.Parameters.AddWithValue("$key", key); cmd.Parameters.AddWithValue("$owner", owner);
            cmd.Parameters.AddWithValue("$buyer", (object?)buyer ?? DBNull.Value); cmd.Parameters.AddWithValue("$bid", bid);
            cmd.Parameters.AddWithValue("$buy", buyNow); cmd.Parameters.AddWithValue("$seconds", seconds);
            cmd.Parameters.AddWithValue("$item", item); cmd.ExecuteNonQuery();
        }
        async Task<byte[]> Query(NativeNetworkRecoverySelfTest.Client client)
        {
            await client.Send(188, [0]);
            return (await client.ReadUntil(1, 188)).Body;
        }
        Check((await Query(seller)).AsSpan(0, 3).SequenceEqual(new byte[] { 1, 0, 0 }), "empty seller list reads current records");
        Insert(character.Id, first, 120, 370, other.Id, 600, firstItem);
        Insert(character.Id, second, -1, 1900, null, 5500, secondItem);
        byte[] body = await Query(seller);
        Check(body.AsSpan(0, 3).SequenceEqual(new byte[] { 1, 0, 2 }), "native seller ACK contains two rows");
        void CheckRow(int at, byte[] key, int bid, int buyNow, byte[] name, int hours, byte[] item)
        {
            byte[] field = new byte[13];
            name.AsSpan(0, Math.Min(name.Length, 12)).CopyTo(field);
            var row = body.AsSpan(at, 117);
            Check(row[..8].SequenceEqual(key) && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(row[8..]) == bid
                && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(row[12..]) == buyNow && row.Slice(16, 13).SequenceEqual(field)
                && row[29] == hours && row[30..].SequenceEqual(item), "client seller row matches saved ID, prices, buyer and item");
        }
        CheckRow(3, first, 120, 370, other.Name, 1, firstItem);
        CheckRow(120, second, -1, 1900, [], 2, secondItem);
        Check((await Query(peer)).AsSpan(0, 3).SequenceEqual(new byte[] { 1, 0, 0 })
            && store.GoldAuctionListings(account.Id, character.Id).Count == 0,
            "a bidder or mismatched account cannot read the seller's private list");
        await seller.Send(189, [0]);
        Check((await seller.ReadUntil(1, 189)).Body.AsSpan(0, 4).SequenceEqual(new byte[] { 1, 0, 0, 0 }),
            "a seller does not see their listings in personal bids");
        await peer.Send(189, [0]);
        byte[] bids = (await peer.ReadUntil(1, 189)).Body;
        byte[] ownerName = new byte[13];
        character.Name.AsSpan(0, Math.Min(character.Name.Length, 12)).CopyTo(ownerName);
        Check(bids.AsSpan(0, 4).SequenceEqual(new byte[] { 1, 0, 1, 0 }) && bids.AsSpan(4, 8).SequenceEqual(first)
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bids.AsSpan(12)) == 120
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bids.AsSpan(16)) == 370
            && bids.AsSpan(20, 13).SequenceEqual(ownerName)
            && System.Buffers.Binary.BinaryPrimitives.ReadDoubleLittleEndian(bids.AsSpan(33)) == 1.0
            && bids[41] == 1 && bids.AsSpan(42, 87).SequenceEqual(firstItem), "bidder list contains its own native 125-byte row");
        var restingAccount = store.Login("auction-resting", 20, 1);
        Check(store.Create(restingAccount, "RestingOwner"u8.ToArray(), template) == 0, "create independent resting account");
        using var restriction = db.CreateCommand();
        restriction.CommandText = """
            INSERT INTO member_punish_info(m_id,punish_type,occ_time,punish_value,apply_flag,start_time,end_time)
              VALUES($account,10,1,0,1,1,2)
            """;
        restriction.Parameters.AddWithValue("$account", restingAccount.Id);
        restriction.ExecuteNonQuery();
        await using (var restricted = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token))
        {
            var ack = await restricted.LoginWithScriptVersion(restingAccount.Login, 20080418);
            var reader = new PacketReader(ack.Body);
            Check(reader.Byte() == 1, "resting account can log in");
            reader.Ascii(20); reader.Bytes(8); reader.I32(); reader.Ascii(16);
            reader.Bytes(8 + 1 + 5);
            Check(reader.Byte() == 1, "login publishes the active resting marker");
            await restricted.Select(); await Barrier(restricted);
            foreach (ushort command in new ushort[] { 188, 189 })
            {
                await restricted.Send(command, [0]);
                int length = command == 188 ? 3 : 4;
                Check((await restricted.ReadUntil(1, command)).Body.AsSpan(0, length)
                    .SequenceEqual(command == 188 ? new byte[] { 1,0,0 } : new byte[] { 1,0,0,0 }),
                    "personal listing dispatch checks channel presence and character selection for resting accounts");
            }
            await restricted.Send(184, [0, ..first]);
            Check((await restricted.ReadUntil(1,184)).Body.AsSpan(0,3).SequenceEqual(new byte[] {0,207,0}),
                "resting restriction precedes the gold cancellation owner check");
        }
        restriction.CommandText = "UPDATE member_punish_info SET apply_flag=0 WHERE m_id=$account";
        restriction.ExecuteNonQuery();
        Check(!store.Login(restingAccount.Login, 20, 1).RestingUser, "cleared resting marker is absent on next login");
        async Task Cancel(NativeNetworkRecoverySelfTest.Client client, byte error)
        {
            await client.Send(184, [0, ..first]);
            var response = await client.ReadUntil(1,184);
            byte[] expected = error == 0 ? [1,0] : [0,error,0];
            Check(response.Body.AsSpan().StartsWith(expected), $"gold cancellation result {error}");
        }
        await Cancel(peer, 154);
        await Cancel(seller, 153); // A display row alone is not an owned attachment.
        using var escrow = db.CreateCommand();
        var attachment = new WorldItem("auction", 0, 100260012, 1, 3) { Attributes=7, Identity=new(1,0,19) };
        escrow.CommandText = """
            INSERT INTO native_gold_auction_escrow(auction_id,seller_id,item_document,deposit,sender_name,expiry_text)
              VALUES($key,$seller,$item,10000,$sender,X'');
            """;
        escrow.Parameters.AddWithValue("$key", first);
        escrow.Parameters.AddWithValue("$seller", character.Id);
        escrow.Parameters.AddWithValue("$item", JsonSerializer.Serialize(attachment));
        escrow.Parameters.AddWithValue("$sender", "拍賣場"u8.ToArray());
        escrow.ExecuteNonQuery();
        await Cancel(seller, 153); // The bid itself must also be funded.
        escrow.CommandText = """
            INSERT INTO native_gold_auction_bid_escrow(auction_id,buyer_id,reserved_gold) VALUES($key,$buyer,120);
            CREATE TRIGGER reject_cancel_history BEFORE INSERT ON native_gold_auction_cancellations
              BEGIN SELECT RAISE(IGNORE); END;
            """;
        escrow.Parameters.AddWithValue("$buyer", other.Id); escrow.ExecuteNonQuery();
        await Cancel(seller, 153);
        escrow.CommandText = "SELECT COUNT(*) FROM native_mail WHERE receiver_id IN ($seller,$buyer)";
        Check(Equals(escrow.ExecuteScalar(), 0L), "failed cancellation rolls back the item and refund letters");
        escrow.CommandText = "DROP TRIGGER reject_cancel_history"; escrow.ExecuteNonQuery();
        await Cancel(seller, 0); await Cancel(seller, 150);
        escrow.CommandText = """
            SELECT s.money,s.item,s.text,b.money,b.item,b.text,s.sender_name,b.sender_name FROM native_gold_auction_cancellations c
            JOIN native_mail s ON s.id=c.seller_postal_id AND s.receiver_id=$seller
            JOIN native_mail b ON b.id=c.buyer_postal_id AND b.receiver_id=$buyer WHERE c.auction_id=$key
            """;
        using (var settled = escrow.ExecuteReader())
        {
            Check(settled.Read() && settled.GetInt32(0) == 0 && JsonSerializer.Deserialize<WorldItem>(settled.GetString(1))
                == (attachment with { Location="mail" }) && settled.GetInt32(3) == 120 && settled.IsDBNull(4)
                && System.Text.Encoding.UTF8.GetString((byte[])settled[2]).StartsWith("[物品已經取消登錄] \n")
                && System.Text.Encoding.UTF8.GetString((byte[])settled[5]).StartsWith("[販賣人已經取消登錄物品]\n")
                && ((byte[])settled[6]).AsSpan().SequenceEqual("拍賣場"u8)
                && ((byte[])settled[7]).AsSpan().SequenceEqual("拍賣場"u8) && !settled.Read(),
                "cancellation mails the original item without its deposit and refunds the confirmed bid once");
        }
        Console.WriteLine("PASS encrypted gold auction cancellation: owner, resting restriction, escrow, rollback and both return letters");
        Console.WriteLine("PASS encrypted gold seller listings: two 117-byte rows, 64-bit keys, byte-exact item data and owner isolation");
    }

    private static async Task VerifyGoldRegistration(ServerHost host, LocalStore store, string database, NativePvfArchive archive,
        ChannelDefinition channel, CharacterTemplate template, CancellationToken token)
    {
        var account = store.Login("auction-register", 20, 1);
        Check(store.Create(account, "GoldRegistrar"u8.ToArray(), template) == 0, "create isolated gold auction seller");
        int seller = store.Characters(account.Id).Single().Id;
        var initial = store.LoadCharacter(account.Id, seller, template, archive);
        var catalog = NativeItemCatalog.For(archive);
        var auction = NativeAuctionCatalog.For(archive);
        var definition = NativeCharacterInitialData.Index(archive, "stackable/stackable.lst").Keys.Order()
            .Where(id => id != 4332 && auction.Items.TryGetValue(id,out var value) && NativeAuctionCatalog.StackableCategory(value.Category))
            .Select(id => { try { return catalog.Get(id); } catch (InvalidDataException) { return null; } })
            .First(item => item is { Stackable:true, StackLimit:>=5, Packagable:true, AttachType:"[free]", PeriodDays:0,
                ExpirationDate:0, CashPrice:0, InventoryCategory:2 } && !initial.State.Items.Any(i => i.ItemId == item.Id))!;
        var stocked = LocalStore.InsertNativeItems(initial.State, [(definition.Id,5)], catalog).State with { Money=20000 };
        int slot = stocked.Items.Single(i => i.ItemId==definition.Id).Slot;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString());
        db.Open(); using var sql=db.CreateCommand();
        sql.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$seller";
        sql.Parameters.AddWithValue("$doc", JsonSerializer.Serialize(stocked)); sql.Parameters.AddWithValue("$seller",seller);
        Check(sql.ExecuteNonQuery()==1,"seed the actual seller inventory");
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await client.Login(account.Login); await client.Select(); await Barrier(client);
        using var request=new PacketWriter();
        request.Byte(0); request.Byte(0); request.U16((ushort)slot); request.I32(definition.Id); request.I32(3);
        request.I32(120); request.I32(180); request.I32(60); request.Zeros(9);
        var packet=client.Encode(183,request.ToArray());
        sql.CommandText="CREATE TRIGGER fail_auction_receipt BEFORE INSERT ON native_gold_auction_registrations BEGIN SELECT RAISE(IGNORE); END";
        sql.ExecuteNonQuery();
        await client.Write(packet);
        Check((await client.ReadUntil(1,183)).Body.AsSpan(0,3).SequenceEqual(new byte[]{0,153,0}),"failed registration receipt is rejected");
        var failed=store.LoadCharacter(account.Id,seller,template,archive).State;
        Check(failed.Money==20000 && failed.Items.Single(i=>i.Slot==slot && i.Location=="main").Count==5
            && store.GoldAuctionListings(account.Id,seller).Count==0,"registration rollback retains deposit and stack");
        sql.CommandText="DROP TRIGGER fail_auction_receipt";sql.ExecuteNonQuery();
        for (int attempt=0;attempt<2;attempt++)
        {
            await client.Write(packet);
            Check((await client.ReadUntil(1,183)).Body.AsSpan(0,2).SequenceEqual(new byte[]{1,0}),"registration retry or replay succeeds");
            var goldRefresh = (await client.ReadUntil(0,14)).Body;
            var stackRefresh = (await client.ReadUntil(0,14)).Body;
            Check(BinaryPrimitives.ReadUInt16LittleEndian(goldRefresh.AsSpan(3)) == 0
                && BinaryPrimitives.ReadInt32LittleEndian(goldRefresh.AsSpan(9)) == 10000
                && BinaryPrimitives.ReadUInt16LittleEndian(stackRefresh.AsSpan(3)) == slot
                && BinaryPrimitives.ReadInt32LittleEndian(stackRefresh.AsSpan(9)) == 2,
                "after the local deposit and stack deduction, CMD183 is followed by both committed absolute slots");
        }
        var committed=store.LoadCharacter(account.Id,seller,template,archive).State;
        Check(committed.Money==10000 && committed.Items.Single(i=>i.Slot==slot && i.Location=="main").Count==2,
            "replay debits precisely one deposit and removes the offered quantity");
        await client.Send(188,[0]); var list=(await client.ReadUntil(1,188)).Body;
        Check(list.AsSpan(0,3).SequenceEqual(new byte[]{1,0,1}) &&
            System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(list.AsSpan(34))==definition.Id &&
            System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(list.AsSpan(39))==3,"seller sees the newly registered stack");
        await client.Send(184,[0,..list.AsSpan(3,8).ToArray()]);
        Check((await client.ReadUntil(1,184)).Body.AsSpan(0,2).SequenceEqual(new byte[]{1,0}),"cancel the client-created listing");
        var mail=store.MailPage(account.Id,seller,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),new NativeMailCursor(),false).Rows.Single();
        Check(mail.Money==0 && mail.Item?.ItemId==definition.Id && mail.Item.Count==3,"seller receives the exact split stack");
        Console.WriteLine("PASS encrypted gold registration, transaction rollback, replay, seller list and cancellation of a player-owned stack");
        // Sell the two remaining units using a distinct command sequence.
        using var secondRequest = new PacketWriter();
        secondRequest.Byte(0); secondRequest.Byte(0); secondRequest.U16((ushort)slot); secondRequest.I32(definition.Id); secondRequest.I32(2);
        secondRequest.I32(100); secondRequest.I32(200); secondRequest.I32(100); secondRequest.Zeros(9);
        await client.Send(183, secondRequest.ToArray());
        Check((await client.ReadUntil(1,183)).Body[0]==1, "second native listing accepted");
        await client.Send(188,[0]); list=(await client.ReadUntil(1,188)).Body;
        byte[] saleKey = list.AsSpan(3,8).ToArray();
        async Task<(LocalAccount Account,int Role,NativeNetworkRecoverySelfTest.Client Peer)> Buyer(string login)
        {
            var owner=store.Login(login,20,1);
            Check(store.Create(owner,System.Text.Encoding.ASCII.GetBytes(login),template)==0,"create native bidder");
            int role=store.Characters(owner.Id).Single().Id;
            var buyerState=store.LoadCharacter(owner.Id,role,template,archive).State with { Money=1000 };
            using var seed=db.CreateCommand();
            seed.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            seed.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(buyerState)); seed.Parameters.AddWithValue("$id",role); seed.ExecuteNonQuery();
            var peer=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
            await peer.Login(login); await peer.Select(); await Barrier(peer);
            return (owner,role,peer);
        }
        byte[] Bid(int price)
        {
            using var fields=new PacketWriter(); fields.Byte(0); fields.I32(price); fields.Bytes(saleKey);
            fields.FixedAscii("GoldRegistra",13);
            return fields.ToArray();
        }
        var firstBuyer=await Buyer("GoldBidOne"); await using var bidOne=firstBuyer.Peer;
        var lastBuyer=await Buyer("GoldBidTwo"); await using var bidTwo=lastBuyer.Peer;
        async Task<byte[]> Search(uint start)
        {
            using var fields=new PacketWriter();
            fields.Byte(0); fields.U32(start); fields.Byte(0); fields.Byte(31); fields.Byte(1);
            fields.U16(0); fields.I32(definition.Id); fields.Zeros(6); fields.Byte(0); fields.Byte(7);
            await bidOne.Send(186,fields.ToArray());
            return (await bidOne.ReadUntil(1,186)).Body;
        }
        async Task<byte[]> Quote()
        {
            using var fields=new PacketWriter(); fields.Byte(0); fields.I32(definition.Id); fields.Byte(0); fields.Zeros(13);
            await bidOne.Send(182,fields.ToArray());
            return (await bidOne.ReadUntil(1,182)).Body;
        }
        var search=await Search(0);
        Check(search.AsSpan(0,8).SequenceEqual(new byte[]{1,0,1,0,0,0,1,0})
            && search.AsSpan(8,8).SequenceEqual(saleKey)
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(search.AsSpan(51))==definition.Id
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(search.AsSpan(141))==100,
            "public item search exposes the seller's real 137-byte entry and stored unit price");
        async Task<byte[]> Category(ushort category, byte rarity, byte minLevel, byte maxLevel)
        {
            using var fields = new PacketWriter();
            fields.Byte(0); fields.U32(0); fields.U16(category); fields.Byte(rarity); fields.Byte(0); fields.Byte(31);
            fields.Byte(minLevel); fields.Byte(maxLevel); fields.Zeros(6); fields.Byte(0); fields.Byte(7);
            await bidOne.Send(187,fields.ToArray());
            return (await bidOne.ReadUntil(1,186)).Body;
        }
        var itemCategory = auction.Items[definition.Id];
        var categoryRow = await Category(itemCategory.Category, itemCategory.Rarity, 0, 0);
        Check(categoryRow.AsSpan(0,8).SequenceEqual(new byte[]{1,0,1,0,0,0,1,0}) &&
            categoryRow.AsSpan(8,8).SequenceEqual(saleKey), "category query returns actual posted items on CMD186");
        Check((await Category(itemCategory.Category,(byte)((itemCategory.Rarity+1)%6),0,0))
            .AsSpan(0,8).SequenceEqual(new byte[]{1,0,0,0,0,0,0,0}), "category query applies PVF rarity");
        if (itemCategory.Category is >=13001 and <=13006)
            Check((await Category(13000,6,0,0)).AsSpan(8,8).SequenceEqual(saleKey), "parent category includes the native child");
        Check((await Search(1)).AsSpan(0,8).SequenceEqual(new byte[]{1,0,0,0,0,0,0,0}),"later page skips the sold lot position");
        var quote=await Quote();
        Check(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(quote.AsSpan(2))==-1
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(quote.AsSpan(6))==100
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(quote.AsSpan(18))==2,"quote gives market rows before its first sale");
        await bidOne.Send(185,Bid(104));
        Check((await bidOne.ReadUntil(1,185)).Body.AsSpan(0,3).SequenceEqual(new byte[]{0,157,0}),"minimum bid enforced");
        await bidOne.Send(185,Bid(105)); Check((await bidOne.ReadUntil(1,185)).Body[0]==1,"first funded bid");
        await bidOne.Send(185,Bid(110)); Check((await bidOne.ReadUntil(1,185)).Body[1]==156,"own repeated upper bid rejected");
        var buy=bidTwo.Encode(185,Bid(200));
        sql.CommandText="CREATE TRIGGER fail_sale BEFORE INSERT ON native_gold_auction_sales BEGIN SELECT RAISE(IGNORE); END"; sql.ExecuteNonQuery();
        await bidTwo.Write(buy); Check((await bidTwo.ReadUntil(1,185)).Body[1]==153,"injected sale failure");
        sql.CommandText="DROP TRIGGER fail_sale"; sql.ExecuteNonQuery();
        Check(store.LoadCharacter(lastBuyer.Account.Id,lastBuyer.Role,template,archive).State.Money==1000
            && store.GoldAuctionListings(firstBuyer.Account.Id,firstBuyer.Role,true).Count==1,
            "failed buyout rolls back the wallet and preserves the existing bid");
        for (int retry=0;retry<2;retry++)
        {
            await bidTwo.Write(buy); Check((await bidTwo.ReadUntil(1,185)).Body[0]==1,"buyout or replay acknowledged");
        }
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var refund=store.MailPage(firstBuyer.Account.Id,firstBuyer.Role,now,new NativeMailCursor(),false).Rows.Single();
        var won=store.MailPage(lastBuyer.Account.Id,lastBuyer.Role,now,new NativeMailCursor(),false).Rows.Single();
        var proceeds=store.MailPage(account.Id,seller,now,new NativeMailCursor(),false).Rows.Single(row=>row.Item==null);
        var afterSale=await Quote();
        int firstPrice=NativeAuctionCatalog.StackableCategory(auction.Items[definition.Id].Category)?100:200;
        Check(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(afterSale.AsSpan(2))==firstPrice
            && (await Search(0)).AsSpan(0,8).SequenceEqual(new byte[]{1,0,0,0,0,0,0,0}),
            "the first committed sale sets the quoted native price and removes the public listing");
        Check(refund.Money==105 && won.Item?.Count==2 && won.Item.ItemId==definition.Id && proceeds.Money==10190
            && store.GoldAuctionListings(account.Id,seller).Count==0
            && store.LoadCharacter(lastBuyer.Account.Id,lastBuyer.Role,template,archive).State.Money==800,
            "buyout settles one stack, refunds the earlier bid, returns the deposit and collects commission exactly once");
        Console.WriteLine("PASS encrypted gold auction bid, outbid refund, buyout, rollback, deposit and commission");
        // Claiming the first cancelled package puts three units back into the seller's bag.
        using var claim = new PacketWriter(); claim.U32((uint)mail.Id);
        await client.Send((ushort)CommandType.ENUM_CMDPACKET_MAILBOX_EXTRACT_ITEM, claim.ToArray());
        Check((await client.ReadUntil(1,(ushort)CommandType.ENUM_CMDPACKET_MAILBOX_EXTRACT_ITEM)).Body[0]==1, "claim returned stock");
        var expiredStock=store.LoadCharacter(account.Id,seller,template,archive).State;
        int returnedSlot=expiredStock.Items.Single(i=>i.ItemId==definition.Id).Slot;
        var paid=store.ClaimMail(account.Id,seller,template,archive,(uint)proceeds.Id,now);
        Check(paid.Error==0,"claim sale proceeds for the next deposit");
        using var timed=new PacketWriter(); timed.Byte(0); timed.Byte(0); timed.U16((ushort)returnedSlot); timed.I32(definition.Id);
        timed.I32(3); timed.I32(100); timed.I32(-1); timed.I32(0); timed.Zeros(9);
        await client.Send(183,timed.ToArray()); Check((await client.ReadUntil(1,183)).Body[0]==1,"list a timed auction");
        saleKey=store.GoldAuctionListings(account.Id,seller).Single().AuctionId;
        await bidOne.Send(185,Bid(105)); Check((await bidOne.ReadUntil(1,185)).Body[0]==1,"reserve winning timed bid");
        long end=store.GoldAuctionListings(account.Id,seller).Single().ExpiresUtc;
        using var resources = new NativePvfResources(archive.Path,1);
        var letters = new NativeAuctionLetters(Path.GetDirectoryName(database)!);
        Check(!store.DueGoldAuctions(end,true).Any(k=>k.SequenceEqual(saleKey))
            && store.SettleExpiredGoldBid(saleKey,end,resources,letters).Count==0,"bid remains open at the exact expiry second");
        Check(store.DueGoldAuctions(end+1,true).Any(k=>k.SequenceEqual(saleKey))
            && store.SettleExpiredGoldBid(saleKey,end+1,resources,letters).Count==2
            && store.SettleExpiredGoldBid(saleKey,end+1,resources,letters).Count==0,"timed sale notifies both recipients once");
        var winnerMail=store.MailPage(firstBuyer.Account.Id,firstBuyer.Role,end+1,new NativeMailCursor(),false).Rows
            .Single(r=>r.Item?.ItemId==definition.Id);
        Check(winnerMail.Item!.Count==3 &&
            store.MailPage(account.Id,seller,end+1,new NativeMailCursor(),false).Rows.Any(r=>r.Money==10100),
            "timed buyer receives three items and seller receives the winning bid net of commission plus deposit");
        Console.WriteLine("PASS funded gold auction expiry, equality boundary, winner and seller mail, idempotent retry");
        // The winner owns all three units. Relist them at 50 each and sell them in two purchases.
        Check(store.ClaimMail(firstBuyer.Account.Id,firstBuyer.Role,template,archive,(uint)winnerMail.Id,now).Error==0,"claim timed lot");
        var timedPayment=store.MailPage(account.Id,seller,end+1,new NativeMailCursor(),false).Rows.Single(r=>r.Money==10100);
        Check(store.ClaimMail(account.Id,seller,template,archive,(uint)timedPayment.Id,now).Error==0,"claim timed sale for split listing");
        var replenished=LocalStore.InsertNativeItems(store.LoadCharacter(account.Id,seller,template,archive).State,[(definition.Id,3)],catalog).State;
        sql.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$seller";
        sql.Parameters["$doc"].Value=JsonSerializer.Serialize(replenished); sql.ExecuteNonQuery();
        int splitSlot=replenished.Items.Single(i=>i.ItemId==definition.Id).Slot;
        using var split=new PacketWriter(); split.Byte(0); split.Byte(0); split.U16((ushort)splitSlot); split.I32(definition.Id);
        split.I32(3); split.I32(-1); split.I32(150); split.I32(50); split.Zeros(9);
        await client.Send(183,split.ToArray()); Check((await client.ReadUntil(1,183)).Body[0]==1,"register stack for partial sale");
        saleKey=store.GoldAuctionListings(account.Id,seller).Single().AuctionId;
        byte[] Purchase(int count)
        {
            using var w=new PacketWriter(); w.I32(count*50); w.I32(count); w.Bytes(saleKey); w.FixedAscii("GoldRegistra",13);
            return w.ToArray();
        }
        int balance=store.LoadCharacter(lastBuyer.Account.Id,lastBuyer.Role,template,archive).State.Money;
        var partial=bidTwo.Encode(331,Purchase(1));
        sql.CommandText="CREATE TRIGGER fail_split BEFORE INSERT ON native_gold_auction_partial_sales BEGIN SELECT RAISE(IGNORE); END"; sql.ExecuteNonQuery();
        await bidTwo.Write(partial); Check((await bidTwo.ReadUntil(1,331)).Body[1]==153,"failed split sale rolls back");
        sql.CommandText="DROP TRIGGER fail_split"; sql.ExecuteNonQuery();
        for(int i=0;i<2;i++){await bidTwo.Write(partial);Check((await bidTwo.ReadUntil(1,331)).Body[0]==1,"partial purchase replay");}
        var remainder=store.GoldAuctionListings(account.Id,seller).Single();
        Check(remainder.InstantPrice==100 && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(remainder.ItemData.AsSpan(6))==2,
            "partial purchase retains two units with the correct price");
        await bidTwo.Send(331,Purchase(2));Check((await bidTwo.ReadUntil(1,331)).Body[0]==1,"buy final two units");
        sql.CommandText="SELECT quantity,price,deposit,commission FROM native_gold_auction_partial_sales WHERE auction_id=$splitKey ORDER BY rowid";
        sql.Parameters.AddWithValue("$splitKey",saleKey);
        using(var sales=sql.ExecuteReader())
            Check(sales.Read() && sales.GetInt32(0)==1 && sales.GetInt32(1)==50 && sales.GetInt32(2)==0 && sales.GetInt32(3)==2
                && sales.Read() && sales.GetInt32(0)==2 && sales.GetInt32(1)==100 && sales.GetInt32(2)==10000 && sales.GetInt32(3)==5 && !sales.Read(),
                "two partial sale receipts return the deposit exactly once");
        Check(store.GoldAuctionListings(account.Id,seller).Count==0 &&
            store.LoadCharacter(lastBuyer.Account.Id,lastBuyer.Role,template,archive).State.Money==balance-150,
            "completed partial purchases remove the listing and debit precisely the two prices");
        Console.WriteLine("PASS encrypted partial gold auction purchase, remainder, replay, rollback and final deposit refund");
    }

    private static async Task VerifyCharacterSlotExpansion(NativePvfArchive archive, string directory,
        CharacterTemplate template, ChannelDefinition channel, CancellationToken token)
    {
        const string shop = "etc/newcashshop.etc";
        Directory.CreateDirectory(directory);
        string pvfPath = Path.Combine(directory, "slot.pvf");
        var edited = NativePvfFixture.ChangeAfter(archive, shop, "[item]", 2, 2660239);
        edited = NativePvfFixture.ChangeAfter(archive, shop, "[item]", 3, 1, edited);
        edited = NativePvfFixture.ChangeAfter(archive, shop, "[item]", 4, 5, edited);
        NativePvfFixture.Write(archive, pvfPath, new Dictionary<string, byte[]> { [shop] = edited });
        using var variant = new NativePvfArchive(pvfPath);
        var coupon = NativeCeraCatalog.For(variant).Goods.Values.Single(g => g.ItemId == 2660239);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("slot-customer", 20, 1);
        Check(store.Create(account, "SlotBuyer"u8.ToArray(), template) == 0, "create slot expansion fixture");
        var role = store.Characters(account.Id).Single();
        var owner = store.LoadCharacter(account.Id, role.Id, template, variant);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
        sql.Parameters.AddWithValue("$id", role.Id);
        sql.Parameters.AddWithValue("$state", JsonSerializer.Serialize(owner.State with { Money = 30 }));
        Check(sql.ExecuteNonQuery() == 1, "fund slot fixture");
        using var log = new StringWriter();
        await using var host = new ServerHost(variant, directory, log, snapshotTempRootForTest: Path.Combine(directory, "snapshots"));
        await using var lobby = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await using var buyer = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await lobby.Login(account.Login); await buyer.Login(account.Login); await buyer.Select(); await Barrier(buyer);
        async Task Roster(byte limit, byte effect)
        {
            await lobby.Send(8, [0, 0, 2]);
            Check((await lobby.ReadUntil(0, 2)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 2, limit, effect }),
                "existing lobby reads current account limit and effect");
        }
        using var cart = new PacketWriter();
        cart.U16(0); cart.Byte(0); cart.Byte(1); cart.Byte(0); cart.Byte(0); cart.U32(coupon.GoodsNo); cart.Byte(0); cart.Byte(0);
        byte[] request = buyer.Encode(64, cart.ToArray());
        async Task Buy(byte[] frame, byte? limit)
        {
            int before = buyer.Seen.Count;
            await buyer.Write(frame);
            var result = await buyer.ReadUntil(1, 64);
            Check(result.Body[0] == (limit.HasValue ? 1 : 0), "slot expansion purchase ACK");
            var updates = buyer.Seen.Skip(before).Where(p => p.Class == 0 && p.Id == 66).ToArray();
            Check(limit.HasValue
                ? updates.Length == 1 && updates[0].Body.AsSpan(0, 3).SequenceEqual(new byte[] { 8, 0, limit.Value })
                : updates.Length == 0, "slot expansion publishes its one-byte limit only after commit");
        }
        await Roster(18, 18);
        sql.CommandText = "CREATE TRIGGER slot_rollback BEFORE INSERT ON native_cera_receipts BEGIN SELECT RAISE(ABORT,'fixture'); END";
        sql.ExecuteNonQuery();
        try { await Buy(request, null); await Roster(18, 18); }
        finally { sql.CommandText = "DROP TRIGGER slot_rollback"; sql.ExecuteNonQuery(); }
        await Buy(request, 19); await Roster(19, 18);
        await buyer.Send(412, []);
        Check((await buyer.ReadUntil(1, 412)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 7 }), "town cannot confirm a lobby effect");
        await lobby.Send(412, []);
        Check((await lobby.ReadUntil(1, 412)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 1, 19, 19 }), "confirm pending effect");
        await lobby.Send(412, []);
        Check((await lobby.ReadUntil(1, 412)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 18 }), "already confirmed effect rejects replay");
        await Buy(buyer.Encode(64, cart.ToArray()), 20);
        await Buy(request, 20);
        await Buy(buyer.Encode(64, cart.ToArray()), 21);
        await Buy(buyer.Encode(64, cart.ToArray()), null);
        await Roster(21, 19);
        var saved = new LocalStore(database);
        Check(saved.Login(account.Login, 20, 1) is { SlotLimit: 21, SlotEffectCount: 19 }
            && saved.LoadCharacter(account.Id, role.Id, template, variant).State.Money == 15,
            "three committed expansions and debits persist across store restart");
        Console.WriteLine("PASS encrypted account slot expansion, rollback, replay, cross-session confirmation and cap");
    }

    private static async Task VerifyReportedShopCart(NativePvfArchive archive, string database, LocalStore store,
        ServerHost host, CharacterTemplate template, ChannelDefinition channel, CancellationToken token)
    {
        var account = store.Login("shop-wire-reported", 20, 1);
        store.CreditCeraWallet(account.Id, new(37, 2, 5), "wire-cart-initial", "isolated selection balance");
        Check(store.Create(account, "ReportedShop"u8.ToArray(), template) == 0, "create isolated shop customer");
        var character = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, character.Id, template, archive);
        string scheduleDirectory = Path.Combine(Path.GetDirectoryName(database)!, "daily-schedule");
        Directory.CreateDirectory(Path.Combine(scheduleDirectory, "cfg"));
        var shipped = NativeChannelSchedule.Load(scheduleDirectory);
        File.WriteAllText(Path.Combine(scheduleDirectory, "cfg", "siroco.cfg"), "fatigue_time = 09\n");
        var custom = NativeChannelSchedule.Load(scheduleDirectory);
        var boundary = new DateTimeOffset(2026, 11, 21, 6, 0, 0, TimeSpan.FromHours(8));
        long day = shipped.DayStart(boundary);
        var fatigueRules = NativeFatigueRules.Load(archive);
        Check(day == boundary.ToUnixTimeSeconds() && shipped.DayStart(boundary.AddSeconds(-1)) == day - 86400
            && custom.DayStart(boundary) == day - 21 * 3600 && custom.DayStart(boundary.AddHours(3)) == day + 3 * 3600,
            "the shipped realm and local cfg use their configured Taiwan day boundaries");
        Check(fatigueRules.Maximum(100, false) == 156
            && fatigueRules.Maximum(100, true) == 156 + fatigueRules.WeekendBonus
            && fatigueRules.Maximum(0, false) == 0
            && fatigueRules.Maximum(150, true) == 234 + fatigueRules.WeekendBonus,
            "event 2 and event 87 independently control base and additional fatigue");
        var overLimit = initial.State with { Fatigue = 180, MaximumFatigue = 206 };
        var questCatalog = NativeQuestCatalog.Load(archive);
        var reducedLimit = overLimit.AtFatigueDay(day - 86400, 156, questCatalog);
        Check(reducedLimit.Fatigue == 180 && reducedLimit.MaximumFatigue == 156,
            "an ended fatigue event lowers the native cap without fabricating a fatigue refund");
        var completed = (byte[])reducedLimit.ClearedQuests.Clone();
        completed[101] = completed[173] = 1;
        var yesterday = reducedLimit with { ClearedQuests = completed };
        var today = yesterday.AtFatigueDay(day, 156, questCatalog);
        Check(today.ClearedQuests[173] == 0 && today.ClearedQuests[101] == 1 && completed[173] == 1
            && yesterday.AtFatigueDay(day - 86400, 156, questCatalog).ClearedQuests[173] == 1,
            "a new service day resets the daily alchemy quest exactly once and preserves the Linus story quest");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id", character.Id);
            cmd.Parameters.AddWithValue("$state", JsonSerializer.Serialize(initial.State with
                { Money = 4, CargoCapacity = 0, Fatigue = 15, UsedFatigue = 18 }));
            Check(cmd.ExecuteNonQuery() == 1, "fund four one-gold purchases in the isolated store");
        }
        var towns = NativeTownCatalog.For(archive);
        ushort maximumAtStart = fatigueRules.Maximum(store.MaximumFatigueFactor, store.WeekendFatigueEvent);
        LoadedCharacter SelectAt(long start, ushort maximum = 156) =>
            store.EnterTownOnSelection(account.Id, character.Id, template, archive, towns, start, maximum,
                NativeBlacklistRules.Load(archive), start);
        Check(SelectAt(day - 86400).State is { Fatigue: 15, UsedFatigue: 18 }
            && SelectAt(day - 86400).State is { Fatigue: 15, UsedFatigue: 18 },
            "the migration preserves an undated role's fatigue and same-day reselection");
        Check(SelectAt(day, maximumAtStart).State is { Fatigue: 0, UsedFatigue: 0 }
            && store.LoadCharacter(account.Id, character.Id, template, archive).State is { FatigueDayStartUtc: var dayStart }
            && dayStart == day && store.LoadCharacter(account.Id, character.Id, template, archive).State.MaximumFatigue == maximumAtStart,
            "the next reset clears both counters and persists the current PVF/event maximum");
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token))
        {
            await client.Login(account.Login); await client.Select(); await Barrier(client);
            Check(BitConverter.ToInt32(client.Seen.Single(p => p.Class == 1 && p.Id == 4).Body, 18) == 37,
                "character selection reports this account's CERA balance before the shop opens");
            using var overBudget = new PacketWriter();
            overBudget.U16(0); overBudget.Byte(0); overBudget.Byte(6);
            foreach (uint number in new uint[] { uint.MaxValue, 10012, 10060, 10000, 20003, 10905 })
            { overBudget.Byte(0); overBudget.Byte(0); overBudget.U32(number); overBudget.Byte(0); overBudget.Byte(0); }
            var request = client.Encode(64, overBudget.ToArray());
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int firstPacket = client.Seen.Count;
                await client.Write(request); await Barrier(client);
                var replies = client.Seen.Skip(firstPacket).Where(p => p.Class == 1 && p.Id == 64).ToArray();
                Check(replies.Length == 2 && BitConverter.ToUInt16(replies[0].Body, 2) == 21
                    && BitConverter.ToUInt32(replies[0].Body, 9) == uint.MaxValue
                    && BitConverter.ToUInt16(replies[1].Body, 2) == 10 && BitConverter.ToInt32(replies[1].Body, 5) == -1
                    && BitConverter.ToUInt32(replies[1].Body, 9) == 0 && BitConverter.ToInt32(replies[1].Body, 13) == 1
                    && BitConverter.ToInt32(replies[1].Body, 17) == 1
                    && !client.Seen.Skip(firstPacket).Any(p => p.Class == 0 && p.Id is 14 or 53 or 66)
                    && store.LoadCharacter(account.Id, character.Id, template, archive).State.Money == 4,
                    "CMD64: item preflight error followed by one cart budget error, including same-frame replay");
            }
            using var cart = new PacketWriter();
            cart.U16(0); cart.Byte(0); cart.Byte(4);
            foreach (uint goods in new uint[] { 10060, 10000, 20003, 10905 })
            { cart.Byte(0); cart.Byte(0); cart.U32(goods); cart.Byte(0); cart.Byte(0); }
            int start = client.Seen.Count;
            await client.Send(64, cart.ToArray()); await Barrier(client);
            var packets = client.Seen.Skip(start).ToArray();
            var acks = packets.Where(p => p.Class == 1 && p.Id == 64).ToArray();
            Check(acks.Length == 4 && acks.All(p => p.Body[0] == 1)
                && BitConverter.ToInt32(acks[2].Body, 18) == 24
                && packets.Any(p => p.Class == 0 && p.Id == 66 && p.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 11, 0, 8, 0 }))
                && packets.Any(p => p.Class == 0 && p.Id == 66 && p.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 7, 0, 24, 0 }))
                && packets.Any(p => p.Class == 0 && p.Id == 14 && p.Body[0] == 7
                    && BitConverter.ToUInt16(p.Body, 3) == 189 && BitConverter.ToInt32(p.Body, 5) == 24
                    && BitConverter.ToInt32(p.Body, 9) == 1000), "encrypted checkout updates both capacities and the actual feed slot");
        }
        store.CreditCeraWallet(account.Id, new(11), "wire-cart-next", "isolated balance after disconnect");
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token))
        {
            await client.Login(account.Login); await client.Select(); await Barrier(client);
            Check(BitConverter.ToInt32(client.Seen.Single(p => p.Class == 1 && p.Id == 4).Body, 18) == 48,
                "reselection reloads the changed account balance independently of gold purchases");
            var entry = client.Seen.Where(p => p.Class == 0 && p.Id == 13).ToArray();
            Check(entry.Any(p => p.Body[0] == 0 && BitConverter.ToUInt16(p.Body, 1) == 8)
                && entry.Any(p => p.Body[0] == 2 && BitConverter.ToUInt16(p.Body, 1) == 24)
                && entry.Any(p => p.Body[0] == 7 && BitConverter.ToInt32(p.Body, 9) == 1000),
                "reconnecting receives the expanded inventory, vault and saved creature food");
            var beforeSale = store.LoadCharacter(account.Id, character.Id, template, archive).State;
            var feed = beforeSale.Items.Single(i => i.Location == "creature");
            int balance = beforeSale.Money;
            foreach (ushort quantity in new ushort[] {1, checked((ushort)(feed.Count - 1))})
            {
                using var sale = new PacketWriter();
                sale.Byte(7); sale.U16(checked((ushort)feed.Slot)); sale.U16(quantity);
                sale.U32(checked((uint)(7 + feed.Slot + quantity)));
                await client.Send(22, sale.ToArray());
                var ack = await client.ReadUntil(1, 22);
                balance += NativeTownEconomyRules.For(archive).SellPrice(feed, NativeItemCatalog.For(archive).Get(feed.ItemId), quantity);
                Check(ack.Body[0] == 1 && BitConverter.ToInt32(ack.Body, 1) == balance && ack.Body[5] == 7
                    && BitConverter.ToUInt16(ack.Body, 6) == feed.Slot && BitConverter.ToUInt16(ack.Body, 8) == quantity,
                    "pet food sale acknowledges the original creature slot, quantity and committed balance");
                var page = await client.ReadUntil(0, 13);
                var saved = store.LoadCharacter(account.Id, character.Id, template, archive).State;
                int remaining = quantity == 1 ? feed.Count - 1 : 0;
                Check(saved.Money == balance && saved.Items.Where(i => i.Location == "creature").Sum(i => i.Count) == remaining
                    && page.Body.AsSpan(0, WorldPackets.CreatureFeedList(saved).Length).SequenceEqual(WorldPackets.CreatureFeedList(saved)),
                    "partial and final creature food sales refresh the pet inventory and persist");
            }
            var soldFeed = store.LoadCharacter(account.Id, character.Id, template, archive).State;
            var quotes = soldFeed.RedeemItems;
            Check(quotes.Length == 2 && quotes.All(q => q.Item.ItemId == feed.ItemId),
                "each creature feed sale preserves its own count and price");
            var definition = NativeItemCatalog.For(archive).Get(feed.ItemId);
            var firstStack = feed with { Slot = 189, Count = definition.StackLimit, Attributes = 7 };
            var laterStack = feed with { Slot = 190, Count = 1, Attributes = 11 };
            using var fixtureDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            fixtureDb.Open();
            using var fixture = fixtureDb.CreateCommand();
            fixture.CommandText = "UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            fixture.Parameters.AddWithValue("$id", character.Id);
            var doc = fixture.Parameters.Add("$doc", SqliteType.Text);
            var stocked = soldFeed with { Money = quotes.Sum(q => q.Price),
                Items = [..soldFeed.Items, laterStack, firstStack] };
            doc.Value = JsonSerializer.Serialize(stocked);
            Check(fixture.ExecuteNonQuery() == 1, "seed two existing creature stacks in reverse slot order");
            await client.Send(307, [0]);
            Check((await client.ReadUntil(1, 307)).Body is [0, 4, ..]
                && JsonSerializer.Serialize(store.LoadCharacter(account.Id, character.Id, template, archive).State) == JsonSerializer.Serialize(stocked),
                "a full first matching feed stack refuses the buyback without charging or consuming the quote");
            firstStack = firstStack with { Count = definition.StackLimit - 1 };
            doc.Value = JsonSerializer.Serialize(stocked with { Items = [..soldFeed.Items, laterStack, firstStack] });
            fixture.ExecuteNonQuery();
            await client.Send(307, [0]);
            var redeemed = (await client.ReadUntil(1, 307)).Body;
            Check(redeemed[0] == 1 && BitConverter.ToUInt16(redeemed, 1) == 189, "feed buyback selects the lowest matching creature slot");
            await client.ReadUntil(0, 289);
            var merged = store.LoadCharacter(account.Id, character.Id, template, archive).State;
            Check(merged.Money == quotes[1].Price && merged.RedeemItems.Single().SaleId == quotes[1].SaleId
                && merged.Items.Contains(firstStack with { Count = definition.StackLimit })
                && merged.Items.Contains(laterStack), "feed buyback retains the destination stack attributes and later quote");
        }
        Console.WriteLine("PASS encrypted CERA purchase and relog for the four reported goods 10060, 10000, 20003 and 10905");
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
        using var log = new StringWriter();
        var time = new FixedShopTime(new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero));
        await using var host = new ServerHost(variant, directory, log, time,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        try
        {
            await client.Login(account.Login);
            await client.Select();
            string before = SavedCharacter();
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
            int start = client.Seen.Count;
            time.AdvanceDay(); await Barrier(client);
            await Barrier(client);
            Check(client.Seen.Skip(start).Count(p => p.Class == 0 &&
                p.Id == (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE) == 1
                && client.Seen.Skip(start).Count(p => p.Class == 0 && p.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST) == 1
                && store.LoadCharacter(account.Id, character.Id, template, variant).State.FatigueDayStartUtc
                    == NativeChannelSchedule.Load(directory).DayStart(time.GetUtcNow()),
                "an online character receives one daily fatigue update and stays in the same session");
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
    private static async Task VerifySkillStyle(NativePvfArchive archive, string database, LocalStore store,
        ServerHost host, CharacterTemplate template, ChannelDefinition channel, CancellationToken token)
    {
        var account = store.Login("wire-skill-style", 20, 1);
        Check(store.Create(account, "SkillStyle"u8.ToArray(), template) == 0, "create an isolated skill style buyer");
        var role = store.Characters(account.Id).Single();
        LoadedCharacter Load() => store.LoadCharacter(account.Id, role.Id, template, archive);
        var initial = Load();
        var offer = NativeCeraCatalog.For(archive).Goods.Values.Single(g => g.UnlocksSkillStyle && g.Group == 9);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open(); using var cmd = db.CreateCommand();
        var raised = NativeExperience.Add(initial, NativeCharacterInitialData.LevelExperience(archive, 5), template, archive);
        cmd.CommandText = """
            UPDATE characters SET level=5 WHERE id=$id;
            UPDATE character_world_state SET document=json_remove($world,'$.InactiveSkillTree') WHERE character_id=$id;
            """;
        cmd.Parameters.AddWithValue("$id", role.Id);
        cmd.Parameters.AddWithValue("$world", JsonSerializer.Serialize(raised.State with { Money = offer.Gold * 3 + 100 }));
        cmd.ExecuteNonQuery();
        if (offer.Cera > 0) store.CreditCeraWallet(account.Id, new(offer.Cera * 3), "skill-style-credit", "isolated purchase test");
        using var cart = new PacketWriter();
        cart.U16(0); cart.Byte(0); cart.Byte(1); cart.Byte(0); cart.Byte(0); cart.U32(offer.GoodsNo); cart.Byte(0); cart.Byte(0);
        var catalog = NativeSkillCatalog.For(archive);
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token))
        {
            await client.Login(account.Login); await client.Select(); await Barrier(client);
            int before = client.Seen.Count;
            await client.Send(260, [255]); await Barrier(client);
            Check(!client.Seen.Skip(before).Any(p => p.Class == 1 && p.Id == 260) && Load().State.SkillTreeIndex == -1,
                "sentinel tree remains locked on the normal switch request");
            await client.Send(29, [0, 1, 1, 0, 1]); Check((await client.ReadUntil(1, 29)).Body[0] == 1, "learn first tree skill");
            var training = Load().State;
            byte[] buy = client.Encode(64, cart.ToArray());
            cmd.CommandText = "CREATE TRIGGER fail_style BEFORE INSERT ON native_cera_receipts BEGIN SELECT RAISE(ABORT,'isolated'); END";
            cmd.ExecuteNonQuery();
            try
            {
                await client.Write(buy); Check((await client.ReadUntil(1, 64)).Body[0] == 0
                    && Load().State.SkillTreeIndex == -1 && Load().State.Money == training.Money, "failed receipt rolls back style and gold");
            }
            finally { cmd.CommandText = "DROP TRIGGER fail_style"; cmd.ExecuteNonQuery(); }
            int beforePurchase = client.Seen.Count;
            await client.Write(buy); Check((await client.ReadUntil(1, 64)).Body[0] == 1, "skill style checkout retries successfully");
            var enabled = Load();
            Check(enabled.State.SkillTreeIndex == 0 && enabled.State.Skills.SequenceEqual(training.Skills)
                && enabled.State.Sp == training.Sp && enabled.State.Money == training.Money - offer.Gold
                && enabled.State.GetSkillTree(1).Skills.Single(s => s.Id == 1).Level == 1
                && !enabled.State.Items.Any(i => i.ItemId == 821)
                && client.Seen.Skip(beforePurchase).Single(p => p.Class == 0 && p.Id == 19).Body.AsSpan()
                    .StartsWith(WorldPackets.Skills(enabled, catalog)), "PVF special item creates an independently funded tree and publishes both");
            byte[] firstSwitch = client.Encode(260, [0]);
            await client.Write(firstSwitch);
            Check((await client.ReadUntil(1, 260)).Body.AsSpan().StartsWith(new byte[] { 1, 1 }), "switch from first to second tree");
            await client.Send(29, [1, 1, 1, 0, 2]); Check((await client.ReadUntil(1, 29)).Body[0] == 1, "spend only second-tree SP");
            byte slot = Load().State.Skills.Single(s => s.Id == 1).Slot;
            await client.Send(28, [1, slot, 203]); Check((await client.ReadUntil(1,28)).Body[0] == 1, "move the second layout");
            await client.Send(260, [1]); await client.ReadUntil(1, 260);
            int afterSwitch = client.Seen.Count;
            await client.Write(firstSwitch); await Barrier(client);
            Check(Load().State.SkillTreeIndex == 0 && !client.Seen.Skip(afterSwitch).Any(p => p.Class == 1 && p.Id == 260),
                "old switch cannot toggle the character after an intervening second switch");
            await client.Write(buy); await client.ReadUntil(1, 64);
            await client.Send(64, cart.ToArray());
            Check((await client.ReadUntil(1, 64)).Body.AsSpan().StartsWith(new byte[] { 0, 0, 8, 0 })
                && Load().State.Money == enabled.State.Money && Load().State.Sp == training.Sp,
                "purchase replay and a new duplicate purchase preserve the point pools, configuration and balance");
            await client.Send(260, [0]); await client.ReadUntil(1, 260);
        }
        await using var returning = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await returning.Login(account.Login); await returning.Select(); await Barrier(returning);
        var saved = Load();
        Check(saved.State.SkillTreeIndex == 1 && saved.State.Skills.Single(s => s.Id == 1) == new WorldSkill(203, 1, 3)
            && saved.State.GetSkillTree(0).Skills.Single(s => s.Id == 1).Level == 2 && saved.State.GetSkillTree(0).Sp != saved.State.Sp
            && returning.Seen.Single(p => p.Class == 0 && p.Id == 19).Body.AsSpan().StartsWith(WorldPackets.Skills(saved, catalog)),
            "reselection restores the purchased style, current tree and independent layout, levels and points");
        Console.WriteLine("PASS encrypted native skill style purchase, rollback, two-tree learning, switch replay and relog");
    }

    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
    { await client.Send(439, []); Check((await client.ReadUntil(1, 439)).Body[0] == 1, "ordered same-session barrier"); }
    private static void Check(bool value, string message)
    { if (!value) throw new InvalidDataException("Native town slot wire selftest failed: " + message); }
}
