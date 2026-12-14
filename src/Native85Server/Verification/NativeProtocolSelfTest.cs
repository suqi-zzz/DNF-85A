using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

/// <summary>Real encrypted loopback dispatch using an isolated database and an ephemeral port.</summary>
internal static class NativeProtocolSelfTest
{
    private sealed class ManualQuestTime : TimeProvider
    {
        private long _timestamp;
        internal DateTimeOffset? FixedUtcNow { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        public override DateTimeOffset GetUtcNow() => FixedUtcNow ?? base.GetUtcNow();
        internal void Advance(int milliseconds) => _timestamp += milliseconds * TimeSpan.TicksPerMillisecond;
    }

    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel, bool townOnly = false,
        bool questActionGateOnly = false)
    {
        VerifyVisibilityRouting();
        Check(IsLegacySeriaRoom(1, 1) && IsLegacySeriaRoom(11, 3)
            && !IsLegacySeriaRoom(1, 3) && !IsLegacySeriaRoom(17, 3),
            "85A legacy Seria-room area mapping distinguishes the gate room from ordinary town areas");
        // Independently generated from the native small-payload digest and zlib reference.
        byte[] rosterPayload = [2, 18, 18, 0, 0, 0, 0, 0, 0, 0];
        byte[] prepared = GameWire.FinalizePacket(0, 2, rosterPayload);
        Check(prepared[0] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(prepared.AsSpan(1)) == 2
            && BinaryPrimitives.ReadInt32LittleEndian(prepared.AsSpan(3)) == prepared.Length
            && BinaryPrimitives.ReadUInt32LittleEndian(prepared.AsSpan(7)) == 0xA0A397D3u
            && BinaryPrimitives.ReadUInt32LittleEndian(prepared.AsSpan(11)) == GameWire.Crc(prepared.AsSpan(15)),
            "the finalized roster carries both native checksums before the session send");
        using (var compressed = new MemoryStream(prepared, 15, prepared.Length - 15))
        using (var zlib = new ZLibStream(compressed, CompressionMode.Decompress))
        using (var decoded = new MemoryStream())
        {
            zlib.CopyTo(decoded);
            Check(decoded.ToArray().SequenceEqual(Convert.FromHexString("02121200000000000000EAF41834")),
                "the SDK input contains the complete roster and native short-payload digest");
        }
        Directory.CreateDirectory(directory);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var account = store.Login("wire-foundation", 20, 1);
        Check(store.Create(account, "WireGirl"u8.ToArray(), templates[11]) == 0, "create isolated protocol fixture");
        var character = store.Characters(account.Id).Single();
        // Exercise a persisted, visible character before CMD197 hides its grow avatar.
        store.SaveGameEtcOptions(account.Id, NativeGameOptionPackets.Defaults(), character.Id);
        var potionOwner = store.LoadCharacter(account.Id, character.Id, templates[11], archive);
        var potionInsert = LocalStore.InsertNativeItems(potionOwner.State, [(8474, 1), (2600027, 2)], NativeItemCatalog.For(archive));
        var potionState = potionInsert.State with { Money = 100000 };
        using (var potionDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
        {
            potionDb.Open(); using var transaction = potionDb.BeginTransaction(); using var save = potionDb.CreateCommand(); save.Transaction = transaction;
            save.Parameters.AddWithValue("$id", character.Id); save.Parameters.AddWithValue("$document", JsonSerializer.Serialize(potionState));
            save.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; save.ExecuteNonQuery();
            save.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,$item,$count)";
            foreach (var item in potionInsert.Changed)
            {
                save.Parameters.Clear(); save.Parameters.AddWithValue("$id", character.Id);
                save.Parameters.AddWithValue("$slot", item.Slot); save.Parameters.AddWithValue("$item", item.ItemId);
                save.Parameters.AddWithValue("$count", item.Count); save.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        var hpPotionFixture = potionInsert.Changed.Single(item => item.ItemId == 8474);
        var maintainedPotionFixture = potionInsert.Changed.Single(item => item.ItemId == 2600027);
        var scene = townOnly ? null : NativeTutorial.Load(archive, 11);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(townOnly ? 35 : 240));
        using var log = new StringWriter();
        string ReadLog() { lock (log) return log.ToString(); }
        var beforeTaiwanMidnight = new DateTimeOffset(2026, 11, 19, 15, 59, 59, TimeSpan.Zero);
        var questTime = new ManualQuestTime { FixedUtcNow = townOnly ? beforeTaiwanMidnight : null };
        await using var host = new ServerHost(archive, directory, log, questTime,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient { NoDelay = true };
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
        using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
        peer.NoDelay = true;
        listener.Stop();
        Task serving = host.ServeGame(peer, channel, Guid.NewGuid(), timeout.Token,
            channelEnvironmentOverrideForTest: questActionGateOnly ? channel.Environment : null);
        using var crypto = new GameWire();
        var stream = client.GetStream();
        var receivedPackets = new List<NativePacket>();
        ushort sequence = 0;
        string lastSentFrame = string.Empty;
        string lastExpectedPacket = string.Empty;
        try
        {
            // ReadUntil leaves the greeting in its pre-session encoding.
            byte[] helloBody = (await ReadUntil(0, 1)).Body;
            for (int index = 0; index < helloBody.Length; index++)
            {
                byte encoded = helloBody[index];
                helloBody[index] = (byte)(((byte)((encoded << 6) | (encoded >> 2))) ^ 0xB5);
            }
            var hello = new PacketReader(helloBody);
            _ = hello.Bytes(GameWire.KeyMaterial.Length);
            _ = hello.Dstr(16);
            uint advertisedEquipmentSeed = hello.U32();
            if (townOnly)
            {
                _ = hello.Bytes(7); // random value and three channel bytes
                Check(advertisedEquipmentSeed == 30 * 10 + 365 * 126 + 19
                    && hello.I32() == beforeTaiwanMidnight.ToUnixTimeSeconds(),
                    "native hello publishes its date seed and timestamp from the same instant");
                questTime.FixedUtcNow = beforeTaiwanMidnight.AddSeconds(1);
            }
            using (var login = new PacketWriter())
            {
                login.U32(0);
                login.Ascii($"1?127.0.0.1?{host.ChannelPort}?wire-foundation?0?1?0?0?20?1?0?0?0?0?0?47316030");
                login.Ascii(""); login.Ascii(""); login.Byte(0); login.U32(8); login.Zeros(8);
                login.U32(20080418); login.U32(0); login.Byte(1); login.U32(0); login.Byte(0);
                byte[] loginFields = login.ToArray();
                await Send(1, Tail(loginFields, (16 - loginFields.Length % 16) % 16));
            }
            Check((await ReadUntil(1, 1)).Body[0] == 1, "native local login");
            var loadedGameOptions = await ReadUntil(0, 173);
            Check(loadedGameOptions.Body.Length is >= 688 and < 704
                && BinaryPrimitives.ReadInt32LittleEndian(loadedGameOptions.Body) == 76
                && BinaryPrimitives.ReadInt16LittleEndian(loadedGameOptions.Body.AsSpan(6)) == short.MaxValue
                && BinaryPrimitives.ReadInt32LittleEndian(loadedGameOptions.Body.AsSpan(80)) == 300
                && BinaryPrimitives.ReadInt32LittleEndian(loadedGameOptions.Body.AsSpan(384)) == 300,
                "login sends the exact native NOTI173 ETC and quick-chat groups");
            using (var endpoint = new PacketWriter())
            {
                endpoint.Byte(1); endpoint.U32(0); endpoint.U32(0x7f000001);
                endpoint.U16(7010); endpoint.U32(1500); endpoint.Ascii("test");
                byte[] fields = endpoint.ToArray();
                int first = receivedPackets.Count;
                await Send(2, fields[..12]);
                var otherNetwork = (byte[])fields.Clone();
                BinaryPrimitives.WriteUInt32LittleEndian(otherNetwork.AsSpan(5), 0xc0000201);
                using (var proxyDb = new SqliteConnection(new SqliteConnectionStringBuilder
                    { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
                {
                    proxyDb.Open(); using var allow = proxyDb.CreateCommand();
                    allow.CommandText = "INSERT INTO allow_proxy_user(m_id) VALUES($id)";
                    allow.Parameters.AddWithValue("$id", account.Id); allow.ExecuteNonQuery();
                }
                await Send(2, otherNetwork);
                await Send(439, []); await ReadUntil(1, 439);
                Check(!receivedPackets.Skip(first).Any(packet => packet.Class == 1 && packet.Id == 2),
                    "truncated reports and a listed proxy account produce no direct CMD2 ACK");
                await Send(2, Tail(fields, 3));
                Check((await ReadUntil(1, 2)).Body[0] == 1,
                    "a valid local CMD2 receives the compressed native ACK on the same connection");
                Check(!SessionReports.RequiresProxyLookup(0x7f0000fe, IPAddress.Loopback.MapToIPv6())
                    && !SessionReports.RequiresProxyLookup(0, IPAddress.Loopback)
                    && SessionReports.RequiresProxyLookup(0x7f000101, IPAddress.Loopback),
                    "UDP address comparison uses the native byte order and network boundary");
                await using var unlisted = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
                await unlisted.Login("udp-unlisted");
                var localAddresses = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up)
                    .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
                    .Select(entry => entry.Address)
                    .Where(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                    .Distinct().ToArray();
                foreach (var address in localAddresses)
                {
                    uint local = BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());
                    var localReport = (byte[])fields.Clone();
                    BinaryPrimitives.WriteUInt32LittleEndian(localReport.AsSpan(5), local);
                    await unlisted.Send(2, localReport);
                    Check((await unlisted.ReadUntil(1, 2)).Body[0] == 1,
                        "a loopback client can report its own adapter address without a proxy account");
                }
                Console.WriteLine($"PASS encrypted loopback CMD2 for {localAddresses.Length} active non-loopback IPv4 addresses");
                await unlisted.Send(2, otherNetwork);
                Check((await unlisted.ReadUntil(1, 2)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 7 }),
                    "an unlisted proxy account receives error 7");
                await unlisted.Serving.WaitAsync(timeout.Token);
            }
            int preselectionQuestStart = receivedPackets.Count;
            foreach (ushort questCommand in new ushort[] { 31, 32, 33, 34 }) await Send(questCommand, []);
            await Send(439, []);
            Check((await ReadUntil(1, 439)).Body[0] == 1
                && !receivedPackets.Skip(preselectionQuestStart)
                    .Any(packet => packet.Class == 1 && packet.Id is 31 or 32 or 33 or 34)
                && ReadLog().Contains("reason=character-not-selected"),
                "85A state<=2 silently ignores CMD31-CMD34 before character selection and keeps the session alive");
            await Send(7, []);
            Check((await ReadUntil(1, 7)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 19 }),
                "return to selection requires a selected character");
            using (var create = new PacketWriter())
            {
                create.Byte(11); create.Ascii("WireNext"); create.Byte(1); create.Byte(0);
                await Send(5, Tail(create.ToArray(), 1));
            }
            Check((await ReadUntil(1, 5)).Body[0] == 1, "nonzero-tail native character creation");
            var roster = await ReadUntil(0, 2);
            Check(roster.Body[0] == 2 && BinaryPrimitives.ReadUInt16LittleEndian(roster.Body.AsSpan(8)) == 2
                && store.Characters(account.Id).Count == 2, "created character is committed and published");

            if (!questActionGateOnly)
            {
                using (var createLevelUpRole = new PacketWriter())
                {
                    createLevelUpRole.Byte(11); createLevelUpRole.Ascii("WireLevelUp"); createLevelUpRole.Byte(1); createLevelUpRole.Byte(0);
                    await Send(5, Tail(createLevelUpRole.ToArray(), 1));
                }
                Check((await ReadUntil(1, 5)).Body[0] == 1, "create isolated Seria level-up wire role");
                var levelUpRoster = await ReadUntil(0, 2);
                Check(BinaryPrimitives.ReadUInt16LittleEndian(levelUpRoster.Body.AsSpan(8)) == 3
                    && store.Characters(account.Id).Count == 3, "publish the isolated third character");

                var levelUpRole = store.Characters(account.Id).Single(role => role.Slot == 2);
                var levelUpTemplate = templates[levelUpRole.Job];
                var levelUpLoaded = store.LoadCharacter(account.Id, levelUpRole.Id, levelUpTemplate, archive);
                var levelUpQuest = NativeQuestCatalog.Load(archive).Find(4634)
                    ?? throw new InvalidDataException("Level-up quest-order fixture lacks the PVF Seria quest.");
                int levelUpReward = NativeQuestRewardRules.Load(archive).Calculate(levelUpQuest, 1).Experience;
                int levelTwoExperience = NativeCharacterInitialData.LevelExperience(archive, 2);
                Check(levelUpReward > 0 && levelUpReward < levelTwoExperience,
                    "Seria reward EXP can cross the isolated role's native level-2 threshold");
                var levelUpState = levelUpLoaded.State with
                {
                    Experience = levelTwoExperience - levelUpReward,
                    Stamina = 35,
                    ActiveQuests = [new WorldQuest(0, 4634, 0)]
                };
                using (var levelUpDb = new SqliteConnection(new SqliteConnectionStringBuilder
                       { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
                {
                    levelUpDb.Open(); using var transaction = levelUpDb.BeginTransaction(); using var update = levelUpDb.CreateCommand();
                    update.Transaction = transaction;
                    update.CommandText = "UPDATE characters SET level=1 WHERE id=$id";
                    update.Parameters.AddWithValue("$id", levelUpRole.Id);
                    Check(update.ExecuteNonQuery() == 1, "persist isolated Seria level-up role level");
                    update.Parameters.Clear(); update.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
                    update.Parameters.AddWithValue("$document", JsonSerializer.Serialize(levelUpState));
                    update.Parameters.AddWithValue("$id", levelUpRole.Id);
                    Check(update.ExecuteNonQuery() == 1, "persist isolated Seria level-up state and active quest");
                    transaction.Commit();
                }
                var selectionFixtureDb = Path.Combine(directory, "native85.db");
                void SaveSelectionFixture(WorldState state)
                {
                    using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = selectionFixtureDb }.ToString());
                    db.Open(); using var fixture = db.CreateCommand();
                    fixture.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
                    fixture.Parameters.AddWithValue("$id", levelUpRole.Id);
                    fixture.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
                    Check(fixture.ExecuteNonQuery() == 1, "persist the isolated selection fixture");
                }
                foreach (var unavailableState in new[]
                {
                    levelUpState with { CreatedUtc = (long)uint.MaxValue + 1 },
                    levelUpState with { Village = byte.MaxValue }
                })
                {
                    SaveSelectionFixture(unavailableState);
                    int beforeRejectedSelection = receivedPackets.Count;
                    await Send(4, Tail([2], 15));
                    var refusedSelection = await ReadUntil(1, 4);
                    await Send(439, []);
                    Check(refusedSelection.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 })
                        && (await ReadUntil(1, 439)).Body[0] == 1
                        && !receivedPackets.Skip(beforeRejectedSelection).Any(packet => packet.Class == 0 && packet.Id is 13 or 124 or 172 or 452),
                        "a bad stored creation time or location rejects selection before publishing world-entry state");
                }
                SaveSelectionFixture(levelUpState);
                using (var optionDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = selectionFixtureDb }.ToString()))
                {
                    optionDb.Open(); using var option = optionDb.CreateCommand();
                    option.CommandText = "INSERT INTO character_options(character_id,option) VALUES($character,$option)";
                    option.Parameters.AddWithValue("$character", levelUpRole.Id);
                    option.Parameters.AddWithValue("$option", new string('x', NativeCharacterOptionPackets.Capacity));
                    Check(option.ExecuteNonQuery() == 1, "store an isolated options field with a wrong SQLite type and valid length");
                    await Send(4, Tail([2], 15));
                    var refusedSelection = await ReadUntil(1, 4);
                    Check(refusedSelection.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 }),
                        "selection handles a malformed option field as a data error");
                    option.CommandText = "SELECT typeof(option) FROM character_options WHERE character_id=$character";
                    option.Parameters.RemoveAt("$option");
                    Check(Equals(option.ExecuteScalar(), "text"), "failed selection leaves the original option row intact");
                    Check(store.SaveCharacterOption(account.Id, levelUpRole.Id, NativeCharacterOptionPackets.Defaults()),
                        "an explicit full option replacement restores the required BLOB");
                }
                int beforeFirstSelection = receivedPackets.Count;
                await SelectCharacter(2);
                var firstSelectionPackets = receivedPackets.Skip(beforeFirstSelection).ToArray();
                var loadedHotkey = firstSelectionPackets.Single(packet => packet.Class == 0 && packet.Id == 452);
                var loadedCoolTime = firstSelectionPackets.Single(packet => packet.Class == 0 && packet.Id == 172);
                Check(loadedHotkey.Body.Length is >= 5 and < 21
                    && loadedHotkey.Body.AsSpan(0, 5).SequenceEqual(new byte[] { 0, 0, 0, 0, 0 })
                    && Array.FindIndex(firstSelectionPackets, packet => packet.Class == 0 && packet.Id == 452)
                        < Array.FindIndex(firstSelectionPackets, packet => packet.Class == 1 && packet.Id == 4),
                    "native hotkey option loads before the select-character ACK with type0, empty text and bounded cipher tail");
                Check(loadedCoolTime.Body.Length is >= 1 and < 17 && loadedCoolTime.Body[0] == 0
                    && Array.FindIndex(firstSelectionPackets, packet => packet.Class == 0 && packet.Id == 172)
                        < Array.FindIndex(firstSelectionPackets, packet => packet.Class == 0 && packet.Id == 124),
                    "native character load sends the empty NOTI172 cooldown list before world-entry completion");
                int levelUpFinishStart = receivedPackets.Count;
                await Send(34, Tail([34, 0, 0x1A, 0x12, 255, 255, 1, 0], 8));
                var levelUpFinishAck = await ReadUntil(1, 34);
                if (levelUpFinishAck.Body.Length < 4 || levelUpFinishAck.Body[0] != 1 || levelUpFinishAck.Body[3] != 4)
                    throw new InvalidDataException($"Isolated level-up Seria CMD34 failed: ack={Convert.ToHexString(levelUpFinishAck.Body)} log={ReadLog()}");
                NativePacket postFinishQuestList;
                try
                {
                    postFinishQuestList = await ReadUntil(0,
                        (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST);
                }
                catch (OperationCanceledException e)
                {
                    string recentPackets = string.Join(',', receivedPackets.Skip(levelUpFinishStart)
                        .Select(packet => $"{packet.Class}/{packet.Id}:{Convert.ToHexString(packet.Body.AsSpan(0, Math.Min(8, packet.Body.Length)))}"));
                    throw new InvalidDataException($"Isolated level-up Seria CMD34 did not refresh candidates after ACK={Convert.ToHexString(levelUpFinishAck.Body)} packets={recentPackets} log={ReadLog()}", e);
                }
                var levelUpFinishPackets = receivedPackets.Skip(levelUpFinishStart).ToArray();
                var refreshedDetails = levelUpFinishPackets.Single(packet => packet.Class == 0
                    && packet.Id == 2 && packet.Body[0] == 1).Body;
                int statsLength = BinaryPrimitives.ReadInt32LittleEndian(refreshedDetails.AsSpan(9));
                Check(statsLength == 83 && refreshedDetails[13 + statsLength - 1] == 100,
                    "quest level-up publishes restored stamina with the character stats");
                int preFinishQuestListIndex = Array.FindIndex(levelUpFinishPackets, packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST);
                int levelUpFinishAckIndex = Array.FindIndex(levelUpFinishPackets, packet => packet.Class == 1 && packet.Id == 34);
                var levelUpProgressQuestList = preFinishQuestListIndex >= 0
                    ? ReadAcceptableQuestIds(levelUpFinishPackets[preFinishQuestListIndex].Body) : [];
                var postFinishQuestIds = ReadAcceptableQuestIds(postFinishQuestList.Body);
                Check(levelUpFinishAck.Body[0] == 1 && levelUpFinishAck.Body[3] == 4
                    && preFinishQuestListIndex >= 0 && preFinishQuestListIndex < levelUpFinishAckIndex
                    && !levelUpProgressQuestList.Contains(4635) && postFinishQuestIds.Contains(4635)
                    && store.LoadCharacter(account.Id, levelUpRole.Id, levelUpTemplate, archive).Character.Level == 2,
                    "level-up CMD34 sends its pre-completion NOTI21 before ACK, then sends the newly unlocked quest after ACK");
                await Send(7, []);
                Check((await ReadUntil(1, 7)).Body[0] == 1, "level-up wire fixture returns to character selection");
            }

