using System.Net.Sockets;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeNetworkTutorialModeSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log = new StringWriter();
        string ReadLog() { lock (log) return log.ToString(); }
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));

        foreach (byte job in new byte[] { 9, 10 })
        {
            string login = $"wiremode{job}";
            var account = store.Login(login, 20, 1);
            if (store.Create(account, System.Text.Encoding.ASCII.GetBytes($"ModeJob{job}"), templates[job]) != 0)
                throw new InvalidDataException($"Could not create isolated initial tutorial job {job}.");

            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            await client.Login(login);
            await client.Select();
            await client.Send(15, []);
            await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);

            using (var select = new PacketWriter())
            {
                select.U16(checked((ushort)NativeTutorial.DungeonIdFor(job)));
                select.Byte(0); select.Byte(4); select.Byte(0);
                await client.Send(16, select.ToArray());
            }

            NativePacket startMap;
            try { startMap = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP); }
            catch (Exception error) when (error is OperationCanceledException or IOException or InvalidDataException or SocketException)
            {
                throw new InvalidDataException($"Initial tutorial CMD16 mode4 did not start job {job}; packets={string.Join(',', client.Seen.Select(packet => $"{packet.Class}/{packet.Id}"))}; log={ReadLog()}", error);
            }
            await client.Send(439, []);
            Check((await client.ReadUntil(1, 439)).Body[0] == 1, "session processed the map start");
            string trace = ReadLog();
            Check(startMap.Body.Length != 0
                && client.Seen.Any(packet => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_INFO)
                && client.Seen.Any(packet => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE)
                && trace.Contains($"normalized initial mode=4 uid={account.Id} job={job} ")
                && trace.Contains($"TUTORIAL_DUNGEON started uid={account.Id} "),
                $"encrypted first-run CMD16 mode4 normalizes and starts the matching dedicated tutorial for job {job}");
        }

        Console.WriteLine("PASS encrypted first-run tutorial CMD16 mode4 normalization for jobs 9 and 10");
    }

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native tutorial mode network selftest failed: " + operation);
    }
}
