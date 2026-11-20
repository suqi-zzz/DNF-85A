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
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
            {
                throw new InvalidDataException($"Opening quest wire selftest failed job={job} quest={questId}; "
                    + $"packets={string.Join(',', client.Seen.Select(packet => $"{packet.Class}/{packet.Id}"))}; log={log}", error);
            }
            LoadedCharacter Load() => store.LoadCharacter(account.Id, role.Id, templates[job], archive);
        }
        Console.WriteLine("PASS encrypted all-12-job PVF opening quest at tutorial level2: accept, meet-NPC trigger, claim, replay rejection and persistent reselection");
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
