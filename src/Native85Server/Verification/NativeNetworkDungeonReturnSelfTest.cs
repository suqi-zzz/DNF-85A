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
                    ushort y = checked((ushort)completed.Owner.State.Y);
                    byte direction = completed.Owner.State.Direction == 0 ? (byte)1 : (byte)0;
                    using (var position = new PacketWriter())
                    {
                        position.U16(x); position.U16(y); position.Byte(direction); position.U16(0xC132);
                        await client.Send(35, position.ToArray());
                    }
                    var moved = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_POSITION);
                    var persisted = store.LoadCharacter(completed.Account.Id, completed.Owner.Character.Id, templates[job], archive);
                    Check(moved.Body.AsSpan(0, 9).SequenceEqual(new byte[]
                        { (byte)uid, (byte)(uid >> 8), (byte)x, (byte)(x >> 8), (byte)y, (byte)(y >> 8), direction, 0x32, 0xC1 })
                        && persisted.State.X == x && persisted.State.Y == y && persisted.State.Direction == direction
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
