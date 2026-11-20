using Microsoft.Data.Sqlite;

namespace Native85Server.Verification;

/// <summary>Own one newly created temporary tree; retain failed runs for diagnosis.</summary>
internal sealed class NativeSelfTestWorkspace : IDisposable
{
    private readonly string _parent;
    private readonly string _identity = Guid.NewGuid().ToString("N");
    private readonly string _marker;
    private bool _completed;
    internal string Root { get; }
    internal NativeSelfTestWorkspace()
    {
        string temporaryRoot = Environment.GetEnvironmentVariable("NATIVE85_SELFTEST_TEMP_ROOT") ?? Path.GetTempPath();
        _parent = Path.GetFullPath(Path.Combine(temporaryRoot, "Native85Server-tests"));
        Root = Path.GetFullPath(Path.Combine(_parent, _identity));
        if (Directory.Exists(Root)) throw new IOException("自测临时目录已存在，拒绝覆盖。");
        Directory.CreateDirectory(Root);
        _marker = Path.Combine(Root, ".native85-selftest-owner");
        File.WriteAllText(_marker, _identity);
        Console.WriteLine($"SELFTEST_WORKSPACE {Root}");
    }
    internal void Complete() => _completed = true;
    public void Dispose()
    {
        if (!_completed) return;
        // Check the absolute target and ownership before recursive removal.
        // Only this invocation's fresh GUID tree is eligible, never the
        // shared parent or another run's retained failure artifacts.
        var directory = new DirectoryInfo(Path.GetFullPath(Root));
        if (!string.Equals(directory.Parent?.FullName, _parent, StringComparison.OrdinalIgnoreCase)
            || directory.Name != _identity || File.ReadAllText(_marker) != _identity
            || (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("自测临时目录所有权或绝对路径校验失败，保留现场。");
        var pending = new Stack<DirectoryInfo>(); pending.Push(directory);
        while (pending.TryPop(out var current))
            foreach (var child in current.EnumerateFileSystemInfos())
            {
                if ((child.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("自测临时目录包含重解析路径，保留现场。");
                if (child is DirectoryInfo nested) pending.Push(nested);
            }
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory.FullName, true);
        Console.WriteLine($"SELFTEST_WORKSPACE_CLEANED {Root}");
    }
}
