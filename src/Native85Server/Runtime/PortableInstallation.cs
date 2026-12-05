using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal static class PortableInstallation
{
    internal static string ServerData => Path.Combine(AppContext.BaseDirectory, "Data");
    private static string ClientDirectory => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Run"));

    internal static string? FindArchive()
    {
        string local = Path.Combine(ServerData, "Pvf", "Script.pvf");
        if (File.Exists(local)) return local;
        string shared = Path.Combine(ClientDirectory, "Script.pvf");
        return File.Exists(shared) ? shared : null;
    }

    internal static async Task<int> RunTool(string[] args)
    {
        try
        {
            if (args[0] == "--check-runtime")
            {
                if (args.Length != 1) throw new ArgumentException("--check-runtime 不接收参数。");
                CheckRuntime();
                return 0;
            }

            if (args.Length > 3) throw new ArgumentException("用法：--launch-client [DNF.exe 路径] [本地账号]");
            string image = args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(ClientDirectory, "DNF.exe");
            if (!File.Exists(image) || !Path.GetFileName(image).Equals("DNF.exe", StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException($"找不到台服 85A 客户端：{image}");
            string workingDirectory = Path.GetDirectoryName(image)!;
            if (!File.Exists(Path.Combine(workingDirectory, "Script.pvf")))
                throw new FileNotFoundException($"客户端目录缺少 Script.pvf：{workingDirectory}");
            string account = args.Length > 2 ? args[2] : "codex85";
            if (account.Length is < 1 or > 20
                || account.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
                throw new ArgumentException("本地账号须为 1 至 20 位英文字母、数字、连字符或下划线。");

            var endpoint = NativeChannelSchedule.Load(ServerData).DirectoryEndpoint;
            using var probe = new TcpClient(AddressFamily.InterNetwork);
            try { await probe.ConnectAsync(endpoint.Address, endpoint.Port); }
            catch (SocketException ex)
            { throw new IOException($"无法连接频道目录 {endpoint}。请先运行 start-server.cmd 并检查服务端日志。", ex); }

            var start = new ProcessStartInfo(image) { WorkingDirectory = workingDirectory, UseShellExecute = false };
            start.ArgumentList.Add(FormattableString.Invariant(
                $"1?{endpoint.Address}?{endpoint.Port}?{account}?0:00000000000000000000000000000000:0:0:0?1?0?0?20?1?0?0?0?0?0?47316030"));
            using var client = Process.Start(start) ?? throw new IOException($"无法启动客户端：{image}");
            Console.WriteLine($"客户端 PID {client.Id}，频道目录 {endpoint}，本地账号 {account}。");
            return 0;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or Win32Exception or ArgumentException
            or UnauthorizedAccessException or SqliteException or DllNotFoundException or BadImageFormatException
            or EntryPointNotFoundException or TypeInitializationException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    internal static void CheckCipher()
    {
        using var wire = new GameWire();
        byte[] input = Enumerable.Range(1, 32).Select(n => (byte)n).ToArray();
        for (ushort graph = 0; graph < 14; graph++)
        {
            var plain = wire.Transform(graph, wire.Transform(graph, input, decrypt: false), decrypt: true);
            if (!plain.AsSpan().SequenceEqual(input))
                throw new InvalidDataException($"本机加密 DLL 的算法 {graph} 未通过回环校验。");
        }
    }

    private static void CheckRuntime()
    {
        CheckCipher();
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = "SELECT sqlite_version()";
        var version = Convert.ToString(query.ExecuteScalar(), CultureInfo.InvariantCulture);
        var endpoint = NativeChannelSchedule.Load(ServerData).DirectoryEndpoint;
        Console.WriteLine($"PASS Windows x64 runtime, native cipher, SQLite {version}, channel directory {endpoint}");
    }
}
