using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeCeraGoods(uint GoodsNo, int Group, int ItemId, int Count,
    int Gold, int WinPoint, int Cera, int Mileage, int Expiry, byte Sticker, int Featured,
    string Source, bool GiftDisallowed = false, bool PointDisallowed = false,
    bool CartDisallowed = false, bool GiftOnly = false, bool StackBuy = true);
internal sealed record NativeCeraBuyLimit(bool AccountScope, uint GoodsNo, int Limit, int IntervalDays,
    DateTime Begin, DateTime End);

/// <summary>Archive-owned native cash goods. No A21 price tables or manufactured prices.</summary>
internal sealed class NativeCeraCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeCeraCatalog> Catalogs = new();
    internal IReadOnlyDictionary<uint, NativeCeraGoods> Goods { get; }
    private IReadOnlyList<(int Minimum, int Maximum)> BonusRanges { get; }
    internal IReadOnlyDictionary<uint, NativeCeraBuyLimit> BuyLimits { get; private init; } =
        new Dictionary<uint, NativeCeraBuyLimit>();
    internal IReadOnlySet<int> PremiumItems { get; private init; } = new HashSet<int>();
    private NativeCeraCatalog(IReadOnlyDictionary<uint, NativeCeraGoods> goods,
        IReadOnlyList<(int Minimum, int Maximum)> bonusRanges)
    { Goods = goods; BonusRanges = bonusRanges; }

    internal bool MayAwardBonus(long maximumCeraSpend) => BonusRanges.Any(range =>
        range.Minimum <= range.Maximum && range.Maximum >= 0 && range.Minimum <= maximumCeraSpend);

    internal static NativeCeraCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value =>
    {
        var parsed = Parse(new[] { "etc/newcashshop.etc", "cashshop/sudden_shop_1.shp", "cashshop/sudden_shop_2.shp", "cashshop/sudden_shop_3.shp" }
            .Select(path => (path, value.Tokens(path))));
        var premiums = value.Tokens("etc/premiumlist_new.etc"); var premiumItems = new HashSet<int>();
        for (int i = 0; i + 1 < premiums.Count; i++)
            if (premiums[i] is { Type: 5, Text: "[target item]" or "[item]" } && premiums[i + 1].Type == 2)
                premiumItems.Add(premiums[i + 1].Integer);
        return new(parsed.Goods, parsed.BonusRanges)
        { BuyLimits = ParseLimits(value.Tokens("etc/newcashshop_restrict.etc")), PremiumItems = premiumItems };
    });

    // CDataManager::init 0x... sets Etc/NewCashShop.etc; CItemList::init loads
    // that table and then the three sudden shops, assigning by goods number.
    internal static NativeCeraCatalog Parse(IEnumerable<(string Path, IReadOnlyList<ScriptToken> Tokens)> files)
    {
        var all = new Dictionary<uint, NativeCeraGoods>();
        var bonusRanges = new List<(int Minimum, int Maximum)>();
        foreach (var (path, tokens) in files)
        {
            var rows = new List<NativeCeraGoods>(); var services = new List<NativeCeraGoods>();
            var flags = new Dictionary<string, HashSet<uint>>();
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
                    // Authoritative non-national section replaces the corresponding group.
                    if (tag is "[avatar]" or "[coin]" or "[item]" or "[premium]" or "[creature]" or "[package]" or "[mileage item]")
                        rows.RemoveAll(row => row.Group == group);
                    int Int()
                    {
                        if (at >= end || tokens[at].Type != 2) throw new InvalidDataException($"Malformed CERA {tag} in {path}.");
                        return tokens[at++].Integer;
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
                    if (!flags.TryGetValue(tag, out var set)) flags[tag] = set = [];
                    while (at < end)
                    {
                        if (tokens[at].Type != 2) throw new InvalidDataException($"Malformed CERA restriction {tag} in {path}.");
                        int id = tokens[at++].Integer; if (id >= 0) set.Add((uint)id);
                    }
                }
                else if (tag == "[bonus item info]") ReadBonusRanges(tokens, at, end, path, bonusRanges);
                at = end;
            }
            bool Flag(string tag, uint goods) => flags.TryGetValue(tag, out var values) && values.Contains(goods);
            foreach (var row in rows.Concat(services))
                all[row.GoodsNo] = row with
                {
                    GiftDisallowed = row.Featured != 0 || Flag("[gift disallowance]", row.GoodsNo),
                    PointDisallowed = Flag("[cerapoint disallowance]", row.GoodsNo),
                    CartDisallowed = Flag("[cart disallowance]", row.GoodsNo),
                    GiftOnly = Flag("[gift only]", row.GoodsNo),
                    StackBuy = !Flag("[not stackable buy]", row.GoodsNo)
                };
        }
        if (all.Count == 0) throw new InvalidDataException("Native CERA goods catalog is empty.");
        return new(all, bonusRanges.AsReadOnly());
    }

    private static void ReadBonusRanges(IReadOnlyList<ScriptToken> tokens, int at, int end, string path,
        List<(int Minimum, int Maximum)> ranges)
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
            for (int index = 0; index < items; index++)
            {
                _ = Int(); // Reward ID and count are not needed to prove the cart cannot match.
                _ = Int();
                rate += Int();
                if (rate is < int.MinValue or > int.MaxValue) throw Malformed();
            }
            if (rate != 1000) throw Malformed();
            ranges.Add((minimum, maximum));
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
                if (at >= tokens.Count || tokens[at].Type != 2) throw new InvalidDataException("Malformed native CERA daily restriction.");
                return tokens[at++].Integer;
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
