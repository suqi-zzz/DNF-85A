using System.Security.Cryptography;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Native85Server.Data;

namespace Native85Server.Runtime;

internal sealed class NativePvfRuntime : IDisposable
{
    private sealed class Generation(NativePvfResources resources, IDisposable snapshotLease)
    {
        internal NativePvfResources Resources { get; } = resources;
        internal IDisposable SnapshotLease { get; } = snapshotLease;
        internal int Readers;
        internal bool Retired;
    }
    private readonly record struct LocalFileStamp(ulong VolumeSerialNumber, ulong FileIdLow, ulong FileIdHigh,
        long Length, long Created, long Modified, long Changed, uint Attributes);
    private readonly record struct Revision(LocalFileStamp? File, string ContentHash);
    // Bound both delayed deletion and snapshots still retained by readers. A
    // persistent cleanup failure must not accumulate an archive per update.
    private const int MaximumRetiredGenerations = 32;
    private readonly object _gate = new();
    private readonly string _source;
    private readonly IReadOnlyList<ChannelDefinition> _channels;
    private readonly bool _forceContentHash;
    private readonly Action<NativePvfResources> _closeResources;
    private readonly Action? _candidateParsedForTest;
    private readonly HashSet<Generation> _retired = [];
    private readonly HashSet<string> _pendingSnapshotDeletes = new(StringComparer.Ordinal);
    private readonly string? _snapshotTempRootForTest;
    private NativePvfSnapshotDirectory? _snapshotDirectory;
    private Revision? _inspected;
    private (string ContentHash, string Message)? _rejected;
    private Generation? _current;
    private Revision _revision;
    private long _nextGeneration;
    private bool _disposed;
    internal long ContentHashReadCount { get; private set; }
    internal long ParseAttemptCount { get; private set; }
    internal bool UsesLocalFileIdentityCache => _inspected?.File != null;
    internal int DeferredSnapshotCleanupCount
    {
        get { lock (_gate) return _retired.Count(generation => generation.Readers == 0) + _pendingSnapshotDeletes.Count; }
    }
    internal NativePvfRuntime(string source, bool forceContentHashForTest = false,
        Action<NativePvfResources>? closeResourcesForTest = null, Action? candidateParsedForTest = null,
        string? snapshotTempRootForTest = null, IReadOnlyList<ChannelDefinition>? channels = null)
    {
        _source = System.IO.Path.GetFullPath(source);
        _channels = channels ?? LocalChannelTable.Channels;
        _forceContentHash = forceContentHashForTest;
        _closeResources = closeResourcesForTest ?? (static resources => resources.Dispose());
        _candidateParsedForTest = candidateParsedForTest;
        _snapshotTempRootForTest = snapshotTempRootForTest;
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
            RetryRetiredCleanup();
            Revision latest = ReadRevision();
            if (_rejected is { } rejected && rejected.ContentHash == latest.ContentHash)
                throw new InvalidDataException(rejected.Message);
            if (_current == null || latest.ContentHash != _revision.ContentHash)
            {
                if (_retired.Count + _pendingSnapshotDeletes.Count >= MaximumRetiredGenerations)
                    throw new IOException("PVF 旧快照仍被读取或无法清理，已达到保留上限；未发布新的配置。");
                _snapshotDirectory ??= NativePvfSnapshotDirectory.Create(_snapshotTempRootForTest);
                string snapshot = _snapshotDirectory.NewSnapshotPath();
                NativePvfResources? candidate = null;
                bool snapshotCreated = false;
                try
                {
                    // Disallow in-place writes while copying. Editors may still
                    // atomically replace the path; the full revision checks
                    // below detect that without publishing a mixed snapshot.
                    using (var input = new FileStream(_source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                    using (var output = new FileStream(snapshot, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        snapshotCreated = true;
                        input.CopyTo(output);
                    }
                    using (var copied = File.OpenRead(snapshot))
                        if (Convert.ToHexString(SHA256.HashData(copied)) != latest.ContentHash)
                            throw new InvalidDataException("PVF 在复制期间改变，未发布混合配置。");
                    if (ReadRevision(true).ContentHash != latest.ContentHash)
                        throw new InvalidDataException("PVF 正在写入，待保存完成后重试该请求。");
                    ParseAttemptCount++;
                    try { candidate = new(snapshot, checked(_nextGeneration + 1), _channels); }
                    catch (InvalidDataException invalid)
                    {
                        // Only errors from parsing verified bytes describe this
                        // digest. File I/O and revision races are retryable.
                        _rejected = (latest.ContentHash, invalid.Message);
                        throw;
                    }
                    _candidateParsedForTest?.Invoke();
                    Revision validated = ReadRevision(true);
                    if (validated.ContentHash != latest.ContentHash)
                        throw new InvalidDataException("PVF 在解析期间再次改变，未发布混合配置。");
                    latest = validated;
                }
                catch (Exception failure)
                {
                    // Preserve the actual parse/revision error even when a
                    // file indexer temporarily prevents snapshot deletion.
                    bool archiveClosed = true;
                    if (candidate != null)
                    {
                        try { candidate.Dispose(); }
                        catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
                        {
                            _retired.Add(new(candidate, _snapshotDirectory.Retain()) { Retired = true });
                            failure.Data["PvfArchiveCleanupError"] = cleanupError.Message;
                            archiveClosed = false;
                        }
                    }
                    if (snapshotCreated && archiveClosed && DeleteSnapshot(snapshot) is { } deleteError)
                        failure.Data["PvfSnapshotCleanupError"] = deleteError.Message;
                    // A changed but invalid archive never silently serves
                    // stale rules. The previous generation remains only for
                    // requests that already held a lease before replacement.
                    throw;
                }
                // From here on snapshot belongs to the published generation.
                // Old-file deletion must never enter candidate rollback and
                // delete the newly active snapshot after successful parsing.
                var previous = _current;
                var snapshotLease = _snapshotDirectory.Retain();
                _current = new(candidate, snapshotLease); _revision = latest; _nextGeneration++;
                if (previous != null) Retire(previous);
            }
            else _revision = latest; // Metadata changes alone do not create a new content generation.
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
    private Revision ReadRevision(bool force = false)
    {
        using var input = new FileStream(_source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        LocalFileStamp? before = ReadLocalFileStamp(input);
        // Windows records content and metadata writes in ChangeTime even when
        // an editor restores LastWriteTime. FileIdInfo also detects an atomic
        // replacement that preserves every ordinary timestamp and the size.
        // Inspect the opened target each time; no watcher event or time window
        // is required for an unchanged-file fast path.
        if (!force && before != null && _inspected is { } cached && cached.File == before)
            return cached;
        ContentHashReadCount++;
        var revision = new Revision(before, Convert.ToHexString(SHA256.HashData(input)));
        if (ReadLocalFileStamp(input) != before)
            throw new InvalidDataException("PVF 正在写入，待保存完成后重试该请求。");
        if (before != null)
        {
            // The original handle may survive a path replacement because it
            // shares Delete. Verify the name still resolves to that identity.
            using var current = new FileStream(_source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (ReadLocalFileStamp(current) != before)
                throw new InvalidDataException("PVF 正在替换，待保存完成后重试该请求。");
        }
        // An unsupported identity is deliberately never cached as a freshness
        // hint: the next request must hash the content again.
        _inspected = revision;
        return revision;
    }
    private LocalFileStamp? ReadLocalFileStamp(FileStream file)
    {
        if (_forceContentHash || !OperatingSystem.IsWindows()) return null;
        try { return ReadWindowsLocalFileStamp(file); }
        catch (EntryPointNotFoundException) { return null; }
    }
    private static LocalFileStamp? ReadWindowsLocalFileStamp(FileStream file)
    {
        SafeFileHandle handle = file.SafeFileHandle;
        if (GetFileType(handle) != 1 // FILE_TYPE_DISK
            || !GetFileInformationByHandleEx(handle, 0, out FileBasicInfo basic, checked((uint)Marshal.SizeOf<FileBasicInfo>()))
            || basic.ChangeTime <= 0 || (basic.FileAttributes & 0x10) != 0) // FILE_ATTRIBUTE_DIRECTORY
            return null;

        // Resolve junctions/mapped paths from the open handle. A drive letter
        // alone does not prove that its final target is a local filesystem.
        var path = new char[512];
        uint length = GetFinalPathNameByHandle(handle, path, checked((uint)path.Length), 0);
        if (length == 0 || length > 32768) return null;
        if (length >= path.Length)
        {
            path = new char[checked((int)length + 1)];
            length = GetFinalPathNameByHandle(handle, path, checked((uint)path.Length), 0);
            if (length == 0 || length >= path.Length) return null;
        }
        // VOLUME_NAME_DOS returns \\?\C:\... for ordinary local targets.
        // UNC/volume-device forms fall back to a full content digest.
        if (length < 7 || path[0] != '\\' || path[1] != '\\' || path[2] != '?' || path[3] != '\\'
            || !char.IsAsciiLetter(path[4]) || path[5] != ':' || path[6] != '\\') return null;
        uint driveType = GetDriveType(new string(path, 4, 3));
        if (driveType is not (2 or 3 or 6)) return null; // removable, fixed, or RAM disk; never a network drive.
        var fileSystem = new char[16];
        if (!GetVolumeInformationByHandle(handle, null, 0, out _, out _, out _, fileSystem,
                checked((uint)fileSystem.Length))) return null;
        int nameLength = Array.IndexOf(fileSystem, '\0');
        if (nameLength < 0) return null;
        string fileSystemName = new(fileSystem, 0, nameLength);
        // FAT and other filesystems may synthesize ChangeTime from an ordinary
        // timestamp. Only use the independent change record on NTFS/ReFS.
        bool ntfs = fileSystemName.Equals("NTFS", StringComparison.OrdinalIgnoreCase);
        if (!ntfs && !fileSystemName.Equals("ReFS", StringComparison.OrdinalIgnoreCase)) return null;
        if (!GetFileInformationByHandleEx(handle, 18, out FileIdInfo identity, checked((uint)Marshal.SizeOf<FileIdInfo>())))
        {
            // Older NTFS drivers expose a 64-bit file index. ReFS requires the full 128-bit ID.
            if (!ntfs || !GetFileInformationByHandle(handle, out var info)) return null;
            identity.VolumeSerialNumber = info.VolumeSerialNumber;
            identity.FileIdLow = ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow;
            identity.FileIdHigh = 0;
        }
        if (identity.FileIdLow == 0 && identity.FileIdHigh == 0) return null;
        return new(identity.VolumeSerialNumber, identity.FileIdLow, identity.FileIdHigh,
            file.Length, basic.CreationTime, basic.LastWriteTime, basic.ChangeTime, basic.FileAttributes);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct FileBasicInfo
    {
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public long ChangeTime;
        public uint FileAttributes;
    }
    [StructLayout(LayoutKind.Sequential, Pack = 8)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public ulong FileIdLow;
        public ulong FileIdHigh;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, AccessTime, WriteTime;
        public uint VolumeSerialNumber, SizeHigh, SizeLow, LinkCount, FileIndexHigh, FileIndexLow;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation information);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass,
        out FileBasicInfo information, uint size);
    [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass,
        out FileIdInfo information, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetFileType(SafeFileHandle handle);
    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, [Out] char[] path, uint capacity, uint flags);
    [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode)]
    private static extern uint GetDriveType(string rootPath);
    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformationByHandle(SafeFileHandle handle, [Out] char[]? volumeName,
        uint volumeNameCapacity, out uint serialNumber, out uint maximumComponentLength, out uint fileSystemFlags,
        [Out] char[] fileSystemName, uint fileSystemNameCapacity);

    private void Retire(Generation generation)
    {
        generation.Retired = true;
        _retired.Add(generation);
        if (generation.Readers == 0) TryCleanup(generation);
    }
    private void RetryRetiredCleanup()
    {
        foreach (string snapshot in _pendingSnapshotDeletes.ToArray())
            DeleteSnapshot(snapshot);
        foreach (var generation in _retired.Where(generation => generation.Readers == 0).ToArray())
            TryCleanup(generation);
    }
    private Exception? DeleteSnapshot(string snapshot)
    {
        try { File.Delete(snapshot); }
        catch (DirectoryNotFoundException) { } // A later startup sweep may have removed the whole directory.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _pendingSnapshotDeletes.Add(snapshot);
            return error;
        }
        _pendingSnapshotDeletes.Remove(snapshot);
        return null;
    }
    private void TryCleanup(Generation generation)
    {
        try { _closeResources(generation.Resources); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The archive may still be open, so keep its generation lease.
            return;
        }
        _retired.Remove(generation);
        DeleteSnapshot(generation.Resources.Archive.Path);
        generation.SnapshotLease.Dispose();
    }
    private void Release(Generation generation)
    {
        lock (_gate)
        {
            generation.Readers--;
            if (generation.Readers == 0 && generation.Retired) TryCleanup(generation);
        }
    }
    public void Dispose()
    {
        lock (_gate)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (_current != null) Retire(_current);
                _current = null;
            }
            RetryRetiredCleanup();
            _snapshotDirectory?.Dispose();
        }
    }
}
