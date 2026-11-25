using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeCeraGoods(uint GoodsNo, int Group, int ItemId, int Count,
    int Gold, int WinPoint, int Cera, int Mileage, int Expiry, byte Sticker, int Featured,
    string Source, bool GiftDisallowed = false, bool PointDisallowed = false,
    bool CartDisallowed = false, bool GiftOnly = false, bool StackBuy = true);
internal sealed record NativeCeraBuyLimit(bool AccountScope, uint GoodsNo, int Limit, int IntervalDays,
    DateTime Begin, DateTime End);
internal sealed record NativeCeraBonusRow(int ItemId, ushort Count, int CumulativeRate);
internal sealed record NativeCeraBonusRange(int Minimum, int Maximum, NativeCeraBonusRow[] Rows);

/// <summary>Archive-owned native cash goods. No A21 price tables or manufactured prices.</summary>
internal sealed class NativeCeraCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeCeraCatalog> Catalogs = new();
    internal IReadOnlyDictionary<uint, NativeCeraGoods> Goods { get; }
    private IReadOnlyList<NativeCeraBonusRange> BonusRanges { get; }
    internal IReadOnlyDictionary<uint, NativeCeraBuyLimit> BuyLimits { get; private init; } =
        new Dictionary<uint, NativeCeraBuyLimit>();
    internal IReadOnlySet<int> PremiumItems { get; private init; } = new HashSet<int>();
    private NativeCeraCatalog(IReadOnlyDictionary<uint, NativeCeraGoods> goods,
        IReadOnlyList<NativeCeraBonusRange> bonusRanges)
    { Goods = goods; BonusRanges = bonusRanges; }

    internal NativeCeraOutput? DrawBonus(int usedCera, int eventRate, Func<int, int> draw)
    {
        if (draw(1000) > eventRate) return null;
        foreach (var range in BonusRanges)
        {
            if (usedCera < range.Minimum || usedCera > range.Maximum) continue;
            int value = draw(1000);
            var selected = Array.Find(range.Rows, row => row.CumulativeRate > value);
            if (selected != null)
                return selected.ItemId == -1 ? null : new(selected.ItemId, selected.Count);
        }
        return null;
    }

    internal static NativeCeraCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value =>
    {
        var parsed = Parse(new[] { "etc/newcashshop.etc", "cashshop/sudden_shop_1.shp", "cashshop/sudden_shop_2.shp", "cashshop/sudden_shop_3.shp" }
            .Select(path => (path, value.Tokens(path))));
        return new(parsed.Goods, parsed.BonusRanges)
        { BuyLimits = ParseLimits(value.Tokens("etc/newcashshop_restrict.etc")),
          PremiumItems = ParsePremiumItems(value.Tokens("etc/premiumlist_new.etc")) };
    });

    private static IReadOnlySet<int> ParsePremiumItems(IReadOnlyList<ScriptToken> tokens)
    {
        const string path = "etc/premiumlist_new.etc";
        var targets = new Dictionary<int, int>();
        var items = new Dictionary<int, List<int>>();
        int type = 0;
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at] is not { Type: 5, Text: "[type]" or "[target item]" or "[item]" }) continue;
            string tag = tokens[at].Text!;
            if (++at == tokens.Count) throw new InvalidDataException($"{path} 缺少 {tag} 数值。");
            int number = tokens[at].ScanInt(path);
            switch (tag)
            {
                case "[type]": type = number; break;
                case "[target item]": targets[type] = number; break;
                case "[item]":
                    if (!items.TryGetValue(type, out var entries)) items[type] = entries = [];
                    entries.Add(number);
                    while (++at < tokens.Count && tokens[at] is not { Type: 5, Text: "[/item]" }) { }
                    if (at == tokens.Count) throw new InvalidDataException($"{path} 缺少 [/item]。");
                    break;
            }
        }
        // CUserPremium::load registers the target only when this type has no explicit item rows.
        var result = new HashSet<int>();
        foreach (int id in items.Values.SelectMany(entries => entries)
            .Concat(targets.Where(pair => !items.ContainsKey(pair.Key)).Select(pair => pair.Value)))
            if (id != 0 && !result.Add(id)) throw new InvalidDataException($"{path} 重复注册会员物品 {id}。");
        return result;
    }

    // CDataManager::init 0x... sets Etc/NewCashShop.etc; CItemList::init loads
    // that table and then the three sudden shops, assigning by goods number.
    internal static NativeCeraCatalog Parse(IEnumerable<(string Path, IReadOnlyList<ScriptToken> Tokens)> files)
    {
        var all = new Dictionary<uint, NativeCeraGoods>();
        var giftOnly = new HashSet<uint>();
        var bonusRanges = new List<NativeCeraBonusRange>();
        foreach (var (path, tokens) in files)
        {
            var groups = Enumerable.Range(0, 16).Select(_ => new List<NativeCeraGoods>()).ToArray();
            var services = new List<NativeCeraGoods>();
            for (int at = 0; at < tokens.Count;)
            {
                if (tokens[at].Type != 5) { at++; continue; }
                string tag = tokens[at++].Text!; int end = at;
                while (end < tokens.Count && tokens[end].Type != 5) end++;
                if (tag.StartsWith("[/", StringComparison.Ordinal)) { at = end; continue; }
                bool generic = tag is "[coin]" or "[national coin]" or "[item]" or "[national item]"
                    or "[avatar dye]" or "[premium]" or "[national premium]" or "[creature]" or "[national creature]"
                    or "[avagacha coupon]" or "[cargo upgrade kit]" or "[cho service]" or "[creature coupon]" or "[avatar coin]";
                bool avatar = tag is "[avatar]" or "[national avatar]" or "[dont trade avatar]";
                bool package = tag is "[package]" or "[national package]";
                if (generic || avatar || package || tag == "[mileage item]")
                {
                    int group = tag switch
                    {
                        "[coin]" or "[national coin]" => 1,
                        "[avatar]" or "[national avatar]" or "[dont trade avatar]" => 0,
                        "[premium]" or "[national premium]" => 9,
                        "[creature]" or "[national creature]" => 3,
                        "[package]" or "[national package]" => 7,
                        "[mileage item]" => 11,
                        _ => 2
                    };
                    // The importer's storage group can differ from the checkout handler (dye and avatar coins).
                    var rows = groups[tag switch { "[avatar dye]" => 15, "[avatar coin]" => 0, _ => group }];
                    if (tag is "[avatar]" or "[coin]" or "[item]" or "[premium]" or "[creature]" or "[package]" or "[mileage item]" or "[avatar dye]")
                        rows.Clear();
                    int Int()
                    {
                        if (at >= end) throw new InvalidDataException($"Malformed CERA {tag} in {path}.");
                        return tokens[at++].ScanInt(tag);
                    }
                    void Text()
                    {
                        if (at >= end) throw new InvalidDataException($"Missing CERA text in {path}.");
                        if (tokens[at].Type == 9)
                        {
                            at++;
                            if (at >= end || tokens[at++].Type != 10) throw new InvalidDataException($"Malformed translated CERA text in {path}.");
                        }
                        else if (tokens[at++].Type is not (6 or 7 or 8)) throw new InvalidDataException($"Malformed CERA product name in {path}.");
                    }
                    while (at < end)
                    {
                        int goods = Int(), item = 0, count = 1, gold = 0, wp = 0, cera = 0, mileage = 0, expiry = 0, sticker = 0, featured = 0;
                        if (avatar)
                        {
                            item = Int(); expiry = Int(); sticker = Int(); featured = Int(); _ = Int();
                            if (tag == "[dont trade avatar]") { _ = Int(); continue; }
                        }
                        else if (package)
                        { item = Int(); gold = Int(); wp = Int(); cera = Int(); Text(); sticker = Int(); featured = Int(); expiry = Int(); _ = Int(); }
                        else if (group == 11)
                        { _ = Int(); item = Int(); count = Int(); mileage = Int(); Text(); sticker = Int(); }
                        else
                        { item = Int(); count = Int(); gold = Int(); wp = Int(); cera = Int(); Text(); sticker = Int(); featured = Int(); }
                        if (goods < 0) continue; // native sentinel products are not real purchasable IDs
                        if (goods == 0 || item <= 0 || count is < 1 or > ushort.MaxValue || gold < 0 || wp < 0 || cera < 0 || mileage < 0 || sticker is < 0 or > 255)
                            throw new InvalidDataException($"Invalid CERA goods {goods} in {path}.");
                        var product = new NativeCeraGoods((uint)goods, group, item, count, gold, wp, cera, mileage,
                            expiry, (byte)sticker, featured, path);
                        if (tag is "[avagacha coupon]" or "[cargo upgrade kit]" or "[cho service]" or "[creature coupon]") services.Add(product);
                        else rows.Add(product);
                    }
                }
                else if (tag is "[gift disallowance]" or "[cerapoint disallowance]" or "[cart disallowance]" or "[gift only]" or "[not stackable buy]")
                {
                    var numbers = new HashSet<uint>();
                    while (at < end)
                    {
                        int id = tokens[at++].ScanInt(tag);
                        if (id >= 0) numbers.Add((uint)id);
                    }
                    if (tag == "[gift only]") giftOnly.UnionWith(numbers);
                    else foreach (var rows in groups)
                    {
                        var seen = new HashSet<uint>();
                        for (int i = 0; i < rows.Count; i++)
                        {
                            var row = rows[i];
                            if (!numbers.Contains(row.GoodsNo) || (tag != "[not stackable buy]" && !seen.Add(row.GoodsNo))) continue;
                            rows[i] = tag switch
                            {
                                "[gift disallowance]" => row with { GiftDisallowed = true },
                                "[cart disallowance]" => row with { CartDisallowed = true },
                                "[cerapoint disallowance]" => row with { PointDisallowed = true },
                                _ => row with { StackBuy = false }
                            };
                        }
                    }
                }
                else if (tag == "[bonus item info]") ReadBonusRanges(tokens, at, end, path, bonusRanges);
                at = end;
            }
            groups[2].AddRange(services);
            foreach (var row in groups.SelectMany(rows => rows))
                all[row.GoodsNo] = row.Featured == 0 ? row : row with { GiftDisallowed = true };
        }
        foreach (uint number in giftOnly)
            if (all.TryGetValue(number, out var row)) all[number] = row with { GiftOnly = true };
        if (all.Count == 0) throw new InvalidDataException("Native CERA goods catalog is empty.");
        return new(all, bonusRanges.AsReadOnly());
    }

    private static void ReadBonusRanges(IReadOnlyList<ScriptToken> tokens, int at, int end, string path,
        List<NativeCeraBonusRange> ranges)
    {
        InvalidDataException Malformed() => new($"Malformed CERA [bonus item info] in {path} at token {at}.");
        int Int()
        {
            if (at >= end) throw Malformed();
            var token = tokens[at++];
            if (token.Type == 2) return token.Integer;
            if (token.Type == 4)
            {
                double value = Math.Truncate(token.Float);
                if (value >= int.MinValue && value <= int.MaxValue) return (int)value;
            }
            throw Malformed();
        }

        while (at < end)
        {
            int minimum = Int(), maximum = Int(), items = Int();
            if (items <= 0 || items > (end - at) / 3) throw Malformed();
            long rate = 0;
            var rows = new NativeCeraBonusRow[items];
            for (int index = 0; index < items; index++)
            {
                int item = Int();
                ushort count = unchecked((ushort)Int());
                rate += Int();
                if (rate is < int.MinValue or > int.MaxValue) throw Malformed();
                rows[index] = new(item, count, (int)rate);
            }
            if (rate != 1000) throw Malformed();
            ranges.Add(new(minimum, maximum, rows));
        }
    }

    private static IReadOnlyDictionary<uint, NativeCeraBuyLimit> ParseLimits(IReadOnlyList<ScriptToken> tokens)
    {
        var result = new Dictionary<uint, NativeCeraBuyLimit>(); string? section = null;
        for (int at = 0; at < tokens.Count;)
        {
            if (tokens[at].Type == 5) { section = tokens[at++].Text; continue; }
            if (section is not ("[account restrict]" or "[character restrict]"))
                throw new InvalidDataException("Unknown native CERA restriction section.");
            int Int()
            {
                if (at >= tokens.Count) throw new InvalidDataException("Malformed native CERA daily restriction.");
                return tokens[at++].ScanInt("etc/newcashshop_restrict.etc");
            }
            int goods = Int(), limit = Int(), interval = Int();
            DateTime Date()
            {
                int year = Int(), month = Int(), day = Int(), hour = Int();
                try
                {
                    var date = new DateTime(year, month, day, hour, 0, 0, DateTimeKind.Unspecified);
                    _ = NativeCeraLimitSchedule.ToUtc(date);
                    return date;
                }
                catch (ArgumentOutOfRangeException error)
                {
                    throw new InvalidDataException($"etc/newcashshop_restrict.etc 商城商品 {goods} 的限购日期无效 ({year}-{month}-{day} {hour}:00)。", error);
                }
            }
            DateTime begin = Date(), end = Date(); _ = Int();
            if (goods <= 0 || limit < 0 || interval < 0 || end < begin
                || !result.TryAdd((uint)goods, new(section == "[account restrict]", (uint)goods, limit, interval, begin, end)))
                throw new InvalidDataException("Invalid or duplicate native CERA daily restriction.");
        }
        return result;
    }
}
