using System.Threading.Channels;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record NativeRawGameFrame(ClientPacketHeader Header, byte[] Encrypted);
internal sealed record NativeGameInput(NativeRawGameFrame? Frame, NativeDungeonPublication? Publication);

/// <summary>One outstanding raw TCP read survives timer/publication wakeups.
/// GameWire decoding and all sends remain on the caller's single event loop.</summary>
internal sealed class NativeGameInbox(Stream stream, CancellationToken token) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(token);
    private readonly Channel<NativeDungeonPublication> _publications = Channel.CreateUnbounded<NativeDungeonPublication>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false, AllowSynchronousContinuations = false });
    private Task<NativeRawGameFrame>? _frame;
    private Task<bool>? _available;
    internal ChannelWriter<NativeDungeonPublication> Publications => _publications.Writer;
    private async Task<NativeRawGameFrame> ReadFrame()
    {
        byte[] bytes = new byte[ClientPacketHeader.Size]; await stream.ReadExactlyAsync(bytes, _stop.Token);
        var header = ClientPacketHeader.Read(bytes);
        byte[] encrypted = new byte[header.Length - ClientPacketHeader.Size]; await stream.ReadExactlyAsync(encrypted, _stop.Token);
        return new(header, encrypted);
    }
    internal async Task<NativeGameInput> Next(TimeSpan? tickDelay)
    {
        while (true)
        {
            if (_publications.Reader.TryRead(out var publication)) return new(null, publication);
            _frame ??= ReadFrame(); _available ??= _publications.Reader.WaitToReadAsync(_stop.Token).AsTask();
            using var delayStop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            Task delay = Task.Delay(tickDelay ?? Timeout.InfiniteTimeSpan, delayStop.Token);
            Task winner = await Task.WhenAny(_frame, _available, delay);
            if (winner == delay) { await delay; return new(null, null); }
            delayStop.Cancel();
            if (winner == _frame)
            {
                var result = await _frame; _frame = null; return new(result, null);
            }
            bool open = await _available; _available = null;
            if (!open) throw new OperationCanceledException("游戏会话通知入口已关闭。", _stop.Token);
        }
    }
    public async ValueTask DisposeAsync()
    {
        _stop.Cancel(); _publications.Writer.TryComplete();
        if (_frame != null)
        {
            try { await _frame; }
            catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException) { }
        }
        if (_available != null)
        {
            try { await _available; }
            catch (OperationCanceledException) { }
        }
        _stop.Dispose();
    }
}
