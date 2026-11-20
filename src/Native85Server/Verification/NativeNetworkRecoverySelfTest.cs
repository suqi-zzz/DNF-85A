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

internal static class NativeNetworkRecoverySelfTest
{
    private sealed class ManualTime(long milliseconds) : TimeProvider
    {
        private long _milliseconds = milliseconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Interlocked.Read(ref _milliseconds));
        internal void Advance(long value) => Interlocked.Add(ref _milliseconds, value);
    }
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        await VerifyReadFailureCleanup();
        // Actual TCP/cipher/ServerHost and real SQLite recovery, with explicitly
        // ISOLATED SYNTHETIC accounts, balances, prepared rewards and clock.
        Directory.CreateDirectory(directory); string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database); var template = templates[0]; var factory = new NativeItemFactory(17, 1);
        var boot = factory.CreateDefault(NativeItemCatalog.For(archive).Get(100260012), 1, 9);
        var potion = factory.CreateDefault(NativeItemCatalog.For(archive).Get(8474), 2, 3);
        long start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); var clock = new ManualTime(start);
        (LocalAccount Account, LoadedCharacter Owner) Create(string login, string name, int money)
        {
            var account = store.Login(login, 20, 1); Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), template) == 0, "create isolated network owner");
            var role = store.Characters(account.Id).Single(); var owner = store.LoadCharacter(account.Id, role.Id, template, archive);
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()); db.Open();
            using var command = db.CreateCommand(); command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$character";
            command.Parameters.AddWithValue("$character", role.Id); command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(owner.State with { Money = money }));
            command.ExecuteNonQuery(); return (account, store.LoadCharacter(account.Id, role.Id, template, archive));
        }
        var first = Create("wire-recover-a", "NetRecoverA", 1000); var second = Create("wire-recover-b", "NetRecoverB", 700);
        var run = CompletedLorien(archive); var result = Result(run, archive);
        NativeDungeonMemberPreparation Member(LocalAccount account, LoadedCharacter owner, NativeCardReward reward) =>
            new(account.Id, owner.Character.Id, new(0, 0, 0, new uint[21]), reward, null, new(0, null), 0, 100, 1, new(false, false), false);
        store.PrepareDungeonClear(run, result, archive, templates,
            [Member(first.Account, first.Owner, new(26, boot)), Member(second.Account, second.Owner, new(51, potion)), null, null], start);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log, clock,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        await using var a = await Client.Connect(host, channel, timeout.Token);
        await a.Login("wire-recover-a"); await a.Select();
        await using var b = await Client.Connect(host, channel, timeout.Token);
        await b.Login("wire-recover-b"); await b.Select();
        Check(a.InitialMoney == 1000 && b.InitialMoney == 700, "unexpired pending records do not change initial world balances");

        await using var duplicate = await Client.Connect(host, channel, timeout.Token);
        await duplicate.Login("wire-recover-a"); await duplicate.Send(4, [0]);
        Check((await duplicate.ReadUntil(1, 4)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 19 }),
            "a second connection cannot acquire the same selected account authority");

        byte[] partial = a.Encode(439, []); await a.Write(partial.AsMemory(0, 6));
        clock.Advance(64001);
        var notifications = await Task.WhenAll(a.ReadUntil(0, 14), b.ReadUntil(0, 14));
        Check(Money(notifications[0]) == 1026 && Money(notifications[1]) == 751,
            "one actual party payout is routed to both real selected sessions while a partial TCP header remains in flight");
        Check(store.LoadCharacter(first.Account.Id, first.Owner.Character.Id, template, archive).State.Money == 1026
            && store.LoadCharacter(second.Account.Id, second.Owner.Character.Id, template, archive).State.Money == 751
            && store.PendingDungeonRounds().Count == 0, "network timer recovery commits each real party member once");
        await a.Write(partial.AsMemory(6));
        Check((await a.ReadUntil(1, 439)).Body[0] == 1, "the retained partial frame completes with the original sequence and cipher state after timer publication");
        await b.Send(439, []); Check((await b.ReadUntil(1, 439)).Body[0] == 1, "the other recipient session remains ordered after its queued recovery");
        await a.DisposeAsync();
        await duplicate.Select();
        Check(duplicate.InitialMoney == 1026, "disconnect releases only its selected authority and reconnection loads the actual committed inventory");

        var third = Create("wire-recover-c", "NetRecoverC", 1000); var thirdRun = CompletedLorien(archive);
        store.PrepareDungeonClear(thirdRun, Result(thirdRun, archive), archive, templates,
            [Member(third.Account, third.Owner, new(26, factory.CreateDefault(NativeItemCatalog.For(archive).Get(100260012), 1, 9))), null, null, null], start);
        await using var c = await Client.Connect(host, channel, timeout.Token); await c.Login("wire-recover-c"); await c.Select();
        Check(c.InitialMoney == 1026 && c.Seen.All(packet => packet.Class != 0 || packet.Id != 35),
            "already-expired rewards are recovered before the successful character/world inventory load without replaying quest additions or a result-screen packet");
        await c.Send(439, []); await c.ReadUntil(1, 439);
        Check(store.LoadCharacter(third.Account.Id, third.Owner.Character.Id, template, archive).State.Money == 1026,
            "the queued absolute reconciliation cannot double the recovered balance after initial world synchronization");
        Console.WriteLine("PASS 真实加密TCP选角/空闲到期恢复、半包保留、多成员通知路由、选角唯一归属与重连真实库存；未接普通奖励生成入口");
    }

    private static async Task VerifyReadFailureCleanup()
    {
        var failure = new InvalidDataException("Isolated inbox stream read failed.");
        using var stream = new FailingReadStream(failure);
        await using var inbox = new NativeGameInbox(stream, CancellationToken.None);
        bool reported = false;
        try { _ = await inbox.Next(null).WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (InvalidDataException error) when (ReferenceEquals(error, failure)) { reported = true; }
        Check(reported, "the inbox reports the original stream read failure");
        await inbox.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Check(stream.ReadCalls == 1, "disposing the inbox succeeds without replaying or retrying the failed read");
        Console.WriteLine("PASS inbox disposal completes after reporting a stream read failure once");
    }

    private sealed class FailingReadStream(InvalidDataException failure) : MemoryStream
    {
        internal int ReadCalls { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadCalls++;
            return ValueTask.FromException<int>(failure);
        }
    }

    private static int Money(NativePacket packet)
    {
        Check(packet.Body.Length >= 35 && packet.Body[0] == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(packet.Body.AsSpan(3)) == 0, "recovery update starts with actual currency slot0");
        return BinaryPrimitives.ReadInt32LittleEndian(packet.Body.AsSpan(9));
    }
    private static NativeDungeonResult Result(TutorialRun run, NativePvfArchive archive) =>
        NativeDungeonResult.FromCompletedRun(run, NativeDungeonRankRules.Load(archive), new(0, 0, [(0, 0, 95)], 95, 1, 0, new int[5], 0));
    private static TutorialRun CompletedLorien(NativePvfArchive archive)
    {
        var dungeon = NativeDungeonCatalog.For(archive).Get(1); var maze = dungeon.Mazes.Single();
        var run = new TutorialRun(NativeDungeonSceneLoader.Load(archive, 0, dungeon, maze, (0, 0), (0, 2)),
            1000, monsterDrops: NativeTutorialMonsterDropGenerator.For(archive));
        void Clear()
        {
            run.FinishLoading();
            foreach (ushort uid in run.Current.Monsters.Where(pair => pair.Value.Team == 100).Select(pair => pair.Key).ToArray())
                Check(run.TryKill(new(uid, 0, 0, 0, 0, 0, 0, 0), out _), "complete actual native fixture enemy");
        }
        Clear(); for (byte y = 1; y <= 2; y++) { Check(run.Move(new(0, y, 0)) == 0, "walk actual fixture maze"); Clear(); }
        Check(run.TryComplete(), "network recovery binds real completed-run proof"); return run;
    }

    internal sealed class Client(TcpClient connection, TcpClient peer, Task serving, CancellationToken token) : IAsyncDisposable
    {
        private readonly GameWire _crypto = new(); private ushort _sequence; private bool _disposed;
        internal List<NativePacket> Seen { get; } = [];
        internal Task Serving => serving;
        internal int InitialMoney { get; private set; }
        internal static async Task<Client> Connect(ServerHost host, ChannelDefinition channel, CancellationToken token)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
            var connection = new TcpClient { NoDelay = true };
            try
            {
                await connection.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, token);
                var peer = await listener.AcceptTcpClientAsync(token); peer.NoDelay = true;
                var result = new Client(connection, peer, host.ServeGame(peer, channel, Guid.NewGuid(), token), token);
                await result.ReadUntil(0, 1); return result;
            }
            catch { connection.Dispose(); throw; }
            finally { listener.Stop(); }
        }
        internal byte[] Encode(ushort command, byte[] fields)
        {
            byte[] encrypted = _crypto.Transform(command, fields, false), plain = new byte[encrypted.Length]; fields.CopyTo(plain, 0);
            byte[] checkedBytes = new byte[2 + plain.Length]; BinaryPrimitives.WriteUInt16LittleEndian(checkedBytes, _sequence); plain.CopyTo(checkedBytes, 2);
            byte[] frame = new byte[ClientPacketHeader.Size + encrypted.Length]; frame[0] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1), command); BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(3), (uint)frame.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(7), GameWire.Crc(checkedBytes)); BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(11), _sequence++);
            encrypted.CopyTo(frame, ClientPacketHeader.Size); return frame;
        }
        internal Task Write(ReadOnlyMemory<byte> frame) => connection.GetStream().WriteAsync(frame, token).AsTask();
        internal Task Send(ushort command, byte[] fields) => Write(Encode(command, fields));
        internal async Task Login(string login)
        {
            using var body = new PacketWriter(); body.U32(0);
            body.Ascii($"1?127.0.0.1?7001?{login}?0?1?0?0?20?1?0?0?0?0?0?47316030");
            body.Ascii(""); body.Ascii(""); body.Byte(0); body.U32(8); body.Zeros(8); body.U32(20080418); body.U32(0); body.Byte(1); body.U32(0); body.Byte(0);
            await Send(1, body.ToArray()); Check((await ReadUntil(1, 1)).Body[0] == 1, "actual local login for recovery client");
        }
        internal async Task Select()
        {
            int first = Seen.Count; await Send(4, [0]); var ack = await ReadUntil(1, 4); Check(ack.Body[0] == 1, "actual recovery character selection");
            await ReadUntil(0, 124);
            var inventory = Seen.Skip(first).Single(packet => packet.Class == 0 && packet.Id == 13 && packet.Body[0] == 0);
            InitialMoney = BinaryPrimitives.ReadInt32LittleEndian(inventory.Body.AsSpan(11));
        }
        internal async Task<NativePacket> ReadUntil(byte cls, ushort id)
        {
            for (int count = 0; count < 100; count++)
            {
                byte[] header = new byte[15]; await connection.GetStream().ReadExactlyAsync(header, token);
                int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(3)));
                Check(length is >= 15 and < 1_000_000, "actual recovery server frame length");
                byte[] encrypted = new byte[length - 15]; await connection.GetStream().ReadExactlyAsync(encrypted, token);
                Check(GameWire.Crc(encrypted) == BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(7)), "actual recovery server frame CRC");
                byte packetClass = header[0]; ushort code = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(1));
                byte[] body = packetClass == 0 && code == 1 ? encrypted : _crypto.Transform(code, encrypted, true);
                if (packetClass == 0 && code is 2 or 9 or 87)
                {
                    using var input = new MemoryStream(body); using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                    using var output = new MemoryStream(); zlib.CopyTo(output); body = output.ToArray();
                }
                var packet = new NativePacket(packetClass, code, body); Seen.Add(packet);
                if (packetClass == cls && code == id) return packet;
            }
            throw new InvalidDataException("expected actual recovery server response not received");
        }
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return; _disposed = true; connection.Dispose(); peer.Dispose();
            try { await serving.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
            _crypto.Dispose();
        }
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native network recovery selftest failed: " + operation); }
}
