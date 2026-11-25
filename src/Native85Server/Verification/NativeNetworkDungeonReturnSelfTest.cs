using System.Buffers.Binary;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

/// <summary>
/// Actual encrypted TCP selection/return dispatch for every native job. The
/// tutorial-complete flag is an explicit isolated database fixture; no live
/// character, client process, or runtime database participates in this test.
/// </summary>
internal static class NativeNetworkDungeonReturnSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        await VerifyRosterMove(store, host, directory, channel, templates, new NativeCharacterNames(archive), timeout.Token);

        for (byte job = 0; job < 12; job++)
        {
            Check(templates.ContainsKey(job), $"native template exists for job {job}");
            var fresh = Create($"wire-return-{job}", $"ReturnJ{job}", job, false);
            await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
            {
                try
                {
                    await client.Login(fresh.Login);
                    await client.Select();
                    ushort uid = WorldUid(client.Seen);

                    int beforeTownRequest = client.Seen.Count;
                    await client.Send(132, []);
                    await Barrier(client);
                    Check(NoReturn(client.Seen.Skip(beforeTownRequest))
                        && !client.Seen.Skip(beforeTownRequest).Any(IsBackToVillageAck),
                        $"job {job}: CMD132 in town is a silent no-op");

                    await client.Send(15, []);
                    await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
                    int beforeSelectionReturn = client.Seen.Count;
                    // Native CMD132 reads no fields and ignores a bounded
                    // cipher tail, including bytes that are not all zero.
                    await client.Send(132, Enumerable.Repeat((byte)0xA7, 7).ToArray());
                    await Barrier(client);
                    CheckReturn(client.Seen.Skip(beforeSelectionReturn).ToArray(), uid, fresh.Owner.State,
                        $"job {job}: legal selection CMD132 returns the actual owner to town without an ACK");

                    int afterSelectionReturn = client.Seen.Count;
                    await client.Send(132, []);
                    await client.Send(132, []);
                    await Barrier(client);
                    Check(NoReturn(client.Seen.Skip(afterSelectionReturn))
                        && !client.Seen.Skip(afterSelectionReturn).Any(IsBackToVillageAck),
                        $"job {job}: repeated CMD132 cannot duplicate return notifications");

                    await client.Send(15, []);
                    await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
                    using (var select = new PacketWriter())
                    {
                        select.U16(checked((ushort)NativeTutorial.DungeonIdFor(job)));
                        select.Byte(0); select.Byte(0); select.Byte(0);
                        await client.Send(16, select.ToArray());
                    }
                    await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
                    int beforeActiveRequest = client.Seen.Count;
                    await client.Send(132, []);
                    await Barrier(client);
                    Check(NoReturn(client.Seen.Skip(beforeActiveRequest))
                        && !client.Seen.Skip(beforeActiveRequest).Any(IsBackToVillageAck),
                        $"job {job}: active tutorial cannot bypass EPLP state through CMD132 and TCP remains usable");

                    // Finish-loading still targets the same active run after
                    // the ignored request; this verifies more than a ping.
                    using (var finish = new PacketWriter())
                    {
                        finish.U32(0); finish.U32(0);
                        await client.Send(37, finish.ToArray());
                    }
                    Check((await client.ReadUntil(1, 37)).Body[0] == 1,
                        $"job {job}: ignored active-run CMD132 retains the real dungeon owner");
                    await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
                {
                    throw Failure(job, "first-run selection/return", client, log, error);
                }
            }

            var completed = Create($"wire-post-return-{job}", $"PostReturnJ{job}", job, true);
            await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
            {
                try
                {
                    await client.Login(completed.Login);
                    await client.Select();
                    ushort uid = WorldUid(client.Seen);
                    int beforePostIntroductionSelection = client.Seen.Count;
                    await client.Send(15, []);
                    await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
                    var selection = client.Seen.Skip(beforePostIntroductionSelection).ToArray();
                    Check(selection.Any(packet => packet.Class == 0
                        && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE
                        && packet.Body.Length >= 4 && packet.Body[0] == 1
                        && BinaryPrimitives.ReadUInt16LittleEndian(packet.Body.AsSpan(1)) == uid
                        && packet.Body[3] == 1),
                        $"job {job}: completed introduction CMD15 enters the real generic selection state");

                    int beforeUnsupportedSelection = client.Seen.Count;
                    using (var select = new PacketWriter())
                    {
                        // An unknown dungeon must retain the selector until
                        // native CMD132. Configured GlobalTutorial content
                        // is exercised by its separate complete wire flow.
                        select.U16(ushort.MaxValue); select.Byte(0); select.Byte(0); select.Byte(0);
                        await client.Send(16, select.ToArray());
                    }
                    var rejected = await client.ReadUntil(1, 16);
                    await Barrier(client);
                    var rejectedSelection = client.Seen.Skip(beforeUnsupportedSelection).ToArray();
                    Check(rejected.Body.Length >= 2 && rejected.Body[0] == 0 && rejected.Body[1] == 21
                        && NoReturn(rejectedSelection)
                        && !rejectedSelection.Any(packet => packet.Class == 0
                            && (packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_INFO
                                || packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP)),
                        $"job {job}: rejected post-introduction dungeon waits for CMD132 without premature town or fabricated map packets");

                    int beforePostIntroductionReturn = client.Seen.Count;
                    await client.Send(132, []);
                    await Barrier(client);
                    CheckReturn(client.Seen.Skip(beforePostIntroductionReturn).ToArray(), uid, completed.Owner.State,
                        $"job {job}: CMD132 completes the rejected post-introduction selection return without an ACK");

                    ushort x = checked((ushort)(completed.Owner.State.X + 1));
                    int beforePosition = client.Seen.Count;
                    ushort y = checked((ushort)completed.Owner.State.Y);
                    byte direction = completed.Owner.State.Direction == 0 ? (byte)1 : (byte)0;
                    using (var position = new PacketWriter())
                    {
                        position.U16(x); position.U16(y); position.Byte(direction); position.U16(0xC132);
                        await client.Send(35, position.ToArray());
                    }
                    await Barrier(client);
                    var movement = client.Seen.Skip(beforePosition).Where(p => p.Class == 0 &&
                        p.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_POSITION).ToArray();
                    var persisted = store.LoadCharacter(completed.Account.Id, completed.Owner.Character.Id, templates[job], archive);
                    bool gate = NativeTownCatalog.For(archive).Towns[persisted.State.Village].Areas[persisted.State.Area].Type == "[gate]";
                    Check(gate ? movement.Length == 0 : movement.Single().Body.AsSpan(0, 9).SequenceEqual(new byte[]
                        { (byte)uid, (byte)(uid >> 8), (byte)x, (byte)(x >> 8), (byte)y, (byte)(y >> 8), direction, 0x32, 0xC1 }),
                        $"job {job}: position delivery after return follows actual area membership");
                    Check(persisted.State.X == x && persisted.State.Y == y && persisted.State.Direction == direction
                        && LocalStore.HasLeftIntroduction(persisted.State),
                        $"job {job}: returned session accepts and persists actual town movement while preserving tutorial progress");

                    int beforeFinalReplay = client.Seen.Count;
                    await client.Send(132, []);
                    await Barrier(client);
                    Check(NoReturn(client.Seen.Skip(beforeFinalReplay))
                        && !client.Seen.Skip(beforeFinalReplay).Any(IsBackToVillageAck),
                        $"job {job}: post-introduction return replay is silent");
                }
                catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
                {
                    throw Failure(job, "post-introduction selection/return", client, log, error);
                }
            }
        }

        Console.WriteLine("PASS encrypted TCP CMD15/CMD16/CMD132 return ownership, replay, active-run rejection and persisted town movement for all 12 jobs");

        var dbPath = Path.Combine(directory, "native85.db");
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = dbPath }.ToString()))
        {
            db.Open();
            using var events = db.CreateCommand();
            events.Parameters.AddWithValue("$realm", ChannelCatalog.ActiveServerGroup);
            events.CommandText = """
                INSERT INTO dnf_event_log VALUES
                (1,16,$realm+1,0,0,0,0), (2,16,0,unixepoch()+86400,0,0,0),
                (3,16,0,0,unixepoch(),0,0)
                """;
            events.ExecuteNonQuery();
            Check(!new LocalStore(dbPath).ClearRewardEvents.FreeGoldCard, "irrelevant event rows do not enable free gold cards");
            events.CommandText = "INSERT INTO dnf_event_log VALUES (4,16,0,0,0,0,0), (5,16,$realm,0,0,1,0)";
            events.ExecuteNonQuery();
            Check(!new LocalStore(dbPath).ClearRewardEvents.FreeGoldCard, "duplicate active global and realm event rows are rejected");
            events.CommandText = "DELETE FROM dnf_event_log WHERE log_id=5";
            events.ExecuteNonQuery();
            Check(!store.ClearRewardEvents.FreeGoldCard && new LocalStore(dbPath).ClearRewardEvents.FreeGoldCard,
                "the start snapshot enables an active event even when both parameters are zero");
            Check(!new LocalStore(dbPath).ClearRewardEvents.BlankGoldCardItem, "free gold cards alone do not enable blank items");
            events.CommandText = "INSERT INTO dnf_event_log VALUES (6,19,$realm,0,0,0,0)";
            events.ExecuteNonQuery();
            Check(!store.ClearRewardEvents.BlankGoldCardItem && new LocalStore(dbPath).ClearRewardEvents.BlankGoldCardItem,
                "blank item event is loaded independently from the same realm snapshot");
            events.CommandText = "INSERT INTO dnf_event_log VALUES (7,3,$realm,0,0,125,0)";
            events.ExecuteNonQuery();
            events.CommandText = "INSERT INTO dnf_event_log VALUES (8,2,$realm,0,0,150,0), (9,87,$realm,0,0,0,0)";
            events.ExecuteNonQuery();
            Check(!store.WeekendFatigueEvent && store.MaximumFatigueFactor == 100
                && new LocalStore(dbPath) is { MaximumFatigueFactor: 150, WeekendFatigueEvent: true },
                "event 2 captures its startup factor while existing hosts retain their original snapshot");
        }
        await RunLorien(archive, directory, templates, channel, store, host, log, timeout.Token,
            Create("lorien-wire", "LorienWire", 0, true), false);
        await using (var eventHost = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-event-snapshots")))
        {
            await RunLorien(archive, directory, templates, channel, store, eventHost, log, timeout.Token,
                Create("lorien-event", "LorienEvent", 0, true), true, extraExpPercent: 125);
        }
        string ticketPvf = Path.Combine(directory, "entry-ticket.pvf");
        var lorien = NativeDungeonCatalog.For(archive).Get(1);
        NativePvfFixture.Write(archive, ticketPvf, new Dictionary<string, byte[]>
        {
            [lorien.Resource] = NativePvfFixture.PrependIntegerList(archive, lorien.Resource, "[required item]", [8474, 1, 1])
        });
        using (var ticketArchive = new NativePvfArchive(ticketPvf))
        await using (var ticketHost = new ServerHost(ticketArchive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-ticket-snapshots")))
        {
            await RunLorien(ticketArchive, directory, templates, channel, store, ticketHost, log, timeout.Token,
                Create("lorien-ticket", "LorienTicket", 0, true), true, ticketRequired: true, extraExpPercent: 125);
        }

        var entryFixture = Create("entry-retry", "EntryRetry", 0, false);
        bool failFirstRoom = true;
        int loads = 0;
        await using var retryHost = new ServerHost(archive, directory, log,
            tutorialSceneFactoryForTest: (pvf, job) => ++loads == 1
                ? throw new FileNotFoundException("Isolated missing scene resource")
                : NativeTutorial.Load(pvf, job) with { NoFatigue = false },
            tutorialDropGenerator: pvf => failFirstRoom
                ? throw new InvalidDataException("Isolated first-room resource failure")
                : NativeTutorialMonsterDropGenerator.For(pvf),
            snapshotTempRootForTest: Path.Combine(directory, "retry-snapshots"));
        await using var retryClient = await NativeNetworkRecoverySelfTest.Client.Connect(retryHost, channel, timeout.Token);
        await retryClient.Login(entryFixture.Login);
        await retryClient.Select();
        await retryClient.Send(15, []);
        await retryClient.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
        using var retrySelection = new PacketWriter();
        retrySelection.U16(checked((ushort)NativeTutorial.DungeonIdFor(0)));
        retrySelection.Byte(0); retrySelection.Byte(0); retrySelection.Byte(0);
        Check(loads == 0, "opening the selector does not select a random maze or read the scene");
        await retryClient.Send(16, retrySelection.ToArray());
        var missingScene = await retryClient.ReadUntil(1, 16);
        Check(missingScene.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 }) && loads == 1,
            "a scene read failure leaves the selector available on the same connection");
        await retryClient.Send(16, retrySelection.ToArray());
        var failure = await retryClient.ReadUntil(1, 16);
        var afterFailure = store.LoadCharacter(entryFixture.Account.Id, entryFixture.Owner.Character.Id, templates[0], archive);
        Check(failure.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 })
            && afterFailure.State.Fatigue == entryFixture.Owner.State.Fatigue
            && afterFailure.State.UsedFatigue == entryFixture.Owner.State.UsedFatigue,
            "failed room preparation leaves both persistent fatigue counters intact");
        failFirstRoom = false;
        await retryClient.Send(16, retrySelection.ToArray());
        await retryClient.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
        var afterRetry = store.LoadCharacter(entryFixture.Account.Id, entryFixture.Owner.Character.Id, templates[0], archive);
        Check(loads == 3 && afterRetry.State.Fatigue == afterFailure.State.Fatigue + 1
            && afterRetry.State.UsedFatigue == afterFailure.State.UsedFatigue + 1,
            "same-session entry retry charges once after the start room is ready");
        Console.WriteLine("PASS first-room failure and same-session retry preserve dungeon entry fatigue");

        await retryClient.Send(37, new byte[8]);
        await retryClient.ReadUntil(1, 37);
        using var kill = new PacketWriter();
        kill.Ascii("//kill");
        int firstKill = retryClient.Seen.Count;
        await retryClient.Send(107, [0]);
        await retryClient.Send(176, kill.ToArray());
        await Barrier(retryClient);
        bool IsDeath(NativePacket p) => p.Class == 0 && p.Id == (ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER;
        Check(!retryClient.Seen.Skip(firstKill).Any(IsDeath), "ordinary account cannot perform a GM room kill");
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
        {
            db.Open(); using var insert = db.CreateCommand();
            insert.CommandText = "INSERT INTO gm_manifest(m_id,level) VALUES($gm,1)";
            insert.Parameters.AddWithValue("$gm", entryFixture.Account.Id);
            insert.ExecuteNonQuery();
        }
        await retryClient.Send(176, kill.ToArray()); await Barrier(retryClient);
        Check(!retryClient.Seen.Skip(firstKill).Any(IsDeath), "GM room kill requires active GM mode");
        await retryClient.Send(107, [0]); await retryClient.Send(176, kill.ToArray()); await Barrier(retryClient);
        var start = retryClient.Seen.Last(p => p.Class == 0 && p.Id == (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
        int map = BinaryPrimitives.ReadUInt16LittleEndian(start.Body.AsSpan(14));
        var gmScene = NativeTutorial.Load(archive, 0);
        int enemies = gmScene.Monsters[map].Count(m => m.Team == 100);
        var deaths = retryClient.Seen.Skip(firstKill).Where(IsDeath).ToArray();
        Check(enemies > 0 && deaths.Length == enemies
            && deaths.Select(p => BinaryPrimitives.ReadUInt16LittleEndian(p.Body)).Distinct().Count() == enemies,
            "GM room kill reports each enemy once and preserves friendly actors");
        int afterKill = retryClient.Seen.Count;
        await retryClient.Send(176, kill.ToArray()); await Barrier(retryClient);
        Check(!retryClient.Seen.Skip(afterKill).Any(IsDeath), "replaying GM kill does not duplicate deaths");
        foreach (var cell in NativeNetworkGlobalTutorialSelfTest.Route(gmScene).Skip(1))
        {
            await retryClient.Send(45, NativeNetworkGlobalTutorialSelfTest.Move(cell.X, cell.Y));
            var room = await retryClient.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
            Check(room.Body[0] == cell.X && room.Body[1] == cell.Y, "GM-cleared room permits the next PVF room");
            await retryClient.Send(176, kill.ToArray());
            int beforeLoad = retryClient.Seen.Count;
            await Barrier(retryClient);
            Check(!retryClient.Seen.Skip(beforeLoad).Any(IsDeath), "GM kill waits for actual room loading");
            await retryClient.Send(37, new byte[8]);
            await retryClient.ReadUntil(1, 37);
            int beforeDeaths = retryClient.Seen.Count;
            await retryClient.Send(176, kill.ToArray());
            await Barrier(retryClient);
            var notified = retryClient.Seen.Skip(beforeDeaths).Where(IsDeath)
                .Select(p => BinaryPrimitives.ReadUInt16LittleEndian(p.Body)).Order().ToArray();
            var expected = new List<ushort>();
            int currentMap = BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(14));
            for (int row = 0; row < room.Body[16]; row++)
            {
                int offset = 17 + 16 * row;
                int order = BinaryPrimitives.ReadInt32LittleEndian(room.Body.AsSpan(offset + 2));
                var template = gmScene.Monsters[currentMap].Single(m => m.SpawnOrder == order);
                if (template.Team != 100) continue;
                ushort monsterUid = BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(offset + 6));
                expected.Add(monsterUid);
                if (NativeDungeonKillStatistics.MonsterRole(template.Kind) != 3) continue;
                using var bossCheck = new PacketWriter();
                bossCheck.U16(1); bossCheck.U16(monsterUid); bossCheck.U32(0);
                await retryClient.Send(117, bossCheck.ToArray());
                var ack = await retryClient.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_BOSS_DIE_CHECK);
                Check(ack.Body[0] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(ack.Body.AsSpan(2)) == monsterUid,
                    "GM boss death is confirmed through the ordinary boss request");
            }
            Check(notified.SequenceEqual(expected.Order()), "GM room kill notifies exactly the loaded enemy UIDs");
        }
        Check(retryClient.Seen.Skip(firstKill).Count(p => p.Class == 0 &&
            p.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ENABLE_CLEAR_DUNGEON) == 1, "GM run enables clear once");
        Console.WriteLine("PASS encrypted GM tutorial room transitions, loading gate, boss confirmation and single clear");
        Console.WriteLine("PASS authorised GM current-room kill, ordinary and inactive account denial, and replay");

        (string Login, LocalAccount Account, LoadedCharacter Owner) Create(string login, string name, byte job, bool completed)
        {
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), templates[job]) == 0,
                $"create isolated return fixture job {job}");
            var role = store.Characters(account.Id).Single();
            var owner = store.LoadCharacter(account.Id, role.Id, templates[job], archive);
            if (completed)
            {
                Check(store.SetTutorialFlag(account.Id, role.Id, 31).Changed,
                    $"persist explicit isolated introduction-complete flag job {job}");
                owner = store.LoadCharacter(account.Id, role.Id, templates[job], archive);
            }
            return (login, account, owner);
        }
    }

    private static async Task VerifyRosterMove(LocalStore store, ServerHost host, string directory,
        ChannelDefinition channel, IReadOnlyDictionary<byte, CharacterTemplate> templates, NativeCharacterNames names, CancellationToken token)
    {
        var account = store.Login("wire-roster-order", 20, 1);
        foreach (byte job in new byte[] { 0, 3, 11 })
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"RosterJ{job}"), templates[job]) == 0,
                "create distinct roster roles");
        using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = Path.Combine(directory, "native85.db") }.ToString());
        db.Open();
        using var fixture = db.CreateCommand();
        fixture.CommandText = "UPDATE characters SET slot=6 WHERE account_id=$account AND slot=2";
        fixture.Parameters.AddWithValue("$account", account.Id);
        Check(fixture.ExecuteNonQuery() == 1, "isolated roster has a vacant database slot");
        var initialRoles = store.Characters(account.Id);
        var options = store.LoadGameEtcOptions(account.Id);
        options[1] = 1;
        store.SaveGameEtcOptions(account.Id, options, initialRoles[1].Id);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await using var stale = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await client.Login(account.Login); await stale.Login(account.Login);
        async Task List(NativeNetworkRecoverySelfTest.Client connection)
        {
            await connection.Send(8, [0, 0, 2]);
            var packet = await connection.ReadUntil(0, 2);
            var displayed = store.Characters(account.Id);
            Check(packet.Body.AsSpan().StartsWith(LobbyPackets.Roster(account, displayed, names, default)),
                "account roster carries the committed display order");
            int row = 10;
            foreach (var role in displayed)
            {
                int equipment = row + 2 + 4 + role.Name.Length + 6;
                int visible = equipment + 1 + packet.Body[equipment] * 22 + 10;
                Check(packet.Body[visible] == (role.Id == initialRoles[1].Id ? 3 : 1),
                    "each roster actor has its own saved appearance and the base visibility bit");
                row = visible + 13;
            }
        }
        await List(client); await List(stale);
        var moveFirst = client.Encode(292, [2,0,0,0,0,0,0,0]);
        int first = client.Seen.Count;
        await client.Write(moveFirst); await client.Write(moveFirst); await Barrier(client);
        var roles = store.Characters(account.Id);
        Check(roles.Select(c => c.Job).SequenceEqual(new byte[] { 11, 0, 3 })
            && roles.Select(c => c.Slot).SequenceEqual(new[] { 0, 1, 6 })
            && !client.Seen.Skip(first).Any(p => p.Id == 292 || p.Class == 0 && p.Id == 2),
            "a valid roster insertion and its replay move only once with no ACK");
        await stale.Send(292, [0,0,0,0,1,0,0,0]);
        Check((await stale.ReadUntil(0, 2)).Body.AsSpan().StartsWith(LobbyPackets.Roster(account, roles, names, default)),
            "a stale client refreshes before moving a different character");
        fixture.CommandText = "CREATE TRIGGER fail_order BEFORE UPDATE OF slot ON characters WHEN NEW.slot=6 BEGIN SELECT RAISE(ABORT,'fixture'); END";
        fixture.ExecuteNonQuery();
        try
        {
            await client.Send(292, [0,0,0,0,2,0,0,0]);
            Check((await client.ReadUntil(0, 2)).Body.AsSpan().StartsWith(LobbyPackets.Roster(account, roles, names, default)),
                "a rejected final slot write rolls back every prior position change");
        }
        finally { fixture.CommandText = "DROP TRIGGER fail_order"; fixture.ExecuteNonQuery(); }
        await client.Send(292, [0,0,0,0,2,0,0,0]); await Barrier(client);
        Check(store.Characters(account.Id).Select(c => c.Job).SequenceEqual(new byte[] { 0,3,11 }),
            "same-connection retry restores forward ordering");
        await client.Send(292, [255,255,255,255,0,0,0,0]); await Barrier(client);
        await client.Send(292, [2,0,0,0,0,0,0,0]); await Barrier(client);
        await client.Select();
        var minimum = client.Seen.Last(p => p.Class == 0 && p.Id == 2 && p.Body[0] == 0);
        Check(minimum.Body.AsSpan().IndexOf("RosterJ11"u8) >= 0, "select immediately resolves the moved character");
        await client.Send(292, [0,0,0,0,2,0,0,0]); await Barrier(client);
        Check(store.Characters(account.Id)[0].Job == 11, "town state cannot reorder the lobby roster");
        await using var reconnect = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await reconnect.Login(account.Login); await List(reconnect);
        async Task CreateName(byte[] name, byte result)
        {
            using var fields = new PacketWriter();
            fields.Byte(3); fields.Dstr(name); fields.Byte(0); fields.Byte(0);
            await reconnect.Send(5, fields.ToArray());
            var ack = await reconnect.ReadUntil(1, 5);
            Check(result == 0 ? ack.Body[0] == 1 : ack.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, result }),
                "native name result on the same lobby connection");
        }
        await CreateName("風_月"u8.ToArray(), 159);
        await CreateName([0xff,0xff,0xff,0xff], 159);
        await CreateName("風月"u8.ToArray(), 0);
        var withNewName = await reconnect.ReadUntil(0, 2);
        Check(withNewName.Body.AsSpan().IndexOf("風月"u8) >= 0 &&
            store.Characters(account.Id).Count(c => c.Name.AsSpan().SequenceEqual("風月"u8)) == 1,
            "UTF-8 Chinese names survive creation, persistence and publication byte-for-byte");
        fixture.CommandText = "INSERT INTO slang_list VALUES ('風'); INSERT INTO slang_list_name VALUES ('Reserved')";
        fixture.ExecuteNonQuery();
        try
        {
            var fresh = new LocalStore(Path.Combine(directory, "native85.db"));
            var listed = fresh.Characters(account.Id);
            int nameEnd = LobbyPackets.Roster(account, listed, names, default).AsSpan().IndexOf("風月"u8) + "風月"u8.Length;
            Check(listed.Single(c => c.Name.AsSpan().SequenceEqual("風月"u8)).NameRestricted &&
                LobbyPackets.Roster(account, listed, names, default)[nameEnd] == 1 &&
                !store.Characters(account.Id).Any(c => c.NameRestricted),
                "startup reload marks an existing name while the running snapshot keeps its previous word list");
            Check(fresh.Create(account, "風林"u8.ToArray(), templates[0]) == 159 &&
                fresh.Create(account, "XReservedX"u8.ToArray(), templates[3]) == 159 &&
                fresh.Create(account, "XreservedX"u8.ToArray(), templates[11]) == 0,
                "both native word lists match exact byte substrings without case folding");
        }
        finally
        {
            fixture.CommandText = "DELETE FROM slang_list WHERE slang='風'; DELETE FROM slang_list_name WHERE slang='Reserved'";
            fixture.ExecuteNonQuery();
        }
        Console.WriteLine("PASS encrypted PVF name ranges, Chinese UTF-8 creation, rejected names and roster round trip");
        Console.WriteLine("PASS encrypted roster move in both directions, sparse slots, stale list, replay, rollback, selection and relog");
    }

    private static async Task RunLorien(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel, LocalStore store,
        ServerHost host, StringWriter log, CancellationToken cancellation,
        (string Login, LocalAccount Account, LoadedCharacter Owner) adventurer, bool freeGoldCard, bool ticketRequired = false,
        int extraExpPercent = 0)
    {
        var leveling = store.TutorialLevelUp(adventurer.Account.Id, adventurer.Owner.Character.Id, templates[0],
            archive, NativeTutorial.LevelUpMapIdFor(0));
        var town = NativeTownCatalog.For(archive).Towns[1];
        var permission = town.JobPermissions.GetValueOrDefault(0) ?? town.Permission;
        var completedQuests = leveling.State.ClearedQuests.ToArray();
        foreach (int id in permission.CompletedQuests) completedQuests[id] = 1;
        completedQuests[101] = 1;
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
        {
            db.Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE character_world_state SET document=$s WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id", leveling.Character.Id);
            cmd.Parameters.AddWithValue("$s", System.Text.Json.JsonSerializer.Serialize(leveling.State with
                { Village = 1, Area = town.GateArea, Money = 1500, ClearedQuests = completedQuests }));
            Check(cmd.ExecuteNonQuery() == 1, "isolated adventurer is at the native town entrance");
        }
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, cancellation))
        {
            await client.Login(adventurer.Login); await client.Select(); await Barrier(client);
            await client.Send(31, [31,0,102,0]);
            Check((await client.ReadUntil(1, 31)).Body[0] == 1, "accept Adventure Begins after its prerequisite");
            await client.Send(15, []); await client.ReadUntil(0, 27);
            await client.Send(16, [1, 0, 0, 0, 0]);
            Check((await client.ReadUntil(1, 16)).Body.AsSpan(0, 2).SequenceEqual(new byte[] {0, 8}),
                "Lorien requires the world map of the character's actual dungeon gate");
            await client.Send(132, []); await Barrier(client);
            await client.Send(36, NativeTownDirectionWireSelfTest.Area(2, 5)); await Barrier(client);
            await client.Send(15, []); await client.ReadUntil(0, 27);
            await client.Send(16, [1, 0, 1, 0, 0]);
            Check((await client.ReadUntil(1, 16)).Body.AsSpan(0, 2).SequenceEqual(new byte[] {0, 19}),
                "Lorien enforces PVF designated difficulty");
            if (ticketRequired)
            {
                await client.Send(16, [1, 0, 0, 0, 0]);
                Check((await client.ReadUntil(1, 16)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 0, 17, 0 }),
                    "ordinary admission identifies the member missing the configured ticket");
                await client.Send(143, [38, 0, 0, 0, 1]); await client.ReadUntil(1, 143);
            }
            int started = client.Seen.Count;
            await client.Send(16, [1, 0, 0, 0, 0]); await Barrier(client);
            var packets = client.Seen.Skip(started).ToArray();
            Check(packets.Any(p => p.Class == 0 && p.Id == 29), $"Lorien admission: {log.ToString().Split('\n').LastOrDefault(l => l.Contains("DUNGEON_ENTRY"))}");
            var info = packets.Single(p => p.Class == 0 && p.Id == 28);
            var room = packets.Single(p => p.Class == 0 && p.Id == 29);
            var dungeon = NativeDungeonCatalog.For(archive).Get(1);
            var maze = dungeon.Mazes.Single(m => m.Index == info.Body[3]);
            Check(BinaryPrimitives.ReadUInt16LittleEndian(info.Body) == dungeon.Id
                && maze.Starts.Contains((room.Body[0], room.Body[1])) && maze.Bosses.Contains((info.Body[4], info.Body[5])),
                "ordinary entry publishes a native start and boss cell of the selected maze");
            var destinations = new List<(int X, int Y)>();
            if (room.Body[0] != 0) destinations.Add((0, 0));
            for (int y = 1; y <= info.Body[5]; y++) destinations.Add((0, y));
            if (info.Body[4] != 0) destinations.Add((info.Body[4], info.Body[5]));
            var scene = NativeDungeonSceneLoader.Load(archive, 0, dungeon, maze, (room.Body[0],room.Body[1]),
                (info.Body[4],info.Body[5]), NativeMapCatalog.For(archive));
            for (int step = 0; ; step++)
            {
                await client.Send(37, new byte[8]); await client.ReadUntil(1, 37);
                if (ticketRequired && step == 0)
                {
                    await Barrier(client);
                    Check(!ReloadAdventurer().State.Items.Any(item => item.ItemId == 8474),
                        "the first successful load consumes the configured ticket");
                    int beforeReplay = client.Seen.Count;
                    await client.Send(37, new byte[8]); await Barrier(client);
                    Check(!client.Seen.Skip(beforeReplay).Any(p => p.Class == 0 && p.Id is 14 or 24),
                        "a repeated loading report neither charges nor expels the paid entrant");
                }
                int mapId = BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(14));
                var monsters = scene.Monsters[mapId];
                for (int i = 0; i < room.Body[16]; i++)
                {
                    int offset = 17 + 16 * i;
                    int spawn = BinaryPrimitives.ReadInt32LittleEndian(room.Body.AsSpan(offset + 2));
                    if (monsters.Single(m => m.SpawnOrder == spawn).Team != 100) continue;
                    ushort uid = BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(offset + 6));
                    await client.Send(39, NativeNetworkGlobalTutorialSelfTest.DieMonster(uid));
                    await client.ReadUntil(0, 38);
                }
                if (step == destinations.Count) break;
                var next = destinations[step];
                var move = NativeNetworkGlobalTutorialSelfTest.Move(next.X, next.Y);
                if (step == 0)
                {
                    using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                        { DataSource = Path.Combine(directory, "native85.db") }.ToString());
                    db.Open(); using var cmd = db.CreateCommand();
                    cmd.CommandText = "CREATE TRIGGER fail_lorien_move BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'isolated'); END";
                    cmd.ExecuteNonQuery();
                    try
                    {
                        await client.Send(45, move);
                        Check((await client.ReadUntil(1, 45)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 }),
                            "failed fatigue commit keeps the same room available for retry");
                    }
                    finally { cmd.CommandText = "DROP TRIGGER fail_lorien_move"; cmd.ExecuteNonQuery(); }
                }
                await client.Send(45, move);
                room = await client.ReadUntil(0, 29);
                if (step == 0 && step + 1 < destinations.Count)
                {
                    // Revisit the starting room after clearing this destination on the next iteration.
                    destinations.Insert(1, (scene.StartX, scene.StartY));
                    destinations.Insert(2, next);
                }
            }
            await client.ReadUntil(0, 31);
            using var report = new PacketWriter();
            report.Byte(1); report.U16(1); report.Byte(1); report.U16(1); report.U32(0); report.Byte(95);
            report.Byte(95); report.I32(1); report.I32(0); report.Zeros(20); report.Byte(0);
            await client.Send(46, report.ToArray());
            var score = await client.ReadUntil(0, 34);
            Check(score.Body[6] == 95 && BinaryPrimitives.ReadUInt16LittleEndian(score.Body.AsSpan(9)) == WorldUid(client.Seen)
                && score.Body[15] == 1, "score notification contains the selected character and saved personal record");
            var reward = await client.ReadUntil(0, 35);
            var pending = store.PendingDungeonRounds(adventurer.Account.Id, leveling.Character.Id).Single();
            var round = store.LoadDungeonRound(pending.RunId, archive);
            var member = round.Document.Members[0]!;
            var credit = round.Document.ExperienceCredits.Single();
            uint bonus = checked((uint)((ulong)member.Experience.Components[0] * (uint)extraExpPercent / 100));
            Check(reward.Body[16] == (extraExpPercent == 0 ? 0 : 1)
                && member.Experience.Components[4] == bonus && BinaryPrimitives.ReadUInt32LittleEndian(reward.Body.AsSpan(17)) == bonus,
                "native extra EXP event uses its configured percentage in the committed round and reward preview");
            Check(round.Document.Cards.Phase == 2 && credit.Requested > 0 && credit.Requested == member.Experience.Total
                && credit.AfterExperience == store.LoadCharacter(adventurer.Account.Id, leveling.Character.Id, templates[0], archive).State.Experience
                && BinaryPrimitives.ReadUInt32LittleEndian(reward.Body) == member.Experience.Components[0],
                "Lorien reward preview is backed by committed EXP and both prepared cards");
            int configuredFee = NativeClearRewardRules.Load(archive).GoldCardCommission(scene.BasisLevel);
            int expectedFee = freeGoldCard ? 0 : configuredFee;
            // The client consumes quest rows, then eight variable-length normal card slots.
            int feeOffset = 86 + reward.Body[85] * 15;
            for (int slot = 0; slot < 8; slot++)
                feeOffset += 1 + reward.Body[feeOffset] * 8;
            Check(configuredFee > 0 && member.PaidCost == expectedFee
                && BinaryPrimitives.ReadInt32LittleEndian(reward.Body.AsSpan(feeOffset)) == expectedFee,
                "configured gold card fee matches the saved round and the client's preview");
            int ended = client.Seen.Count;
            await client.Send(46, report.ToArray()); await Barrier(client);
            Check(!client.Seen.Skip(ended).Any(p => p.Class == 0 && p.Id is 34 or 35), "a repeated result cannot republish score or rewards");
            await client.Send(69, []); await client.ReadUntil(1, 69);
            await client.Send(70, []); await client.ReadUntil(1, 70);
            await client.Send(71, [0, 1]); await client.ReadUntil(1, 71);
            await client.Send(71, [1, 2]); await client.ReadUntil(1, 71);
            await Barrier(client);
            var settled = store.LoadDungeonRound(pending.RunId, archive);
            LoadedCharacter ReloadAdventurer() => store.LoadCharacter(adventurer.Account.Id, leveling.Character.Id, templates[0], archive);
            var paidOwner = ReloadAdventurer();
            Check(settled.Settled && settled.Document.Cards.Owners[0][1] == 0 && settled.Document.Cards.Owners[1][2] == 0
                && paidOwner.State.Money == 1500 - expectedFee + member.Normal.Gold + member.Paid.Gold,
                "ordinary and paid card selections settle the original pair and debit the PVF fee once");
            await client.Send(71, [1, 2]); await Barrier(client);
            Check(System.Text.Json.JsonSerializer.Serialize(ReloadAdventurer().State) == System.Text.Json.JsonSerializer.Serialize(paidOwner.State),
                "replaying the paid selection preserves the wallet, inventory and EXP");
            Console.WriteLine($"PASS encrypted ordinary solo score, EXP, reward preview, card selection, payout and replay (free gold card={freeGoldCard}, fee={expectedFee})");
            await client.Send(33, [33,0,102,0,0]);
            Check((await client.ReadUntil(1, 33)).Body[0] == 1, "client's Lorien-clear quest event is accepted");
            await client.Send(42, []); await client.ReadUntil(0, 24); await Barrier(client);
            await client.Send(34, [34,0,102,0,255,255,1,0]);
            Check((await client.ReadUntil(1, 34)).Body[0] == 1, "turn in the actual quest after returning to town");
            var offers = await client.ReadUntil(0, 21);
            Check(Enumerable.Range(0, BinaryPrimitives.ReadUInt16LittleEndian(offers.Body.AsSpan(1))).Any(i =>
                BinaryPrimitives.ReadUInt16LittleEndian(offers.Body.AsSpan(3 + i * 2)) == 103), "quest 103 is offered after quest 102 is claimed");
            var saved = store.LoadCharacter(adventurer.Account.Id, leveling.Character.Id, templates[0], archive);
            int chargedRooms = destinations.Append((scene.StartX, scene.StartY)).Distinct().Count();
            Check(saved.State.ClearedQuests[102] == 1 && saved.State.DungeonBestTimes.Any(time => time.DungeonId == 1)
                && saved.State.UsedFatigue == leveling.State.UsedFatigue + chargedRooms
                && saved.State.Fatigue == leveling.State.Fatigue + chargedRooms
                && saved.State.LuckPoint == Math.Clamp(leveling.State.LuckPoint!.Value + NativeLuckRules.Load(archive).PointPerFatigue * chargedRooms, 0, 99999)
                && saved.State.Area == 2, "Lorien persists quest completion, best time, and one charge per newly entered room");
            Console.WriteLine("PASS encrypted Lorien gate, fixed difficulty, room traversal, boss clear, score, town return and quest 102 turn-in");
        }
    }

    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
    {
        // A real ordered response bounds the assertions about absent output;
        // no timing sleeps or abandoned reads are needed.
        await client.Send(439, []);
        Check((await client.ReadUntil(1, 439)).Body[0] == 1, "same encrypted session responds to the command barrier");
    }

    private static ushort WorldUid(IReadOnlyList<NativePacket> packets)
    {
        var info = packets.Last(packet => packet.Class == 0
            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO && packet.Body[0] == 0);
        return BinaryPrimitives.ReadUInt16LittleEndian(info.Body.AsSpan(3));
    }

    private static bool IsBackToVillageAck(NativePacket packet) => packet.Class == 1 && packet.Id == 132;

    private static bool NoReturn(IEnumerable<NativePacket> packets) => !packets.Any(packet => packet.Class == 0
        && (packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS
            || packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE
                && packet.Body.Length >= 4 && packet.Body[3] == 0));

    private static void CheckReturn(IReadOnlyList<NativePacket> packets, ushort uid, WorldState state, string operation)
    {
        var area = packets.SingleOrDefault(packet => packet.Class == 0
            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS);
        var userState = packets.SingleOrDefault(packet => packet.Class == 0
            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE);
        var fatigue = packets.SingleOrDefault(packet => packet.Class == 0
            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE);
        var acceleration = packets.SingleOrDefault(packet => packet.Class == 0
            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE);
        var info = packets.SingleOrDefault(packet => packet.Class == 0
            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO);
        Check(area != null && area.Body.Length >= 12 && area.Body[0] == state.Village && area.Body[1] == state.Area
            && BinaryPrimitives.ReadUInt16LittleEndian(area.Body.AsSpan(2)) == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(area.Body.AsSpan(4)) == uid
            && userState != null && userState.Body.Length >= 4 && userState.Body[0] == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(userState.Body.AsSpan(1)) == uid && userState.Body[3] == 0
            && fatigue != null && fatigue.Body.Length >= 8
            && fatigue.Body.AsSpan(0, 8).SequenceEqual(WorldPackets.Fatigue(state))
            && acceleration != null && acceleration.Body.Length >= 3
            && info != null && info.Body.Length >= 5 && info.Body[0] == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(info.Body.AsSpan(3)) == uid
            && !packets.Any(IsBackToVillageAck), operation);
        ushort[] ordered = packets.Where(packet => packet.Class == 0
                && packet.Id != (ushort)NotificationType.ENUM_NOTIPACKET_USER_AREA)
            .Select(packet => packet.Id).ToArray();
        Check(ordered.SequenceEqual(new ushort[]
            { (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS,
              (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE,
              (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE,
              (ushort)NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE,
              (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO }), operation + "; native return notification order");
    }

    private static InvalidDataException Failure(byte job, string phase, NativeNetworkRecoverySelfTest.Client client,
        StringWriter log, Exception error)
        => new($"Native dungeon return network selftest failed for job {job} during {phase}; "
            + $"packets={string.Join(',', client.Seen.Select(packet => $"{packet.Class}/{packet.Id}"))}; log={log}", error);

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native dungeon return network selftest failed: " + operation);
    }
}
