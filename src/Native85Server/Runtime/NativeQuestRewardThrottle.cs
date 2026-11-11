namespace Native85Server.Runtime;

internal sealed class NativeQuestRewardThrottle(TimeProvider time)
{
    private bool _started;
    private long _tick;
    private uint _count;

    internal bool TryAcquire()
    {
        long now = time.GetTimestamp();
        if (!_started || time.GetElapsedTime(_tick, now) > TimeSpan.FromMilliseconds(1000))
        {
            _started = true;
            _tick = now;
            _count = 0;
            return true;
        }

        return ++_count <= 1;
    }
}
