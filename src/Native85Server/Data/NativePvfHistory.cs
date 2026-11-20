namespace Native85Server.Data;

/// <summary>Durable content-addressed archives needed by pending real reward
/// records. An existing mismatched file is never overwritten or replaced by
/// the newest PVF. These archives contain no invented gameplay data.</summary>
internal sealed class NativePvfHistory(string directory)
{
    internal string DirectoryPath { get; } = Path.GetFullPath(directory);
    private string ArchivePath(string contentHash)
    {
        if (contentHash.Length != 64 || contentHash.Any(value => !Uri.IsHexDigit(value)))
            throw new InvalidDataException("结算PVF内容标识不是有效的SHA-256。");
        return Path.Combine(DirectoryPath, contentHash.ToUpperInvariant() + ".pvf");
    }
    internal NativePvfArchive Open(string contentHash)
    {
        string path = ArchivePath(contentHash);
        if (!File.Exists(path)) throw new FileNotFoundException("缺少已准备结算所需的原始PVF快照，未使用当前设置替代。", path);
        var archive = new NativePvfArchive(path);
        try
        {
            if (!archive.ContentHash.Equals(contentHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("历史PVF内容与结算SHA-256不符，未覆盖归档。");
            return archive;
        }
        catch { archive.Dispose(); throw; }
    }
    internal void Preserve(NativePvfArchive source)
    {
        string hash = source.ContentHash, target = ArchivePath(hash);
        if (File.Exists(target)) { using var existing = Open(hash); return; }
        System.IO.Directory.CreateDirectory(DirectoryPath);
        string temporary = Path.Combine(DirectoryPath, ".native85-" + Guid.NewGuid().ToString("N") + ".partial");
        bool ownsTemporary = false;
        Exception? publishError = null;
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemporary = true;
                source.CopySnapshotTo(output);
                output.Flush(true);
            }
            using (var copied = new NativePvfArchive(temporary))
                if (copied.ContentHash != hash) throw new InvalidDataException("原始PVF快照复制校验失败，未准备结算。");
            try
            {
                File.Move(temporary, target, false);
                ownsTemporary = false;
            }
            catch (IOException) when (File.Exists(target))
            {
                // Another owner may have preserved the same hash first.
                // Validate its complete bytes; never overwrite that path.
                using var winner = Open(hash);
            }
        }
        catch (Exception error)
        {
            publishError = error;
            throw;
        }
        finally
        {
            if (ownsTemporary)
            {
                try { File.Delete(temporary); }
                catch (Exception cleanupError) when (publishError != null
                    && cleanupError is IOException or UnauthorizedAccessException)
                {
                    publishError.Data["PvfHistoryCleanupError"] = cleanupError.Message;
                }
            }
        }
    }
}
