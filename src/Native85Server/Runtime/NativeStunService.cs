using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace Native85Server.Runtime;

/// <summary>The three local UDP endpoints used by the 85A channel greeting.</summary>
internal sealed class NativeStunService : IAsyncDisposable
{
    private readonly UdpClient[] _sockets;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task[] _loops;
    internal IReadOnlyList<IPEndPoint> Endpoints { get; }

    internal NativeStunService(IReadOnlyList<IPEndPoint> configured)
    {
        if (configured.Count != 3 || configured.Any(ep => ep.AddressFamily != AddressFamily.InterNetwork || !IPAddress.IsLoopback(ep.Address)))
            throw new InvalidDataException("本地 STUN 服务需要三个 IPv4 回环端点。");
        var sockets = new List<UdpClient>();
        try
        {
            foreach (var end in configured)
            {
                var socket = new UdpClient(AddressFamily.InterNetwork);
                sockets.Add(socket);
                socket.Client.ExclusiveAddressUse = true;
                socket.Client.Bind(end);
                if (OperatingSystem.IsWindows())
                    socket.Client.IOControl(unchecked((int)0x9800000c), new byte[4], null); // UDP peer closure is per datagram.
            }
        }
        catch
        {
            foreach (var socket in sockets) socket.Dispose();
            _stop.Dispose();
            throw;
        }
        _sockets = sockets.ToArray();
        Endpoints = _sockets.Select(socket => (IPEndPoint)socket.Client.LocalEndPoint!).ToArray();
        _loops = Enumerable.Range(0,3).Select(Receive).ToArray();
    }

    private async Task Receive(int index)
    {
        var socket = _sockets[index];
        while (!_stop.IsCancellationRequested)
        {
            var read = await socket.ReceiveAsync(_stop.Token);
            if (read.Buffer.Length == 0) continue;
            byte[] response;
            var source = socket;
            if (index == 2)
            {
                response = new byte[2];
                BinaryPrimitives.WriteUInt16LittleEndian(response,(ushort)Math.Min(read.Buffer.Length,1500));
            }
            else
            {
                if (read.Buffer[0] is not (1 or 5)) continue;
                if (read.Buffer[0] == 5) source = _sockets[2];
                response = new byte[7];
                response[0] = 2;
                uint ip = BinaryPrimitives.ReadUInt32BigEndian(read.RemoteEndPoint.Address.GetAddressBytes());
                BinaryPrimitives.WriteUInt32LittleEndian(response.AsSpan(1),ip);
                BinaryPrimitives.WriteUInt16LittleEndian(response.AsSpan(5),(ushort)read.RemoteEndPoint.Port);
            }
            await source.SendAsync(response,read.RemoteEndPoint,_stop.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try { await Task.WhenAll(_loops); }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        finally
        {
            foreach (var socket in _sockets) socket.Dispose();
            _stop.Dispose();
        }
    }
}
