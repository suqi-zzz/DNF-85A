using System.Globalization;
using System.Net;

namespace Native85Server.Data;

internal sealed record NativeChannelSchedule(int ResetHour)
{
    internal IReadOnlyList<IPEndPoint> StunEndpoints { get; init; } = [];
    private static IPEndPoint OriginalEndpoint() => new(IPAddress.Parse("127.0.0.2"), 7101);
    internal IPEndPoint DirectoryEndpoint { get; private init; } = OriginalEndpoint();
    internal static NativeChannelSchedule Load(string dataDirectory)
    {
        string path = Path.Combine(dataDirectory, "cfg", "siroco.cfg");
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "cfg", "siroco.cfg");
        int? hour = null;
        var addresses = new List<IPAddress>();
        var ports = new List<int>();
        foreach (string line in File.ReadLines(path))
        {
            int separator = line.IndexOf('=');
            if (separator < 0) continue;
            string key = line[..separator].Trim(), value = line[(separator+1)..].Trim();
            if (key == "stun_ip")
            {
                if (!IPAddress.TryParse(value,out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || !IPAddress.IsLoopback(address))
                    throw new InvalidDataException($"本地频道 stun_ip 无效：{path}");
                addresses.Add(address);
            }
            if (key == "stun_port")
            {
                if (!int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int port) || port is < 1 or > 65535)
                    throw new InvalidDataException($"本地频道 stun_port 无效：{path}");
                ports.Add(port);
            }
            if (key != "fatigue_time") continue;
            if (!int.TryParse(line[(separator + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture,
                out int parsed) || parsed is < 0 or > 23)
                throw new InvalidDataException($"频道配置 fatigue_time 超出 0 至 23：{path}");
            hour = parsed;
        }
        if ((addresses.Count != 0 || ports.Count != 0) && (addresses.Count != 3 || ports.Count != 3))
            throw new InvalidDataException($"频道 STUN 配置数量无效：{path}");
        return new(hour ?? throw new InvalidDataException($"频道配置缺少 fatigue_time：{path}"))
            { StunEndpoints = addresses.Zip(ports,(ip,port) => new IPEndPoint(ip,port)).ToArray(),
                DirectoryEndpoint = ReadDirectoryEndpoint(dataDirectory) };
    }

    private static IPEndPoint ReadDirectoryEndpoint(string dataDirectory)
    {
        string path = Path.Combine(dataDirectory, "cfg", "channel.cfg");
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "cfg", "channel.cfg");
        if (!File.Exists(path)) return OriginalEndpoint();
        bool server = true;
        string? host = null, portText = null;
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Split(["//", "#"], 2, StringSplitOptions.None)[0].Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                server = line[1..^1].Trim().Equals("server", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!server || line.Length == 0 || line[0] == ';') continue;
            int split = line.IndexOf('=');
            if (split < 0) split = line.IndexOfAny([' ', '\t']);
            if (split < 0) continue;
            string key = line[..split].Trim();
            string value = line[(split + 1)..].Trim();
            if (value.Length >= 2 && value[0] == value[^1] && value[0] is '"' or '\'' or '`')
                value = value[1..^1];
            if (key.Equals("this_ip", StringComparison.OrdinalIgnoreCase)) host = value;
            if (key.Equals("this_tcp_port", StringComparison.OrdinalIgnoreCase)) portText = value;
        }
        if (!int.TryParse(portText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
            throw new InvalidDataException($"频道目录 this_tcp_port 无效或缺失：{path}");
        if (!IPAddress.TryParse(host ?? IPAddress.Loopback.ToString(), out var address)
            || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || !IPAddress.IsLoopback(address))
            throw new InvalidDataException($"本地频道 this_ip 需要 IPv4 回环地址：{path}");
        return new(address, port);
    }

    internal long DayStart(DateTimeOffset now)
    {
        var local = now.ToOffset(TimeSpan.FromHours(8));
        var boundary = new DateTimeOffset(local.Year, local.Month, local.Day, ResetHour, 0, 0, local.Offset);
        return (now < boundary ? boundary.AddDays(-1) : boundary).ToUnixTimeSeconds();
    }
}
