using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

/// <summary>CMD48 changes one persisted durability value and never replaces a client's tutorial preview.</summary>
internal static class NativeEquipmentUseWireSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(240));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        var globals = NativeGlobalTutorialCatalog.For(archive);

        foreach (byte job in templates.Keys.Order())
        {
            await Exercise(job, false, NativeTutorial.DungeonIdFor(job));
            if (globals.TryGet(job, out var global)) await Exercise(job, true, global.DungeonId);
        }
        Console.WriteLine("PASS encrypted CMD48 ACK-only durability persistence, repeated use/exhaustion and no full preview refresh for all 12 initial and every PVF-configured GlobalTutorial job");

        async Task Exercise(byte job, bool global, int dungeon)
        {
            string login = $"equip-use-{job}-{(global ? "g" : "i")}";
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"UseJ{job}{(global ? "G" : "I")}"), templates[job]) == 0,
                $"create isolated CMD48 fixture job {job}, global={global}");
            var character = store.Characters(account.Id).Single();
            var loaded = store.LoadCharacter(account.Id, character.Id, templates[job], archive);
            if (global) Check(store.SetTutorialFlag(account.Id, character.Id, 31).Changed,
                $"explicit isolated introduction-complete prerequisite job {job}");

            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            try
            {
                await client.Login(login); await client.Select();
                await client.Send(15, []);
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
                using (var selection = new PacketWriter())
                {
                    selection.U16(checked((ushort)dungeon)); selection.Byte(0); selection.Byte(0); selection.Byte(0);
                    await client.Send(16, selection.ToArray());
                }
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
                await client.Send(37, new byte[8]);
                await client.ReadUntil(1, 37);
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING);

                loaded = store.LoadCharacter(account.Id, character.Id, templates[job], archive);
                var weapon = loaded.State.Items.Single(item => item.Location == "equipment" && item.Slot == 11);
                int startingDurability = weapon.Durability;
                Check(startingDurability > 1 && !weapon.Stackable,
                    $"job {job}: actual starting weapon supports repeated native durability use");

                // Each request is a genuine use, not an idempotent retry. The
                // native owner consumes one durability and returns only its
                // command ACK; a full USERINFO would replace local level85,
                // class/equipment/skill previews owned by GlobalTutorial.
                for (int use = 1; use <= startingDurability; use++)
                {
                    int beforePackets = client.Seen.Count;
                    await client.Send(48, [11, 0xA7, 0xA7, 0xA7, 0xA7, 0xA7, 0xA7, 0xA7]);
                    var ack = await client.ReadUntil(1, 48);
                    Check(ack.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 1, 11 }),
                        $"job {job}, global={global}: CMD48 successful use {use} acknowledges its actual slot");
                    await Barrier(client);
                    CheckNoRefresh(client.Seen.Skip(beforePackets), job, global);
                    VerifyStored(startingDurability - use);
                }

                for (int replay = 0; replay < 2; replay++)
                {
                    int beforePackets = client.Seen.Count;
                    await client.Send(48, [11]);
                    var exhausted = await client.ReadUntil(1, 48);
                    Check(exhausted.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 11 }),
                        $"job {job}, global={global}: exhausted weapon cannot decrement below zero");
                    await Barrier(client);
                    CheckNoRefresh(client.Seen.Skip(beforePackets), job, global);
                    VerifyStored(0);
                }

                void VerifyStored(int remaining)
                {
                    var current = store.LoadCharacter(account.Id, character.Id, templates[job], archive);
                    var currentWeapon = current.State.Items.Single(item => item.Location == "equipment" && item.Slot == 11);
                    Check(currentWeapon.Durability == remaining,
                        $"job {job}, global={global}: actual SQLite durability equals {remaining}");
                    var normalized = current.State with
                    {
                        Items = current.State.Items.Select(item => item == currentWeapon
                            ? item with { Durability = startingDurability } : item).ToArray()
                    };
                    Check(JsonSerializer.Serialize(current.Character) == JsonSerializer.Serialize(loaded.Character)
                        && JsonSerializer.Serialize(normalized) == JsonSerializer.Serialize(loaded.State),
                        $"job {job}, global={global}: CMD48 preserves level, advance, equipment identity, avatar, skills, quests and every unrelated stored field");
                }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
            {
                throw new InvalidDataException($"Native equipment-use network selftest failed job={job} global={global}; "
                    + $"packets={string.Join(',', client.Seen.Select(packet => $"{packet.Class}/{packet.Id}"))}; log={log}", error);
            }
        }
    }

    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
    {
        await client.Send(439, []);
        Check((await client.ReadUntil(1, 439)).Body[0] == 1, "ordered same-session command barrier");
    }

    private static void CheckNoRefresh(IEnumerable<NativePacket> packets, byte job, bool global)
        => Check(!packets.Any(packet => packet.Class == 0 && packet.Id is
                (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO or
                (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO or
                (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST or
                (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST),
            $"job {job}, global={global}: CMD48 success/error emits no full USERINFO/inventory/skills/quests refresh");

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native equipment-use wire selftest failed: " + operation);
    }
}
