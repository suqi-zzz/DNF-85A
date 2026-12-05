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
                    await client.Send(117, new byte[8]);
                    await Barrier(client);
                    Check(NoReturn(client.Seen.Skip(beforeTownRequest))
                        && !client.Seen.Skip(beforeTownRequest).Any(IsBackToVillageAck)
                        && !client.Seen.Skip(beforeTownRequest).Any(packet => packet.Class == 0 && packet.Id == 115),
                        $"job {job}: stale return and boss checks are silent in town");

                    await client.Send(15, []);
                    await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
                    await client.Send(117, new byte[8]);
                    Check((await client.ReadUntil(0, 115)).Body.AsSpan().StartsWith(new byte[] { 0, 21 }),
                        $"job {job}: selection has a party but no legitimate boss UID");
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
            events.CommandText = "INSERT INTO dnf_event_log VALUES (10,36,$realm,0,0,0,0)";
            events.ExecuteNonQuery();
            Check(!store.DungeonMonsterEvent && new LocalStore(dbPath).DungeonMonsterEvent,
                "active native realm event 36 enables encounters for new hosts");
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
        var ticketDungeon = NativePvfFixture.PrependIntegerList(archive, lorien.Resource, "[required item]", [8474, 1, 1]);
        ticketDungeon = NativePvfFixture.AppendCopiedSection(archive, lorien.Resource, "[clear condition]",
            [new(5, NativePvfFixture.StringIndex(archive, "[destroy object]"), "[destroy object]"),
             new(2, 5, null), new(2, 2, null),
             new(5, NativePvfFixture.StringIndex(archive, "[/clear condition]"), "[/clear condition]")], ticketDungeon);
        ticketDungeon = NativePvfFixture.AppendCopiedSection(archive, lorien.Resource, "[coin info]",
            [new(7, NativePvfFixture.StringIndex(archive, "[easy]"), "[easy]"), new(2, 0, null), new(2, 0, null),
             new(5, NativePvfFixture.StringIndex(archive, "[/coin info]"), "[/coin info]")], ticketDungeon);
        var ticketFiles = new Dictionary<string, byte[]> { [lorien.Resource] = ticketDungeon };
        uint objectDrops = NativePvfFixture.EnsureString(archive, ticketFiles, "[dungeon object drop]");
        ticketFiles[lorien.Resource] = NativePvfFixture.AppendIntegerSection(ticketFiles[lorien.Resource], objectDrops, 1055, 10001);
        const string parameters = "etc/serverparameter.etc", burning = "[burning fatigue event param]";
        // Admit once and leave, then cross threshold two on the next admission.
        // Crossing three is a room change; each refill returns one fatigue.
        byte[] burningScript = NativePvfFixture.ChangeAfter(archive, parameters, burning, 11, 2);
        foreach (var (offset, value) in new (int, uint)[] { (12, 31), (13, 1), (21, 3), (22, 45), (23, 1) })
            burningScript = NativePvfFixture.ChangeAfter(archive, parameters, burning, offset, value, burningScript);
        ticketFiles[parameters] = burningScript;
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = dbPath }.ToString()))
        {
            db.Open(); using var insert = db.CreateCommand();
            insert.CommandText = "INSERT INTO dnf_event_log(event_type,server_id,start_time,end_time,parameter1,parameter2) VALUES (15,0,0,0,0,0)";
            insert.ExecuteNonQuery();
        }
        ticketFiles[lorien.Resource] = NativePvfFixture.AppendIntegerSection(ticketFiles[lorien.Resource],
            NativePvfFixture.StringIndex(archive, "[event monster]"), 512, 10000, 1, 1, 100, 3, 4);
        NativePvfFixture.AppendIntegerSetting(archive, ticketFiles, "etc/serverparameter.etc", "[light server no]", channel.ServerGroup);
        string huntQuest = NativeQuestCatalog.Load(archive).Find(102)!.Resource;
        ticketFiles[huntQuest] = NativePvfFixture.AppendIntegerSection(archive.Read(huntQuest),
            NativePvfFixture.StringIndex(archive, "[monster reward item]"), 1, -1, -1, 3080, 1, 101, 100);
        uint lightHunt = NativePvfFixture.EnsureString(archive, ticketFiles, "[light enemy reward item]");
        ticketFiles[huntQuest] = NativePvfFixture.AppendIntegerSection(ticketFiles[huntQuest], lightHunt, 1, 1, 1, 0, 3080, 2, 101, 3);
        var mapFiles = NativeCharacterInitialData.Index(archive, "map/map.lst");
        ticketFiles[lorien.Resource] = NativePvfFixture.AppendIntegerSection(ticketFiles[lorien.Resource],
            NativePvfFixture.StringIndex(archive, "[map specification]"), 0, 1, 8);
        ticketFiles[lorien.Resource] = NativePvfFixture.AppendCopiedSection(archive, lorien.Resource, "[boss room entrance condition]",
            [new(7, NativePvfFixture.StringIndex(archive, "[hunt monster]"), null), new(2, 1, null),
             new(2, 50097, null), new(2, 1, null), new(2, 1, null)], ticketFiles[lorien.Resource]);
        string sealMap = "map/" + mapFiles[8];
        string sourceSeal = "map/" + mapFiles[7015];
        var sealTokens = archive.Tokens(sourceSeal);
        int sealAt = NativePvfSections.FindUnique(sealTokens, sourceSeal, "[monster condition]");
        ticketFiles[sealMap] = NativePvfFixture.AppendCopiedSection(archive, sealMap, "[monster condition]",
            sealTokens.Skip(sealAt + 1).TakeWhile(t => t.Type != 5).ToArray(), archive.Read(sealMap));
        var ticketMaze = lorien.Mazes.Single();
        foreach (int mapId in ticketMaze.Starts.SelectMany(cell => NativeMapCatalog.For(archive).StartMaps(lorien.Id, ticketMaze.Grids[cell])).Distinct())
        {
            string path = "map/" + mapFiles[mapId];
            var champions = NativePvfFixture.AppendNumericSetting(archive, path, "[champion]", 2, 2);
            ticketFiles[path] = NativePvfFixture.AppendCopiedSection(archive, path, "[fix champion]", [], champions);
            ticketFiles[path] = NativePvfFixture.AppendIntegerSection(ticketFiles[path],
                NativePvfFixture.StringIndex(archive, "[event monster position]"), 420, 210, 0);
        }
        NativePvfFixture.Write(archive, ticketPvf, ticketFiles);
        using (var ticketArchive = new NativePvfArchive(ticketPvf))
        await using (var ticketHost = new ServerHost(ticketArchive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-ticket-snapshots")))
        {
            await RunLorien(ticketArchive, directory, templates, channel, store, ticketHost, log, timeout.Token,
                Create("lorien-ticket", "LorienTicket", 0, true), true, ticketRequired: true, extraExpPercent: 125);
        }

        var entryFixture = Create("entry-retry", "EntryRetry", 0, false);
        VerifyQuestMazeAdmission(archive, entryFixture.Owner);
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
        var gmCatalog = NativeGameMasterCommands.Load(archive);
        kill.Dstr(System.Text.Encoding.UTF8.GetBytes("//" + gmCatalog.KillRoom));
        using var startMode = new PacketWriter();
        startMode.Dstr(System.Text.Encoding.UTF8.GetBytes("//" + gmCatalog.StartMode));
        int firstKill = retryClient.Seen.Count;
        await retryClient.Send(176, startMode.ToArray());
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
        await retryClient.Send(176, startMode.ToArray());
        await retryClient.Send(176, startMode.ToArray());
        await retryClient.Send(176, kill.ToArray()); await Barrier(retryClient);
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
            await retryClient.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING);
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

    private static void VerifyQuestMazeAdmission(NativePvfArchive archive, LoadedCharacter owner)
    {
        var catalog = NativeDungeonCatalog.For(archive);
        var towns = NativeTownCatalog.For(archive);
        var worlds = NativeWorldMapCatalog.For(archive);
        foreach (int id in new[] { 15, 141 })
        {
            var dungeon = catalog.Get(id);
            var marked = dungeon.Mazes.Single(m => m.EscapeHell);
            var gate = (from town in towns.Towns.Values from area in town.Areas.Values
                where worlds.AtArea(towns, town.Id, area.Id)?.HasDungeon(id) == true
                select (Village: town.Id, Area: area.Id)).First();
            var character = owner with { Character = owner.Character with { Level = (byte)dungeon.MinimumRequiredLevel },
                State = owner.State with { Village = gate.Village, Area = gate.Area, ActiveQuests = [new(0, marked.QuestId, 0)],
                    DungeonPermissions = new Dictionary<int, byte> { [id] = 3 } } };
            int difficulty = Math.Max(0, marked.QuestMinimumDifficulty);
            var normal = dungeon.SoloMazeCandidates(character, difficulty);
            Check(NativeSoloDungeon.CheckEntry(archive, character, dungeon, checked((byte)difficulty)) == 0 && normal.Contains(marked)
                && !dungeon.SoloMazeCandidates(character, difficulty, hellParty: true).Contains(marked),
                $"ordinary dungeon {id} admits its marked quest maze and only the hell-party selection filters it out");
            var scene = NativeDungeonSceneLoader.Load(archive, character.Character.Job, dungeon, marked, marked.Starts[0], marked.Bosses[0]);
            var run = new TutorialRun(scene, 1200, monsterDrops: NativeTutorialMonsterDropGenerator.For(archive));
            Check(WorldPackets.TutorialMap(scene, run.Current).Length > 17, $"publish an actual ordinary quest map in dungeon {id}");
        }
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
        var catalog = NativeItemCatalog.For(archive);
        var initialState = leveling.State with
        {
            Village = 1, Area = town.GateArea, Money = 1500, Coins = ticketRequired ? 0 : 2,
            PaidCoins = ticketRequired ? 0 : 1, ClearedQuests = completedQuests
        };
        byte[]? saleRequest = null;
        WorldItem? damagedWeapon = null;
        if (!ticketRequired && !freeGoldCard)
        {
            initialState = LocalStore.InsertNativeItems(initialState, [(1055, 1)], catalog).State;
            var weapon = initialState.Items.Single(item => item.Location == "equipment" && item.Slot == 11);
            damagedWeapon = weapon with { Durability = 0 };
            initialState = initialState with { Items = initialState.Items.Select(item => item == weapon ? damagedWeapon : item).ToArray() };
            var saleItem = initialState.Items.Single(item => item.ItemId == 1055 && item.Location == "main");
            using var sale = new PacketWriter();
            sale.Byte(0); sale.U16(checked((ushort)saleItem.Slot)); sale.U16(1);
            sale.U32(checked((uint)(saleItem.Slot + 1)));
            saleRequest = sale.ToArray();
        }
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
        {
            db.Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE character_world_state SET document=$s WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id", leveling.Character.Id);
            cmd.Parameters.AddWithValue("$s", System.Text.Json.JsonSerializer.Serialize(initialState));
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
            if (ticketRequired)
            {
                SetTestLevel(18);
                await client.Send(16, [1, 0, 0, 0, 0]); await client.ReadUntil(0, 29);
                int beforeGiveup = client.Seen.Count;
                await client.Send(42, []); await client.ReadUntil(0, 24); await Barrier(client);
                Check(!client.Seen.Skip(beforeGiveup).Any(packet => packet.Class == 0 && packet.Id == 33)
                    && ReloadAdventurer().State.Stamina == 100, "light realm exemption from the changed PVF");
                SetTestLevel(leveling.Character.Level);
                await client.Send(15, []); await client.ReadUntil(0, 27);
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
            byte lastKeyCount = 0;
            int championKills = 0;
            var killEconomy = NativeDungeonEconomyRules.Load(archive);
            bool testedKillRetry = false;
            int questMaterialKills = 0;
            byte[]? previousLoad = null;
            for (int step = 0; ; step++)
            {
                if (previousLoad != null)
                {
                    int beforeStale = client.Seen.Count;
                    await client.Write(previousLoad); await Barrier(client);
                    Check(!client.Seen.Skip(beforeStale).Any(p => p.Class == 1 && p.Id == 37 || p.Class == 0 && p.Id == 30),
                        "a prior room loading report cannot release a newly entered room");
                }
                previousLoad = client.Encode(37, new byte[8]);
                int beforeLoad = client.Seen.Count;
                await client.Write(previousLoad); await client.ReadUntil(0, 30);
                Check(client.Seen.Skip(beforeLoad).Count(p => p.Class == 1 && p.Id == 37 && p.Body[0] == 1) == (step == 0 ? 1 : 0),
                    "ordinary dungeon executes the start hook once per run");
                if (step == 0 && !ticketRequired)
                {
                    if (saleRequest != null)
                    {
                        await client.Send(22, saleRequest);
                        Check((await client.ReadUntil(1, 22)).Body.AsSpan().StartsWith(new byte[] { 0, 19 })
                            && ReloadAdventurer().State.Items.Any(item => item.ItemId == 1055),
                            "the dungeon merchant cannot sell inventory items before clear");
                    }
                    ushort uid = WorldUid(client.Seen);
                    byte[] target = [(byte)uid, (byte)(uid >> 8)];
                    byte[] deathFrame = client.Encode(40, [1, 0, 2, 0]);
                    await client.Write(deathFrame);
                    var dead = await client.ReadUntil(0, 32);
                    Check(dead.Body.AsSpan().StartsWith(new byte[] { target[0], target[1], 0 }), "dead state carries the actual member UID");
                    await client.Write(deathFrame);
                    Check((await client.ReadUntil(1, 40)).Body.AsSpan().StartsWith(new byte[] { 0, 18 }), "duplicate death rejected");
                    await client.Send(41, [0, 0]);
                    Check((await client.ReadUntil(1, 41)).Body.AsSpan().StartsWith(new byte[] { 0, 21 }), "unknown revival target rejected");
                    using var faultDb = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                        { DataSource = Path.Combine(directory, "native85.db") }.ToString());
                    faultDb.Open();
                    using var fault = faultDb.CreateCommand();
                    fault.CommandText = "CREATE TRIGGER fail_revival BEFORE UPDATE OF document ON character_world_state BEGIN SELECT RAISE(ABORT,'revival'); END";
                    fault.ExecuteNonQuery();
                    try
                    {
                        await client.Send(41, target);
                        Check((await client.ReadUntil(1, 41)).Body.AsSpan().StartsWith(new byte[] { 0, 17 }) && ReloadAdventurer().State.Coins == 2,
                            "failed coin transaction preserves the wallet and permits retry");
                    }
                    finally { fault.CommandText = "DROP TRIGGER fail_revival"; fault.ExecuteNonQuery(); }
                    byte[] reviveFrame = client.Encode(41, target);
                    await client.Write(reviveFrame);
                    var alive = await client.ReadUntil(0, 32);
                    var success = await client.ReadUntil(1, 41);
                    Check(alive.Body.AsSpan().StartsWith(new byte[] { target[0], target[1], 1 })
                        && success.Body.AsSpan().StartsWith(new byte[] { 1, target[0], target[1], 0 })
                        && ReloadAdventurer().State is { Coins: 1, PaidCoins: 1 }, "normal coin spent before paid coin");
                    await client.Write(deathFrame);
                    await client.ReadUntil(1, 40);
                    await client.Write(reviveFrame);
                    Check((await client.ReadUntil(1, 41)).Body.AsSpan().StartsWith(new byte[] { 0, 18 }) && ReloadAdventurer().State.Coins == 1,
                        "replayed death and revival leave the actor alive and wallet intact");
                    await client.Send(40, [2, 0, 0, 0]); await client.ReadUntil(0, 32);
                    await client.Send(41, target); await client.ReadUntil(0, 32); await client.ReadUntil(1, 41);
                    Check(ReloadAdventurer().State is { Coins: 0, PaidCoins: 0 }, "second death can spend the remaining paid coin");
                    Console.WriteLine("PASS encrypted solo death, revival, rollback, stale reports and normal/paid coin priority");
                }
                if (ticketRequired && step == 0)
                {
                    ushort target = WorldUid(client.Seen);
                    await client.Send(40, [1, 0, 2, 0]); await client.ReadUntil(0, 32);
                    await client.Send(41, [(byte)target, (byte)(target >> 8)]);
                    var revived = await client.ReadUntil(0, 32);
                    var ack = await client.ReadUntil(1, 41);
                    Check(revived.Body.AsSpan().StartsWith(new byte[] { (byte)target, (byte)(target >> 8), 1 })
                        && ack.Body.AsSpan().StartsWith(new byte[] { 1, (byte)target, (byte)(target >> 8), 1 })
                        && ReloadAdventurer().State is { Coins: 0, PaidCoins: 0 },
                        "the bound easy-mode PVF allows free revival with no coins and a zero use limit");
                    await Barrier(client);
                    Check(!ReloadAdventurer().State.Items.Any(item => item.ItemId == 8474),
                        "the first successful load consumes the configured ticket");
                    int beforeReplay = client.Seen.Count;
                    await client.Send(37, new byte[8]); await Barrier(client);
                    Check(!client.Seen.Skip(beforeReplay).Any(p => p.Class == 0 && p.Id is 14 or 24 or 30 || p.Class == 1 && p.Id == 37),
                        "a repeated loading report neither charges the ticket nor republishes start or room completion");
                }
                int mapId = BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(14));
                var monsters = scene.RoomMonsters(room.Body[0], room.Body[1], mapId);
                if (ticketRequired && step == destinations.Count)
                {
                    Check(scene.MapPassiveObjectIds[mapId].Contains(5), "the final room contains the PVF object for the ticket fixture");
                    int from = client.Seen.Count;
                    await client.Send(39, NativeNetworkGlobalTutorialSelfTest.DieMonster(ushort.MaxValue, passiveObject: true));
                    byte[] objectFrame = client.Encode(39, NativeNetworkGlobalTutorialSelfTest.DieMonster(5, passiveObject: true));
                    await client.Write(objectFrame);
                    await client.Write(objectFrame);
                    await Barrier(client);
                    Check(!client.Seen.Skip(from).Any(p => p.Class == 0 && p.Id is 31 or 38 || p.Class == 1 && p.Id == 39),
                        "unknown objects and a replay cannot complete the two-object condition or publish a monster death");
                    await client.Send(39, NativeNetworkGlobalTutorialSelfTest.DieMonster(5, passiveObject: true));
                    break; // boss and ordinary enemies remain alive when the configured objects end this dungeon
                }
                if (!ticketRequired && step == destinations.Count)
                {
                    var roster = Enumerable.Range(0, room.Body[16]).Select(i => 17 + 16 * i)
                        .Select(offset => (Uid: BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(offset + 6)),
                            Boss: NativeDungeonKillStatistics.MonsterRole(room.Body[offset + 13]) == 3)).ToArray();
                    ushort boss = roster.Single(actor => actor.Boss).Uid;
                    Check(roster.Length > 1, "the isolated Lorien boss room has surviving ordinary enemies");
                    int firstDeath = client.Seen.Count;
                    if (!freeGoldCard)
                    {
                        await client.Send(39, NativeNetworkGlobalTutorialSelfTest.DieMonster(boss));
                        var dead = await client.ReadUntil(0, 38);
                        Check(BinaryPrimitives.ReadUInt16LittleEndian(dead.Body) == boss, "first kill is the boss");
                    }
                    using var confirmation = new PacketWriter();
                    confirmation.U16(1); confirmation.U16(boss); confirmation.U32(0);
                    await client.Send(117, confirmation.ToArray());
                    var ack = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_BOSS_DIE_CHECK);
                    Check(ack.Body.AsSpan().StartsWith(new byte[] { 1, 1, (byte)boss, (byte)(boss >> 8) }),
                        "the actual boss UID depletes the native boss order");
                    await client.ReadUntil(0, 31);
                    var resolved = client.Seen.Skip(firstDeath).Where(p => p.Class == 0).ToList();
                    var deadUids = resolved.Where(p => p.Id == 38).Select(p => BinaryPrimitives.ReadUInt16LittleEndian(p.Body)).Order().ToArray();
                    Check(deadUids.SequenceEqual(roster.Select(actor => actor.Uid).Order())
                        && resolved.Count(p => p.Id == 37) == roster.Length && resolved.Count(p => p.Id == 31) == 1,
                        "boss timeout resolves each actual remaining monster and grants one EXP update per death before clear");
                    await client.Send(39, NativeNetworkGlobalTutorialSelfTest.DieMonster(roster.First(actor => !actor.Boss).Uid));
                    await client.ReadUntil(1, 39);
                    Console.WriteLine($"PASS encrypted Lorien boss cleanup, reward ordering and late kill rejection, CMD39 before CMD117={(!freeGoldCard)}");
                    break;
                }
                for (int i = 0; i < room.Body[16]; i++)
                {
                    int offset = 17 + 16 * i;
                    int spawn = BinaryPrimitives.ReadInt32LittleEndian(room.Body.AsSpan(offset + 2));
                    var targetMob = spawn < 10000 ? monsters.Single(m => m.SpawnOrder == spawn)
                        : new TutorialMonster(BinaryPrimitives.ReadInt32LittleEndian(room.Body.AsSpan(offset + 8)), room.Body[offset + 12],
                            room.Body[offset + 13], 100, spawn);
                    if (targetMob.Team != 100) continue;
                    ushort uid = BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(offset + 6));
                    targetMob = targetMob with { Level = room.Body[offset + 12], Kind = room.Body[offset + 13] };
                    var previousOwner = ReloadAdventurer();
                    var expectedExp = killEconomy.SoloMonsterExperience(dungeon, 0, targetMob, previousOwner.Character.Level,
                        store.MonsterRewards, freeGoldCard);
                    if (saleRequest != null && step == 0 && !testedKillRetry)
                        Check(expectedExp.Total > 0, "the first ordinary monster earns positive experience before settlement");
                    var killFields = NativeNetworkGlobalTutorialSelfTest.DieMonster(uid, suppressDrops: ticketRequired);
                    int materialBefore = previousOwner.State.Items.Where(item => item.Location == "main" && item.ItemId == 3080).Sum(item => item.Count);
                    int materialDelta = ticketRequired && targetMob.Id == 1 && materialBefore < 3 ? Math.Min(2, 3 - materialBefore) : 0;
                    if (!testedKillRetry)
                    {
                        using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                            { DataSource = Path.Combine(directory, "native85.db") }.ToString());
                        db.Open(); using var fault = db.CreateCommand();
                        fault.CommandText = "CREATE TRIGGER fail_hunting_exp BEFORE UPDATE OF document ON character_world_state BEGIN SELECT RAISE(ABORT,'isolated'); END";
                        fault.ExecuteNonQuery();
                        try
                        {
                            int beforeFault = client.Seen.Count;
                            await client.Send(39, killFields); await client.ReadUntil(1, 39);
                            var rolledBack = ReloadAdventurer().State;
                            Check(!client.Seen.Skip(beforeFault).Any(p => p.Class == 0 && p.Id is 14 or 37 or 38)
                                && rolledBack.Experience == previousOwner.State.Experience
                                && rolledBack.Items.Where(item => item.Location == "main" && item.ItemId == 3080).Sum(item => item.Count) == materialBefore,
                                "a failed kill transaction rolls back quest materials and EXP before reporting the death");
                        }
                        finally { fault.CommandText = "DROP TRIGGER fail_hunting_exp"; fault.ExecuteNonQuery(); }
                    }
                    int beforeKill = client.Seen.Count;
                    await client.Send(39, killFields);
                    var expPacket = await client.ReadUntil(0, 37);
                    var notification = await client.ReadUntil(0, 38);
                    var materialUpdates = client.Seen.Skip(beforeKill).Where(p => p.Class == 0 && p.Id == 14
                        && p.Body.Length >= 13 && BinaryPrimitives.ReadInt32LittleEndian(p.Body.AsSpan(5)) == 3080).ToList();
                    Check(materialUpdates.Count == (materialDelta > 0 ? 1 : 0)
                        && (materialDelta == 0 || BinaryPrimitives.ReadInt32LittleEndian(materialUpdates[0].Body.AsSpan(9)) == materialBefore + materialDelta)
                        && ReloadAdventurer().State.Items.Where(item => item.Location == "main" && item.ItemId == 3080)
                            .Sum(item => item.Count) == materialBefore + materialDelta,
                        "only the selected PVF realm's matching quest yields a persisted, capped quest stack on a legitimate death");
                    if (materialDelta > 0) questMaterialKills++;
                    int totalXp = checked(previousOwner.State.Experience + expectedExp.Total);
                    Check(BinaryPrimitives.ReadInt32LittleEndian(expPacket.Body.AsSpan(1)) == totalXp
                        && BinaryPrimitives.ReadInt32LittleEndian(expPacket.Body.AsSpan(33)) == expectedExp.WeekendBonus
                        && ReloadAdventurer().State.Experience == totalXp, "kill EXP and event category agree with the committed character");
                    if (saleRequest != null && step == 0 && !testedKillRetry)
                        Console.WriteLine($"PASS first Lorien monster EXP before clear: {previousOwner.State.Experience} -> {totalXp}");
                    int role = NativeDungeonKillStatistics.MonsterRole(room.Body[offset + 13]);
                    if (ticketRequired)
                    {
                        Check(notification.Body[2] == 0, "the ticket fixture requested a death without random drops");
                        byte key = notification.Body[4];
                        if (role == 1)
                        {
                            var sync = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_KEY_COUNT);
                            Check(sync.Body[0] == key && (key == lastKeyCount || key == unchecked((byte)(lastKeyCount + 1))),
                                "champion NOTI38 and NOTI50 carry the same dungeon counter");
                            lastKeyCount = key;
                            championKills++;
                        }
                        else Check(key == (role == 0 ? byte.MaxValue : lastKeyCount),
                            "ordinary monsters use the sentinel and other ranked monsters retain the current key count");
                    }
                    if (!testedKillRetry)
                    {
                        await client.Send(39, killFields); await client.ReadUntil(1, 39);
                        Check(ReloadAdventurer().State.Experience == totalXp, "repeated kill cannot grant a second experience award");
                        testedKillRetry = true;
                    }
                }
                if (step == destinations.Count) break;
                if (ticketRequired && step == 0)
                    Check(Enumerable.Range(0, room.Body[16]).Count(i =>
                        BinaryPrimitives.ReadInt32LittleEndian(room.Body.AsSpan(19 + 16 * i)) == 10000) == 1,
                        "the enabled PVF event emits one additional killable actor with its full client spawn position");
                var next = destinations[step];
                if (ticketRequired && step == 0)
                {
                    await client.Send(45, NativeNetworkGlobalTutorialSelfTest.Move(scene.BossX, scene.BossY));
                    Check((await client.ReadUntil(1, 45)).Body.AsSpan().StartsWith(new byte[] { 0, 7 }),
                        "the cleared start room refuses the boss door while the bound seal monster is alive");
                }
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
            if (ticketRequired)
            {
                await client.ReadUntil(0, 31);
                Check(championKills >= 2, "two PVF-assigned champions reached the network death path");
                Check(questMaterialKills == 2, "two eligible kills fill the light-realm mission reward to its three-item cap");
                ushort survivingUid = BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(23));
                await client.Send(39, NativeNetworkGlobalTutorialSelfTest.DieMonster(survivingUid));
                var staleDeath = await client.ReadUntil(1, 39);
                Check(staleDeath.Body.AsSpan().StartsWith(TutorialCombatPackets.RejectedDieMonster(survivingUid)),
                    "a surviving mob report after the victory notification receives the native rejection");
            }
            using var report = new PacketWriter();
            report.Byte(0); report.U16(37); report.Byte(1); report.U16(1); report.U32(0); report.Byte(95);
            report.Byte(95); report.I32(1); report.I32(0); report.Zeros(20); report.Byte(0);
            var beforeResult = ReloadAdventurer();
            void RewardFault(bool enable)
            {
                using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    { DataSource = Path.Combine(directory, "native85.db") }.ToString());
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = enable
                    ? "CREATE TRIGGER fail_clear_prepare BEFORE INSERT ON native_dungeon_rounds BEGIN SELECT RAISE(ABORT,'isolated reward fault'); END"
                    : "DROP TRIGGER fail_clear_prepare";
                cmd.ExecuteNonQuery();
            }
            if (!ticketRequired) RewardFault(true);
            await client.Send(46, report.ToArray());
            var score = await client.ReadUntil(0, 34);
            Check(score.Body[6] == 95 && BinaryPrimitives.ReadUInt16LittleEndian(score.Body.AsSpan(9)) == WorldUid(client.Seen)
                && score.Body[15] == 1, "score notification contains the selected character and saved personal record");
            if (!ticketRequired)
            {
                try
                {
                    await Barrier(client);
                    var afterScore = ReloadAdventurer();
                    Check(afterScore.State.DungeonBestTimes.Single().Milliseconds == BinaryPrimitives.ReadInt32LittleEndian(score.Body.AsSpan(1))
                        && afterScore.State.Experience == beforeResult.State.Experience
                        && afterScore.State.Money == beforeResult.State.Money
                        && !afterScore.State.DungeonPermissions!.ContainsKey(1)
                        && !store.PendingDungeonRounds(adventurer.Account.Id, leveling.Character.Id).Any()
                        && !client.Seen.Skip(started).Any(p => p.Class == 0 && p.Id == 35),
                        "a failed reward transaction still publishes the recorded score and rolls back all reward effects");
                }
                finally { RewardFault(false); }
                if (freeGoldCard)
                {
                    byte[] replay = report.ToArray();
                    replay[11] = 0; // Different submitted rank after scoring.
                    await client.Send(46, replay);
                }
                // For the ordinary fee case the original 15-second timer must deliver the reward unaided.
            }
            var reward = await client.ReadUntil(0, 35);
            var pending = store.PendingDungeonRounds(adventurer.Account.Id, leveling.Character.Id).Single();
            var round = store.LoadDungeonRound(pending.RunId, archive);
            var member = round.Document.Members[0]!;
            Check(round.Document.Result.RankPoint == 95 && client.Seen.Skip(started).Count(p => p.Class == 0 && p.Id == 34) == 1,
                "the accepted score survives reward recovery and is sent once");
            var credit = round.Document.ExperienceCredits.Single();
            uint bonus = checked((uint)((ulong)member.Experience.Components[0] * (uint)extraExpPercent / 100));
            Check(reward.Body[16] == (extraExpPercent == 0 ? 0 : 1)
                && member.Experience.Components[4] == bonus && BinaryPrimitives.ReadUInt32LittleEndian(reward.Body.AsSpan(17)) == bonus,
                "native extra EXP event uses its configured percentage in the committed round and reward preview");
            uint burningExp = ticketRequired ? member.Experience.Components[0] * 45 / 100 : 0;
            Check(member.Experience.Components[18] == burningExp
                && BinaryPrimitives.ReadUInt32LittleEndian(reward.Body.AsSpan(73)) == burningExp,
                "burning fatigue uses the independent PVF tier in both the reward snapshot and NOTI35");
            if (ticketRequired)
            {
                foreach (ushort threshold in new ushort[] { 2, 3 })
                    Check(client.Seen.Any(p => p.Class == 0 && p.Id == (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE
                        && BinaryPrimitives.ReadUInt16LittleEndian(p.Body) == 1
                        && BinaryPrimitives.ReadUInt16LittleEndian(p.Body.AsSpan(4)) == threshold),
                        "admission and first-time movement publish the independently committed fatigue refill");
            }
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
            var unlocked = await client.ReadUntil(0, 5);
            Check(unlocked.Body.AsSpan(0, 5).SequenceEqual(new byte[] { 1, 0, 1, 0, 1 })
                && member.UnlockedDifficulty == 1 && ReloadAdventurer().State.DungeonPermissions![1] == 1,
                "normal clear persists Lorien permission and sends the one-dungeon update after reward preview");
            int ended = client.Seen.Count;
            await client.Send(46, report.ToArray()); await Barrier(client);
            Check(!client.Seen.Skip(ended).Any(p => p.Class == 0 && p.Id is 5 or 34 or 35),
                "a repeated result cannot republish score, rewards or dungeon permission");
            await client.Send(69, []); await client.ReadUntil(1, 69);
            await client.Send(70, []); await client.ReadUntil(1, 70);
            await client.Send(71, [0, 1]); await client.ReadUntil(1, 71);
            await client.Send(71, [1, 2]); await client.ReadUntil(1, 71);
            await Barrier(client);
            var settled = store.LoadDungeonRound(pending.RunId, archive);
            LoadedCharacter ReloadAdventurer() => store.LoadCharacter(adventurer.Account.Id, leveling.Character.Id, templates[0], archive);
            void SetTestLevel(int level)
            {
                using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    { DataSource = Path.Combine(directory, "native85.db") }.ToString());
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = "UPDATE characters SET level=$level WHERE id=$id";
                cmd.Parameters.AddWithValue("$level", level);
                cmd.Parameters.AddWithValue("$id", leveling.Character.Id);
                Check(cmd.ExecuteNonQuery() == 1, "set isolated dungeon penalty level");
            }
            var paidOwner = ReloadAdventurer();
            Check(settled.Settled && settled.Document.Cards.Owners[0][1] == 0 && settled.Document.Cards.Owners[1][2] == 0
                && paidOwner.State.Money == 1500 - expectedFee + member.Normal.Gold + member.Paid.Gold,
                "ordinary and paid card selections settle the original pair and debit the PVF fee once");
            await client.Send(71, [1, 2]); await Barrier(client);
            Check(System.Text.Json.JsonSerializer.Serialize(ReloadAdventurer().State) == System.Text.Json.JsonSerializer.Serialize(paidOwner.State),
                "replaying the paid selection preserves the wallet, inventory and EXP");
            if (saleRequest != null)
            {
                var saleItem = paidOwner.State.Items.Single(item => item.ItemId == 1055 && item.Location == "main");
                int price = NativeTownEconomyRules.For(archive).SellPrice(saleItem, catalog.Get(saleItem.ItemId), 1);
                byte[] saleFrame = client.Encode(22, saleRequest);
                await client.Write(saleFrame);
                var saleReply = await client.ReadUntil(1, 22);
                var afterSale = ReloadAdventurer().State;
                Check(price > 0 && saleReply.Body[0] == 1
                    && BinaryPrimitives.ReadInt32LittleEndian(saleReply.Body.AsSpan(1)) == paidOwner.State.Money + price
                    && afterSale.Money == paidOwner.State.Money + price
                    && !afterSale.Items.Any(item => item.Location == saleItem.Location && item.Slot == saleItem.Slot),
                    "the dungeon merchant sells an item after clear and commits the balance and inventory");
                await client.Write(saleFrame);
                Check((await client.ReadUntil(1, 22)).Body.AsSpan().StartsWith(new byte[] { 0, 17 })
                    && ReloadAdventurer().State.Money == afterSale.Money, "replaying a dungeon sale cannot credit gold twice");
                Console.WriteLine($"PASS encrypted Lorien merchant sale after settlement: {paidOwner.State.Money} -> {afterSale.Money}; pre-clear rejection and sale replay");
                using var repair = new PacketWriter();
                repair.Byte(3); repair.U16(11); repair.U16(ushort.MaxValue);
                int charge = NativeTownEconomyRules.For(archive).RepairPrice(damagedWeapon!,catalog.Get(damagedWeapon!.ItemId),paidOwner.Character.Level);
                await client.Send(23,repair.ToArray());
                var receipt = (await client.ReadUntil(1,23)).Body;
                var repaired = ReloadAdventurer().State;
                Check(receipt[0]==1 && BitConverter.ToInt32(receipt,1)==afterSale.Money-charge && repaired.Money==afterSale.Money-charge
                    && repaired.Items.Single(item=>item.Location=="equipment" && item.Slot==11).Durability==catalog.Get(damagedWeapon.ItemId).Durability,
                    "Delilah repairs the equipped weapon and charges the bound PVF price before leaving the cleared dungeon");
                Console.WriteLine($"PASS solo post-clear merchant repair: weapon restored, gold charged {charge}");
            }
            Console.WriteLine($"PASS encrypted ordinary solo score, EXP, reward preview, card selection, payout and replay (free gold card={freeGoldCard}, fee={expectedFee})");
            await client.Send(33, [33,0,102,0,0]);
            Check((await client.ReadUntil(1, 33)).Body[0] == 1, "client's Lorien-clear quest event is accepted");
            int beforeChoice = client.Seen.Count;
            await client.Send(72, [2, 2]);
            Check((await client.ReadUntil(1, 72)).Body.AsSpan().StartsWith(new byte[] { 1, 2, 2 }),
                "the original client's request 2 receives its EPLP selection broadcast");
            await client.Send(72, [1, 3]); await client.ReadUntil(1, 72);
            await Barrier(client);
            Check(NoReturn(client.Seen.Skip(beforeChoice)), "a menu update and command 3 leave the completed party in its room");
            await client.Send(72, [1, 2]);
            Check((await client.ReadUntil(1, 72)).Body.AsSpan().StartsWith(new byte[] { 1, 1, 2 }), "confirm return to town");
            int afterChoice = client.Seen.Count;
            await client.Send(72, [1, 2]); await client.ReadUntil(0, 24); await Barrier(client);
            Check(!client.Seen.Skip(afterChoice).Any(packet => packet.Class == 1 && packet.Id == 72),
                "a duplicate selection cannot restart the committed town-return timer");
            await client.Send(34, [34,0,102,0,255,255,1,0]);
            Check((await client.ReadUntil(1, 34)).Body[0] == 1, "turn in the actual quest after returning to town");
            var offers = await client.ReadUntil(0, 21);
            Check(Enumerable.Range(0, BinaryPrimitives.ReadUInt16LittleEndian(offers.Body.AsSpan(1))).Any(i =>
                BinaryPrimitives.ReadUInt16LittleEndian(offers.Body.AsSpan(3 + i * 2)) == 103), "quest 103 is offered after quest 102 is claimed");
            var saved = store.LoadCharacter(adventurer.Account.Id, leveling.Character.Id, templates[0], archive);
            // The light-server fixture entered the first room once before abandoning that run.
            int chargedRooms = destinations.Append((scene.StartX, scene.StartY)).Distinct().Count() + (ticketRequired ? 1 : 0);
            Check(saved.State.ClearedQuests[102] == 1 && saved.State.DungeonBestTimes.Any(time => time.DungeonId == 1)
                && saved.State.UsedFatigue == leveling.State.UsedFatigue + chargedRooms
                && saved.State.Fatigue == leveling.State.Fatigue + chargedRooms - (ticketRequired ? 2 : 0)
                && saved.State.LuckPoint == Math.Clamp(leveling.State.LuckPoint!.Value + NativeLuckRules.Load(archive).PointPerFatigue * chargedRooms, 0, 99999)
                && saved.State.Area == 2, "Lorien persists quest completion, best time, and one charge per newly entered room");
            Console.WriteLine("PASS encrypted Lorien gate, fixed difficulty, room traversal, boss clear, score, town return and quest 102 turn-in");
            if (!ticketRequired && !freeGoldCard)
            {
                SetTestLevel(17);
                await client.Send(15, []); await client.ReadUntil(0, 27);
                await client.Send(16, [1, 0, 0, 0, 0]); await client.ReadUntil(0, 29);
                int at17 = client.Seen.Count;
                await client.Send(42, []); await client.ReadUntil(0, 24); await Barrier(client);
                Check(!client.Seen.Skip(at17).Any(packet => packet.Class == 0 && packet.Id == 33)
                    && ReloadAdventurer().State.Stamina == 100, "level 17 leaves without weakness");
                SetTestLevel(18);
                using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    { DataSource = Path.Combine(directory, "native85.db") }.ToString());
                db.Open(); using var cmd = db.CreateCommand();
                cmd.CommandText = "INSERT INTO gm_manifest(m_id,level) VALUES($gm,1)";
                cmd.Parameters.AddWithValue("$gm", adventurer.Account.Id);
                cmd.ExecuteNonQuery();
                await client.Send(107, [0]);
                await client.Send(15, []); await client.ReadUntil(0, 27);
                await client.Send(16, [1, 0, 0, 0, 0]); await client.ReadUntil(0, 29);
                int inGmMode = client.Seen.Count;
                await client.Send(42, []); await client.ReadUntil(0, 24); await Barrier(client);
                Check(!client.Seen.Skip(inGmMode).Any(packet => packet.Class == 0 && packet.Id == 33)
                    && ReloadAdventurer().State.Stamina == 100, "level 18 with active GM mode is exempt");
                await client.Send(107, [0]);
                await client.Send(15, []); await client.ReadUntil(0, 27);
                await client.Send(16, [1, 0, 0, 0, 0]); await client.ReadUntil(0, 29);
                await client.Send(37, new byte[8]); await client.ReadUntil(1, 37);
                await client.Send(40, [1, 0, 2, 0]); await client.ReadUntil(0, 32);
                ushort uid = WorldUid(client.Seen);
                await client.Send(41, [(byte)uid, (byte)(uid >> 8)]);
                Check((await client.ReadUntil(1, 41)).Body.AsSpan().StartsWith(new byte[] { 0, 17 }), "empty wallet refuses revival");
                cmd.CommandText = "CREATE TRIGGER fail_stamina BEFORE UPDATE OF document ON character_world_state WHEN json_extract(NEW.document,'$.Stamina')=10 BEGIN SELECT RAISE(ABORT,'isolated'); END";
                cmd.ExecuteNonQuery();
                try
                {
                    while (true)
                    {
                        lock (log)
                            if (log.ToString().Contains("SOLO_GIVEUP write-retry")) break;
                        await Task.Delay(25, cancellation);
                    }
                    Check(ReloadAdventurer().State.Stamina == 100, "failed penalty write leaves old stamina intact");
                }
                finally { cmd.CommandText = "DROP TRIGGER fail_stamina"; cmd.ExecuteNonQuery(); }
                int failed = client.Seen.Count;
                await client.ReadUntil(0, 24); await Barrier(client);
                var returned = client.Seen.Skip(failed).Where(packet => packet.Class == 0).ToList();
                int penalty = returned.FindIndex(packet => packet.Id == 33);
                Check(penalty > returned.FindIndex(packet => packet.Id == 24) && returned[penalty].Body[0] == 10
                    && returned.FindIndex(packet => packet.Id == 2) > penalty && returned.Count(packet => packet.Id == 33) == 1
                    && log.ToString().Contains("reason=solo-defeat") && ReloadAdventurer().State is { Coins: 0, Stamina: 10 },
                    "death timeout commits one weakness after town entry and before the basic info, including a transient storage failure");
            }
        }
        // Earlier releases saved the clear round and its member seat without a permission field.
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE character_world_state SET document=json_remove(document,'$.DungeonPermissions') WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id", leveling.Character.Id);
            Check(cmd.ExecuteNonQuery() == 1, "isolated character has a legacy permission record");
        }
        await using var returning = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, cancellation);
        await returning.Login(adventurer.Login);
        await returning.Select();
        await Barrier(returning);
        var list = returning.Seen.Single(packet => packet.Class == 0 && packet.Id == 5);
        var restored = store.LoadCharacter(adventurer.Account.Id, leveling.Character.Id, templates[0], archive);
        if (!ticketRequired && !freeGoldCard)
        {
            var detail = returning.Seen.Single(packet => packet.Class == 0 && packet.Id == 2 && packet.Body[0] == 1);
            Check(restored.State.Stamina == 10 && detail.Body[95] == 10, "reselected character shows persistent weakness");
        }
        Check(list.Body.AsSpan(0, 5).SequenceEqual(new byte[] { 1, 0, 1, 0, 1 }) && restored.State.DungeonPermissions![1] == 1,
            "relogin restores the legacy member's normal clear from the committed round and publishes its permission");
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
