using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeChannelReadinessSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        Directory.CreateDirectory(directory);
        string live = Path.Combine(directory, "Script.pvf");
        string staged = Path.Combine(directory, "updated.pvf");
        File.Copy(source.Path, live);
        const string resource = "etc/channel_info.etc";
        var existing = ChannelCatalog.Enabled(source);
        int[] newIds = Enumerable.Range(1, 255).Except(existing.Select(channel => channel.ChannelId)).Take(2).ToArray();
        var tokens = source.Tokens(resource);
        int firstRow = Enumerable.Range(0, tokens.Count - 1).Single(index => tokens[index].Text == "[server]"
            && tokens[index + 1].Integer == ChannelCatalog.ActiveServerGroup) + 2;
        int firstNewPort = (existing[0] with { ChannelId = newIds[0] }).Port;
        int secondNewPort = (existing[1] with { ChannelId = newIds[1] }).Port;
        byte[] settings = NativePvfFixture.ChangeToken(source, resource, tokens[firstRow], (uint)newIds[0]);
        settings = NativePvfFixture.ChangeToken(source, resource, tokens[firstRow + 16], (uint)newIds[1], settings);
        NativePvfFixture.Write(source, staged, new Dictionary<string, byte[]> { [resource] = settings });

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        using var log = new ShutdownLog();
        using var archive = new NativePvfArchive(live);
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        archive.Dispose();
        var listeners = new ConcurrentDictionary<int, TcpListener>();
        var firstStagedListener = new TaskCompletionSource<TcpListener>(TaskCreationOptions.RunContinuationsAsynchronously);
        var shutdownBindEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseShutdownBind = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int allowSecondPort = 0;
        int holdOriginalPort = 0;
        Task serving = host.Run(deadline.Token, logicalPort =>
        {
            if (logicalPort == secondNewPort && Volatile.Read(ref allowSecondPort) == 0)
                throw new SocketException((int)SocketError.AddressAlreadyInUse);
            if (logicalPort == existing[0].Port && Volatile.Read(ref holdOriginalPort) != 0)
            {
                shutdownBindEntered.TrySetResult();
                releaseShutdownBind.Task.Wait(deadline.Token);
            }
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listeners[logicalPort] = listener;
            if (logicalPort == firstNewPort) firstStagedListener.TrySetResult(listener);
            return listener;
        });
        try
        {
            await WaitForLog("PVF_ACTIVE generation=1 ");
            int discoveryPort = Port(listeners[ServerHost.ChannelPort]);
            Check(await ReplyType(discoveryPort, 1) == 3, "baseline list is served after startup binds");
            File.Move(staged, live, true);
            string bindError = new SocketException((int)SocketError.AddressAlreadyInUse).Message;
            await WaitForLog("PVF_UPDATE rejected reason=" + bindError);
            var rolledBack = await firstStagedListener.Task.WaitAsync(deadline.Token);
            Check(Port(rolledBack) == 0 && Port(listeners[existing[0].Port]) != 0,
                "partial bind closes the staged listener and keeps the existing ones");
            Check(await ReplyType(discoveryPort, 1) == null && await ReplyType(discoveryPort, 9) == null,
                "both discovery responses withhold the candidate while a required listener cannot bind");
            await WaitForLog("当前 PVF 的频道监听尚未全部就绪");
            Volatile.Write(ref allowSecondPort, 1);
            await WaitForLog("PVF_ACTIVE generation=2 ");
            Check(Port(listeners[firstNewPort]) != 0 && Port(listeners[secondNewPort]) != 0
                && Port(listeners[existing[0].Port]) == 0 && Port(listeners[existing[1].Port]) == 0,
                "successful retry binds both new listeners and closes removed listeners");
            Check(await ReplyType(discoveryPort, 1) == 3 && await ReplyType(discoveryPort, 9) == 10,
                "both discovery responses are available once every configured listener is ready");

            using var idle = new TcpClient();
            await idle.ConnectAsync(IPAddress.Loopback, discoveryPort, deadline.Token);
            using NetworkStream idleStream = idle.GetStream();
            await idleStream.WriteAsync(ChannelWire.Frame(11, []), deadline.Token);
            byte[] greeting = new byte[11];
            await idleStream.ReadExactlyAsync(greeting, deadline.Token);
            Check(greeting[1] == 12 && BinaryPrimitives.ReadUInt32LittleEndian(greeting.AsSpan(2)) == 47,
                "idle connection has entered the server's read loop");
            await idleStream.ReadExactlyAsync(new byte[36], deadline.Token);
            lock (log)
            {
                string connection = log.ToString().Split(Environment.NewLine)
                    .Last(line => line.Contains(" CONNECT session=", StringComparison.Ordinal));
                string session = connection.Split("session=", 2)[1].Split(' ', 2)[0];
                log.WaitForDisconnect(session, deadline.Token);
            }

            File.Copy(source.Path, staged);
            Volatile.Write(ref holdOriginalPort, 1);
            File.Move(staged, live, true);
            await shutdownBindEntered.Task.WaitAsync(deadline.Token);
            Task disposal = host.DisposeAsync().AsTask();
            try
            {
                Check(!disposal.IsCompleted, "disposal waits for an in-flight listener reconciliation");
                releaseShutdownBind.TrySetResult();
                await log.DisconnectReached.Task.WaitAsync(deadline.Token);
                Check(!disposal.IsCompleted && !serving.IsCompleted,
                    "shutdown waits for an accepted connection to finish its cleanup");
            }
            finally
            {
                releaseShutdownBind.TrySetResult();
                log.ReleaseDisconnect.TrySetResult();
            }
            await disposal.WaitAsync(deadline.Token);
            Check(serving.IsCompleted && listeners.Values.All(listener => Port(listener) == 0),
                "disposal completes after the listener task and all owned sockets close");
            Check(await idleStream.ReadAsync(new byte[1], deadline.Token) == 0,
                "global shutdown closes the accepted socket without another request");
        }
        finally
        {
            deadline.Cancel();
            try { await serving; }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
        }
        Console.WriteLine("PASS loopback listener publication, bind failure rollback and discovery retry after PVF replacement");
        Console.WriteLine("PASS loopback listener disposal waits for an interrupted PVF listener reconciliation");
        Console.WriteLine("PASS loopback shutdown drains an accepted idle connection before disposing resources");

        async Task WaitForLog(string marker)
        {
            while (true)
            {
                lock (log)
                    if (log.ToString().Contains(marker, StringComparison.Ordinal)) return;
                if (serving.IsCompleted)
                {
                    await serving;
                    throw new InvalidDataException("Listener stopped before logging " + marker);
                }
                await Task.Delay(20, deadline.Token);
            }
        }

        async Task<byte?> ReplyType(int port, byte request)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, deadline.Token);
            using NetworkStream stream = client.GetStream();
            await stream.WriteAsync(ChannelWire.Frame(request, []), deadline.Token);
            byte[] header = new byte[2];
            if (await stream.ReadAsync(header.AsMemory(0, 1), deadline.Token) == 0) return null;
            await stream.ReadExactlyAsync(header.AsMemory(1), deadline.Token);
            return header[1];
        }
    }

    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    private sealed class ShutdownLog : StringWriter
    {
        private string? _marker;
        private CancellationToken _deadline;
        internal TaskCompletionSource DisconnectReached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleaseDisconnect { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void WaitForDisconnect(string session, CancellationToken deadline)
        {
            _marker = " DISCONNECT session=" + session;
            _deadline = deadline;
        }

        public override void WriteLine(string? value)
        {
            base.WriteLine(value);
            if (_marker != null && value?.EndsWith(_marker, StringComparison.Ordinal) == true)
            {
                DisconnectReached.TrySetResult();
                ReleaseDisconnect.Task.Wait(_deadline);
            }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException("Channel readiness selftest failed: " + message);
    }
}