            // No CMD8 is sent: the authenticated account must already own
            // its real roster when a reconnecting client selects slot zero.
            ushort worldUid = await SelectCharacter();
            if (townOnly)
            {
                await Send(107, [0]); await Send(439, []); await ReadUntil(1, 439);
                Check(!ReadLog().Contains("GM_MODE "), "ordinary account cannot toggle GM mode");
                SettingsFixtureSql($"INSERT INTO gm_manifest(m_id,level) VALUES({account.Id},1)");
                await Send(107, [0]); await Send(439, []); await ReadUntil(1, 439);
                Check(ReadLog().Contains($"GM_MODE account={account.Id} character={character.Id} enabled=True"),
                    "listed GM account can activate mode after selecting a character");
                await Send(7, []); await ReadUntil(1, 7); await SelectCharacter();
                await Send(107, [0]); await Send(439, []); await ReadUntil(1, 439);
                Check(ReadLog().Split($"GM_MODE account={account.Id} character={character.Id} enabled=True").Length == 3,
                    "return to selection clears GM mode for the next entry");
                await using var gmClient = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
                var gmLogin = await gmClient.LoginWithScriptVersion(account.Login, 20080418);
                byte[] gmPayload = LobbyPackets.Login(account, channel, true);
                Check(gmLogin.Body.AsSpan(0, gmPayload.Length).SequenceEqual(gmPayload)
                    && gmPayload[^3] == 1 && LobbyPackets.Login(account, channel)[^3] == 0,
                    "login sets the native GM byte only for a manifest member");
                SettingsFixtureSql($"DELETE FROM gm_manifest WHERE m_id={account.Id}");
            }
            if (questActionGateOnly)
            {
                // The native level check uses the actual character, including on channels displaying level 70.
                var equipOwner = store.LoadCharacter(account.Id, character.Id, templates[11], archive);
                var itemCatalog = NativeItemCatalog.For(archive);
                var wrist = itemCatalog.Get(22234);
                var equipFixture = LocalStore.InsertNativeItems(equipOwner.State, [(wrist.Id, 1)], itemCatalog);
                var wristSlot = equipFixture.Changed.Single().Slot;
                using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
                {
                    db.Open();
                    using var seedItem = db.CreateCommand();
                    seedItem.CommandText = "UPDATE character_world_state SET document=$doc WHERE character_id=$id";
                    seedItem.Parameters.AddWithValue("$id", character.Id);
                    seedItem.Parameters.AddWithValue("$doc", JsonSerializer.Serialize(equipFixture.State));
                    Check(seedItem.ExecuteNonQuery() == 1, "seed level-restricted wrist for selected character");
                }
                using (var move = new PacketWriter())
                {
                    move.Byte(0); move.U16(checked((ushort)wristSlot)); move.U32((uint)wrist.Id); move.I32(1);
                    move.Byte(3); move.U16(checked((ushort)wrist.EquipmentSlot)); move.U32(0); move.I32(0); move.Byte(0); move.Byte(0);
                    await Send(19, move.ToArray());
                }
                var equipReply = await ReadUntil(1, 19);
                byte levelError = channel.Environment == 14 ? (byte)7 : (byte)14;
                Check(equipReply.Body.AsSpan(0, 4).SequenceEqual(new byte[] {0, levelError, 0, 3})
                    && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items.SequenceEqual(equipFixture.State.Items),
                    $"CMD19 refuses the underlevel wrist without moving it on channel environment {channel.Environment}");
                async Task<NativePacket> SendQuestAction(ushort command)
                {
                    using var request = new PacketWriter();
                    request.U16(command); request.U16(4634);
                    if (command == 33) request.Byte(0);
                    if (command == 34) { request.U16(ushort.MaxValue); request.U16(1); }
                    await Send(command, Tail(request.ToArray(), 8));
                    return await ReadUntil(1, command);
                }

                if (channel.IsPvpSkillTreeChannel)
                {
                    foreach (ushort command in new ushort[] { 31, 32, 33, 34 })
                    {
                        await Send(command, []);
                        var rejected = await ReadUntil(1, command);
                        Check(rejected.Body.Length >= 2 && rejected.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 1 }),
                            $"native PvP skill-tree channel rejects CMD{command} with error1 before quest state changes (body={Convert.ToHexString(rejected.Body)} log={ReadLog()})");
                    }
                }
                else
                {
                    Check(channel.Environment == 13 && channel.IsPvp,
                        "the non-skill-tree PvP comparison fixture retains its broader PvP classification");
                    var acceptedQuest = await SendQuestAction(31);
                    Check(acceptedQuest.Body[0] == 1
                        && BinaryPrimitives.ReadUInt16LittleEndian(acceptedQuest.Body.AsSpan(1)) == 4634,
                        "ordinary PvP channels retain native CMD31 quest access");
                    var triggeredQuest = await SendQuestAction(33);
                    Check(triggeredQuest.Body[0] == 1
                        && BinaryPrimitives.ReadUInt16LittleEndian(triggeredQuest.Body.AsSpan(1)) == 4634,
                        "ordinary PvP channels retain native CMD33 quest access");
                    var finishedQuest = await SendQuestAction(34);
                    Check(finishedQuest.Body[0] == 1
                        && BinaryPrimitives.ReadUInt16LittleEndian(finishedQuest.Body.AsSpan(1)) == 4634,
                        "ordinary PvP channels retain native CMD34 quest access");
                }
                await Send(439, []);
                Check((await ReadUntil(1, 439)).Body[0] == 1,
                    "quest-channel gate preserves the encrypted session after all four action results");
                await Send(3, []);
                Check((await ReadUntil(1, 3)).Body[0] == 1, "native exit after quest-channel gate test");
                await serving;
                return;
            }
            uint[] questNotifyIds = [4634, 4635, 1016, 4634, 4635, 0, 0, 0, 0, 0];
            byte[] questNotifyRequest;
            using (var questNotify = new PacketWriter())
            {
                questNotify.Byte(5);
                foreach (uint questId in questNotifyIds.Take(5)) questNotify.U32(questId);
                questNotifyRequest = Tail(questNotify.ToArray(), 11);
            }
            uint[] savedQuestNotify = store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.QuestNotify;
            Check(!savedQuestNotify.SequenceEqual(questNotifyIds), "the quest reminder request changes the saved slots");
            SettingsFixtureSql(FormattableString.Invariant($"""
                CREATE TRIGGER isolated_quest_notify_save_failure BEFORE UPDATE ON character_world_state
                WHEN OLD.character_id = {character.Id}
                BEGIN SELECT RAISE(ABORT,'isolated quest reminder save failure'); END
                """));
            try
            {
                int beforeFailedNotify = receivedPackets.Count;
                await Send(504, questNotifyRequest);
                await Send(439, []);
                Check((await ReadUntil(1, 439)).Body[0] == 1
                    && !receivedPackets.Skip(beforeFailedNotify).Any(packet => packet.Class == 1 && packet.Id == 504)
                    && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.QuestNotify.SequenceEqual(savedQuestNotify),
                    "a failed CMD504 write preserves the saved slots and keeps the same connection open without a reply");
            }
            finally { SettingsFixtureSql("DROP TRIGGER isolated_quest_notify_save_failure"); }

            int beforeQuestNotify = receivedPackets.Count;
            await Send(504, questNotifyRequest);
            await Send(439, []);
            Check((await ReadUntil(1, 439)).Body[0] == 1
                && !receivedPackets.Skip(beforeQuestNotify).Any(packet => packet.Class == 1 && packet.Id == 504)
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.QuestNotify.SequenceEqual(questNotifyIds),
                "the same CMD504 request silently saves the quest reminder slots after storage recovers");
            using (var invalidQuestNotify = new PacketWriter())
            {
                invalidQuestNotify.Byte(1); invalidQuestNotify.U32(ushort.MaxValue);
                await Send(504, Tail(invalidQuestNotify.ToArray(), 11));
            }
            await Send(439, []); await ReadUntil(1, 439);
            Check(store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.QuestNotify.SequenceEqual(questNotifyIds),
                "invalid CMD504 quest IDs do not replace the saved notification list");
            using (var excessiveQuestNotify = new PacketWriter())
            {
                excessiveQuestNotify.Byte(6);
                for (int index = 0; index < 6; index++) excessiveQuestNotify.U32(4634);
                await Send(504, Tail(excessiveQuestNotify.ToArray(), 7));
            }
            int afterExcessiveQuestNotify = receivedPackets.Count;
            await Send(439, []);
            Check((await ReadUntil(1, 439)).Body[0] == 1
                && !receivedPackets.Skip(afterExcessiveQuestNotify).Any(packet => packet.Class == 1 && packet.Id == 504)
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.QuestNotify.SequenceEqual(questNotifyIds),
                "native CMD504 rejects a six-ID request without overwriting state or closing the session");
            var initialEmoticons = receivedPackets.LastOrDefault(packet => packet.Class == 0 && packet.Id == 411)
                ?? await ReadUntil(0, 411);
            ushort initialEmoticonCount = BinaryPrimitives.ReadUInt16LittleEndian(initialEmoticons.Body);
            ushort initialSlot18 = BinaryPrimitives.ReadUInt16LittleEndian(initialEmoticons.Body.AsSpan(146));
            ushort initialIcon18 = BinaryPrimitives.ReadUInt16LittleEndian(initialEmoticons.Body.AsSpan(148));
            int initialTextLength18 = BinaryPrimitives.ReadInt32LittleEndian(initialEmoticons.Body.AsSpan(150));
            Check(initialEmoticons.Body.Length == 208
                && initialEmoticonCount == 24 && initialSlot18 == 18 && initialIcon18 == 42 && initialTextLength18 == 0,
                $"world entry publishes NOTI411 after NOTI124 (length={initialEmoticons.Body.Length} count={initialEmoticonCount} slot18={initialSlot18} icon18={initialIcon18} textLength18={initialTextLength18})");
            try
            {
                await Send(439, []); await ReadUntil(1, 439);
            }
            catch (OperationCanceledException e)
            {
                throw new InvalidDataException("CMD439 did not receive an ACK after NOTI411; session log=" + ReadLog(), e);
            }
            byte[] emoticonText = "hello"u8.ToArray();
            byte[] otherEmoticonText = "else"u8.ToArray();
            string settingsDatabase = Path.Combine(directory, "native85.db");
            NativeChatEmoticonCatalog emoticonCatalog = NativeChatEmoticonCatalog.Load(archive);
            var otherSettingsWriter = new LocalStore(settingsDatabase);
            otherSettingsWriter.UpdateChatEmoticons(account.Id, emoticonCatalog, [new(19, otherEmoticonText)]);
            int beforeEmoticonSave = receivedPackets.Count;
            using (var emoticonSave = new PacketWriter())
            {
                emoticonSave.U16(1); emoticonSave.U16(18); emoticonSave.I32(emoticonText.Length); emoticonSave.Bytes(emoticonText);
                // The 13 defined bytes are padded to the next cipher block;
                // adding 11 first would round to 32 and leave 19 tail bytes.
                await Send(470, Tail(emoticonSave.ToArray(), 3));
            }
            bool emoticonNoticeBeforeAck = false;
            NativePacket emoticonAck;
            try
            {
                emoticonAck = await ReadUntil(1, 470, packet =>
                {
                    if (packet.Class == 0 && packet.Id == 411) emoticonNoticeBeforeAck = true;
                });
            }
            catch (OperationCanceledException e)
            {
                string packets = string.Join(',', receivedPackets.Skip(beforeEmoticonSave).Select(packet => $"{packet.Class}/{packet.Id}"));
                string serverFailure = serving.IsFaulted ? serving.Exception!.Flatten().ToString() : $"serveStatus={serving.Status}";
                throw new InvalidDataException($"CMD470 did not receive an ACK before timeout; sent={lastSentFrame}; expected={lastExpectedPacket}; packets={packets}; {serverFailure}; session log={ReadLog()}", e);
            }
            var changedEmoticons = await ReadUntil(0, 411);
            var persistedEmoticons = store.LoadChatEmoticons(account.Id);
            var persistedRows = NativeChatEmoticonPackets.ReadConfiguration(persistedEmoticons);
            byte[] expectedEmoticonNotice = NativeChatEmoticonPackets.Notification(persistedEmoticons);
            Check(emoticonAck.Body[0] == 1 && !emoticonNoticeBeforeAck
                && changedEmoticons.Body.Length == 208
                && BinaryPrimitives.ReadUInt16LittleEndian(changedEmoticons.Body.AsSpan(148)) == 42
                && BinaryPrimitives.ReadInt32LittleEndian(changedEmoticons.Body.AsSpan(150)) == emoticonText.Length
                && changedEmoticons.Body.AsSpan(154, emoticonText.Length).SequenceEqual(emoticonText)
                && persistedEmoticons.Length == 528
                && persistedRows[19].Text.AsSpan(0, otherEmoticonText.Length).SequenceEqual(otherEmoticonText)
                && changedEmoticons.Body.AsSpan(0, expectedEmoticonNotice.Length).SequenceEqual(expectedEmoticonNotice)
                && otherSettingsWriter.UpdateChatEmoticons(account.Id, emoticonCatalog).SequenceEqual(persistedEmoticons),
                "encrypted CMD470 commits both settings writers' edits, ACKs before NOTI411 and refreshes the durable configuration");
            using (var invalidEmoticonSave = new PacketWriter())
            {
                invalidEmoticonSave.U16(25);
                await Send(470, Tail(invalidEmoticonSave.ToArray(), 14));
            }
            await Send(439, []); await ReadUntil(1, 439);
            Check(store.LoadChatEmoticons(account.Id).SequenceEqual(persistedEmoticons),
                "malformed CMD470 is rejected without changing saved config or closing the verified connection");
            short[] oldGameOptions = store.LoadGameEtcOptions(account.Id);
            short[] changedGameOptions = oldGameOptions.ToArray(); changedGameOptions[1] = 0;
            async Task SendGameOptions()
            {
                using var gameOptions = new PacketWriter();
                gameOptions.I32(NativeGameOptionPackets.PayloadBytes);
                foreach (short value in changedGameOptions) gameOptions.U16(unchecked((ushort)value));
                await Send(197, gameOptions.ToArray());
                await Send(439, []); await ReadUntil(1, 439);
            }
            void SettingsFixtureSql(string sql)
            {
                using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "native85.db") }.ToString());
                db.Open(); using var command = db.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
            }
            int beforeFailedGameOptionChange = receivedPackets.Count;
            SettingsFixtureSql("CREATE TRIGGER isolated_game_option_save_failure BEFORE INSERT ON account_game_etc_options BEGIN SELECT RAISE(ABORT,'isolated account option save failure'); END");
            try
            {
                await SendGameOptions();
                Check(store.LoadGameEtcOptions(account.Id).SequenceEqual(oldGameOptions)
                    && !receivedPackets.Skip(beforeFailedGameOptionChange).Any(packet => packet.Class == 0 && packet.Id is 446 or 356),
                    "failed account settings save leaves persistent/live visibility unchanged and publishes no success notification");
            }
            finally { SettingsFixtureSql("DROP TRIGGER isolated_game_option_save_failure"); }
            int beforeGameOptionChange = receivedPackets.Count;
            await SendGameOptions(); // Identical retry must not be suppressed by an uncommitted in-memory value.
            var gameOptionPackets = receivedPackets.Skip(beforeGameOptionChange).ToArray();
            var growVisibility = gameOptionPackets.FirstOrDefault(packet => packet.Class == 0 && packet.Id == 446);
            if (growVisibility == null)
                throw new InvalidDataException($"Native encrypted loopback selftest failed: CMD197 local refresh; packets={string.Join(',', gameOptionPackets.Select(packet => $"{packet.Class}/{packet.Id}"))}; log={ReadLog()}");
            Check(growVisibility.Body.Length is >= 1 and < 17 && growVisibility.Body[0] == 0,
                "CMD197 sends the native local grow-avatar refresh when the option is hidden");
            var reopenedGameOptions = new LocalStore(Path.Combine(directory, "native85.db"))
                .LoadGameEtcOptions(account.Id);
            Check(reopenedGameOptions.SequenceEqual(changedGameOptions),
                "encrypted CMD197 persists all ETC options through database reopen");
            if (!ReadLog().Contains("GAME_OPTION_SAVE committed account=1 changed=true growAvatarChanged=True visibleValues=1"))
                throw new InvalidDataException("Native encrypted loopback selftest failed: CMD197 visibility state; log=" + ReadLog());
            byte[] quickChat0 = Enumerable.Range(0, NativeGameOptionPackets.QuickChatBytes).Select(value => (byte)value).ToArray();
            byte[] quickChat1 = Enumerable.Range(0, NativeGameOptionPackets.QuickChatBytes).Select(value => (byte)(255 - value)).ToArray();
            async Task SendQuickChat(byte type, byte[] optionBytes)
            {
                using var quickChat = new PacketWriter(); quickChat.Byte(type); quickChat.I32(optionBytes.Length); quickChat.Bytes(optionBytes);
                await Send(365, Tail(quickChat.ToArray(), 5));
                await Send(439, []); await ReadUntil(1, 439);
            }
            await SendQuickChat(0, quickChat0);
            Check(store.LoadQuickChatOptions(account.Id).All(value => value == 0),
                "native quick-chat first half remains staged until the type1 flush packet");
            await SendQuickChat(1, quickChat1);
            byte[] expectedQuickChat = quickChat0.Concat(quickChat1).ToArray();
            Check(store.LoadQuickChatOptions(account.Id).SequenceEqual(expectedQuickChat)
                && new LocalStore(Path.Combine(directory, "native85.db")).LoadQuickChatOptions(account.Id).SequenceEqual(expectedQuickChat),
                "encrypted CMD365 type1 flush persists both native quick-chat records across store reopen");
            byte[] originalQuickChat = store.LoadQuickChatOptions(account.Id);
            var dirtiedQuickChat = NativeGameOptionPackets.ApplyQuickChat(originalQuickChat,
                new(0, Enumerable.Repeat((byte)0x5a, NativeGameOptionPackets.QuickChatBytes).ToArray()), false);
            var revertedQuickChat = NativeGameOptionPackets.ApplyQuickChat(dirtiedQuickChat.Options,
                new(0, originalQuickChat.AsSpan(0, NativeGameOptionPackets.QuickChatBytes).ToArray()), dirtiedQuickChat.Changed);
            var noOpFlush = NativeGameOptionPackets.ApplyQuickChat(revertedQuickChat.Options,
                new(1, originalQuickChat.AsSpan(NativeGameOptionPackets.QuickChatBytes).ToArray()), revertedQuickChat.Changed);
            Check(dirtiedQuickChat.Changed && revertedQuickChat.Changed && noOpFlush.Flush
                && !noOpFlush.Changed && new LocalStore(Path.Combine(directory, "native85.db"))
                    .SaveQuickChatOptions(account.Id, noOpFlush.Options) == false,
                "a native final-fragment flush clears staged dirty state even when the committed pair matches the database");
            // Two logged-in connections can edit independent halves of one
            // account document. The final writer must preserve the half that
            // only the other connection changed after both loaded the pair.
            await using (var concurrentSettings = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
            {
                await concurrentSettings.Login(account.Login);
                await concurrentSettings.Send(439, []); await concurrentSettings.ReadUntil(1, 439);
                using (var remoteOptions = new PacketWriter())
                {
                    remoteOptions.I32(NativeGameOptionPackets.PayloadBytes);
                    foreach (short value in oldGameOptions) remoteOptions.U16(unchecked((ushort)value));
                    await concurrentSettings.Send(197, remoteOptions.ToArray());
                }
                await concurrentSettings.Send(439, []); await concurrentSettings.ReadUntil(1, 439);
                Check(store.LoadGameEtcOptions(account.Id).SequenceEqual(oldGameOptions),
                    "a second connection persists its game options while the selected connection retains its view");
                int beforeGameOptionResave = receivedPackets.Count;
                await SendGameOptions();
                Check(store.LoadGameEtcOptions(account.Id).SequenceEqual(changedGameOptions)
                    && !receivedPackets.Skip(beforeGameOptionResave).Any(packet => packet.Class == 0 && packet.Id is 446 or 356),
                    "a save matching the selected connection's view replaces the other connection's saved options without a redundant visibility refresh");
                byte[] remoteFirst = Enumerable.Repeat((byte)0x3C, NativeGameOptionPackets.QuickChatBytes).ToArray();
                byte[] localSecond = Enumerable.Repeat((byte)0xC3, NativeGameOptionPackets.QuickChatBytes).ToArray();
                foreach (var part in new[] { (Type: (byte)0, Text: remoteFirst), (Type: (byte)1, Text: quickChat1) })
                {
                    using var fragment = new PacketWriter(); fragment.Byte(part.Type); fragment.I32(part.Text.Length); fragment.Bytes(part.Text);
                    await concurrentSettings.Send(365, fragment.ToArray());
                }
                await concurrentSettings.Send(439, []); await concurrentSettings.ReadUntil(1, 439);
                Check(store.LoadQuickChatOptions(account.Id).SequenceEqual(remoteFirst.Concat(quickChat1)),
                    "the other connection commits its first segment before the stale connection edits its second");
                SettingsFixtureSql("CREATE TRIGGER isolated_quick_chat_save_failure BEFORE INSERT ON account_quick_chat_options BEGIN SELECT RAISE(ABORT,'isolated quick-chat save failure'); END");
                try
                {
                    await SendQuickChat(1, localSecond);
                    Check(store.LoadQuickChatOptions(account.Id).SequenceEqual(remoteFirst.Concat(quickChat1)),
                        "a failed quick-chat merge leaves both durable segments unchanged");
                }
                finally { SettingsFixtureSql("DROP TRIGGER isolated_quick_chat_save_failure"); }
                SettingsFixtureSql("CREATE TRIGGER isolated_quick_chat_skip_save BEFORE INSERT ON account_quick_chat_options BEGIN SELECT RAISE(IGNORE); END");
                try
                {
                    await SendQuickChat(1, localSecond);
                    Check(store.LoadQuickChatOptions(account.Id).SequenceEqual(remoteFirst.Concat(quickChat1)),
                        "a skipped quick-chat write leaves both durable segments unchanged");
                }
                finally { SettingsFixtureSql("DROP TRIGGER isolated_quick_chat_skip_save"); }
                await SendQuickChat(1, localSecond);
                Check(new LocalStore(Path.Combine(directory, "native85.db")).LoadQuickChatOptions(account.Id)
                        .SequenceEqual(remoteFirst.Concat(localSecond)),
                    "same-value flush retry keeps its pending mask and preserves the other connection's independent segment");
                await SendQuickChat(1, localSecond);
                Check(store.LoadQuickChatOptions(account.Id).SequenceEqual(remoteFirst.Concat(localSecond)),
                    "a later no-op fragment cannot undo the merged document");
            }
            await VerifyMalformedGameOptions(directory, channel, host, timeout.Token);
            await VerifyEmoticonRefreshRetry(archive, directory, templates[11], channel, host, timeout.Token);
            const string originalHotkeyText = "I01\t42\n";
            byte[] hotkeyText = System.Text.Encoding.ASCII.GetBytes(originalHotkeyText);
            using (var option = new PacketWriter())
            {
                option.I32(hotkeyText.Length); option.Bytes(hotkeyText);
                await Send(198, Tail(option.ToArray(), 7));
            }
            await Send(439, []); await ReadUntil(1, 439);
            Check(store.LoadHotkeyOption(account.Id, 0).SequenceEqual(hotkeyText)
                && new LocalStore(Path.Combine(directory, "native85.db")).LoadHotkeyOption(account.Id, 0).SequenceEqual(hotkeyText),
                "encrypted CMD198 persists the native key/value text by account and type across store reopen");
            await Send(4, Tail([0], 15));
            Check((await ReadUntil(1, 4)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 19 }),
                "a selected character cannot be replaced by another selection request");
            await Send(7, []);
            Check((await ReadUntil(1, 7)).Body[0] == 1, "return to selection succeeds");
            await Send(7, []);
            Check((await ReadUntil(1, 7)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 19 }),
                "return releases the selected-character authority");
            byte[] secondHotkeyText = "I01\t43\n"u8.ToArray();
            await using (var otherHotkeyClient = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
            {
                await otherHotkeyClient.Login(account.Login);
                SettingsFixtureSql($"UPDATE account_hotkey_options SET option=CAST(option AS TEXT) WHERE account_id={account.Id} AND key_type=0");
                using var optionDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "native85.db") }.ToString());
                optionDb.Open();
                using var storedHotkey = optionDb.CreateCommand();
                storedHotkey.CommandText = "SELECT option FROM account_hotkey_options WHERE account_id=$account AND key_type=0";
                storedHotkey.Parameters.AddWithValue("$account", account.Id);
                int beforeMalformedHotkeySelect = otherHotkeyClient.Seen.Count;
                await otherHotkeyClient.Select();
                Check(Equals(storedHotkey.ExecuteScalar(), originalHotkeyText)
                    && !otherHotkeyClient.Seen.Skip(beforeMalformedHotkeySelect).Any(packet => packet.Class == 0 && packet.Id == 452),
                    "selection succeeds without sending malformed saved hotkeys and retains the original SQLite TEXT");
                using var option = new PacketWriter();
                option.I32(secondHotkeyText.Length); option.Bytes(secondHotkeyText);
                byte[] replacement = option.ToArray();
                async Task SaveHotkeys()
                {
                    await otherHotkeyClient.Send(198, replacement);
                    await otherHotkeyClient.Send(439, []);
                    Check((await otherHotkeyClient.ReadUntil(1, 439)).Body[0] == 1, "the hotkey connection remains available");
                }
                SettingsFixtureSql("CREATE TRIGGER isolated_hotkey_skip_save BEFORE INSERT ON account_hotkey_options BEGIN SELECT RAISE(IGNORE); END");
                try
                {
                    int beforeSaveLog = ReadLog().Length;
                    await SaveHotkeys();
                    string saveLog = ReadLog()[beforeSaveLog..];
                    Check(Equals(storedHotkey.ExecuteScalar(), originalHotkeyText)
                        && saveLog.Contains("HOTKEY_SAVE unavailable", StringComparison.Ordinal)
                        && !saveLog.Contains("HOTKEY_SAVE committed", StringComparison.Ordinal),
                        "a zero-row hotkey write keeps the original value and reports a save failure");
                }
                finally { SettingsFixtureSql("DROP TRIGGER isolated_hotkey_skip_save"); }
                await SaveHotkeys();
                Check(store.LoadHotkeyOption(account.Id, 0).SequenceEqual(secondHotkeyText),
                    "retrying the validated full replacement repairs the stored type and persists the new bytes");
                await otherHotkeyClient.Send(7, []);
                Check((await otherHotkeyClient.ReadUntil(1, 7)).Body[0] == 1,
                    "the other hotkey connection releases its selection before the first selects again");
            }
            int beforeHotkeyReselect = receivedPackets.Count;
            Check(await SelectCharacter() == worldUid, "world UID remains owned by this connection");
            byte[] expectedHotkeyNotice = NativeHotkeyOptionPackets.Notification(0, secondHotkeyText);
            var reselectionPackets = receivedPackets.Skip(beforeHotkeyReselect)
                .TakeWhile(packet => packet.Class != 1 || packet.Id != 4).ToArray();
            var refreshedHotkey = reselectionPackets.SingleOrDefault(packet => packet.Class == 0 && packet.Id == 452);
            Check(refreshedHotkey != null && refreshedHotkey.Body.AsSpan().StartsWith(expectedHotkeyNotice),
                "reselecting the same character type publishes the other connection's saved hotkeys before selection ACK");
            var questNotifyOnReselect = receivedPackets.Last(packet => packet.Class == 1 && packet.Id == 4);
            byte[] expectedQuestNotifyPrefix = new byte[20];
            for (int index = 0; index < 5; index++)
                BinaryPrimitives.WriteUInt32LittleEndian(expectedQuestNotifyPrefix.AsSpan(index * 4), questNotifyIds[index]);
            Check(questNotifyOnReselect.Body.AsSpan(142, 20).SequenceEqual(expectedQuestNotifyPrefix),
                "CMD4 restores the first five persisted native quest-notify IDs after reselect");
            int weaponId = templates[11].StartingItems.Single(item => item.Location == "equipment" && item.Slot == 11).ItemId;
            await MoveItem(3, 11, 0, 9, weaponId);
            Check(store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items
                .Any(item => item.Location == "main" && item.Slot == 9 && item.ItemId == weaponId), "wire unequip is committed");
            await MoveItem(0, 9, 3, 11, weaponId);
            Check(store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items
                .Any(item => item.Location == "equipment" && item.Slot == 11 && item.ItemId == weaponId), "wire re-equip is committed");
            byte quickSkill = store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Skills.Single(skill => skill.Slot == 0).Id;
            int beforeSkillMove = receivedPackets.Count;
            await Send(28, Tail([0, 0, 198], 13));
            var movedSkillAck = await ReadUntil(1, 28);
            Check(movedSkillAck.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 1, 255, 0, 198 })
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Skills.Single(skill => skill.Id == quickSkill).Slot == 198,
                "encrypted CMD28 acknowledges and persists the new quickbar slot");
            await Send(28, Tail([0, 198, 0], 13));
            var restoredSkillAck = await ReadUntil(1, 28);
            await Send(439, []); await ReadUntil(1, 439);
            Check(restoredSkillAck.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 1, 255, 198, 0 })
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Skills.Single(skill => skill.Id == quickSkill).Slot == 0
                && !receivedPackets.Skip(beforeSkillMove).Any(packet => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO),
                "moving back restores the original slot without a full skill refresh");
            if (townOnly)
            {
            var acceptableOnEntry = ReadAcceptableQuestIds(receivedPackets.Last(packet =>
                packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST).Body);
            Check(acceptableOnEntry.Contains(4634),
                "encrypted world entry publishes the PVF-owned first Seria NPC quest");
            int questPacketsStart = receivedPackets.Count;
            using (var acceptQuest = new PacketWriter())
            {
                acceptQuest.U16(31); acceptQuest.U16(4634);
                await Send(31, Tail(acceptQuest.ToArray(), 12));
            }
            var acceptQuestAck = await ReadUntil(1, 31);
            Check(acceptQuestAck.Body[0] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(acceptQuestAck.Body.AsSpan(1)) == 4634,
                "encrypted NPC quest acceptance commits the real PVF quest");
            Check(store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.ActiveQuests
                    .Single().QuestId == 4634
                && !receivedPackets.SkipWhile(packet => packet.Class != 1 || packet.Id != 31).Skip(1)
                    .Any(packet => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST),
                "CMD31 commits its active slot without an unsolicited acceptable-list refresh");
            Check(!receivedPackets.SkipWhile(packet => packet.Class != 1 || packet.Id != 31).Skip(1)
                .Any(packet => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST),
                "CMD31 dependencies stay in the native ACK instead of a replacement inventory snapshot");
            using (var meetNpc = new PacketWriter())
            {
                meetNpc.U16(33); meetNpc.U16(4634); meetNpc.Byte(0);
                await Send(33, Tail(meetNpc.ToArray(), 11));
            }
            Check((await ReadUntil(1, 33)).Body[0] == 1, "encrypted CMD33 completes the native meet-NPC trigger");
            Check(!receivedPackets.Skip(questPacketsStart).Any(packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST),
                "native CMD31/CMD33 do not emit an acceptable-list refresh");
            int nonpositiveMultiplierStart = receivedPackets.Count;
            using (var ignoredFinishQuest = new PacketWriter())
            {
                ignoredFinishQuest.U16(34); ignoredFinishQuest.U16(4634);
                ignoredFinishQuest.U16(ushort.MaxValue); ignoredFinishQuest.U16(0);
                await Send(34, Tail(ignoredFinishQuest.ToArray(), 8));
            }
            await Send(439, []);
            Check((await ReadUntil(1, 439)).Body[0] == 1
                && !receivedPackets.Skip(nonpositiveMultiplierStart).Any(packet => packet.Class == 1 && packet.Id == 34)
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive)
                    .State.ActiveQuests.Single().Trigger == 0,
                "native CMD34 with a nonpositive multiplier is silent, leaves the active trigger unchanged and keeps the session alive");
            using (var finishQuest = new PacketWriter())
            {
                finishQuest.U16(34); finishQuest.U16(4634); finishQuest.U16(ushort.MaxValue); finishQuest.U16(1);
                await Send(34, Tail(finishQuest.ToArray(), 8));
            }
            int finishPacketsStart = receivedPackets.Count;
            var finishQuestAck = await ReadUntil(1, 34);
            Check(finishQuestAck.Body[0] == 1 && finishQuestAck.Body[3] == 4,
                "encrypted NPC quest submission returns the native meet-NPC reward payload");
            var afterFinish = ReadAcceptableQuestIds((await ReadUntil(0,
                (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST)).Body);
            var finishPackets = receivedPackets.Skip(finishPacketsStart).ToArray();
            int finishAckIndex = Array.FindIndex(finishPackets, packet => packet.Class == 1 && packet.Id == 34);
            int acceptableIndex = Array.FindIndex(finishPackets, packet => packet.Class == 0
                && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST);
            int expIndex = Array.FindIndex(finishPackets, packet => packet.Class == 0
                && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_EXP);
            Check(afterFinish.Contains(4635)
                && finishAckIndex >= 0 && acceptableIndex > finishAckIndex && expIndex >= 0 && expIndex < finishAckIndex
                && !finishPackets.Any(packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_CHARAC_QP_POINT)
                && !finishPackets.Any(packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST)
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.ClearedQuests[4634] == 1,
                "CMD34 sends EXP before reward ACK, then refreshes quests without a duplicate inventory snapshot");

            var shopGood = FirstOrdinaryShopGood(archive);
            using (var buy = new PacketWriter())
            {
                buy.U32(checked((uint)shopGood.ItemId)); buy.U32(1); buy.U32(checked((uint)shopGood.ShopId));
                await Send(21, Tail(buy.ToArray(), 4));
            }
            var buyAck = await ReadUntil(1, 21);
            ushort boughtSlot = BinaryPrimitives.ReadUInt16LittleEndian(buyAck.Body.AsSpan(17));
            Check(buyAck.Body[0] == 1 && BinaryPrimitives.ReadInt32LittleEndian(buyAck.Body.AsSpan(19)) == shopGood.ItemId,
                "encrypted CMD21 buys a PVF-listed stackable from its NPC shop");
            await ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST);
            var boughtItem = store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items
                .Single(item => item.Location == "main" && item.Slot == boughtSlot && item.ItemId == shopGood.ItemId);
            using (var sell = new PacketWriter())
            {
                sell.Byte(0); sell.U16(boughtSlot); sell.U16(1); sell.U32((uint)(boughtSlot + 1));
                await Send(22, Tail(sell.ToArray(), 7));
            }
            var sellAck = await ReadUntil(1, 22);
            Check(sellAck.Body[0] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(sellAck.Body.AsSpan(6)) == boughtSlot,
                "encrypted CMD22 sells the selected stack from the native inventory space");
            await ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST);
            await ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO);
            Check(!store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items
                .Any(item => item.Location == "main" && item.Slot == boughtSlot && item.ItemId == shopGood.ItemId),
                "CMD22 sale persists the inventory removal and gold balance");

            var beforeEquipmentBuy = store.LoadCharacter(account.Id, character.Id, templates[11], archive).State;
            var equipmentGood = FirstOrdinaryShopGood(archive, stackable: false, maximumPrice: beforeEquipmentBuy.Money);
            var equipment = NativeItemCatalog.For(archive).Get(equipmentGood.ItemId);
            async Task<NativePacket> BuyEquipment(uint seed)
            {
                using var request = new PacketWriter();
                request.U32(checked((uint)equipment.Id)); request.U32(seed); request.U32(checked((uint)equipmentGood.ShopId));
                await Send(21, Tail(request.ToArray(), 4));
                return await ReadUntil(1, 21);
            }
            var nextDaySeed = await BuyEquipment(advertisedEquipmentSeed + 1);
            var refusedEquipment = store.LoadCharacter(account.Id, character.Id, templates[11], archive).State;
            Check(nextDaySeed.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 1 })
                && refusedEquipment.Money == beforeEquipmentBuy.Money && refusedEquipment.Items.SequenceEqual(beforeEquipmentBuy.Items),
                "NPC equipment purchase after midnight rejects the new date seed on the existing connection");
            var equipmentAck = await BuyEquipment(advertisedEquipmentSeed);
            Check(equipmentAck.Body[0] == 1, "NPC equipment purchase accepts the connection's original advertised date seed");
            await ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST);
            ushort equipmentSlot = BinaryPrimitives.ReadUInt16LittleEndian(equipmentAck.Body.AsSpan(17));
            var equipmentAfter = store.LoadCharacter(account.Id, character.Id, templates[11], archive).State;
            Check(equipmentAfter.Money == beforeEquipmentBuy.Money - equipment.Price
                && equipmentAfter.Items.Any(item => item.Location == "main" && item.Slot == equipmentSlot
                    && item.ItemId == equipment.Id && item.AdditionalInfo == advertisedEquipmentSeed),
                "NPC equipment purchase persists the original date seed and the configured charge");

            Check(store.UseEquipment(account.Id, character.Id, templates[11], archive, 11).Error == 0,
                "town repair fixture consumes one real equipped durability point");
            using (var repair = new PacketWriter())
            {
                repair.Byte(3); repair.U16(11); repair.U16(ushort.MaxValue);
                await Send(23, Tail(repair.ToArray(), 11));
            }
            var repairAck = await ReadUntil(1, 23);
            Check(repairAck.Body[0] == 1 && repairAck.Body[5] == 3
                && BinaryPrimitives.ReadUInt16LittleEndian(repairAck.Body.AsSpan(6)) == 11
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items
                    .Single(item => item.Location == "equipment" && item.Slot == 11).Durability == NativeItemCatalog.For(archive).Get(weaponId).Durability,
                "encrypted CMD23 repairs equipped durability and returns the native space/slot result");

            using (var cera = new PacketWriter())
            {
                cera.U16(0); cera.Byte(0); cera.Byte(1);
                cera.Byte(0); cera.Byte(0); cera.U32(12345); cera.Byte(0); cera.Byte(0);
                await Send(64, Tail(cera.ToArray(), 4));
            }
            NativePacket ceraAck;
            try { ceraAck = await ReadUntil(1, 64); }
            catch (OperationCanceledException e)
            {
                throw new InvalidDataException($"CMD64 did not receive its local billing refusal; sent={lastSentFrame}; expected={lastExpectedPacket}; log={ReadLog()}", e);
            }
            Check(ceraAck.Body.Length >= 25 && ceraAck.Body[0] == 0 && ceraAck.Body[2] == 0x15
                && BinaryPrimitives.ReadInt32LittleEndian(ceraAck.Body.AsSpan(9)) == 12345
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Money
                    == BinaryPrimitives.ReadInt32LittleEndian(repairAck.Body.AsSpan(1)),
                $"encrypted CERA purchase returns a billing-unavailable failure without charging: len={ceraAck.Body.Length} body={Convert.ToHexString(ceraAck.Body)} money={store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Money}/{BinaryPrimitives.ReadInt32LittleEndian(repairAck.Body.AsSpan(1))}");

            var offer = NativeCeraCatalog.For(archive).Goods[10012];
            var beforeCheckout = store.LoadCharacter(account.Id, character.Id, templates[11], archive).State;
            var walletBeforeCheckout = store.GetCeraWallet(account.Id);
            Check(offer.Gold > 0 && beforeCheckout.Money >= offer.Gold,
                "isolated checkout failure fixture has enough gold for the configured product");
            using var failingCheckout = new PacketWriter();
            failingCheckout.U16(0); failingCheckout.Byte(0); failingCheckout.Byte(1);
            failingCheckout.Byte(0); failingCheckout.Byte(0); failingCheckout.U32(offer.GoodsNo);
            failingCheckout.Byte(0); failingCheckout.Byte(0);
            SettingsFixtureSql("CREATE TRIGGER isolated_checkout_receipt_failure BEFORE INSERT ON native_cera_receipts BEGIN SELECT RAISE(ABORT,'isolated checkout failure'); END");
            try
            {
                await Send(64, failingCheckout.ToArray());
                var unavailable = await ReadUntil(1, 64);
                Check(unavailable.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 0, 19, 0 })
                    && JsonSerializer.Serialize(store.LoadCharacter(account.Id, character.Id, templates[11], archive).State)
                        == JsonSerializer.Serialize(beforeCheckout)
                    && store.GetCeraWallet(account.Id) == walletBeforeCheckout,
                    "checkout receipt failure rolls back delivery and returns a normal cart failure on the live loopback");
                await Send(439, []);
                Check((await ReadUntil(1, 439)).Body[0] == 1, "the session remains available after checkout rollback");
            }
            finally { SettingsFixtureSql("DROP TRIGGER isolated_checkout_receipt_failure"); }
            await Send(64, failingCheckout.ToArray());
            var recoveredCheckout = await ReadUntil(1, 64);
            var afterCheckout = store.LoadCharacter(account.Id, character.Id, templates[11], archive).State;
            Check(recoveredCheckout.Body[0] == 1 && afterCheckout.Money == beforeCheckout.Money - offer.Gold
                && afterCheckout.Items.Where(item => item.ItemId == offer.ItemId).Sum(item => item.Count)
                    == beforeCheckout.Items.Where(item => item.ItemId == offer.ItemId).Sum(item => item.Count) + offer.Count,
                "the next checkout succeeds and grants exactly one purchase after storage recovers");

            using (var upgrade = new PacketWriter())
            {
                upgrade.Byte(0); upgrade.U16(11); upgrade.U32((uint)weaponId);
                upgrade.U16(3); upgrade.U16(ushort.MaxValue); upgrade.I32(0);
                await Send(80, Tail(upgrade.ToArray(), 1));
            }
            var upgradeReply = await ReadUntil(1, 80);
            Check(upgradeReply.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 0, 4, 0 })
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items
                    .Single(item => item.Location == "equipment" && item.Slot == 11).Attributes == 0,
                "encrypted CMD80 reads its requested inventory row and does not upgrade a worn equipment slot");

                return;
            }
            var tutorialScene = scene ?? throw new InvalidDataException("Dungeon scene was not loaded for the dungeon protocol selftest.");
            await Send(15, []);
            bool sawTutorialDetail = false;
            await ReadUntil(0, 27, packet =>
            {
                if (packet.Class == 0 && packet.Id == 3)
                    Check(packet.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 1, (byte)worldUid, (byte)(worldUid >> 8), 1 }),
                        "NOTI3 carries the selected world UID and dungeon state");
                if (packet.Class == 0 && packet.Id == 2 && packet.Body.Length >= 3
                    && packet.Body[0] == 1)
                    sawTutorialDetail = true;
            });
            Check(sawTutorialDetail, "CMD197 is followed by the native tutorial USERINFO detail using the updated session state");
            await Send(16, []); // field truncation must not kill the TCP session
            await Send(16, Tail([0x13, 0x27, 0, 0, 0], 11));
            NativePacket room = await ReadUntil(0, 29);
            Check(MapId(room) == 61022, "initial tutorial map");
            ushort fatigueAfterDungeonEntry = store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Fatigue;
            await FinishLoading();
            using (var usePotion = new PacketWriter())
            {
                usePotion.U16(checked((ushort)hpPotionFixture.Slot)); usePotion.Byte(0);
                usePotion.I32(1001); usePotion.I32(8474); usePotion.I32(0);
                await Send(44, Tail(usePotion.ToArray(), 1));
            }
            NativePacket potionAck;
            try { potionAck = await ReadUntil(1, 44); }
            catch (OperationCanceledException e)
            {
                string serverFailure = serving.IsFaulted ? serving.Exception!.Flatten().ToString() : $"serveStatus={serving.Status}";
                throw new InvalidDataException($"CMD44 initial use did not receive ACK; sent={lastSentFrame}; {serverFailure}; session log={ReadLog()}", e);
            }
            var usedPotionOwner = store.LoadCharacter(account.Id, character.Id, templates[11], archive);
            Check(potionAck.Body.Length is >= 12 and < 28 && potionAck.Body[0] == 1
                && BinaryPrimitives.ReadUInt16LittleEndian(potionAck.Body.AsSpan(1)) == hpPotionFixture.Slot
                && potionAck.Body[3] == 0 && BinaryPrimitives.ReadInt32LittleEndian(potionAck.Body.AsSpan(4)) == 1001
                && BinaryPrimitives.ReadInt32LittleEndian(potionAck.Body.AsSpan(8)) == 8474
                && !usedPotionOwner.State.Items.Any(item => item.ItemId == 8474)
                && usedPotionOwner.State.CoolTimeItems.Length == 0,
                "encrypted CMD44 consumes one real PVF tutorial HP potion without inventing a server cooldown");
            using (var useMaintainedPotion = new PacketWriter())
            {
                useMaintainedPotion.U16(checked((ushort)maintainedPotionFixture.Slot)); useMaintainedPotion.Byte(0);
                useMaintainedPotion.I32(1002); useMaintainedPotion.I32(2600027); useMaintainedPotion.I32(0);
                await Send(44, Tail(useMaintainedPotion.ToArray(), 1));
            }
            NativePacket maintainedAck;
            try { maintainedAck = await ReadUntil(1, 44); }
            catch (OperationCanceledException e)
            {
                string serverFailure = serving.IsFaulted ? serving.Exception!.Flatten().ToString() : $"serveStatus={serving.Status}";
                throw new InvalidDataException($"CMD44 maintenance use did not receive ACK; sent={lastSentFrame}; {serverFailure}; session log={ReadLog()}", e);
            }
            var maintainedOwner = store.LoadCharacter(account.Id, character.Id, templates[11], archive);
            var maintainedExpiry = maintainedOwner.State.CoolTimeItems.Single(item => item.ItemId == 2600027).ExpireUtcSecond;
            Check(maintainedAck.Body[0] == 1 && maintainedOwner.State.Items.Single(item => item.ItemId == 2600027).Count == 1
                && maintainedExpiry >= DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1799
                && maintainedExpiry <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1800,
                "CMD44 commits one item and the PVF maintenance-only 30-minute cooldown atomically");
            byte[] cooldownNotice = StackableUsePackets.ContinuousItemNotification(maintainedOwner.State.CoolTimeItems,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            Check(cooldownNotice.Length == 9 && cooldownNotice[0] == 1
                && BinaryPrimitives.ReadInt32LittleEndian(cooldownNotice.AsSpan(1)) == 2600027
                && BinaryPrimitives.ReadInt32LittleEndian(cooldownNotice.AsSpan(5)) is >= 1799 and <= 1800,
                "NOTI172 serializes the persisted item ID and remaining cooldown seconds");
            using (var usePotionAgain = new PacketWriter())
            {
                usePotionAgain.U16(checked((ushort)maintainedPotionFixture.Slot)); usePotionAgain.Byte(0);
                usePotionAgain.I32(1003); usePotionAgain.I32(2600027); usePotionAgain.I32(0);
                await Send(44, Tail(usePotionAgain.ToArray(), 1));
            }
            NativePacket cooldownDenied;
            try { cooldownDenied = await ReadUntil(1, 44); }
            catch (OperationCanceledException e)
            {
                string serverFailure = serving.IsFaulted ? serving.Exception!.Flatten().ToString() : $"serveStatus={serving.Status}";
                throw new InvalidDataException($"CMD44 cooldown denial did not receive ACK; sent={lastSentFrame}; {serverFailure}; session log={ReadLog()}", e);
            }
            var cooldownReloaded = new LocalStore(Path.Combine(directory, "native85.db"))
                .LoadCharacter(account.Id, character.Id, templates[11], archive);
            Check(cooldownDenied.Body.AsSpan(0, 3).SequenceEqual(new byte[] { 0, 19, 0 })
                && BinaryPrimitives.ReadInt32LittleEndian(cooldownDenied.Body.AsSpan(3)) == 1003
                && BinaryPrimitives.ReadInt32LittleEndian(cooldownDenied.Body.AsSpan(7)) == 2600027
                && cooldownReloaded.State.Items.Single(item => item.ItemId == 2600027).Count == 1
                && cooldownReloaded.State.CoolTimeItems.Single(item => item.ItemId == 2600027).ExpireUtcSecond == maintainedExpiry,
                "encrypted CMD44 rejects immediate cooldown reuse with native error 19 and preserves item and persisted expiry");
            using (var cleanupPotion = new PacketWriter())
            {
                cleanupPotion.Byte(0); cleanupPotion.Byte(1); cleanupPotion.U16(0);
                cleanupPotion.U16(checked((ushort)maintainedPotionFixture.Slot));
                cleanupPotion.U32(2600027); cleanupPotion.I32(1); cleanupPotion.I32(0);
                await Send(18, Tail(cleanupPotion.ToArray(), 14));
            }
            var cleanupAck = await ReadUntil(1, 18);
            Check(cleanupAck.Body.AsSpan(0, 3).SequenceEqual(new byte[] { 1, 0, 1 }),
                "test-owned maintained potion remainder is removed through the ordinary isolated inventory owner");
            await ReadUntil(0, 13);
            Check(!store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items.Any(item => item.ItemId == 2600027),
                "CMD44 test fixture stock is drained before the existing tutorial reward protocol case");
            using (var prematureMove = new PacketWriter())
            {
                prematureMove.Byte(1); prematureMove.Byte(0); prematureMove.I32(0); prematureMove.I32(0);
                prematureMove.Byte(0); prematureMove.U16(0); prematureMove.Zeros(16); prematureMove.Zeros(32);
                prematureMove.U16(0); prematureMove.I32(0);
                int beforePrematureMove = receivedPackets.Count;
                await Send(45, Tail(prematureMove.ToArray(), 5));
                var rejectedMove = await ReadUntil(1, 45);
                Check(rejectedMove.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 20 })
                    && !receivedPackets.Skip(beforePrematureMove).Any(packet => packet.Class == 0 && packet.Id == 29),
                    "encrypted CMD45 cannot leave a live-enemy room or publish the next map");
            }
            await Send(48, Tail([11], 15));
            Check((await ReadUntil(1, 48)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 1, 11 }),
                "CMD48 consumes the real equipped weapon durability");
            await Send(587, Tail([7, 0], 14));
            using (var statistics = new PacketWriter())
            {
                for (int value = 1; value <= 6; value++) statistics.I32(value);
                await Send(123, statistics.ToArray());
            }
            await Send(587, [1]);
            await Send(191, []);
            await Send(191, Tail([0, 1], 6));
            Check((await ReadUntil(0, 170)).Body.AsSpan(0, 4).SequenceEqual(
                new byte[] { (byte)worldUid, (byte)(worldUid >> 8), 0, 1 }), "story state is forwarded after malformed request");
            await Send(191, Tail([1, 2], 6));
            Check((await ReadUntil(0, 170)).Body.AsSpan(0, 4).SequenceEqual(
                new byte[] { (byte)worldUid, (byte)(worldUid >> 8), 1, 2 }),
                "native dialogue story type 2 pauses the world state for the matching player");
            await Send(191, Tail([0, 2], 6));
            Check((await ReadUntil(0, 170)).Body.AsSpan(0, 4).SequenceEqual(
                new byte[] { (byte)worldUid, (byte)(worldUid >> 8), 0, 2 }),
                "native dialogue story type 2 resumes the world state for the matching player");
            await Send(38, Tail([1, 0, 38, 0, 1, 0], 10));
            await Send(143, Tail([30, 0, 0, 0, 0], 11));
            await Send(439, []); // ordered response fences the preceding no-ACK commands
            Check((await ReadUntil(1, 439)).Body[0] == 1, "skill and tutorial-flag frames retain the session");
            Check((store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.TutorialFlags & (1u << 30)) != 0,
                "nonzero-tail CMD143 commits its real flag");

            int count = room.Body[16];
            for (int row = 0; row < count; row++)
            {
                int offset = 17 + row * 16;
                int spawn = BinaryPrimitives.ReadInt32LittleEndian(room.Body.AsSpan(offset + 2));
                if (tutorialScene.Monsters[61022][spawn].Team != 100) continue;
                ushort uid = BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(offset + 6));
                await Send(39, DieMonster(uid));
                Check(BinaryPrimitives.ReadUInt16LittleEndian((await ReadUntil(0, 38)).Body) == uid,
                    "native death notification identifies the accepted enemy");
            }
            await Send(45, []);
            Check((await ReadUntil(1, 45)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 }),
                "malformed map move is rejected without closing the connection");
            using (var move = new PacketWriter())
            {
                move.Byte(1); move.Byte(0); move.I32(0); move.I32(0); move.Byte(0); move.U16(0);
                move.Zeros(16); move.Zeros(32); move.U16(0); move.I32(0);
                await Send(45, Tail(move.ToArray(), 5));
            }
            room = await ReadUntil(0, 29);
            Check(MapId(room) == 61023, "real CMD45 reaches the second map");
            await FinishLoading();
            await Send(481, []);
            var tutorialLevelUpPackets = receivedPackets.Count;
            Check((await ReadUntil(1, 481)).Body[0] == 1, "CMD481 succeeds on client map 61023");
            var tutorialLevelUpNotifications = receivedPackets.Skip(tutorialLevelUpPackets).ToArray();
            var levelUpQuestNotice = tutorialLevelUpNotifications.FirstOrDefault(packet => packet.Class == 0
                && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST);
            Check(levelUpQuestNotice != null && levelUpQuestNotice.Body.Length >= 3
                && levelUpQuestNotice.Body[0] == 2
                && tutorialLevelUpNotifications.Any(packet => packet.Class == 0 && packet.Id == 411)
                && Array.FindIndex(tutorialLevelUpNotifications, packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST)
                    < Array.FindIndex(tutorialLevelUpNotifications, packet => packet.Class == 1 && packet.Id == 481),
                "CMD481 level-up emits the level-2 native NOTI21 quest candidates before ACK and NOTI411 after USERINFO");
            Check(tutorialLevelUpNotifications.Any(packet => packet.Class == 0 && packet.Id == 411),
                "native level-up path recalculates and sends NOTI411 after level/USERINFO refresh");
            var upgraded = store.LoadCharacter(account.Id, character.Id, templates[11], archive);
            Check(upgraded.Character.Level == 2 && upgraded.State.Experience == NativeCharacterInitialData.LevelExperience(archive, 2),
                "wire-level tutorial upgrade persists real PVF experience");
            await Send(481, []);
            Check((await ReadUntil(1, 481)).Body[0] == 1
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Sp == upgraded.State.Sp,
                "CMD481 replay acknowledges without duplicating SP");

            for (int row = 0; row < room.Body[16]; row++)
            {
                int offset = 17 + row * 16;
                int spawn = BinaryPrimitives.ReadInt32LittleEndian(room.Body.AsSpan(offset + 2));
                if (tutorialScene.Monsters[61023][spawn].Team != 100) continue;
                await Send(39, DieMonster(BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(offset + 6))));
                await ReadUntil(0, 38);
            }
            using (var move = new PacketWriter())
            {
                move.Byte(2); move.Byte(0); move.I32(0); move.I32(0); move.Byte(0); move.U16(0);
                move.Zeros(16); move.Zeros(32); move.U16(0); move.I32(0);
                await Send(45, Tail(move.ToArray(), 5));
            }
            Check(MapId(await ReadUntil(0, 29)) == 61024, "wire third tutorial room");
            await FinishLoading();
            int beforeTutorialReward = receivedPackets.Count;
            await Send(143, Tail([38, 0, 0, 0, 1], 11));
            var rewardAck = await ReadUntil(1, 143);
            Check(rewardAck.Body.AsSpan(0, 12).SequenceEqual(new byte[] { 1, 1, 3, 0, 0x1A, 0x21, 0, 0, 1, 0, 0, 0 }),
                "native reward ACK identifies potion8474 and quickslot3");
            await Send(143, Tail([38, 0, 0, 0, 1], 11));
            await Send(439, []); await ReadUntil(1, 439);
            Check(!receivedPackets.Skip(beforeTutorialReward).Any(packet => packet.Class == 0 && packet.Id == 13)
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items
                    .Single(item => item.ItemId == 8474).Count == 1,
                "native tutorial reward sends only its adding ACK and remains idempotent without a duplicate inventory snapshot");
            using (var consume = new PacketWriter())
            {
                consume.Byte(0); consume.Byte(1); consume.U16(0); consume.U16(3); consume.U32(8474); consume.I32(1); consume.I32(0);
                await Send(18, Tail(consume.ToArray(), 14));
            }
            var consumed = await ReadUntil(1, 18);
            Check(consumed.Body.AsSpan(0, 11).SequenceEqual(new byte[] { 1, 0, 1, 3, 0, 1, 0, 0, 0, 0, 0 }),
                "CMD18 native consumption ACK preserves slot, decrement and deletion type");
            await ReadUntil(0, 13);
            Check(!store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items.Any(item => item.ItemId == 8474),
                "wire potion consumption is durably removed");

            await Send(7, []);
            Check((await ReadUntil(1, 7)).Body[0] == 1, "return releases the running tutorial");
            await SelectCharacter();
            await Send(15, []);
            await ReadUntil(0, 27); // proves level-two entry and previous dungeon state reset
            await Send(16, Tail([0x13, 0x27, 0, 0, 0], 11));
            room = await ReadUntil(0, 29);
            ushort bossUid = 0;
            int[] maps = [61022, 61023, 61024, 61025, 61026, 61029, 61027, 61028];
            for (int cell = 0; cell < maps.Length; cell++)
            {
                Check(MapId(room) == maps[cell], "full wire traversal follows PVF room order");
                await FinishLoading();
                for (int row = 0; row < room.Body[16]; row++)
                {
                    int offset = 17 + row * 16;
                    var monster = tutorialScene.Monsters[maps[cell]][BinaryPrimitives.ReadInt32LittleEndian(room.Body.AsSpan(offset + 2))];
                    if (monster.Team != 100) continue;
                    ushort monsterUid = BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(offset + 6));
                    if (monster.Kind == 3) bossUid = monsterUid;
                    await Send(39, DieMonster(monsterUid)); await ReadUntil(0, 38);
                }
                if (cell == maps.Length - 1) break;
                using var move = new PacketWriter();
                move.Byte((byte)(cell + 1)); move.Byte(0); move.I32(0); move.I32(0); move.Byte(0); move.U16(0);
                move.Zeros(16); move.Zeros(32); move.U16(0); move.I32(0);
                await Send(45, Tail(move.ToArray(), 5)); room = await ReadUntil(0, 29);
                Check(store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Fatigue == fatigueAfterDungeonEntry,
                    "CMD45 room transition does not consume another dungeon fatigue charge");
            }
            Check((await ReadUntil(0, 31)).Body.Length == 0, "final enemy death enables native tutorial completion");
            using (var boss = new PacketWriter())
            {
                boss.U16(1); boss.U16(bossUid); boss.U32(0x12345678);
                // Match the observed client body's 32 bytes, including a
                // nonzero suffix the native eight-byte reader does not own.
                await Send(117, Tail(boss.ToArray(), 24));
            }
            var bossAck = await ReadUntil(0, 115);
            Check(bossAck.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 1, 1 })
                && BinaryPrimitives.ReadUInt16LittleEndian(bossAck.Body.AsSpan(2)) == bossUid,
                "CMD117 acknowledges only the actual dead boss UID");
            using (var bossReplay = new PacketWriter())
            {
                bossReplay.U16(1); bossReplay.U16(bossUid); bossReplay.U32(0x12345678);
                await Send(117, Tail(bossReplay.ToArray(), 24));
            }
            Check((await ReadUntil(0, 115)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 }),
                "CMD117 cannot acknowledge the same boss UID twice after consuming its native pending order");
            int beforeEplp = receivedPackets.Count;
            await Send(72, Tail([1, 1], 13));
            await Send(439, []); await ReadUntil(1, 439);
            Check(!receivedPackets.Skip(beforeEplp).Any(packet => packet.Class == 1 && packet.Id == 72)
                && ReadLog().Contains("EPLP_COMMAND ignored")
                && ReadLog().Contains("副本没有已准备奖励"),
                "CMD72 cannot claim return-to-town success from NOTI31 while native result/reward preparation is absent; the session remains usable");
            await Send(143, Tail([31, 0, 0, 0, 1], 11));
            await ReadUntil(0, 24);
            var townState = await ReadUntil(0, 3);
            Check(townState.Body[3] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(townState.Body.AsSpan(1)) == worldUid,
                "flag31 returns the same character to town with native USER_STATE0");
            Check((await ReadUntil(0, 36)).Body.AsSpan(0, 8).SequenceEqual(new byte[] { 0, 0, 156, 0, 0, 0, 0, 0 }),
                "return publishes all four native fatigue shorts");
            await Send(143, Tail([31, 0, 0, 0, 1], 11));
            await Send(439, []); await ReadUntil(1, 439);
            Check(ReadLog().Split("TUTORIAL_CLEAR enabled").Length == 2
                && ReadLog().Split("TUTORIAL_RETURN town").Length == 2,
                "completion and flag31 return are emitted once");
            await Send(7, []); await ReadUntil(1, 7);
            await SelectCharacter();
            await Send(15, []);
            await ReadUntil(0, 27);
            int afterCompletedDungeonSelection = receivedPackets.Count;
            await Send(16, Tail([0xFF, 0xFF, 0, 0, 0], 11)); // deliberately nonexistent native dungeon
            var completedIntroductionAck = await ReadUntil(1, 16);
            Check(completedIntroductionAck.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 })
                && !receivedPackets.Skip(afterCompletedDungeonSelection).Any(packet => packet.Class == 0 && packet.Id == 24),
                "completed introduction enters the general selector and an unknown dungeon does not send town packets before CMD132");
            await Send(132, []);
            await ReadUntil(0, 24);
            var restoredTownState = await ReadUntil(0, 3);
            var restoredFatigue = await ReadUntil(0, 36);
            var restoredFatigueAcceleration = await ReadUntil(0, 487);
            var restoredCharacterInfo = await ReadUntil(0, 2);
            bool townStateRestored = restoredTownState.Body.Length >= 4 && restoredTownState.Body[3] == 0
                && BinaryPrimitives.ReadUInt16LittleEndian(restoredTownState.Body.AsSpan(1)) == worldUid;
            bool fatigueRestored = restoredFatigue.Body.AsSpan(0, 8).SequenceEqual(new byte[] { 0, 0, 156, 0, 0, 0, 0, 0 });
            Check(townStateRestored && fatigueRestored &&
                BinaryPrimitives.ReadUInt16LittleEndian(restoredFatigueAcceleration.Body) == NativeFatigueAcceleration.For(archive).Limit &&
                restoredFatigueAcceleration.Body[2] == 0
                && restoredCharacterInfo.Body.Length > 0 && ReadLog().Contains("reason=back2-village132"),
                $"post-introduction CMD132 restores town USER_STATE0, fatigue, acceleration and USERINFO after selection failure; state={Convert.ToHexString(restoredTownState.Body)} fatigue={Convert.ToHexString(restoredFatigue.Body)}");
            await Send(439, []);
            await ReadUntil(1, 439);
            await Send(7, []); await ReadUntil(1, 7);
            await SelectCharacter(1);
            Check(ReadLog().Contains("SECURITY_STATUS account=1 status=7")
                && ReadLog().Contains("CHARACTER_STATISTIC account=1"), "native telemetry readers retain their actual records");
            int beforeGatePosition = receivedPackets.Count;
            using (var position = new PacketWriter())
            {
                position.U16(480); position.U16(240); position.Byte(1); position.U16(0xCAFE);
                await Send(35, Tail(position.ToArray(), 9));
            }
            await Send(439, []); await ReadUntil(1, 439);
            Check(!receivedPackets.Skip(beforeGatePosition).Any(p => p.Class == 0 && p.Id == 22),
                "a visible character in the private gate has no area member to receive the position broadcast");
            var positioned = store.LoadCharacter(account.Id, store.Characters(account.Id)[1].Id, templates[11], archive);
            Check(positioned.State.X == 480 && positioned.State.Y == 240 && positioned.State.Direction == 1,
                "town coordinates and direction survive a production database reload");
            await MoveArea(17, 0, 350, 250);
            var areaChange = await ReadUntil(0, 23);
            Check(areaChange.Body.AsSpan(0, 10).SequenceEqual(new byte[] {
                (byte)worldUid, (byte)(worldUid >> 8), 17, 0, 94, 1, 250, 0, 1, 1 }),
                "CMD36 emits the native USER_AREA record for a normal town area");
            var areaUsers = await ReadUntil(0, 24);
            Check(areaUsers.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 17, 0 })
                && BinaryPrimitives.ReadUInt16LittleEndian(areaUsers.Body.AsSpan(4)) == worldUid,
                "CMD36 attaches the same world actor to the real PVF area");
            var movedArea = store.LoadCharacter(account.Id, positioned.Character.Id, templates[11], archive);
            Check(movedArea.State.Village == 17 && movedArea.State.Area == 0
                && movedArea.State.X == 350 && movedArea.State.Y == 250,
                "CMD36 persists the real area and coordinates");
            await Send(7, []); await ReadUntil(1, 7);
            int gateArea = NativeTownCatalog.For(archive).Towns[17].GateArea;
            Check(await SelectCharacter(1) == worldUid
                && store.LoadCharacter(account.Id, positioned.Character.Id, templates[11], archive).State.Area == gateArea,
                "reselecting a moved character returns to the current town's PVF gate");
            await MoveArea(1, 0, 20, 30);
            Check((await ReadUntil(1, 36)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 0, 7, 1 }),
                "the job-specific PVF quest prerequisite prevents entering a locked town");
            await MoveArea(17, 254, 20, 30);
            Check((await ReadUntil(1, 36)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 0, 21, 0 })
                && store.LoadCharacter(account.Id, positioned.Character.Id, templates[11], archive).State.Area == gateArea,
                "an undefined area is rejected without overwriting the character location");
            await Send(31, Tail([31, 0, 0x1A, 0x12], 12));
            var questAck = await ReadUntil(1, 31);
            Check(questAck.Body.AsSpan(0, 8).SequenceEqual(new byte[] { 1, 0x1A, 0x12, 1, 0, 0, 0, 0 }),
                "native initial quest accepts through actual encrypted dispatch");
            await Send(31, Tail([31, 0, 0x1A, 0x12], 12));
            Check((await ReadUntil(1, 31)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 18 }),
                "wire duplicate quest acceptance is rejected");
            await Send(33, Tail([33, 0, 0x1A, 0x12, 0], 11));
            Check((await ReadUntil(1, 33)).Body.AsSpan(0, 7).SequenceEqual(new byte[] { 1, 0x1A, 0x12, 0, 0, 0, 0 }),
                "wire NPC quest condition follows the real native decrement contract");
            await Send(32, Tail([32, 0, 0x1A, 0x12], 12));
            Check((await ReadUntil(1, 32)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 1, 0x1A, 0x12 }),
                "wire give-up releases the persisted quest");
            await Send(31, Tail([31, 0, 0x1A, 0x12], 12)); await ReadUntil(1, 31);
            await Send(33, Tail([33, 0, 0x1A, 0x12, 0], 11)); await ReadUntil(1, 33);
            int rewardOwner = store.Characters(account.Id)[1].Id;
            var beforeReward=store.LoadCharacter(account.Id,rewardOwner,templates[11],archive);
            string beforeFailedReward = JsonSerializer.Serialize(beforeReward);
            questTime.Advance(1001);
            using (var failureDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
            {
                failureDb.Open(); using var failure = failureDb.CreateCommand();
                failure.CommandText = "CREATE TRIGGER quest_reward_commit_fixture_abort BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT, 'isolated quest reward commit failure'); END";
                failure.ExecuteNonQuery();
                try
                {
                    await Send(34, Tail([34, 0, 0x1A, 0x12, 255, 255, 1, 0], 8));
                    Check((await ReadUntil(1, 34)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 1 })
                        && JsonSerializer.Serialize(store.LoadCharacter(account.Id, rewardOwner, templates[11], archive)) == beforeFailedReward,
                        "a real encrypted quest reward write failure preserves EXP, completion, created-item records and the TCP session");
                }
                finally
                {
                    failure.CommandText = "DROP TRIGGER quest_reward_commit_fixture_abort"; failure.ExecuteNonQuery();
                }
            }
            await Send(34, Tail([34, 0, 0x1A, 0x12, 255, 255, 1, 0], 8));
            var finishAck = await ReadUntil(1, 34);
            Check(finishAck.Body[0]==1 && finishAck.Body[3]==4 && finishAck.Body[8]==0,"actual CMD34 returns the meet-NPC item reward");
            var earned=NativeQuestCatalog.Load(archive).Find(4634)!.RewardItems.Where(r=>r.Matches(beforeReward.Character))
                .GroupBy(r=>r.ItemId).ToDictionary(g=>g.Key,g=>g.Sum(r=>r.Count));
            var afterReward=store.LoadCharacter(account.Id,rewardOwner,templates[11],archive);
            var reported=new Dictionary<int,int>();
            var rewardRows=new PacketReader(finishAck.Body[9..]);
            int rowCount=rewardRows.Byte();
            for(int row=0;row<rowCount;row++)
            {
                int slot=rewardRows.U16(),id=rewardRows.I32(),value=rewardRows.I32();
                var owned=afterReward.State.Items.Single(i=>i.Location=="main" && i.Slot==slot && i.ItemId==id);
                if(!owned.Stackable) Check(owned.Identity!=null && value==owned.AdditionalInfo,"quest equipment seed and persisted identity");
                reported[id]=reported.GetValueOrDefault(id)+(owned.Stackable ? value : 1);
                rewardRows.Bytes(7);
            }
            rewardRows.EndWithCipherTail();
            Check(earned.Count==reported.Count && earned.All(p=>reported.GetValueOrDefault(p.Key)==p.Value &&
                afterReward.State.Items.Where(i=>i.Location=="main" && i.ItemId==p.Key).Sum(i=>i.Count)-
                beforeReward.State.Items.Where(i=>i.Location=="main" && i.ItemId==p.Key).Sum(i=>i.Count)==p.Value),
                "all first-quest PVF rewards match CMD34 quantities and committed inventory deltas");
            Check(store.LoadCharacter(account.Id, store.Characters(account.Id)[1].Id, templates[11], archive).State.ClearedQuests[4634] == 1,
                "wire quest completion survives the production persistence path");
            string completedQuestState = JsonSerializer.Serialize(store.LoadCharacter(account.Id, rewardOwner, templates[11], archive));
            await Send(34, Tail([34, 0, 0x1A, 0x12, 255, 255, 1, 0], 8));
            Check((await ReadUntil(1, 34)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 1 })
                && JsonSerializer.Serialize(store.LoadCharacter(account.Id, rewardOwner, templates[11], archive)) == completedQuestState,
                "the actual session rejects a third CMD34 in the native one-second window without changing completed rewards");
            await Send(7, []); await ReadUntil(1, 7);
            using (var createCollectionRole = new PacketWriter())
            {
                createCollectionRole.Byte(0); createCollectionRole.Ascii("WireCollect"); createCollectionRole.Byte(2); createCollectionRole.Byte(0);
                await Send(5, Tail(createCollectionRole.ToArray(), 1));
            }
            Check((await ReadUntil(1, 5)).Body[0] == 1, "create the actual collection-quest owner through native dispatch");
            await ReadUntil(0, 2);
            var collectionRole = store.Characters(account.Id).Last();
            var collectionFixture = NativeExperience.Add(store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive),
                NativeCharacterInitialData.LevelExperience(archive, 14), templates[0], archive);
            var collectionCatalog = NativeQuestCatalog.Load(archive);
            var collectionQuest = collectionCatalog.Find(201)
                ?? throw new InvalidDataException("Collection wire fixture is missing PVF quest 201.");
            var collectionRewardRules = NativeQuestRewardRules.Load(archive);
            int requestedCollectionGold = collectionRewardRules.Calculate(collectionQuest, collectionFixture.Character.Level).Gold;
            int collectionGoldLimit = collectionRewardRules.MoneyLimit(collectionFixture.Character.Level);
            Check(collectionQuest.RewardItems.Any(item => item.ItemId == 0) && requestedCollectionGold > 0,
                "collection quest 201 has a live PVF gold reward for the money-full wire regression");
            collectionFixture = collectionFixture with
            {
                State = collectionFixture.State with { Money = collectionGoldLimit }
            };
            // Explicit synthetic level context, confined to this selftest's
            // temporary database; the real running role database is never opened.
            using (var fixtureDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
            {
                fixtureDb.Open(); using var transaction = fixtureDb.BeginTransaction(); using var update = fixtureDb.CreateCommand();
                update.Transaction = transaction; update.Parameters.AddWithValue("$id", collectionRole.Id);
                update.Parameters.AddWithValue("$level", collectionFixture.Character.Level);
                update.CommandText = "UPDATE characters SET level=$level WHERE id=$id"; update.ExecuteNonQuery();
                update.Parameters.RemoveAt("$level"); update.Parameters.AddWithValue("$document", JsonSerializer.Serialize(collectionFixture.State));
                update.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; update.ExecuteNonQuery();
                transaction.Commit();
            }
            await Send(8, Tail([255, 255, 2], 13));
            var accountRoster = await ReadUntil(0, 2);
            await Send(8, Tail([42, 0, 2], 13));
            Check((await ReadUntil(0, 2)).Body.SequenceEqual(accountRoster.Body),
                "mode 2 returns the same requester-owned roster for any target UID");
            Check(await SelectCharacter(checked((byte)collectionRole.Slot)) == worldUid,
                "native roster refresh binds the isolated collection fixture to the same authenticated account");
            var beforeLearning = store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive);
            var wireSkills = NativeSkillCatalog.For(archive);
            var beforeSkill = beforeLearning.State.Skills.First(owned =>
            {
                var definition = wireSkills.Get(0, owned.Id);
                return definition.Active && definition.CanCustomizeCommand
                    && definition.Learning.CanLearn(beforeLearning.Character.Level, 0, 0, owned.Level + 1)
                    && definition.Learning.Cost(owned.Level, owned.Level + 1, 0, 0) > 0;
            });
            int nativeCost = wireSkills.Get(0, beforeSkill.Id).Learning.Cost(beforeSkill.Level, beforeSkill.Level + 1, 0, 0);
            Check(nativeCost > 0, "the actual male-slayer skill has a positive native learning cost");
            await Send(29, Tail([0, 1, beforeSkill.Id, 0, 1], 11));
            var learnedAck = await ReadUntil(1, 29);
            var afterLearning = store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive);
            Check(learnedAck.Body[0] == 1 && learnedAck.Body[1] == 255 && learnedAck.Body[6] == 1
                && learnedAck.Body[7] == beforeSkill.Slot && learnedAck.Body[8] == beforeSkill.Id && learnedAck.Body[9] == beforeSkill.Level + 1
                && learnedAck.Body[10] == 0
                && BinaryPrimitives.ReadUInt16LittleEndian(learnedAck.Body.AsSpan(2)) == beforeLearning.State.Sp - nativeCost
                && afterLearning.State.Sp == beforeLearning.State.Sp - nativeCost
                && afterLearning.State.Skills.Single(skill => skill.Id == beforeSkill.Id).Level == beforeSkill.Level + 1,
                "actual encrypted CMD29 reports the committed skill level, native cost and saved-command state");
            await Send(29, Tail([0, 1, beforeSkill.Id, 1, 1], 11));
            var refundAck = await ReadUntil(1, 29);
            var afterRefund = store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive);
            Check(refundAck.Body[0] == 1 && refundAck.Body[8] == beforeSkill.Id && refundAck.Body[9] == beforeSkill.Level
                && BinaryPrimitives.ReadUInt16LittleEndian(refundAck.Body.AsSpan(2)) == beforeLearning.State.Sp
                && afterRefund.State.Sp == beforeLearning.State.Sp
                && afterRefund.State.Skills.Single(skill => skill.Id == beforeSkill.Id).Level == beforeSkill.Level,
                "the same encrypted CMD29 path refunds only the purchased level and persists the exact restored point balance");
            await Send(328, Tail([1, beforeSkill.Id, 0, 2, 4, 8], 10));
            Check((await ReadUntil(1, 328)).Body[0] == 1, "save a command before leveling the skill");
            await Send(29, Tail([0, 1, beforeSkill.Id, 0, 1], 11));
            var customizedLearn = await ReadUntil(1, 29);
            Check(customizedLearn.Body[0] == 1 && customizedLearn.Body[8] == beforeSkill.Id
                && customizedLearn.Body.AsSpan(10, 4).SequenceEqual(new byte[] { 1, 2, 4, 8 }),
                "learning a customized skill returns its saved key count and client key codes");
            await Send(329, []);
            Check((await ReadUntil(1, 329)).Body[0] == 1, "restore default keys after learning");
            var tokenOwner = store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive);
            var tokenFixture = LocalStore.InsertNativeItems(tokenOwner.State, [(2660294, 2)], NativeItemCatalog.For(archive));
            // This is a clearly labeled owned-token stock fixture in the same
            // isolated temporary database, published by a normal re-selection.
            using (var stockDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
            {
                stockDb.Open(); using var transaction = stockDb.BeginTransaction(); using var stock = stockDb.CreateCommand(); stock.Transaction = transaction;
                stock.Parameters.AddWithValue("$id", collectionRole.Id); stock.Parameters.AddWithValue("$document", JsonSerializer.Serialize(tokenFixture.State));
                stock.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; stock.ExecuteNonQuery();
                stock.Parameters.RemoveAt("$document"); stock.Parameters.AddWithValue("$slot", tokenFixture.Changed.Single().Slot);
                stock.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,2660294,2)"; stock.ExecuteNonQuery();
                transaction.Commit();
            }
            await Send(7, []); await ReadUntil(1, 7); await SelectCharacter(checked((byte)collectionRole.Slot));
            async Task RequestTokenRefund()
            {
                using var tokenRequest = new PacketWriter();
                tokenRequest.I32(2660294); tokenRequest.Byte(0); tokenRequest.Byte(beforeSkill.Id); tokenRequest.Byte(1);
                await Send(424, Tail(tokenRequest.ToArray(), 9));
            }
            await RequestTokenRefund();
            bool inventoryBeforeTokenAck = false;
            var tokenAck = await ReadUntil(1, 424, packet =>
            {
                if (packet.Class == 0 && packet.Id == 13) inventoryBeforeTokenAck = true;
            });
            Check(tokenAck.Body[0] == 1 && tokenAck.Body[1] == 0 && tokenAck.Body[2] == 255
                && BinaryPrimitives.ReadUInt16LittleEndian(tokenAck.Body.AsSpan(3)) == beforeLearning.State.Sp
                && tokenAck.Body[6] == beforeSkill.Id && tokenAck.Body[7] == beforeSkill.Level
                && BinaryPrimitives.ReadInt32LittleEndian(tokenAck.Body.AsSpan(8)) == 2660294 && tokenAck.Body[12] == 1
                && !inventoryBeforeTokenAck,
                "actual encrypted CMD424 sends the native skill/material callback before authoritative inventory replacement");
            await ReadUntil(0, 13);
            var afterToken = store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive);
            Check(afterToken.State.Items.Single(item => item.ItemId == 2660294).Count == 1
                && afterToken.State.Sp == beforeLearning.State.Sp
                && afterToken.State.Skills.Single(skill => skill.Id == beforeSkill.Id).Level == beforeSkill.Level,
                "encrypted token refund persists the same real point/level/material transaction");
            await Send(29, Tail([0, 1, beforeSkill.Id, 0, 1], 11)); await ReadUntil(1, 29);
            var beforeTokenFailure = store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive);
            using (var failureDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
            {
                failureDb.Open(); using var failure = failureDb.CreateCommand();
                failure.CommandText = "CREATE TRIGGER synthetic_wire_token_failure BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'isolated wire commit failure'); END"; failure.ExecuteNonQuery();
                try
                {
                    await RequestTokenRefund();
                    Check((await ReadUntil(1, 424)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 1 }),
                        "database rollback returns a failed CMD424 without claiming a material refund");
                    await Send(439, []); await ReadUntil(1, 439);
                }
                finally { failure.CommandText = "DROP TRIGGER synthetic_wire_token_failure"; failure.ExecuteNonQuery(); }
            }
            var afterTokenFailure = store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive);
            Check(JsonSerializer.Serialize(beforeTokenFailure.State) == JsonSerializer.Serialize(afterTokenFailure.State),
                "the real wire failure preserves inventory and skills and keeps the verified TCP session usable");
            await RequestTokenRefund(); await ReadUntil(1, 424); await ReadUntil(0, 13);
            Check(!store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive).State.Items.Any(item => item.ItemId == 2660294),
                "a corrected subsequent request consumes the one real remaining token exactly once");
            int dependencyPacketsStart = receivedPackets.Count;
            await Send(31, Tail([31, 0, 201, 0], 12));
            var dependencyAck = await ReadUntil(1, 31);
            Check(dependencyAck.Body[7] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(dependencyAck.Body.AsSpan(8)) == 177
                && BinaryPrimitives.ReadInt32LittleEndian(dependencyAck.Body.AsSpan(10)) == 3080
                && BinaryPrimitives.ReadInt32LittleEndian(dependencyAck.Body.AsSpan(14)) == 1,
                "nonempty CMD31 dependency data passes actual encryption and dispatch");
            Check(!receivedPackets.Skip(dependencyPacketsStart).SkipWhile(packet => packet.Class != 1 || packet.Id != 31).Skip(1)
                .Any(packet => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST),
                "CMD31 dependency ACK does not require an extra inventory snapshot");
            await Send(32, Tail([32, 0, 201, 0], 12));
            bool sawReclaim = false;
            var cancelAck = await ReadUntil(1, 32, packet =>
            {
                if (packet.Class == 0 && packet.Id == 14)
                {
                    sawReclaim = packet.Body.Length >= 35 && packet.Body[0] == 0
                        && BinaryPrimitives.ReadUInt16LittleEndian(packet.Body.AsSpan(3)) == 177
                        && BinaryPrimitives.ReadInt32LittleEndian(packet.Body.AsSpan(5)) == -1;
                }
            });
            Check(cancelAck.Body[0] == 1 && sawReclaim
                && !store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive).State.Items.Any(item => item.ItemId == 3080),
                "give-up emits native NOTI14 removal before its success ACK and commits the actual item reclamation");
            await Send(31, Tail([31, 0, 201, 0], 12)); await ReadUntil(1, 31);
            await Send(33, Tail([33, 0, 201, 0, 0], 11)); await ReadUntil(1, 33);
            questTime.Advance(1001);
            int collectionFinishPacketsStart = receivedPackets.Count;
            await Send(34, Tail([34, 0, 201, 0, 255, 255, 1, 0], 8));
            var collectionAck = await ReadUntil(1, 34);
            var collectionMoneyFull = await ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_MONEY_FULL);
            var collectionCompletionNotice = await ReadUntil(0,
                (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST);
            Check(collectionAck.Body[3] == 0 && collectionAck.Body[8] == 1 && collectionAck.Body[9] == 0
                && BinaryPrimitives.ReadUInt16LittleEndian(collectionAck.Body.AsSpan(10)) == 177
                && BinaryPrimitives.ReadInt32LittleEndian(collectionAck.Body.AsSpan(12)) == 1 && collectionAck.Body[16] == 0,
                "actual CMD34 collection callback places consumed inventory records before the reward payload");
            var moneyFullReader = new PacketReader(collectionMoneyFull.Body);
            Check(moneyFullReader.Byte() == 4 && moneyFullReader.I32() == requestedCollectionGold
                && moneyFullReader.I32() == 0,
                "CMD34 emits native reason-4 NOTI51 with requested gold and zero inserted at the PVF level cap");
            var collectionCompletionIds = ReadAcceptableQuestIds(collectionCompletionNotice.Body);
            var collectionFinishWire = receivedPackets.Skip(collectionFinishPacketsStart).ToArray();
            int collectionAckPosition = Array.FindIndex(collectionFinishWire, packet => packet.Class == 1 && packet.Id == 34);
            int moneyFullPosition = Array.FindIndex(collectionFinishWire, packet => packet.Class == 0
                && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_MONEY_FULL);
            int completionListPosition = Array.FindIndex(collectionFinishWire, packet => packet.Class == 0
                && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST);
            Check(collectionAckPosition >= 0 && moneyFullPosition > collectionAckPosition
                && completionListPosition > moneyFullPosition && collectionCompletionIds.Count > 0,
                "native quest money-full notification follows CMD34 ACK and precedes the completed NOTI21 selector");
            Check(!receivedPackets.Skip(collectionFinishPacketsStart).SkipWhile(packet => packet.Class != 1 || packet.Id != 34).Skip(1)
                .Any(packet => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST),
                "CMD34 reward ACK does not require an extra inventory snapshot");
            var collectionComplete = store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive);
            Check(collectionComplete.State.ClearedQuests[201] == 1 && collectionComplete.State.ActiveQuests.Length == 0
                && !collectionComplete.State.Items.Any(item => item.ItemId == 3080) && collectionComplete.State.Money > 0,
                "the full encrypted collection chain persists spend, money and completion without user-operated testing");
            var titleQuest = NativeQuestCatalog.Load(archive).Quests.Values
                .Where(quest => quest.Grade == 7).OrderBy(quest => quest.Id).FirstOrDefault()
                ?? throw new InvalidDataException("Native PVF lacks a grade-7 quest for the silent dispatcher regression.");
            int silentQuestPacketsStart = receivedPackets.Count;
            foreach (ushort questId in new[] { checked((ushort)titleQuest.Id), (ushort)65535 })
            foreach (ushort commandId in new ushort[] { 31, 32, 33, 34 })
            {
                using var ignoredQuest = new PacketWriter();
                ignoredQuest.U16(commandId); ignoredQuest.U16(questId);
                if (commandId == 33) ignoredQuest.Byte(0);
                if (commandId == 34) { ignoredQuest.U16(ushort.MaxValue); ignoredQuest.U16(1); }
                await Send(commandId, Tail(ignoredQuest.ToArray(), 8));
            }
            await Send(439, []);
            Check((await ReadUntil(1, 439)).Body[0] == 1
                && !receivedPackets.Skip(silentQuestPacketsStart)
                    .Any(packet => packet.Class == 1 && packet.Id is 31 or 32 or 33 or 34),
                "unknown and grade-7 CMD31-CMD34 actions remain silent like the native dispatcher without closing the session");

            var currentQuests = NativeQuestCatalog.Load(archive);
            ushort removedQuestId = checked((ushort)Enumerable.Range(1, 29999).Reverse().First(id => currentQuests.Find(id) == null));
            await Send(7, []);
            Check((await ReadUntil(1, 7)).Body[0] == 1, "return to the lobby before restoring an isolated orphan quest fixture");
            using (var fixtureDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "native85.db") }.ToString()))
            {
                fixtureDb.Open(); using var fixture = fixtureDb.CreateCommand();
                fixture.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
                fixture.Parameters.AddWithValue("$id", collectionRole.Id);
                fixture.Parameters.AddWithValue("$document", JsonSerializer.Serialize(collectionComplete.State with
                {
                    ActiveQuests = [new WorldQuest(0, removedQuestId, 1)]
                }));
                Check(fixture.ExecuteNonQuery() == 1, "restore only the isolated orphan quest fixture");
            }
            await SelectCharacter(checked((byte)collectionRole.Slot));
            using (var abandonOrphan = new PacketWriter())
            {
                abandonOrphan.U16(32); abandonOrphan.U16(removedQuestId);
                await Send(32, abandonOrphan.ToArray());
            }
            var orphanAck = await ReadUntil(1, 32);
            var afterOrphan = store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive).State;
            Check(orphanAck.Body[0] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(orphanAck.Body.AsSpan(1)) == removedQuestId
                && afterOrphan.ActiveQuests.Length == 0 && afterOrphan.ClearedQuests[removedQuestId] == 0
                && afterOrphan.Items.SequenceEqual(collectionComplete.State.Items) && afterOrphan.Money == collectionComplete.State.Money,
                "an active legacy quest missing from PVF can be abandoned over the existing connection without inventing a reward or removal");
            await Send(3, []);
            Check((await ReadUntil(1, 3)).Body[0] == 1, "native exit");
            await serving;
            Check(ReadLog().Contains("TUTORIAL_REQUEST malformed")
                && ReadLog().Contains("TUTORIAL_MOVE accepted"), "actual dispatch paths were exercised");
        }
        finally
        {
            timeout.Cancel();
            client.Close(); peer.Close();
            try { await serving; }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        }

        async Task Send(ushort command, byte[] fields)
        {
            byte[] encrypted = crypto.Transform(command, fields, false);
            byte[] plain = new byte[encrypted.Length]; fields.CopyTo(plain, 0);
            byte[] checksum = new byte[2 + plain.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(checksum, sequence); plain.CopyTo(checksum, 2);
            byte[] header = new byte[ClientPacketHeader.Size]; header[0] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(1), command);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(3), checked((uint)(header.Length + encrypted.Length)));
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(7), GameWire.Crc(checksum));
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(11), sequence++);
            lastSentFrame = $"command={command} class={header[0]} sequence={sequence - 1} plain={fields.Length} encrypted={encrypted.Length} declared={BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(3))}";
            await stream.WriteAsync(header, timeout.Token); await stream.WriteAsync(encrypted, timeout.Token);
        }

        async Task<NativePacket> ReadUntil(byte packetClass, ushort packetId, Action<NativePacket>? observe = null)
        {
            lastExpectedPacket = $"class={packetClass} id={packetId}";
            for (int frame = 0; frame < 64; frame++)
            {
                var header = new byte[15]; await stream.ReadExactlyAsync(header, timeout.Token);
                int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(3)));
                Check(length is >= 15 and < 1_000_000, "server frame length");
                var encrypted = new byte[length - 15]; await stream.ReadExactlyAsync(encrypted, timeout.Token);
                Check(GameWire.Crc(encrypted) == BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(7)), "server frame CRC");
                byte cls = header[0]; ushort command = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(1));
                byte[] body = cls == 0 && command == 1 ? encrypted : crypto.Transform(command, encrypted, true);
                if (command is 2 or 9 or 87)
                {
                    using var compressed = new MemoryStream(body);
                    using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
                    using var output = new MemoryStream(); zlib.CopyTo(output); body = output.ToArray();
                }
                var packet = new NativePacket(cls, command, body); receivedPackets.Add(packet); observe?.Invoke(packet);
                if (cls == packetClass && command == packetId) return packet;
            }
            throw new InvalidDataException($"Loopback selftest did not receive {packetClass}/{packetId}.");
        }

        async Task<ushort> SelectCharacter(byte slot = 0)
        {
            await Send(4, Tail([slot], 15));
            var selected = await ReadUntil(1, 4);
            Check(selected.Body[0] == 1, "select without a new roster request");
            ushort uid = BinaryPrimitives.ReadUInt16LittleEndian(selected.Body.AsSpan(9));
            await ReadUntil(0, 124, packet =>
            {
                if (packet.Class == 0 && packet.Id == 24)
                {
                    var selectedRole = store.Characters(account.Id)[slot];
                    byte expectedVisible = (byte)(NativeGameOptionPackets.CharacterBaseVisible
                        | (selectedRole.RosterGrowAvatarVisible
                            ? NativeGameOptionPackets.GrowAvatarVisibleFlag : 0));
                    Check(BinaryPrimitives.ReadUInt16LittleEndian(packet.Body.AsSpan(4)) == uid
                        && packet.Body[11] == expectedVisible,
                        "initial area contains the visible local world UID and current character visibility");
                }
            });
            return uid;
        }

        async Task FinishLoading()
        {
            await Send(37, Tail([0x44, 0x33, 0x22, 0x11, 0x88, 0x77, 0x66, 0x55], 7));
            await ReadUntil(0, 30);
        }

        async Task MoveArea(byte village, byte area, ushort x, ushort y)
        {
            using var move = new PacketWriter();
            move.Byte(village); move.Byte(area); move.U16(x); move.U16(y); move.Byte(1); move.U16(17); move.U16(3);
            await Send(36, Tail(move.ToArray(), 5));
        }

        async Task MoveItem(byte sourceSpace, ushort sourceSlot, byte destinationSpace, ushort destinationSlot, int itemId)
        {
            using var move = new PacketWriter();
            move.Byte(sourceSpace); move.U16(sourceSlot); move.U32((uint)itemId); move.I32(0);
            move.Byte(destinationSpace); move.U16(destinationSlot); move.U32(0); move.I32(0); move.Byte(0); move.Byte(0);
            int beforeMove = receivedPackets.Count;
            await Send(19, Tail(move.ToArray(), 8));
            var ack = await ReadUntil(1, 19);
            Check(ack.Body[0] == 1 && ack.Body[1] == sourceSpace
                && BinaryPrimitives.ReadUInt16LittleEndian(ack.Body.AsSpan(2)) == sourceSlot
                && ack.Body[8] == destinationSpace
                && BinaryPrimitives.ReadUInt16LittleEndian(ack.Body.AsSpan(9)) == destinationSlot,
                "native CMD19 ACK shape");
            Check(receivedPackets.Skip(beforeMove).Any(packet => packet.Class == 0 && packet.Id == 2 && packet.Body[0] == 0),
                "town equipment appearance arrives before the movement ACK");
        }
    }

    private static HashSet<ushort> ReadAcceptableQuestIds(byte[] body)
    {
        var reader = new PacketReader(body);
        byte level = reader.Byte();
        if (level is < 1 or > 85) throw new InvalidDataException("Native acceptable-quest level was invalid.");
        int count = reader.U16();
        var ids = new HashSet<ushort>();
        for (int index = 0; index < count; index++)
            if (!ids.Add(reader.U16())) throw new InvalidDataException("Native acceptable-quest list contains duplicate IDs.");
        reader.EndWithCipherTail();
        return ids;
    }

    private static (int ShopId, int ItemId) FirstOrdinaryShopGood(NativePvfArchive archive,
        bool stackable = true, int maximumPrice = int.MaxValue)
    {
        var shops = NativeNpcShopCatalog.For(archive);
        var items = NativeItemCatalog.For(archive);
        foreach (var shop in shops.Shops.Values.OrderBy(shop => shop.Id))
        foreach (int itemId in shop.Items)
        {
            try
            {
                var item = items.Get(itemId);
                if (item.Stackable != stackable || item.InventoryCategory != (stackable ? 2 : 1)
                    || item.Price < 0 || item.Price > maximumPrice || item.CashPrice != 0
                    || item.WinPointPrice != 0 || item.FinishPointPrice != 0 || item.NeedMaterialId != -1
                    || item.GuildPowerPrice != 0 || item.UserPowerPrice != 0
                    || item.RandomOption || shop.OneADay || shop.OnlyBuy) continue;
                return (shop.Id, itemId);
            }
            catch (InvalidDataException) { }
        }
        throw new InvalidDataException("原生 PVF 没有可供隔离城镇协议回归的普通 NPC 商品。");
    }

    private static int MapId(NativePacket packet) => BinaryPrimitives.ReadUInt16LittleEndian(packet.Body.AsSpan(14));
    private static bool IsLegacySeriaRoom(int village, int area) =>
        (village == 1 && area == 1) || (village == 2 && area == 5)
        || (village == 3 && area == 2) || (village == 4 && area == 1)
        || (village == 5 && area == 1) || (village == 6 && area == 4)
        || (village == 9 && area == 2) || (village == 11 && area == 3);
    private static async Task VerifyMalformedGameOptions(string directory,
        ChannelDefinition channel, ServerHost host, CancellationToken token)
    {
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("settings-malformed", 20, 1);
        string etcText = new('E', NativeGameOptionPackets.PayloadBytes);
        string quickChatText = new('Q', NativeGameOptionPackets.QuickChatBytes * 2);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open();
        using (var seed = db.CreateCommand())
        {
            seed.CommandText = """
                INSERT INTO account_game_etc_options(account_id,option) VALUES($account,$etc);
                INSERT INTO account_quick_chat_options(account_id,option) VALUES($account,$quickChat);
                """;
            seed.Parameters.AddWithValue("$account", account.Id);
            seed.Parameters.AddWithValue("$etc", etcText);
            seed.Parameters.AddWithValue("$quickChat", quickChatText);
            Check(seed.ExecuteNonQuery() == 2, "seed same-size SQLite TEXT in both preference rows");
        }
        object? ReadRawOption(string table)
        {
            using var query = db.CreateCommand();
            query.CommandText = $"SELECT option FROM {table} WHERE account_id=$account";
            query.Parameters.AddWithValue("$account", account.Id);
            return query.ExecuteScalar();
        }
        static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
        {
            await client.Send(439, []);
            Check((await client.ReadUntil(1, 439)).Body[0] == 1, "the malformed-settings connection remains available");
        }
        static async Task SendQuickChat(NativeNetworkRecoverySelfTest.Client client, byte type, byte[] text)
        {
            using var fragment = new PacketWriter();
            fragment.Byte(type); fragment.I32(text.Length); fragment.Bytes(text);
            await client.Send(365, fragment.ToArray());
        }

        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await client.Login(account.Login);
        var login = await client.ReadUntil(0, 173);
        short[] defaults = NativeGameOptionPackets.Defaults();
        Check(login.Body.AsSpan().StartsWith(NativeGameOptionPackets.LoginNotification(defaults))
            && Equals(ReadRawOption("account_game_etc_options"), etcText)
            && Equals(ReadRawOption("account_quick_chat_options"), quickChatText),
            "login sends existing defaults and retains both malformed preference rows as their original TEXT");
        using (var replacement = new PacketWriter())
        {
            replacement.I32(NativeGameOptionPackets.PayloadBytes);
            foreach (short value in defaults) replacement.U16(unchecked((ushort)value));
            await client.Send(197, replacement.ToArray());
        }
        await Barrier(client);
        Check(store.LoadGameEtcOptions(account.Id).SequenceEqual(defaults)
            && ReadRawOption("account_game_etc_options") is byte[],
            "an explicit full ETC save can replace the corrupt row even when it matches the fallback");

        byte[] pendingSecond = Enumerable.Repeat((byte)0x72, NativeGameOptionPackets.QuickChatBytes).ToArray();
        await SendQuickChat(client, 1, pendingSecond);
        await Barrier(client);
        Check(Equals(ReadRawOption("account_quick_chat_options"), quickChatText),
            "a one-segment flush cannot replace unreadable bytes for the other segment");

        byte[] repairedFirst = Enumerable.Repeat((byte)0x18, NativeGameOptionPackets.QuickChatBytes).ToArray();
        byte[] repairedSecond = Enumerable.Repeat((byte)0x91, NativeGameOptionPackets.QuickChatBytes).ToArray();
        await using (var repair = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token))
        {
            await repair.Login(account.Login);
            await SendQuickChat(repair, 0, repairedFirst);
            await SendQuickChat(repair, 1, repairedSecond);
            await Barrier(repair);
            Check(store.LoadQuickChatOptions(account.Id).SequenceEqual(repairedFirst.Concat(repairedSecond)),
                "a second connection can repair the row by editing both segments");
        }
        await SendQuickChat(client, 1, pendingSecond);
        await Barrier(client);
        Check(store.LoadQuickChatOptions(account.Id).SequenceEqual(repairedFirst.Concat(pendingSecond)),
            "the same partial flush retries after repair and preserves the other connection's committed first segment");
    }

    private static async Task VerifyEmoticonRefreshRetry(NativePvfArchive archive, string directory,
        CharacterTemplate template, ChannelDefinition channel, ServerHost host, CancellationToken token)
    {
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database); var account = store.Login("settings-retry", 20, 1);
        Check(store.Create(account, "SettingsRetry"u8.ToArray(), template) == 0,
            "create isolated automatic settings-refresh owner");
        void FixtureSql(string sql)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open(); using var command = db.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
        }
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, token);
        await client.Login(account.Login); await Barrier();
        int first = client.Seen.Count;
        FixtureSql("CREATE TRIGGER isolated_emoticon_refresh_failure BEFORE INSERT ON account_chat_emoticons WHEN NEW.account_id="
            + account.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " BEGIN SELECT RAISE(ABORT,'isolated automatic settings refresh failure'); END");
        try
        {
            await client.Select(); await Barrier();
            Check(store.LoadChatEmoticons(account.Id).All(value => value == 0)
                && !client.Seen.Skip(first).Any(packet => packet.Class == 0 && packet.Id == 411),
                "failed automatic emoticon normalization retains its old session value and publishes no uncommitted configuration");
        }
        finally { FixtureSql("DROP TRIGGER isolated_emoticon_refresh_failure"); }
        await client.Send(7, []); Check((await client.ReadUntil(1, 7)).Body[0] == 1,
            "refresh-retry owner returns to selection");
        first = client.Seen.Count;
        await client.Select(); await Barrier();
        var catalog = NativeChatEmoticonCatalog.Load(archive);
        byte[] expected = catalog
            .Recalculate(new byte[NativeChatEmoticonPackets.ConfigurationBytes]).Configuration;
        Check(client.Seen.Skip(first).Any(packet => packet.Class == 0 && packet.Id == 411)
            && new LocalStore(database).LoadChatEmoticons(account.Id).SequenceEqual(expected),
            "the same session retries automatic normalization on its next refresh and persists it before publication");

        byte[] otherSlotText = "keep"u8.ToArray();
        byte[] restored = store.UpdateChatEmoticons(account.Id, catalog, [new(19, otherSlotText)]);
        string malformed = new('x', NativeChatEmoticonPackets.ConfigurationBytes);
        using var optionDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        optionDb.Open();
        using var replace = optionDb.CreateCommand();
        replace.CommandText = "UPDATE account_chat_emoticons SET option=$option WHERE account_id=$account";
        replace.Parameters.AddWithValue("$account", account.Id);
        var option = replace.Parameters.AddWithValue("$option", malformed);
        using var read = optionDb.CreateCommand();
        read.CommandText = "SELECT option FROM account_chat_emoticons WHERE account_id=$account";
        read.Parameters.AddWithValue("$account", account.Id);
        Check(replace.ExecuteNonQuery() == 1, "seed same-size SQLite TEXT in the saved emoticon configuration");

        await client.Send(7, []);
        Check((await client.ReadUntil(1, 7)).Body[0] == 1, "the emoticon owner returns to selection");
        first = client.Seen.Count;
        await client.Select(); await Barrier();
        Check(!client.Seen.Skip(first).Any(packet => packet.Class == 0 && packet.Id == 411)
            && Equals(read.ExecuteScalar(), malformed),
            "selection succeeds with the malformed saved emoticons and retains the original TEXT without publishing the configuration");

        byte[] changedSlotText = "edit"u8.ToArray();
        using var edit = new PacketWriter();
        edit.U16(1); edit.U16(18); edit.I32(changedSlotText.Length); edit.Bytes(changedSlotText);
        byte[] request = edit.ToArray();
        first = client.Seen.Count;
        await client.Send(470, request);
        var refused = await client.ReadUntil(1, 470);
        await Barrier();
        Check(refused.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 1 })
            && !client.Seen.Skip(first).Any(packet => packet.Class == 0 && packet.Id == 411)
            && Equals(read.ExecuteScalar(), malformed),
            "a partial emoticon edit against malformed storage rejects without replacing the original row");

        option.SqliteType = SqliteType.Blob;
        option.Value = restored;
        Check(replace.ExecuteNonQuery() == 1, "restore a valid configuration containing the other slot");
        await client.Send(470, request);
        Check((await client.ReadUntil(1, 470)).Body[0] == 1, "the same connection can retry the partial edit after restoration");
        var notice = await client.ReadUntil(0, 411);
        byte[] committed = store.LoadChatEmoticons(account.Id);
        var rows = NativeChatEmoticonPackets.ReadConfiguration(committed);
        Check(rows[18].Text.AsSpan().StartsWith(changedSlotText)
            && rows[19].Text.AsSpan().StartsWith(otherSlotText)
            && notice.Body.AsSpan().StartsWith(NativeChatEmoticonPackets.Notification(committed)),
            "the retried edit updates its own slot and preserves the other slot in storage and notification");

        async Task Barrier()
        { await client.Send(439, []); Check((await client.ReadUntil(1, 439)).Body[0] == 1, "settings-refresh ordered barrier"); }
    }

    private static void VerifyVisibilityRouting()
    {
        Check(Enumerable.Range(14, 3).All(type => new ChannelDefinition(3, 11, "test", type, "[none]", 0, [])
                .IsPvpSkillTreeChannel)
            && !new ChannelDefinition(3, 11, "test", 13, "[none]", 0, []).IsPvpSkillTreeChannel
            && new ChannelDefinition(3, 11, "test", 13, "[none]", 0, []).IsPvp,
            "native quest-action gate is limited to channel types 14..16, narrower than the general PvP flag");
        var sessions = new NativeWorldSessions();
        var sameArea = System.Threading.Channels.Channel.CreateUnbounded<NativeDungeonPublication>();
        var otherArea = System.Threading.Channels.Channel.CreateUnbounded<NativeDungeonPublication>();
        var otherChannel = System.Threading.Channels.Channel.CreateUnbounded<NativeDungeonPublication>();
        using var source = sessions.ForConnection(Guid.NewGuid(), 3, 11, false, System.Threading.Channels.Channel.CreateUnbounded<NativeDungeonPublication>().Writer);
        using var peer = sessions.ForConnection(Guid.NewGuid(), 3, 11, false, sameArea.Writer);
        using var distant = sessions.ForConnection(Guid.NewGuid(), 3, 11, false, otherArea.Writer);
        using var other = sessions.ForConnection(Guid.NewGuid(), 3, 12, false, otherChannel.Writer);
        Check(source.TrySelect(1, 101, 17, 3) && peer.TrySelect(2, 202, 17, 3)
            && distant.TrySelect(3, 303, 17, 4) && other.TrySelect(4, 404, 17, 3),
            "visibility routing fixtures acquire distinct account/character/channel bindings");
        source.UpdateLocation(17, 3, false, false); peer.UpdateLocation(17, 3, false, false);
        distant.UpdateLocation(17, 4, false, false); other.UpdateLocation(17, 3, false, false);
        byte[] body = [1, 0, 7]; sessions.PublishVisibleValues(1, 101, body);
        Check(sameArea.Reader.TryRead(out var publication)
            && publication is NativeWorldVisibilityPublication visible
            && visible.Body.AsSpan().SequenceEqual(body)
            && !otherArea.Reader.TryRead(out _) && !otherChannel.Reader.TryRead(out _),
            "NOTI356 is queued only to other selected users in the same town area and channel");
        source.PublishTownPosition(body);
        Check(sameArea.Reader.TryRead(out var firstMove) && firstMove is NativeTownPositionPublication,
            "a public-area peer has a movement notification");
        var movement = (NativeTownPositionPublication)firstMove!;
        Check(peer.CanReceive(movement) && movement.Body.AsSpan().SequenceEqual(body)
            && !otherArea.Reader.TryRead(out _) && !otherChannel.Reader.TryRead(out _),
            "a town position reaches a peer sharing the same public area and channel");
        peer.UpdateLocation(17, 4, false, false);
        peer.UpdateLocation(17, 3, false, false);
        Check(!peer.CanReceive(movement), "a peer returning to the same area discards movement from its previous visit");
        source.PublishTownPosition(body);
        Check(sameArea.Reader.TryRead(out var queuedMove) && queuedMove is NativeTownPositionPublication,
            "a new movement is queued after the peer reenters");
        source.UpdateLocation(17, 3, true, false);
        Check(!peer.CanReceive((NativeTownPositionPublication)queuedMove!), "departed sender movement cannot be delivered late");
        source.UpdateLocation(17, 3, false, true);
        source.PublishTownPosition(body);
        Check(!sameArea.Reader.TryRead(out _), "a private gate has no public position recipients");
        source.UpdateLocation(17, 3, false, false);
        peer.UpdateLocation(17, 5, false, false); sessions.PublishVisibleValues(1, 101, body);
        Check(!sameArea.Reader.TryRead(out _) && !otherArea.Reader.TryRead(out _),
            "moving a peer to another area removes it from future visibility broadcasts");
        source.UpdateLocation(17, 4, false, false); sessions.PublishVisibleValues(1, 101, body);
        Check(otherArea.Reader.TryRead(out var movedAreaPublication)
            && movedAreaPublication is NativeWorldVisibilityPublication movedAreaVisible
            && movedAreaVisible.Body.AsSpan().SequenceEqual(body),
            "moving the source publishes visibility only to the new area's members");
        source.UpdateLocation(17, 3, false, true); sessions.PublishVisibleValues(1, 101, body);
        Check(!sameArea.Reader.TryRead(out _), "native town gate-area visibility change is sent only to the source user");

        var pvpSessions = new NativeWorldSessions();
        var pvpOtherArea = System.Threading.Channels.Channel.CreateUnbounded<NativeDungeonPublication>();
        using var pvpSource = pvpSessions.ForConnection(Guid.NewGuid(), 3, 13, true,
            System.Threading.Channels.Channel.CreateUnbounded<NativeDungeonPublication>().Writer);
        using var pvpPeer = pvpSessions.ForConnection(Guid.NewGuid(), 3, 13, true, pvpOtherArea.Writer);
        Check(pvpSource.TrySelect(11, 111, 17, 3) && pvpPeer.TrySelect(12, 121, 17, 9), "PvP visibility fixture owns two accounts");
        pvpSource.UpdateLocation(17, 3, false, false); pvpPeer.UpdateLocation(17, 9, false, false);
        pvpSessions.PublishVisibleValues(11, 111, body);
        Check(pvpOtherArea.Reader.TryRead(out var pvpPublication)
            && pvpPublication is NativeWorldVisibilityPublication pvpVisible
            && pvpVisible.Body.AsSpan().SequenceEqual(body),
            "native PvP visibility updates broadcast across the channel rather than town areas");
        pvpSource.UpdateChannelType(false);
        pvpSessions.PublishVisibleValues(11, 111, body);
        Check(!pvpOtherArea.Reader.TryRead(out _),
            "players on different channel types during a resource reload do not exchange visibility updates");
        pvpPeer.UpdateChannelType(false);
        pvpSessions.PublishVisibleValues(11, 111, body);
        Check(!pvpOtherArea.Reader.TryRead(out _),
            "the updated town channel type restores the town-area broadcast boundary");
    }
    private static byte[] Tail(byte[] fields, int count) => fields.Concat(Enumerable.Repeat((byte)0xA5, count)).ToArray();
    private static byte[] DieMonster(ushort uid)
    {
        using var w = new PacketWriter();
        w.U16(uid); w.U16(1); w.Zeros(8); w.U32(1); w.U32(1); w.Byte(0);
        w.U16(455); w.U16(237); w.Zeros(4); w.U16(0); w.Byte(0); w.Zeros(8); w.Zeros(14);
        return Tail(w.ToArray(), 5);
    }
    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native encrypted loopback selftest failed: " + operation);
    }
}
