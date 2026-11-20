using System.Security.Cryptography;
using System.Text;

namespace Native85Server.Runtime;

/// <summary>Owns one directory of immutable PVF snapshots for a runtime instance.</summary>
internal sealed class NativePvfSnapshotDirectory : IDisposable
{
    private const string OwnerFileName = "owner.lock";
    private const string SweepFileName = ".sweep.lock";
    private const string SnapshotPrefix = "snapshot-";
    private const string SnapshotSuffix = ".pvf";
    private static readonly byte[] OwnerMagic = "Native85PVFSnapshot/1\n"u8.ToArray();
    private readonly object _gate = new();
    private readonly Guid _ownerId;
    private FileStream? _ownerLock;
    private int _leaseCount = 1;
    private bool _disposeRequested;
    private bool _cleanupStarted;

    internal string DirectoryPath { get; }

    private NativePvfSnapshotDirectory(string directoryPath, Guid ownerId, FileStream ownerLock)
    {
        DirectoryPath = directoryPath;
        _ownerId = ownerId;
        _ownerLock = ownerLock;
    }

    internal static NativePvfSnapshotDirectory Create(string? tempRootForTest = null)
    {
        string root = Path.GetFullPath(tempRootForTest ?? Path.Combine(Path.GetTempPath(), "native85-pvf-runtime"));
        if (Directory.Exists(root)) RejectReparsePoint(root);
        Directory.CreateDirectory(root);
        RejectReparsePoint(root);

        using var sweepLock = TryOpenSweepLock(root);
        if (sweepLock != null) SweepAbandonedInstances(root);

        Guid ownerId = Guid.NewGuid();
        string directory = Path.Combine(root, "instance-" + ownerId.ToString("N"));
        Directory.CreateDirectory(directory);
        string ownerPath = Path.Combine(directory, OwnerFileName);
        FileStream? ownerLock = null;
        try
        {
            RejectReparsePoint(directory);
            ownerLock = new FileStream(ownerPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            ownerLock.Write(OwnerRecord(ownerId));
            ownerLock.Flush(true);
            return new(directory, ownerId, ownerLock);
        }
        catch
        {
            if (ownerLock != null)
            {
                ownerLock.Dispose();
                try
                {
                    RejectReparsePoint(directory);
                    File.Delete(ownerPath);
                    Directory.Delete(directory, false);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            throw;
        }
    }

    internal string NewSnapshotPath()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposeRequested, this);
            return Path.Combine(DirectoryPath, SnapshotPrefix + Guid.NewGuid().ToString("N") + SnapshotSuffix);
        }
    }

