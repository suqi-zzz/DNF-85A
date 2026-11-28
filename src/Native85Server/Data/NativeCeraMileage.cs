using System.Globalization;
using System.Text;

namespace Native85Server.Data;

internal sealed class NativeCeraMileage
{
    internal const string Resource = "nexon/cerashopmileage.txt";
    private readonly int _defaultRate;
    private readonly Dictionary<int, int> _rates = [];

    internal NativeCeraMileage(byte[] data)
    {
        int end = Array.IndexOf(data, (byte)0xff);
        string[] lines = Encoding.Latin1.GetString(data, 0, end < 0 ? data.Length : end).Split('\n');
        int? defaultRate = null;
        foreach (var row in Rows("default", ["percent"]))
        {
            defaultRate = row[0];
            break;
        }
        if (defaultRate is null or < 0 or > 1000)
            throw new InvalidDataException($"{Resource} 缺少有效的默认里程返还比例。");
        _defaultRate = defaultRate.Value;
        foreach (var row in Rows("item", ["ipg_no", "percent"]))
        {
            // Arad_Mileage_Data::find returns the first row. A prior negative
            // rate also acts as the native not-found sentinel during loading.
            if (!_rates.TryAdd(row[0], row[1]) && _rates[row[0]] >= 0)
                throw new InvalidDataException($"{Resource} 的商品 {row[0]} 重复设置里程。");
        }

        IEnumerable<int[]> Rows(string name, string[] fields)
        {
            string section = $"[{name}]";
            int header = Array.FindIndex(lines, line => line.TrimStart().StartsWith(section, StringComparison.Ordinal));
            if (header < 0) throw new InvalidDataException($"{Resource} 缺少 {section}。");
            string[] columns = Split(lines[header].TrimStart()[section.Length..]);
            int[] indices = fields.Select(field => Array.FindLastIndex(columns, column =>
                column.Split('/').Contains(field, StringComparer.Ordinal))).ToArray();
            if (indices.Contains(-1)) throw new InvalidDataException($"{Resource} 的 {section} 缺少必要列。");
            for (int i = header + 1; i < lines.Length; i++)
            {
                string[] values = Split(lines[i]);
                if (values.Length == 0 || values[0].StartsWith('[')) yield break;
                if (values.Length <= columns.Length) throw new InvalidDataException($"{Resource} 第 {i + 1} 行不完整。");
                // The first token names the row. GetInt uses atoi on the named column.
                yield return indices.Select(index => ReadInt(values[index + 1])).ToArray();
            }
        }
    }

    private static string[] Split(string line) => line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);

    private static int ReadInt(string text)
    {
        int digits = text[0] is '+' or '-' ? 1 : 0;
        int end = digits;
        while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
        if (end == digits) return 0;
        if (int.TryParse(text.AsSpan(0, end), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value))
            return value;
        throw new InvalidDataException($"{Resource} 的数值超出整数范围。");
    }

    internal int Earned(uint goodsNo, int ceraPrice)
    {
        int rate = _rates.GetValueOrDefault(unchecked((int)goodsNo), -1);
        if ((uint)rate > 1000) rate = _defaultRate;
        return (int)((long)ceraPrice * rate / 1000);
    }
}
