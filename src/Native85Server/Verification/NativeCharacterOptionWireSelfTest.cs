using System.Buffers.Binary;
using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

/// <summary>Per-character option restore/save through the actual encrypted TCP owner.</summary>
internal static class NativeCharacterOptionWireSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var globals = NativeGlobalTutorialCatalog.For(archive);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));

        foreach (byte job in templates.Keys.Order())
        {
            string login = $"option-wire-{job}";
            var account = store.Login(login, 20, 1);
            foreach (char suffix in new[] { 'A', 'B' })
                Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"OptionJ{job}{suffix}"), templates[job]) == 0,
                    $"job {job}: create isolated per-character option fixture {suffix}");
            var roles = store.Characters(account.Id).OrderBy(role => role.Slot).ToArray();
            store.SaveGameEtcOptions(account.Id, NativeGameOptionPackets.Defaults(), roles[0].Id);
            foreach (var role in roles) _ = store.LoadCharacter(account.Id, role.Id, templates[job], archive);
            bool global = globals.TryGet(job, out var globalDefinition);
            if (global) _ = store.SetTutorialFlag(account.Id, roles[0].Id, 31);
            byte[] expected = NativeCharacterOptionPackets.Defaults();
            // These are option IDs, including possible temporary preview
            // skills; saving them must never grant a real skill or a level.
            BinaryPrimitives.WriteUInt16LittleEndian(expected.AsSpan(256), 221);
            BinaryPrimitives.WriteUInt16LittleEndian(expected.AsSpan(384), 222);
            expected[9] = job;

            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            try
            {
                await client.Login(login);
                await Select(0, NativeCharacterOptionPackets.Defaults());
                await client.Send(15, []);
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
                using (var select = new PacketWriter())
                {
                    select.U16(checked((ushort)(global ? globalDefinition!.DungeonId : NativeTutorial.DungeonIdFor(job))));
                    select.Byte(0); select.Byte(0); select.Byte(0);
                    await client.Send(16, select.ToArray());
                }
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
                await Barrier(client);
                string before = CharacterState(roles[0].Id);

                int first = client.Seen.Count;
                await client.Send(445, Save(expected));
                await client.Send(445, Save(expected));
                await Barrier(client);
                CheckSaveOutput(client.Seen.Skip(first), job);
                Check(store.LoadCharacterOption(account.Id, roles[0].Id).AsSpan().SequenceEqual(expected)
                    && before == CharacterState(roles[0].Id),
                    $"job {job}: both tree lock lists persist without replacing the active tutorial preview or real character");

                foreach (byte[] malformed in new byte[][] { [], [1, 2, 0, 0], [0, 2, 0, 0, 7] })
                {
                    first = client.Seen.Count;
                    await client.Send(445, malformed);
                    await Barrier(client);
                    CheckSaveOutput(client.Seen.Skip(first), job);
                    Check(store.LoadCharacterOption(account.Id, roles[0].Id).AsSpan().SequenceEqual(expected)
                        && before == CharacterState(roles[0].Id),
                        $"job {job}: invalid or truncated CMD445 cannot mutate options or terminate its encrypted session");
                }

                await ReturnToSelection(client);
                await Select(0, expected);
                await ReturnToSelection(client);
                await Select(1, NativeCharacterOptionPackets.Defaults());
                Check(store.LoadCharacterOption(account.Id, roles[1].Id).All(value => value == 0xff),
                    $"job {job}: another character does not inherit either skill-tree lock list");
                await ReturnToSelection(client);
                await Select(0, expected);
                var reopened = new LocalStore(database);
                Check(reopened.LoadCharacterOption(account.Id, roles[0].Id).AsSpan().SequenceEqual(expected)
                    && before == CharacterState(roles[0].Id),
                    $"job {job}: database reopen retains opaque options while level, equipment, skills and quests remain real");
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
            {
                throw new InvalidDataException($"CharacterOption wire selftest failed job={job}; "
                    + $"packets={string.Join(',', client.Seen.Select(packet => $"{packet.Class}/{packet.Id}"))}; log={log}", error);
            }

            string CharacterState(int character) => JsonSerializer.Serialize(store.LoadCharacter(account.Id, character, templates[job], archive));

            async Task Select(byte slot, byte[] option)
            {
                int first = client.Seen.Count;
                await client.Send(4, [slot]);
                Check((await client.ReadUntil(1, 4)).Body[0] == 1, $"job {job}: select actual option owner slot {slot}");
                await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_CHARACTER_OPTION);
                await Barrier(client);
                var selected = client.Seen.Skip(first).ToArray();
                int ack = Array.FindIndex(selected, packet => packet.Class == 1 && packet.Id == 4);
                int entry = Array.FindIndex(selected, packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_GAMEWORLD_COMPLETE);
                int restore = Array.FindIndex(selected, packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_CHARACTER_OPTION);
                Check(ack >= 0 && entry > ack && restore > entry,
                    $"job {job}: CMD4/world entry completes before NOTI390");
                int qp = Array.FindIndex(selected, packet => packet.Class == 0 && packet.Id == 348);
                int grow = Array.FindIndex(selected, packet => packet.Class == 0 && packet.Id == 446);
                int visible = Array.FindIndex(selected, packet => packet.Class == 0 && packet.Id == 356);
                ushort uid = BinaryPrimitives.ReadUInt16LittleEndian(selected[ack].Body.AsSpan(9));
                Check(qp > entry && grow == qp + 1 && visible == grow + 1 && visible < restore
                    && selected[grow].Body[0] == (slot == 0 ? 1 : 0)
                    && BinaryPrimitives.ReadUInt16LittleEndian(selected[visible].Body) == uid
                    && selected[visible].Body[2] == (slot == 0 ? 3 : 1),
                    $"job {job}: entry restores the selected character's QP and appearance in native order");
                var notification = selected[restore];
                Check(BinaryPrimitives.ReadUInt32LittleEndian(notification.Body) == NativeCharacterOptionPackets.Capacity
                    && notification.Body.AsSpan(4, NativeCharacterOptionPackets.Capacity).SequenceEqual(option),
                    $"job {job}: NOTI390 restores exactly this character's 512 option bytes");
            }
        }
        Console.WriteLine("PASS encrypted per-character NOTI390 defaults/ordering, CMD445 two-tree option persistence, malformed/replay handling, character switching and tutorial preview isolation for all 12 jobs");
    }

    private static byte[] Save(byte[] value)
    {
        using var packet = new PacketWriter(); packet.U32(checked((uint)value.Length)); packet.Bytes(value); return packet.ToArray();
    }
    private static async Task ReturnToSelection(NativeNetworkRecoverySelfTest.Client client)
    { await client.Send(7, []); Check((await client.ReadUntil(1, 7)).Body[0] == 1, "native same-session return to selection"); }
    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
    { await client.Send(439, []); Check((await client.ReadUntil(1, 439)).Body[0] == 1, "ordered encrypted session remains usable"); }
    private static void CheckSaveOutput(IEnumerable<NativePacket> output, byte job)
        => Check(!output.Any(packet => packet.Class == 1 && packet.Id == 445
            || packet.Class == 0 && packet.Id is (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO
                or (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST or (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO
                or (ushort)NotificationType.ENUM_NOTIPACKET_CHARACTER_OPTION),
            $"job {job}: save has no fabricated ACK, full state refresh or reflected option packet");
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native CharacterOption wire selftest failed: " + operation); }
}