    internal IDisposable Retain()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposeRequested, this);
            _leaseCount = checked(_leaseCount + 1);
            return new Lease(this);
        }
    }

    public void Dispose()
    {
        bool cleanup;
        lock (_gate)
        {
            if (_disposeRequested) return;
            _disposeRequested = true;
            cleanup = --_leaseCount == 0;
            if (cleanup) _cleanupStarted = true;
        }
        if (cleanup) CleanupOwnedDirectory();
    }

    private void Release()
    {
        bool cleanup;
        lock (_gate)
        {
            if (_leaseCount == 0) return;
            cleanup = --_leaseCount == 0 && _disposeRequested && !_cleanupStarted;
            if (cleanup) _cleanupStarted = true;
        }
        if (cleanup) CleanupOwnedDirectory();
    }

    private void CleanupOwnedDirectory()
    {
        FileStream? ownerLock = Interlocked.Exchange(ref _ownerLock, null);
        if (ownerLock == null) return;
        string root = Path.GetDirectoryName(DirectoryPath)!;
        FileStream? sweepLock = null;
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                ownerLock.Dispose();
                return;
            }
            RejectReparsePoint(root);
            sweepLock = OpenExclusive(Path.Combine(root, SweepFileName), FileMode.OpenOrCreate);
            ownerLock.Dispose();
            SweepInstance(DirectoryPath, _ownerId);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The directory remains marked as owned for a later startup sweep.
            ownerLock.Dispose();
        }
        finally { sweepLock?.Dispose(); }
    }

    private sealed class Lease(NativePvfSnapshotDirectory owner) : IDisposable
    {
        private NativePvfSnapshotDirectory? _owner = owner;
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release();
    }

    private static void SweepAbandonedInstances(string root)
    {
        IEnumerable<string> directories;
        try
        {
            RejectReparsePoint(root);
            directories = Directory.EnumerateDirectories(root, "instance-*", SearchOption.TopDirectoryOnly).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }

        foreach (string directory in directories)
        {
            Guid? ownerId = OwnerIdFromDirectory(directory);
            if (ownerId == null) continue;
            SweepInstance(directory, ownerId.Value);
        }
    }

    private static Guid? OwnerIdFromDirectory(string directory)
    {
        try
        {
            RejectReparsePoint(directory);
            string name = Path.GetFileName(directory);
            return name.StartsWith("instance-", StringComparison.Ordinal)
                && Guid.TryParseExact(name[9..], "N", out Guid id) ? id : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private static void SweepInstance(string directory, Guid ownerId)
    {
        string ownerPath = Path.Combine(directory, OwnerFileName);
        FileStream ownerLock;
        try
        {
            RejectReparsePoint(directory);
            RejectReparsePoint(ownerPath);
            ownerLock = OpenExclusive(ownerPath, FileMode.Open);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }

        bool complete;
        using (ownerLock)
        {
            try
            {
                if (!HasExpectedOwner(ownerLock, ownerId)) return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }
            complete = true;
            string[] files;
            try { files = Directory.GetFiles(directory, "*", SearchOption.TopDirectoryOnly); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }

            foreach (string file in files)
            {
                if (string.Equals(file, ownerPath, StringComparison.OrdinalIgnoreCase)) continue;
                if (!IsOwnedSnapshot(file)) { complete = false; continue; }
                try
                {
                    RejectReparsePoint(file);
                    File.Delete(file);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { complete = false; }
            }

            try
            {
                if (Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly).Any())
                    complete = false;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { complete = false; }
            if (!complete) return;
        }

        // Removing the directory itself is deliberately non-recursive. Any
        // unknown file or subdirectory leaves the ownership marker in place.
        try
        {
            File.Delete(ownerPath);
            Directory.Delete(directory, false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            RestoreOwnerMarker(directory, ownerPath, ownerId);
        }
    }

    private static void RestoreOwnerMarker(string directory, string ownerPath, Guid ownerId)
    {
        try
        {
            if (!Directory.Exists(directory)) return;
            RejectReparsePoint(directory);
            if (File.Exists(ownerPath)) return;
            using var owner = new FileStream(ownerPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            owner.Write(OwnerRecord(ownerId));
            owner.Flush(true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static bool HasExpectedOwner(FileStream ownerLock, Guid ownerId)
    {
        if (ownerLock.Length != OwnerMagic.Length + 32) return false;
        byte[] record = new byte[checked((int)ownerLock.Length)];
        ownerLock.ReadExactly(record);
        byte[] expected = OwnerRecord(ownerId);
        return CryptographicOperations.FixedTimeEquals(record, expected);
    }

    private static byte[] OwnerRecord(Guid ownerId)
        => [.. OwnerMagic, .. Encoding.ASCII.GetBytes(ownerId.ToString("N"))];

    private static bool IsOwnedSnapshot(string path)
    {
        string name = Path.GetFileName(path);
        return name.StartsWith(SnapshotPrefix, StringComparison.Ordinal)
            && name.EndsWith(SnapshotSuffix, StringComparison.OrdinalIgnoreCase)
            && Guid.TryParseExact(name[SnapshotPrefix.Length..^SnapshotSuffix.Length], "N", out _);
    }

    private static FileStream OpenExclusive(string path, FileMode mode)
    {
        if (File.Exists(path) || Directory.Exists(path)) RejectReparsePoint(path);
        var stream = new FileStream(path, mode, FileAccess.ReadWrite, FileShare.None);
        try
        {
            RejectReparsePoint(path);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static FileStream? TryOpenSweepLock(string root)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return OpenExclusive(Path.Combine(root, SweepFileName), FileMode.OpenOrCreate); }
        catch (IOException error) when (IsSharingViolation(error)) { return null; }
    }

    private static bool IsSharingViolation(IOException error)
        => (error.HResult & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000)
            && (error.HResult & 0xffff) is 32 or 33;

    private static void RejectReparsePoint(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Refusing PVF snapshot reparse point: {path}");
    }
}
