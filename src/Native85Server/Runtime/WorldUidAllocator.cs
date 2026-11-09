namespace Native85Server.Runtime;

internal sealed class WorldUidAllocator
{
    private const ushort MaximumUid = ushort.MaxValue - 1;
    private readonly object _sync = new();
    private readonly HashSet<ushort> _active = [];
    private readonly SortedSet<ushort> _available = [];
    private ushort _next;

    internal Lease Allocate()
    {
        lock (_sync)
        {
            if (_available.Count != 0)
            {
                ushort reusable = _available.Min;
                _available.Remove(reusable);
                if (!_active.Add(reusable))
                    throw new InvalidOperationException("85A 世界用户 UID free list 与活动会话冲突。");
                return new Lease(this, reusable);
            }
            for (int attempt = 0; attempt < MaximumUid; attempt++)
            {
                _next = _next >= MaximumUid ? (ushort)1 : (ushort)(_next + 1);
                if (_active.Add(_next)) return new Lease(this, _next);
            }
        }
        throw new InvalidOperationException("85A 世界用户 UID 已耗尽。");
    }

    private void Release(ushort uid)
    {
        lock (_sync)
        {
            if (!_active.Remove(uid))
                throw new InvalidOperationException("85A 世界用户 UID lease 状态无效。");
            if (!_available.Add(uid))
                throw new InvalidOperationException("85A 世界用户 UID 被重复归还。");
        }
    }

    internal sealed class Lease(WorldUidAllocator owner, ushort id) : IDisposable
    {
        private WorldUidAllocator? _owner = owner;
        internal ushort Id { get; } = id;

        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release(Id);
    }
}
