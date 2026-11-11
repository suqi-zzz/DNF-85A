using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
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
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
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
        Directory.CreateDirectory(directory);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var account = store.Login("wire-foundation", 20, 1);
        Check(store.Create(account, "WireGirl"u8.ToArray(), templates[11]) == 0, "create isolated protocol fixture");
        var character = store.Characters(account.Id).Single();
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
        var questTime = new ManualQuestTime();
        await using var host = new ServerHost(archive, directory, log, questTime);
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
            await ReadUntil(0, 1); // actual native hello; keys are process-local test material
            using (var login = new PacketWriter())
            {
                login.U32(0);
                login.Ascii("1?127.0.0.1?7001?wire-foundation?0?1?0?0?20?1?0?0?0?0?0?47316030");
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
            if (questActionGateOnly)
            {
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
            int beforeQuestNotify = receivedPackets.Count;
            using (var questNotify = new PacketWriter())
            {
                questNotify.Byte(5);
                foreach (uint questId in questNotifyIds.Take(5)) questNotify.U32(questId);
                await Send(504, Tail(questNotify.ToArray(), 11));
            }
            await Send(439, []);
            Check((await ReadUntil(1, 439)).Body[0] == 1
                && !receivedPackets.Skip(beforeQuestNotify).Any(packet => packet.Class == 1 && packet.Id == 504)
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.QuestNotify.SequenceEqual(questNotifyIds),
                "encrypted CMD504 silently saves the native quest-notify slots with an ordered session fence");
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
            Check(emoticonAck.Body[0] == 1 && !emoticonNoticeBeforeAck
                && changedEmoticons.Body.Length == 208
                && BinaryPrimitives.ReadUInt16LittleEndian(changedEmoticons.Body.AsSpan(148)) == 42
                && BinaryPrimitives.ReadInt32LittleEndian(changedEmoticons.Body.AsSpan(150)) == emoticonText.Length
                && changedEmoticons.Body.AsSpan(154, emoticonText.Length).SequenceEqual(emoticonText)
                && persistedEmoticons.Length == 528
                && new LocalStore(Path.Combine(directory, "native85.db")).LoadChatEmoticons(account.Id).SequenceEqual(persistedEmoticons),
                "encrypted CMD470 commits the 528-byte account config, ACKs before NOTI411 and restores edited text");
            using (var invalidEmoticonSave = new PacketWriter())
            {
                invalidEmoticonSave.U16(25);
                await Send(470, Tail(invalidEmoticonSave.ToArray(), 14));
            }
            await Send(439, []); await ReadUntil(1, 439);
            Check(store.LoadChatEmoticons(account.Id).SequenceEqual(persistedEmoticons),
                "malformed CMD470 is rejected without changing saved config or closing the verified connection");
            short[] changedGameOptions = store.LoadGameEtcOptions(account.Id); changedGameOptions[1] = 0;
            int beforeGameOptionChange = receivedPackets.Count;
            using (var gameOptions = new PacketWriter())
            {
                gameOptions.I32(NativeGameOptionPackets.PayloadBytes);
                foreach (short value in changedGameOptions) gameOptions.U16(unchecked((ushort)value));
                await Send(197, gameOptions.ToArray());
            }
            await Send(439, []); await ReadUntil(1, 439);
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
            byte[] hotkeyText = System.Text.Encoding.ASCII.GetBytes("I01\t42\n");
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
            Check(await SelectCharacter() == worldUid, "world UID remains owned by this connection");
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
            await Send(28, Tail([0, 0, 198], 13));
            var movedSkillAck = await ReadUntil(1, 28);
            var movedSkillNotice = await ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO);
            Check(movedSkillAck.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 1, 255, 0, 198 })
                && ReadSkillSlot(movedSkillNotice.Body, quickSkill) == 198
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Skills.Single(skill => skill.Id == quickSkill).Slot == 198,
                "actual encrypted CMD28 immediately publishes its new quickbar slot to the client and persistence");
            await Send(28, Tail([0, 198, 0], 13));
            var restoredSkillAck = await ReadUntil(1, 28);
            var restoredSkillNotice = await ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO);
            Check(restoredSkillAck.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 1, 255, 198, 0 })
                && ReadSkillSlot(restoredSkillNotice.Body, quickSkill) == 0,
                "the native skill notification restores the original slot before the tutorial begins");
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

            using (var upgrade = new PacketWriter())
            {
                upgrade.Byte(0); upgrade.U16(11); upgrade.U32((uint)weaponId);
                upgrade.U16(3); upgrade.U16(ushort.MaxValue); upgrade.I32(0);
                await Send(80, Tail(upgrade.ToArray(), 1));
            }
            Check((await ReadUntil(1, 80)).Body.AsSpan(0, 4).SequenceEqual(new byte[] { 0, 0, 19, 0 })
                && store.LoadCharacter(account.Id, character.Id, templates[11], archive).State.Items
                    .Single(item => item.Location == "equipment" && item.Slot == 11).Attributes == 0,
                "encrypted CMD80 refuses to claim reinforcement success without the native penalty/material owner");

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
            byte[] cooldownNotice = StackableUsePackets.CoolTimeNotification(maintainedOwner.State.CoolTimeItems,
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
            await ReadUntil(0, 2);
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
            ushort bossUid = 0; int bossId = 0;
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
                    if (monster.Kind == 3) { bossUid = monsterUid; bossId = monster.Id; }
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
                boss.U16((ushort)bossId); boss.U16(bossUid); boss.U32(0x12345678);
                await Send(117, Tail(boss.ToArray(), 8));
            }
            var bossAck = await ReadUntil(0, 115);
            Check(bossAck.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 1, 1 })
                && BinaryPrimitives.ReadUInt16LittleEndian(bossAck.Body.AsSpan(2)) == bossUid,
                "CMD117 acknowledges only the actual dead boss UID");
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
            int afterCompletedCharacterEntry = receivedPackets.Count;
            await Send(15, []);
            await Send(16, Tail([0xB2, 0x0D, 0, 0, 0], 11)); // native GlobalTutorial dungeon 3506
            var completedIntroductionAck = await ReadUntil(1, 16);
            Check(completedIntroductionAck.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 })
                && !receivedPackets.Skip(afterCompletedCharacterEntry).Any(packet => packet.Class == 0 && packet.Id == 27),
                "completed introduction does not reopen the ordinary tutorial selector and rejects GlobalTutorial 3506");
            await ReadUntil(0, 24);
            var restoredTownState = await ReadUntil(0, 3);
            var restoredFatigue = await ReadUntil(0, 36);
            var restoredFatigueAcceleration = await ReadUntil(0, 487);
            var restoredCharacterInfo = await ReadUntil(0, 2);
            bool townStateRestored = restoredTownState.Body.Length >= 4 && restoredTownState.Body[3] == 0
                && BinaryPrimitives.ReadUInt16LittleEndian(restoredTownState.Body.AsSpan(1)) == worldUid;
            bool fatigueRestored = restoredFatigue.Body.AsSpan(0, 8).SequenceEqual(new byte[] { 0, 0, 156, 0, 0, 0, 0, 0 });
            Check(townStateRestored && fatigueRestored && restoredFatigueAcceleration.Body.AsSpan(0, 3).SequenceEqual(new byte[] { 0, 0, 0 })
                && restoredCharacterInfo.Body.Length > 0 && ReadLog().Contains("reason=unsupported-dungeon"),
                $"unsupported post-introduction dungeon request restores town USER_STATE0, fatigue, acceleration and USERINFO; state={Convert.ToHexString(restoredTownState.Body)} fatigue={Convert.ToHexString(restoredFatigue.Body)}");
            await Send(439, []);
            await ReadUntil(1, 439);
            await Send(7, []); await ReadUntil(1, 7);
            await SelectCharacter(1);
            Check(ReadLog().Contains("SECURITY_STATUS account=1 status=7")
                && ReadLog().Contains("CHARACTER_STATISTIC account=1"), "native telemetry readers retain their actual records");
            using (var position = new PacketWriter())
            {
                position.U16(480); position.U16(240); position.Byte(1); position.U16(0xCAFE);
                await Send(35, Tail(position.ToArray(), 9));
            }
            var positionNotice = await ReadUntil(0, 22);
            Check(positionNotice.Body.AsSpan(0, 9).SequenceEqual(new byte[] {
                (byte)worldUid, (byte)(worldUid >> 8), 0xE0, 1, 240, 0, 1, 0xFE, 0xCA }),
                "town position broadcasts actual UID, coordinates, direction and native context");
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
            Check(await SelectCharacter(1) == worldUid
                && store.LoadCharacter(account.Id, positioned.Character.Id, templates[11], archive).State.Area == 0,
                "reselecting a moved character restores its normal area instead of forcing the creation gate");
            await MoveArea(1, 0, 20, 30);
            Check((await ReadUntil(1, 36)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 0, 7, 1 }),
                "the job-specific PVF quest prerequisite prevents entering a locked town");
            await MoveArea(17, 254, 20, 30);
            Check((await ReadUntil(1, 36)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 0, 21, 0 })
                && store.LoadCharacter(account.Id, positioned.Character.Id, templates[11], archive).State.Area == 0,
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
            string beforeFailedReward = JsonSerializer.Serialize(store.LoadCharacter(account.Id, rewardOwner, templates[11], archive));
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
            Check(finishAck.Body[0] == 1 && finishAck.Body[3] == 4 && finishAck.Body[9] == 3,
                "actual CMD34 awards the real first-quest equipment and two stackables");
            var rewardedBoots = store.LoadCharacter(account.Id, store.Characters(account.Id)[1].Id, templates[11], archive)
                .State.Items.Single(item => item.ItemId == 100260012);
            Check(rewardedBoots.Identity != null
                && BinaryPrimitives.ReadInt32LittleEndian(finishAck.Body.AsSpan(10 + 2 * 17 + 6)) == rewardedBoots.AdditionalInfo,
                "encrypted quest dispatch publishes the real newly created equipment seed and persists its identity");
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
            await Send(8, Tail([255, 255, 2], 13)); await ReadUntil(0, 2);
            Check(await SelectCharacter(checked((byte)collectionRole.Slot)) == worldUid,
                "native roster refresh binds the isolated collection fixture to the same authenticated account");
            var beforeLearning = store.LoadCharacter(account.Id, collectionRole.Id, templates[0], archive);
            var wireSkills = NativeSkillCatalog.For(archive);
            var beforeSkill = beforeLearning.State.Skills.First(owned =>
            {
                var definition = wireSkills.Get(0, owned.Id);
                return definition.Active && definition.Learning.CanLearn(beforeLearning.Character.Level, 0, 0, owned.Level + 1)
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
            await Send(29, Tail([0, 1, beforeSkill.Id, 0, 1], 11)); await ReadUntil(1, 29);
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
                if (cls == 0 && command is 2 or 9 or 87)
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
                    short[] currentOptions = store.LoadGameEtcOptions(account.Id);
                    byte expectedVisible = (byte)(NativeGameOptionPackets.CharacterBaseVisible
                        | (NativeGameOptionPackets.GrowAvatarVisible(currentOptions)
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
            await Send(19, Tail(move.ToArray(), 8));
            var ack = await ReadUntil(1, 19);
            Check(ack.Body[0] == 1 && ack.Body[1] == sourceSpace
                && BinaryPrimitives.ReadUInt16LittleEndian(ack.Body.AsSpan(2)) == sourceSlot
                && ack.Body[8] == destinationSpace
                && BinaryPrimitives.ReadUInt16LittleEndian(ack.Body.AsSpan(9)) == destinationSlot,
                "native CMD19 ACK shape");
            await ReadUntil(0, 13); await ReadUntil(0, 2);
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

    private static int ReadSkillSlot(byte[] body, byte skillId)
    {
        var reader = new PacketReader(body);
        int slot = -1;
        for (int tree = 0; tree < 2; tree++)
        {
            _ = reader.U16();
            int count = reader.Byte();
            for (int index = 0; index < count; index++)
            {
                byte currentSlot = reader.Byte(); byte currentId = reader.Byte();
                _ = reader.Byte(); _ = reader.Byte();
                if (currentId == skillId) slot = currentSlot;
            }
        }
        _ = reader.U16(); _ = reader.U16(); reader.EndWithCipherTail();
        return slot;
    }

    private static (int ShopId, int ItemId) FirstOrdinaryShopGood(NativePvfArchive archive)
    {
        var shops = NativeNpcShopCatalog.For(archive);
        var items = NativeItemCatalog.For(archive);
        foreach (var shop in shops.Shops.Values.OrderBy(shop => shop.Id))
        foreach (int itemId in shop.Items)
        {
            try
            {
                var item = items.Get(itemId);
                if (!item.Stackable || item.InventoryCategory != 2 || item.Price < 0 || item.CashPrice != 0
                    || item.WinPointPrice != 0 || item.FinishPointPrice != 0 || item.NeedMaterialId != -1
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
