using System.Buffers.Binary;
using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

/// <summary>Every class's PVF opening quest through the real encrypted dispatcher.</summary>
internal static class NativeOpeningQuestWireSelfTest
{
    private sealed class QuestClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        internal void Advance() => _timestamp += TimeSpan.FromSeconds(2).Ticks;
    }

    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var quests = NativeQuestCatalog.Load(archive);
        var openings = NativeInitialQuestCatalog.For(quests);
        var clock = new QuestClock();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log, clock,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));

        foreach (byte job in templates.Keys.Order())
        {
            string login = $"opening-wire-{job}";
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"OpeningJ{job}"), templates[job]) == 0,
                $"job {job}: create isolated opening-quest owner");
            var role = store.Characters(account.Id).Single();
            _ = Load();
            // This isolated fixture represents the legitimate second-room
            // upgrade. Use its actual native EXP/SP transaction and each
            // class's own room instead of inventing level2 statistics.
            var upgraded = store.TutorialLevelUp(account.Id, role.Id, templates[job], archive,
                NativeTutorial.LevelUpMapIdFor(job));
            Check(upgraded.Character.Level == 2, $"job {job}: fixture uses the real tutorial level2 upgrade");
            _ = store.SetTutorialFlag(account.Id, role.Id, 31);
            ushort questId = checked((ushort)(openings.ForJob(job)
                ?? throw new InvalidDataException($"Native job {job} lacks its opening quest.")));
            var definition = quests.Find(questId)!;
            foreach (byte exitFlag in new byte[] { 31, 77 })
                await VerifyInterruptedIntroduction(job, questId, exitFlag);
            await VerifyManualExit(job, questId);
            Check(definition.TriggerType == "[meet npc]" && definition.Conditions.SequenceEqual(new[] { 2 })
                && definition.NpcIndex == 2 && definition.InitialTrigger() == 1,
                $"job {job}: its actual PVF opening task is the Seria meet-NPC condition");

            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            try
            {
                await client.Login(login); await client.Select(); await Barrier(client);
                var candidate = client.Seen.Last(packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST);
                Check(Acceptable(candidate).Contains(questId) && Load().State.ActiveQuests.Length == 0,
                    $"job {job}: level2 post-tutorial entry offers the correct task without fabricating acceptance");

                await client.Send(31, Action(31, questId));
                var accepted = await client.ReadUntil(1, 31);
                Check(accepted.Body.Length >= 8 && accepted.Body[0] == 1
                    && BinaryPrimitives.ReadUInt16LittleEndian(accepted.Body.AsSpan(1)) == questId
                    && BinaryPrimitives.ReadInt32LittleEndian(accepted.Body.AsSpan(3)) == 1
                    && Load().State.ActiveQuests.Single() is { Slot: 0, Trigger: 1, AcceptedDependencies.Length: 0 } acceptedQuest
                    && acceptedQuest.QuestId == questId,
                    $"job {job}: actual CMD31 accepts its opening task with trigger1");
                await client.Send(31, Action(31, questId));
                Check((await client.ReadUntil(1, 31)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 18 }),
                    $"job {job}: repeated acceptance cannot duplicate the task");

                string beforePremature = JsonSerializer.Serialize(Load());
                await client.Send(34, Action(34, questId));
                Check((await client.ReadUntil(1, 34)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 22 })
                    && beforePremature == JsonSerializer.Serialize(Load()),
                    $"job {job}: untriggered task cannot award rewards or consume the active slot");
                clock.Advance();

                int first = client.Seen.Count;
                await client.Send(33, Action(33, questId));
                var triggered = await client.ReadUntil(1, 33); await Barrier(client);
                Check(triggered.Body.AsSpan(0, 7).SequenceEqual(QuestPackets.ActionResult(33, questId, 0, 0))
                    && Load().State.ActiveQuests.Single() is { Slot: 0, Trigger: 0, AcceptedDependencies.Length: 0 } triggeredQuest
                    && triggeredQuest.QuestId == questId
                    && !client.Seen.Skip(first).Any(packet => packet.Class == 0
                        && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST),
                    $"job {job}: NPC event CMD33 flags0 commits trigger1 to0 and replies without a fabricated quest-list refresh");
                string beforeTriggerReplay = JsonSerializer.Serialize(Load());
                await client.Send(33, Action(33, questId));
                Check((await client.ReadUntil(1, 33)).Body.AsSpan(0, 7).SequenceEqual(triggered.Body.AsSpan(0, 7))
                    && beforeTriggerReplay == JsonSerializer.Serialize(Load()),
                    $"job {job}: repeated meet-NPC event retains trigger0 and cannot award anything");

                var beforeReward = Load();
                int beforeFinish = client.Seen.Count;
                await client.Send(34, Action(34, questId));
                var finished = await client.ReadUntil(1, 34);
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST);
                await Barrier(client);
                var afterReward = Load();
                Check(finished.Body.Length >= 10 && finished.Body[0] == 1
                    && BinaryPrimitives.ReadUInt16LittleEndian(finished.Body.AsSpan(1)) == questId && finished.Body[3] == 4
                    && afterReward.State.ClearedQuests[questId] == 1
                    && afterReward.State.ActiveQuests.All(active => active.QuestId != questId),
                    $"job {job}: independent CMD34 claims the real meet-NPC reward and finishes exactly its own task");
                foreach (var reward in definition.RewardsFor(beforeReward).Where(item => item.ItemId > 0))
                    Check(Count(afterReward, reward.ItemId) - Count(beforeReward, reward.ItemId) == reward.Count,
                        $"job {job}: PVF reward item {reward.ItemId} enters the real inventory once");
                var completion = client.Seen.Skip(beforeFinish).ToArray();
                int ackIndex = Array.FindIndex(completion, packet => packet.Class == 1 && packet.Id == 34);
                int listIndex = Array.FindIndex(completion, packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST);
                Check(ackIndex >= 0 && listIndex > ackIndex,
                    $"job {job}: completion ACK precedes the post-completion NPC candidate list");

                string completed = JsonSerializer.Serialize(afterReward);
                clock.Advance();
                await client.Send(34, Action(34, questId));
                Check((await client.ReadUntil(1, 34)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 22 })
                    && completed == JsonSerializer.Serialize(Load()),
                    $"job {job}: repeated claim cannot repeat EXP, items or completion effects");
                await client.Send(33, Action(33, questId));
                Check((await client.ReadUntil(1, 33)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 22 }),
                    $"job {job}: a completed task cannot be retriggered after its active slot is released");
                await client.Send(7, []); await client.ReadUntil(1, 7);
                await client.Select(); await Barrier(client);
                var reopened = new LocalStore(database).LoadCharacter(account.Id, role.Id, templates[job], archive);
                Check(completed == JsonSerializer.Serialize(reopened)
                    && reopened.State.ActiveQuests.All(active => active.QuestId != questId)
                    && reopened.State.ClearedQuests[questId] == 1,
                    $"job {job}: reselection and database reopen preserve completion without reviving the opening task");
                ushort handIn = job == 11 ? (ushort)4635 : (ushort)101;
                ushort successor = job == 11 ? (ushort)4637 : (ushort)102;
                await VerifyFollowup(client, login, handIn, successor, Load);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
            {
                throw new InvalidDataException($"Opening quest wire selftest failed job={job} quest={questId}: {error.Message}; "
                    + $"packets={string.Join(',', client.Seen.Select(packet => $"{packet.Class}/{packet.Id}"))}; log={log}", error);
            }
            LoadedCharacter Load() => store.LoadCharacter(account.Id, role.Id, templates[job], archive);
        }
        Console.WriteLine("PASS encrypted all-12-job PVF opening quest at tutorial level2: accept, meet-NPC trigger, claim, replay rejection and persistent reselection");

        static async Task EnterFirstRoom(NativeNetworkRecoverySelfTest.Client client, byte job)
        {
            await client.Send(15, []);
            await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
            using var select = new PacketWriter();
            select.U16(checked((ushort)NativeTutorial.DungeonIdFor(job)));
            select.Byte(0); select.Byte(0); select.Byte(0);
            await client.Send(16, select.ToArray());
            await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
        }

        async Task VerifyManualExit(byte job, ushort questId)
        {
            var account = store.Login($"manual-exit-{job}", 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"ManualExit{job}"), templates[job]) == 0,
                $"job {job}: create a fresh character for manual return");
            int id = store.Characters(account.Id).Single().Id;
            var initial = store.LoadCharacter(account.Id, id, templates[job], archive);
            Check(initial.Character.Level == 1 && initial.State.TutorialFlags == 0 && initial.State.ActiveQuests.Length == 0
                && initial.State.ClearedQuests.All(value => value == 0), $"job {job}: start without tutorial or quest history");
            await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
            {
                await client.Login(account.Login);
                await client.Select();
                await EnterFirstRoom(client, job);
                await client.Send(37, new byte[8]);
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING);
                // The normal client sends these requests in order when leaving the first room without a kill.
                await client.Send(42, []);
                await client.Send(143, [31, 0, 0, 0, 1]);
                await client.Send(31, Action(31, questId));
                await client.Send(143, [36, 0, 0, 0, 1]);
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS);
                var accepted = await client.ReadUntil(1, 31);
                await Barrier(client);
                Check(accepted.Body[0] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(accepted.Body.AsSpan(1)) == questId,
                    $"job {job}: accept the opening quest in the same connection as manual return");
            }
            await using var fresh = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            await fresh.Login(account.Login);
            await fresh.Select();
            var saved = new LocalStore(database).LoadCharacter(account.Id, id, templates[job], archive);
            Check(saved.Character.Level == 1 && LocalStore.HasLeftIntroduction(saved.State)
                && saved.State.ActiveQuests.Single() is { Trigger: 1 } active && active.QuestId == questId
                && saved.State.ClearedQuests[questId] == 0, $"job {job}: reselect with the accepted quest and its pending NPC trigger");
            await fresh.Send(33, Action(33, questId));
            Check((await fresh.ReadUntil(1, 33)).Body.AsSpan(0, 7).SequenceEqual(QuestPackets.ActionResult(33, questId, 0, 0)),
                $"job {job}: meet Seria after manual exit and reconnect");
            await fresh.Send(34, Action(34, questId));
            Check((await fresh.ReadUntil(1, 34)).Body[0] == 1, $"job {job}: collect the opening quest reward at level one");
            await Barrier(fresh);
            var completed = new LocalStore(database).LoadCharacter(account.Id, id, templates[job], archive);
            Check(completed.State.ClearedQuests[questId] == 1 && completed.State.ActiveQuests.Length == 0,
                $"job {job}: the reward commits the correct opening quest");
            Console.WriteLine($"PASS job {job}: first-room manual return, immediate quest {questId}, reconnect and claim");
        }

        async Task VerifyInterruptedIntroduction(byte job, ushort questId, byte exitFlag)
        {
            string login = $"intro-exit-{job}-{exitFlag}";
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"Exit{job}F{exitFlag}"), templates[job]) == 0,
                $"create isolated job {job} for introduction flag {exitFlag}");
            var role = store.Characters(account.Id).Single();
            LoadedCharacter Load() => store.LoadCharacter(account.Id, role.Id, templates[job], archive);

            await using (var first = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
            {
                await first.Login(login);
                await first.Select();
                await EnterFirstRoom(first, job);
                await first.Send(143, [1, 0, 0, 0, 0]);
                if (exitFlag == 31) await first.Send(143, [31, 0, 0, 0, 1]);
                await Barrier(first);
            }
            if (exitFlag == 77)
            {
                await using var resumed = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
                await resumed.Login(login);
                await resumed.Select();
                var owner = Load();
                Check(owner.Character.Level == 1 && (owner.State.TutorialFlags & 2) != 0
                    && !LocalStore.HasLeftIntroduction(owner.State) && owner.State.ActiveQuests.Length == 0,
                    $"job {job}: disconnect preserves partial tutorial progress");
                // With only flag 1 in CMD4 the native reader (0x137AD50)
                // sends CMD143(77,1) on selection before another dungeon entry.
                await resumed.Send(143, [77, 0, 0, 0, 1]);
                await Barrier(resumed);
            }
            Check(LocalStore.HasLeftIntroduction(Load().State), $"job {job}: persist exit flag {exitFlag}");
            await using var town = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            await town.Login(login);
            await town.Select();
            var candidate = town.Seen.Last(packet => packet.Class == 0
                && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST);
            Check(Acceptable(candidate).Contains(questId) && Load().State.ActiveQuests.Length == 0,
                $"job {job}: level1 exit flag {exitFlag} offers opening quest {questId} on re-entry");
            await town.Send(31, Action(31, questId));
            Check((await town.ReadUntil(1, 31)).Body[0] == 1 && Load().State.ActiveQuests.Single().QuestId == questId,
                $"job {job}: level1 exit flag {exitFlag} permits ordinary quest acceptance");
            Console.WriteLine($"PASS job {job} level1 exit flag {exitFlag} and fresh login accepts opening quest {questId}");
        }

        async Task VerifyFollowup(NativeNetworkRecoverySelfTest.Client client, string login,
            ushort handIn, ushort successor, Func<LoadedCharacter> load)
        {
            const ushort offers = (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST;
            var quest = quests.Find(handIn)!;
            var next = quests.Find(successor)!;
            Check(quest.TriggerType == "[meet npc]" && quest.TriggerSubtype == -1 && quest.NpcIndex == 2
                && quest.Conditions.SequenceEqual(new[] { next.NpcIndex }),
                $"follow-up {successor} is published by the NPC visited in {handIn}");
            Check(Acceptable(client.Seen.Last(p => p.Class == 0 && p.Id == offers)).Contains(handIn),
                $"post-opening offers include {handIn}");
            await client.Send(31, Action(31, handIn));
            Check((await client.ReadUntil(1, 31)).Body[0] == 1, $"accept quest {handIn}");
            await client.Send(33, Action(33, handIn));
            Check((await client.ReadUntil(1, 33)).Body.AsSpan(0, 7)
                .SequenceEqual(QuestPackets.ActionResult(33, handIn, 0, 0)), $"meet NPC for {handIn}");

            clock.Advance();
            await client.Send(34, Action(34, handIn));
            var reply = await client.ReadUntil(1, 34);
            Check(reply.Body[0] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(reply.Body.AsSpan(1)) == handIn,
                $"turn in quest {handIn}");
            var immediate = Acceptable(await client.ReadUntil(0, offers));
            Check(immediate.Contains(successor) && !immediate.Contains(handIn) && load().State.ClearedQuests[handIn] == 1,
                $"post-ACK list offers {successor} and persists completion of {handIn}");

            await client.DisposeAsync();
            await using var fresh = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            await fresh.Login(login);
            await fresh.Select();
            var restored = Acceptable(fresh.Seen.Last(p => p.Class == 0 && p.Id == offers));
            Check(restored.Contains(successor) && !restored.Contains(handIn), $"fresh login restores offer {successor}");
            await fresh.Send(31, Action(31, successor));
            var accepted = await fresh.ReadUntil(1, 31);
            var saved = load().State;
            Check(accepted.Body[0] == 1 && BinaryPrimitives.ReadUInt16LittleEndian(accepted.Body.AsSpan(1)) == successor
                && saved.ClearedQuests[handIn] == 1
                && saved.ActiveQuests.Any(q => q.QuestId == successor && q.Trigger == next.InitialTrigger()),
                $"fresh connection accepts and saves {successor}");
            Console.WriteLine($"PASS {login} delivered {handIn}, received {successor} after ACK and fresh login, then accepted and persisted it");
        }
    }

    private static int Count(LoadedCharacter owner, int item) => owner.State.Items.Where(value => value.ItemId == item).Sum(value => value.Count);
    private static int[] Acceptable(NativePacket packet)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(packet.Body.AsSpan(1));
        return Enumerable.Range(0, count).Select(index => (int)BinaryPrimitives.ReadUInt16LittleEndian(packet.Body.AsSpan(3 + 2 * index))).ToArray();
    }
    private static byte[] Action(ushort command, ushort quest)
    {
        using var packet = new PacketWriter(); packet.U16(command); packet.U16(quest);
        if (command == 33) packet.Byte(0);
        if (command == 34) { packet.U16(ushort.MaxValue); packet.U16(1); }
        // The live client sends block padding. Nonzero bytes keep the test
        // from accidentally depending on zero-filled transport tails.
        byte[] fields = packet.ToArray();
        return fields.Concat(Enumerable.Repeat((byte)0xA7, (16 - fields.Length % 16) % 16)).ToArray();
    }
    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
    { await client.Send(439, []); Check((await client.ReadUntil(1, 439)).Body[0] == 1, "ordered session response barrier"); }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native opening quest wire selftest failed: " + operation); }
}
