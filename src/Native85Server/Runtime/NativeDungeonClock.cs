namespace Native85Server.Runtime;

/// <summary>CParty's whole-dungeon timer, excluding each accepted map-load interval.</summary>
internal sealed class NativeDungeonClock
{
    private readonly TimeProvider _time;
    private readonly long _started;
    private long _loadStarted;
    private TimeSpan _loadingTime;
    private long? _finished;
    internal bool Loading { get; private set; } = true;

    internal NativeDungeonClock(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _started = _loadStarted = _time.GetTimestamp();
    }
    internal long PlayingMilliseconds
    {
        get
        {
            long now = _finished ?? _time.GetTimestamp();
            TimeSpan loading = _loadingTime + (Loading ? _time.GetElapsedTime(_loadStarted, now) : TimeSpan.Zero);
            return (_time.GetElapsedTime(_started, now) - loading).Ticks / TimeSpan.TicksPerMillisecond;
        }
    }
    internal bool FinishLoading()
    {
        if (!Loading || _finished != null) return false;
        _loadingTime += _time.GetElapsedTime(_loadStarted, _time.GetTimestamp());
        Loading = false; return true;
    }
    internal void BeginLoading()
    {
        if (Loading || _finished != null) throw new InvalidOperationException("副本计时器不能重复开始加载或在通关后加载。");
        _loadStarted = _time.GetTimestamp(); Loading = true;
    }
    internal void Freeze()
    {
        if (Loading) throw new InvalidOperationException("房间尚未完成加载，不能冻结通关计时。");
        _finished ??= _time.GetTimestamp();
    }
}
