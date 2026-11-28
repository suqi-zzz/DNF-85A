using System.Globalization;

namespace Native85Server.Data;

internal sealed class NativeMemberRules(string dataDirectory)
{
    private string[] Rows(string name)
    {
        string local = Path.Combine(dataDirectory, "cfg", name);
        string path = File.Exists(local) ? local : Path.Combine(AppContext.BaseDirectory, "cfg", name);
        return File.ReadAllLines(path).Select(row => row.Trim()).Where(row => row.Length != 0 && row[0] != '#').ToArray();
    }

    internal int Capacity(int level)
    {
        var rows = Rows("member_cnt_config.tbl");
        if (rows.Length is 0 or > 10) throw new InvalidDataException("师徒名额表长度无效。");
        int index = level / 10;
        if (index < 0 || index >= rows.Length) return 0;
        var row = rows[index].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (row.Length != 3 || !int.TryParse(row[2], out int limit) || limit is < 0 or > 10)
            throw new InvalidDataException("师徒名额表记录无效。");
        return limit;
    }

    internal int[] ExperienceThresholds()
    {
        var rows = Rows("member_exp.tbl");
        var thresholds = rows.Select(row => int.Parse(row, CultureInfo.InvariantCulture)).ToArray();
        if (thresholds.Length is < 2 or > 11 || thresholds[0] != 0 ||
            thresholds.Zip(thresholds.Skip(1)).Any(pair => pair.First >= pair.Second))
            throw new InvalidDataException("师徒经验表无效。");
        return thresholds;
    }

    internal static (byte Level, uint Current, uint Next) Progress(int[] thresholds, uint experience)
    {
        uint value = Math.Min(experience, checked((uint)thresholds[^1]));
        int level = 1;
        while (level < thresholds.Length - 1 && value > thresholds[level]) level++;
        uint start = checked((uint)thresholds[level - 1]);
        return (checked((byte)level), value - start, checked((uint)thresholds[level]) - start);
    }
}
