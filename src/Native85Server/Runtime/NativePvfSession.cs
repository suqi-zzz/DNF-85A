namespace Native85Server.Runtime;

/// <summary>Keep a selected dungeon and its rewards on the same resource generation.</summary>
internal sealed class NativePvfSession(NativePvfRuntime runtime) : IDisposable
{
    private NativePvfRuntime.Lease? _dungeon;
    internal NativePvfRuntime.Lease Acquire() => _dungeon?.Retain() ?? runtime.Acquire();
    internal void SelectDungeon(NativePvfRuntime.Lease request)
    {
        if (_dungeon != null) throw new InvalidOperationException("副本资源代际已绑定。");
        _dungeon = request.Retain();
    }
    internal void LeaveDungeon() => Interlocked.Exchange(ref _dungeon, null)?.Dispose();
    public void Dispose() => LeaveDungeon();
}
