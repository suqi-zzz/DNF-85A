using System.Globalization;
using System.Net;

namespace Native85Server.Data;

internal sealed record NativeChannelSchedule(int ResetHour)
{
    internal IReadOnlyList<IPEndPoint> StunEndpoints { get; init; } = [];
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
            { StunEndpoints = addresses.Zip(ports,(ip,port) => new IPEndPoint(ip,port)).ToArray() };
    }

    internal long DayStart(DateTimeOffset now)
    {
        var local = now.ToOffset(TimeSpan.FromHours(8));
        var boundary = new DateTimeOffset(local.Year, local.Month, local.Day, ResetHour, 0, 0, local.Offset);
        return (now < boundary ? boundary.AddDays(-1) : boundary).ToUnixTimeSeconds();
    }
}
