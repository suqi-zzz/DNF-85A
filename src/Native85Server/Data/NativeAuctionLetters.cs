using System.Text;
using System.Xml.Linq;

namespace Native85Server.Data;

internal sealed class NativeAuctionLetters
{
    private readonly Dictionary<int, string> _texts;

    internal NativeAuctionLetters(string dataDirectory)
    {
        const string file = "auction-taiwan.xml";
        string path = Path.Combine(dataDirectory, "cfg", file);
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "cfg", file);
        // The VM's C-string terminator is outside the XML 1.0 character set.
        var xml = XDocument.Parse(File.ReadAllText(path).Replace("&#0;\"", "\"", StringComparison.Ordinal));
        var entries = xml.Root?.Element("auction") ?? throw new InvalidDataException("拍卖邮件配置缺少 auction。");
        _texts = entries.Elements("string").ToDictionary(row => (int)row.Attribute("id")!,
            row => (string?)row.Element("twn")?.Attribute("text") ?? throw new InvalidDataException("拍卖邮件配置缺少 twn。"));
        foreach (int id in new[] { 2, 3, 4, 5 })
        {
            if (!_texts.TryGetValue(id, out var value) || value.Split("%s").Length != 3 || !value.Contains("%s%s"))
                throw new InvalidDataException($"拍卖邮件模板 {id} 的物品字段无效。");
        }
        if (!_texts.ContainsKey(7) || !_texts.TryGetValue(100, out var sender) || Encoding.UTF8.GetByteCount(sender) is < 1 or > 29)
            throw new InvalidDataException("拍卖邮件缺少后缀或发件人。");
    }

    internal byte[] Sender => Encoding.UTF8.GetBytes(_texts[100]);
    internal byte[] Outbid(string itemName) => Encode(_texts[0].Replace("%s%s", itemName + _texts[7], StringComparison.Ordinal));
    internal byte[] Sold(string itemName, int price, int deposit, int fee, int payment, int? purchasedCount = null)
    {
        int[] numbers = purchasedCount is int count ? [count, price, deposit, fee, payment] : [price, deposit, fee, payment];
        string[] parts = _texts[purchasedCount.HasValue ? 6 : 1].Split("%d");
        if (parts.Length != numbers.Length + 1) throw new InvalidDataException("拍卖售出邮件的金币字段无效。");
        var text = new StringBuilder();
        for (int i=0; i<parts.Length; i++)
        {
            text.Append(parts[i].Replace("%s%s", itemName + _texts[7], StringComparison.Ordinal));
            if (i<numbers.Length) text.Append(numbers[i].ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return Encode(text.ToString());
    }
    internal byte[] ItemLetter(int id, string itemName)
    {
        string text = _texts[id].Replace("%s%s", itemName + _texts[7], StringComparison.Ordinal);
        // AuctionDictionary uses snprintf with capacity 0xff, including its terminator.
        return Encode(text);
    }

    internal string? NameFromExpiryLetter(byte[] message)
    {
        // Older escrows retained the rendered expiry letter but no separate item name.
        if (message.Length >= 254) return null;
        string text = Encoding.UTF8.GetString(message);
        string[] parts = _texts[3].Split("%s%s", StringSplitOptions.None);
        string suffix = _texts[7] + parts[1];
        if (!text.StartsWith(parts[0], StringComparison.Ordinal) || !text.EndsWith(suffix, StringComparison.Ordinal)
            || text.Length < parts[0].Length + suffix.Length) return null;
        string name = text.Substring(parts[0].Length, text.Length - parts[0].Length - suffix.Length);
        return ItemLetter(3, name).AsSpan().SequenceEqual(message) ? name : null;
    }

    private static byte[] Encode(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return bytes.Length <= 254 ? bytes : bytes[..254];
    }
}
