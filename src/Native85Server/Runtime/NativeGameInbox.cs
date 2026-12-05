using System.Diagnostics;
using System.Threading.Channels;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record NativeRawGameFrame(ClientPacketHeader Header, byte[] Encrypted, long ReceivedAt);
internal sealed record NativeGameInput(NativeRawGameFrame? Frame, NativeDungeonPublication? Publication);

/// <summary>One outstanding raw TCP read survives timer/publication wakeups.
/// GameWire decoding and all sends remain on the caller's single event loop.</summary>
internal sealed class NativeGameInbox(Stream stream, CancellationToken token, TimeProvider? timeProvider = null) : IAsyncDisposable
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(token);
    private readonly Channel<NativeDungeonPublication> _publications = Channel.CreateUnbounded<NativeDungeonPublication>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false, AllowSynchronousContinuations = false });
    private Task<NativeRawGameFrame>? _frame;
    private Task<bool>? _available;
    private int _disposed;
    internal ChannelWriter<NativeDungeonPublication> Publications => _publications.Writer;
    private async Task<NativeRawGameFrame> ReadFrame()
    {
        byte[] bytes = new byte[ClientPacketHeader.Size]; await stream.ReadExactlyAsync(bytes, _stop.Token);
        var header = ClientPacketHeader.Read(bytes);
        byte[] encrypted = new byte[header.Length - ClientPacketHeader.Size]; await stream.ReadExactlyAsync(encrypted, _stop.Token);
        return new(header, encrypted, Stopwatch.GetTimestamp());
    }
    internal async Task<NativeGameInput> Next(TimeSpan? tickDelay)
    {
        while (true)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (_publications.Reader.TryRead(out var publication)) return new(null, publication);
            Task<NativeRawGameFrame> frame = _frame ??= ReadFrame();
            Task<bool> available = _available ??= _publications.Reader.WaitToReadAsync(_stop.Token).AsTask();
            using var delayStop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            Task delay = Task.Delay(tickDelay ?? Timeout.InfiniteTimeSpan, _timeProvider, delayStop.Token);
            Task winner = await Task.WhenAny(frame, available, delay);
            if (winner == delay) { await delay; return new(null, null); }
            delayStop.Cancel();
            if (winner == frame)
            {
                _ = Interlocked.CompareExchange(ref _frame, null, frame);
                var result = await frame;
                return new(result, null);
            }
            _ = Interlocked.CompareExchange(ref _available, null, available);
            bool open = await available;
            if (!open) throw new OperationCanceledException("游戏会话通知入口已关闭。", _stop.Token);
        }
    }
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Task<NativeRawGameFrame>? frame = Interlocked.Exchange(ref _frame, null);
        Task<bool>? available = Interlocked.Exchange(ref _available, null);
        try
        {
            _publications.Writer.TryComplete();
            await _stop.CancelAsync().ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            // Next reports read failures. During shutdown, only observe and
            // retire the work still owned by the inbox.
            if (frame != null) await ((Task)frame).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            if (available != null) await ((Task)available).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        finally { _stop.Dispose(); }
    }
}
