using System.Globalization;

namespace Native85Server.Data;

internal sealed class NativeChannelCapacity
{
    private readonly Dictionary<int, int> _channels = [];
    private int? _default;

    internal NativeChannelCapacity(string dataDirectory)
    {
        LoadDirectory(Path.Combine(AppContext.BaseDirectory, "cfg"));
        LoadDirectory(Path.Combine(dataDirectory, "cfg"));
        if (_default == null) throw new InvalidDataException("希罗克通用频道配置缺少 max_user_num。");
    }

    private void LoadDirectory(string directory)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory, "siroco*.cfg"))
        {
            string suffix = Path.GetFileNameWithoutExtension(file)["siroco".Length..];
            byte channel = 0;
            if (suffix.Length != 0 && !byte.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out channel)) continue;
            foreach (string line in File.ReadLines(file))
            {
                int split = line.IndexOf('=');
                if (split < 0 || line[..split].Trim() != "max_user_num") continue;
                if (!int.TryParse(line[(split+1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int limit))
                    throw new InvalidDataException($"频道容量 max_user_num 无效：{file}");
                if (suffix.Length == 0) _default = limit;
                else _channels[channel] = limit;
            }
        }
    }

    internal int For(int channel) => _channels.GetValueOrDefault(channel, _default!.Value);
}
