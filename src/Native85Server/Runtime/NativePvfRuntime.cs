using System.Security.Cryptography;
using System.Diagnostics;
using Native85Server.Data;

namespace Native85Server.Runtime;

internal sealed class NativePvfRuntime : IDisposable
{
    private sealed class Generation(NativePvfResources resources)
    {
        internal NativePvfResources Resources { get; } = resources;
        internal int Readers;
        internal bool Retired;
    }
    private readonly record struct Metadata(long Length, long Modified, long Created);
    private readonly record struct Revision(Metadata File, string ContentHash);
    private readonly object _gate = new();
    private readonly string _source;
    private readonly FileSystemWatcher _watcher;
    private long _changes;
    private long _checkedChanges = -1;
    private long _lastFullCheck;
    private Revision? _inspected;
    private Generation? _current;
    private Revision _revision;
    private long _nextGeneration;
    private bool _disposed;
    internal NativePvfRuntime(string source)
    {
        _source = System.IO.Path.GetFullPath(source);
        _watcher = new(System.IO.Path.GetDirectoryName(_source)!, System.IO.Path.GetFileName(_source))
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.CreationTime,
        };
        _watcher.Changed += (_, _) => Interlocked.Increment(ref _changes);
        _watcher.Created += (_, _) => Interlocked.Increment(ref _changes);
        _watcher.Deleted += (_, _) => Interlocked.Increment(ref _changes);
        _watcher.Renamed += (_, _) => Interlocked.Increment(ref _changes);
        _watcher.Error += (_, _) => Interlocked.Increment(ref _changes);
        _watcher.EnableRaisingEvents = true;
    }

    internal sealed class Lease(NativePvfResources resources, Action release, Func<Lease> retain) : IDisposable
    {
        internal NativePvfResources Resources { get; } = resources;
        private readonly object _gate = new();
        private Action? _release = release;
        internal Lease Retain()
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_release == null, this);
                return retain();
            }
        }
        public void Dispose()
        {
            Action? release;
            lock (_gate) { release = _release; _release = null; }
            release?.Invoke();
        }
    }
    internal Lease Acquire()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Revision latest = ReadRevision();
            if (_current == null || latest != _revision)
            {
                string snapshot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "native85-pvf-" + Guid.NewGuid().ToString("N") + ".pvf");
                NativePvfResources? candidate = null;
                try
                {
                    // Disallow in-place writes while copying. Editors may still
                    // atomically replace the path; the full revision checks
                    // below detect that without publishing a mixed snapshot.
                    using (var input = new FileStream(_source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    using (var output = new FileStream(snapshot, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        input.CopyTo(output);
                    using (var copied = File.OpenRead(snapshot))
                        if (Convert.ToHexString(SHA256.HashData(copied)) != latest.ContentHash)
                            throw new InvalidDataException("PVF 在复制期间改变，未发布混合配置。");
                    if (ReadRevision(true) != latest) throw new InvalidDataException("PVF 正在写入，待保存完成后重试该请求。");
                    candidate = new(snapshot, checked(_nextGeneration + 1));
                    if (ReadRevision(true) != latest) throw new InvalidDataException("PVF 在解析期间再次改变，未发布混合配置。");
                    var previous = _current;
                    _current = new(candidate); _revision = latest; _nextGeneration++;
                    candidate = null;
                    if (previous != null) Retire(previous);
                }
                catch
                {
                    if (candidate != null) candidate.Dispose();
                    else if (File.Exists(snapshot)) File.Delete(snapshot);
                    // A changed but invalid archive never silently serves
                    // stale rules. The previous generation remains only for
                    // requests that already held a lease before replacement.
                    throw;
                }
            }
            return Retain(_current);
        }
    }
    private Lease Retain(Generation generation)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            generation.Readers++;
            return new(generation.Resources, () => Release(generation), () => Retain(generation));
        }
    }
    private Metadata ReadMetadata()
    {
        var file = new FileInfo(_source);
        return new(file.Length, file.LastWriteTimeUtc.Ticks, file.CreationTimeUtc.Ticks);
    }
    private Revision ReadRevision(bool force = false)
    {
        var metadata = ReadMetadata();
        long changes = Interlocked.Read(ref _changes), now = Stopwatch.GetTimestamp();
        // File notifications give prompt reloads. A periodic full digest catches
        // lost notifications and same-size/time edits beyond the header.
        if (!force && _inspected is { } cached && cached.File == metadata && changes == _checkedChanges
            && Stopwatch.GetElapsedTime(_lastFullCheck, now) < TimeSpan.FromSeconds(30)) return cached;
        using var input = new FileStream(_source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var revision = new Revision(metadata, Convert.ToHexString(SHA256.HashData(input)));
        if (ReadMetadata() != metadata) throw new InvalidDataException("PVF 正在替换，待保存完成后重试该请求。");
        _inspected = revision; _checkedChanges = changes; _lastFullCheck = Stopwatch.GetTimestamp();
        return revision;
    }
    private static void Retire(Generation generation)
    {
        generation.Retired = true;
        if (generation.Readers == 0) generation.Resources.Dispose();
    }
    private void Release(Generation generation)
    {
        lock (_gate)
        {
            generation.Readers--;
            if (generation.Readers == 0 && generation.Retired) generation.Resources.Dispose();
        }
    }
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _watcher.Dispose();
            if (_current != null) Retire(_current);
            _current = null;
        }
    }
}
