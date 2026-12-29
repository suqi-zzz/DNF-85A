using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeCeraGoods(uint GoodsNo, int Group, int ItemId, int Count,
    int Gold, int WinPoint, int Cera, int Mileage, int Expiry, byte Sticker, int Featured,
    string Source, bool GiftDisallowed = false, bool PointDisallowed = false,
    bool CartDisallowed = false, bool GiftOnly = false, bool StackBuy = true, int MileageSubgroup = 0)
{
    // CCeraShop::IsSpecialItem maps item 821 to the skill-style response.
    internal bool UnlocksSkillStyle => ItemId == 821 && Group is 2 or 7 or 9;
}
internal sealed record NativePremiumProduct(int Type, int TargetItem, byte Days, bool Restricted, int FixedExpiry, bool LocalRealm)
{
    internal bool SupportsCheckout => Days != 0 && (Type is 8 or 12 or 22 or 27 or 29 or 33 or 79 or 92 || DiscountPercent>0);
    internal int DiscountPercent {get;init;}
    internal int ExperiencePercent { get; init; }
    internal int FatiguePercent { get; init; }
    internal int AdvantageExperience { get; init; }
    internal int InventoryPercent { get; init; }
    internal int QuestDropPercent { get; init; }
    internal int[] IndependentDropPercent { get; init; } = [];
    internal int OverSkill { get; init; }
    internal int AdvantageCoins {get;init;}
    internal bool LevelGoldBonus {get;init;}
    internal int[] ApplyWeekdays {get;init;}=[];
    internal IReadOnlyDictionary<string,int> OverEquip { get; init; } = new Dictionary<string,int>();
}
internal sealed record NativeCeraBuyLimit(bool AccountScope, uint GoodsNo, int Limit, int IntervalDays,
    DateTime Begin, DateTime End);
internal sealed record NativeCeraBonusRow(int ItemId, ushort Count, int CumulativeRate);
internal sealed record NativeCeraBonusRange(int Minimum, int Maximum, NativeCeraBonusRow[] Rows);
internal sealed record NativeCeraCountReward(byte Threshold, int ItemId, ushort Value);

/// <summary>Archive-owned native cash goods. No A21 price tables or manufactured prices.</summary>
internal sealed class NativeCeraCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeCeraCatalog> Catalogs = new();
    internal IReadOnlyDictionary<uint, NativeCeraGoods> Goods { get; }
    internal IReadOnlyDictionary<int,int> RestrictCodes { get; private init; } = new Dictionary<int,int>();
    internal IReadOnlySet<int> RestrictedItems { get; private init; } = new HashSet<int>();
    private IReadOnlyList<NativeCeraBonusRange> BonusRanges { get; }
    internal IReadOnlyDictionary<uint, NativeCeraBuyLimit> BuyLimits { get; private init; } =
        new Dictionary<uint, NativeCeraBuyLimit>();
    internal IReadOnlySet<int> PremiumItems { get; private init; } = new HashSet<int>();
    internal IReadOnlyDictionary<int, NativePremiumProduct> Contracts { get; private init; } = new Dictionary<int, NativePremiumProduct>();
    internal IReadOnlyDictionary<int, NativePremiumProduct> ContractsByType { get; private init; } = new Dictionary<int, NativePremiumProduct>();
    internal NativePremiumProduct GrowthContract => ContractsByType.TryGetValue(79,out var definition) ? definition
        : throw new InvalidDataException("读取已生效的成长契约收益时，etc/premiumlist_new.etc 缺少 79 型物品定义。");
    internal const string AvatarRoulettePath = "etc/avatar_roulette_jar.etc";
    internal int AvatarCoinItem { get; private init; }
    private NativeCeraMileage? Mileage { get; init; }
    internal const string PurchaseRewardsPath = "cashshop/purcahsebonusitem.shp";
    internal IReadOnlyDictionary<uint, NativeCeraCountReward[]> PurchaseRewards { get; private init; } =
        new Dictionary<uint, NativeCeraCountReward[]>();
    internal int EarnedMileage(NativeCeraGoods goods) => goods.Group == 11 ? 0
        : (Mileage ?? throw new InvalidOperationException("商城里程表尚未加载。")).Earned(goods.GoodsNo, goods.Cera);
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
        var contracts = ParsePremiumItems(value,out var byType);
        return new(parsed.Goods, parsed.BonusRanges)
        { BuyLimits = ParseLimits(value.Tokens("etc/newcashshop_restrict.etc")),
          RestrictCodes = parsed.RestrictCodes, RestrictedItems = parsed.RestrictedItems, AvatarCoinItem = ReadAvatarCoinItem(value.Tokens(AvatarRoulettePath)),
          Mileage = new NativeCeraMileage(value.Read(NativeCeraMileage.Resource)),
          PurchaseRewards = ReadPurchaseRewards(value.Tokens(PurchaseRewardsPath)),
          Contracts = contracts, ContractsByType = byType,
          PremiumItems = contracts.Keys.ToHashSet() };
    });

    private static int ReadAvatarCoinItem(IReadOnlyList<ScriptToken> tokens)
    {
        int item = 0;
        for (int at = 0; at < tokens.Count; at++)
            if (tokens[at] is { Type: 5, Text: "[avatar coin info]" })
            {
                if (++at >= tokens.Count) throw new InvalidDataException($"时装币配置截断：{AvatarRoulettePath}");
                item = tokens[at].ScanInt(AvatarRoulettePath);
            }
        return item;
    }

    private static Dictionary<uint, NativeCeraCountReward[]> ReadPurchaseRewards(IReadOnlyList<ScriptToken> tokens)
    {
        var result = new Dictionary<uint, NativeCeraCountReward[]>();
        int at = 0;
        int Number()
        {
            if (at >= tokens.Count) throw new InvalidDataException($"{PurchaseRewardsPath} 的奖励记录截断。");
            return tokens[at++].ScanInt(PurchaseRewardsPath);
        }
        while (at < tokens.Count)
        {
            if (tokens[at++] is not { Type: 5, Text: "[bonus]" }) continue;
            uint goodsNo = unchecked((uint)Number());
            var rows = new List<NativeCeraCountReward>();
            var thresholds = new HashSet<byte>();
            while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4)
            {
                byte threshold = unchecked((byte)Number());
                if (!thresholds.Add(threshold))
                    throw new InvalidDataException($"{PurchaseRewardsPath} 商品 {goodsNo} 的次数 {threshold} 重复。");
                rows.Add(new(threshold, Number(), unchecked((ushort)Number())));
            }
            if (!result.TryAdd(goodsNo, rows.ToArray()))
                throw new InvalidDataException($"{PurchaseRewardsPath} 商品 {goodsNo} 重复。");
        }
        return result;
    }

    private sealed class PremiumSection
    {
        internal int Target, Days, Expiry, OverSkill, ExperiencePercent, QuestDropPercent, Discount;
        internal int FatiguePercent,AdvantageExperience,InventoryPercent;
        internal List<int> IndependentDropPercent = [];
        internal Dictionary<string,int> OverEquip = [];
        internal bool Local;
        internal bool Advantage;
        internal int Coins;
        internal bool GoldBonus;
        internal int[] Weekdays=[];
        internal readonly List<(int Item, byte Days, bool Restricted)> Items = [];
    }

    private static Dictionary<int, NativePremiumProduct> ParsePremiumItems(NativePvfArchive archive,
        out Dictionary<int,NativePremiumProduct> byType)
    {
        const string path = "etc/premiumlist_new.etc";
        var tokens=archive.Tokens(path);
        var sections = new Dictionary<int, PremiumSection>();
        var equipmentGroups = new List<string[]> { Array.Empty<string>() };
        int at = 0;
        var section = sections[0] = new();
        // This client keeps the type-28 discount in the older table, without a target-item field.
        if(!Enumerable.Range(0,tokens.Count-1).Any(i=>tokens[i].Text=="[type]" && tokens[i+1].Integer==28))
        {
            const string legacy="etc/premiumlist.etc";
            var old=archive.Tokens(legacy);
            int start=Enumerable.Range(0,old.Count-1).FirstOrDefault(i=>old[i].Text=="[type]" && old[i+1].Integer==28,-1);
            if(start>=0)
            {
                tokens=[..tokens,old[start],..old.Skip(start+1).TakeWhile(t=>t.Text!="[type]")];
            }
        }
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        while (at < tokens.Count)
        {
            var tag = tokens[at++];
            if (tag.Type != 5) continue;
            switch (tag.Text)
            {
                case "[overequip list]":
                    while (at < tokens.Count && tokens[at].Type != 5)
                    {
                        int count = Number();
                        if (count is < 0 or > 27 || count > tokens.Count - at) throw new InvalidDataException(path);
                        string[] names = new string[count];
                        for (int j=0; j<count; j++)
                            names[j] = tokens[at++].Text ?? throw new InvalidDataException(path);
                        equipmentGroups.Add(names);
                    }
                    break;
                case "[over skill]": section.OverSkill = checked((ushort)Number()); break;
                case "[cerashop discount rate]":
                    section.Discount=Number();
                    if(section.Discount is <0 or >100) throw new InvalidDataException($"{tag.SourcePath} 商城折扣比例超出 0–100：{section.Discount}");
                    break;
                case "[bonus exp]": section.ExperiencePercent = Number(); break;
                case "[exp]": section.AdvantageExperience=checked((ushort)Number());break;
                case "[fatigue]": section.FatiguePercent=checked((ushort)Number());break;
                case "[inventory limit]": section.InventoryPercent=checked((ushort)Number());break;
                case "[quest item drop rate]": section.QuestDropPercent = Number(); break;
                case "[independent drop rate]":
                    while (at<tokens.Count && tokens[at].Type!=5) section.IndependentDropPercent.Add(Number());
                    break;
                case "[over equipinfo]":
                    int groups = Number();
                    if (groups is < 0 or > 5) throw new InvalidDataException(path);
                    for (int j=0; j<groups; j++)
                    {
                        int group=Number(), rate=Number();
                        if ((uint)group >= equipmentGroups.Count || rate < 0) throw new InvalidDataException(path);
                        foreach (string name in equipmentGroups[group])
                            section.OverEquip[name] = Math.Max(section.OverEquip.GetValueOrDefault(name),rate);
                    }
                    break;
                case "[type]":
                    int type = Number();
                    if (!sections.TryGetValue(type, out section!)) section = sections[type] = new();
                    break;
                case "[target item]": section.Target = Number(); break;
                case "[attr]":
                    if(at>=tokens.Count || tokens[at++] is not {Type:7,Text:"[bonus]" or "[term]"} attribute)
                        throw new InvalidDataException($"{path} [attr] 需要 [bonus] 或 [term]。");
                    section.Advantage=attribute.Text=="[bonus]";
                    break;
                case "[gold bonus]":
                    section.GoldBonus = at < tokens.Count ? tokens[at++].Text switch {
                        "[true]" => true, "[false]" => false, _ => throw new InvalidDataException(path + " [gold bonus]")
                    } : throw new InvalidDataException(path + " [gold bonus] 缺值");
                    break;
                case "[coin]":
                    section.Coins=Number();
                    if(section.Coins<0)throw new InvalidDataException(path+" [coin] 负数");
                    break;
                case "[apply date]":
                    var daysOfWeek=new List<int>();
                    while(at<tokens.Count && tokens[at].Type!=5)
                    {
                        int weekday=Number();
                        if(weekday is <-1 or >6 || daysOfWeek.Count==7)throw new InvalidDataException($"{path} [apply date] 星期越界：{weekday}。");
                        daysOfWeek.Add(weekday);
                    }
                    section.Weekdays=daysOfWeek.TakeWhile(value=>value!=-1).ToArray();break;
                case "[term]": section.Days = Number(); break;
                case "[expire time]": section.Expiry = Number(); break;
                case "[apply target server]":
                    section.Local = at < tokens.Count ? tokens[at++].Text switch {
                        "self" => true, "all" => false, _ => throw new InvalidDataException(path)
                    } : throw new InvalidDataException(path);
                    break;
                case "[item]":
                    int item = Number();
                    byte days = 0, restriction = 0;
                    while (at < tokens.Count && tokens[at] is not { Type: 5, Text: "[/item]" })
                    {
                        var field = tokens[at++];
                        if (field is not { Type: 5, Text: "[term]" or "[restrict]" }) continue;
                        while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4)
                        {
                            byte value = unchecked((byte)Number());
                            if (field.Text == "[term]") days = value;
                            else restriction = value;
                        }
                    }
                    if (at == tokens.Count) throw new InvalidDataException($"{path} 缺少 [/item]。");
                    at++;
                    section.Items.Add((item, days, restriction != 0));
                    break;
            }
        }
        var result = new Dictionary<int, NativePremiumProduct>();
        byType=[];
        foreach (var (type, row) in sections)
        {
            if(type==28 && row.Target==0) row.Target=48;
            if (type==79 && row.IndependentDropPercent.Count!=4)
                throw new InvalidDataException($"{path} 会员 79 的独立掉落应有四个人数档，实际 {row.IndependentDropPercent.Count}。");
            if (row.Items.Count == 0) row.Items.Add((row.Target, unchecked((byte)row.Days), false));
            foreach (var (item, days, restrict) in row.Items)
            {
                var product=new NativePremiumProduct(type,row.Target,days,restrict,row.Expiry,row.Local)
                    { OverSkill=row.OverSkill, OverEquip=row.OverEquip, ExperiencePercent=row.ExperiencePercent,
                        DiscountPercent=row.Advantage ? row.Discount : 0,
                        FatiguePercent=row.Advantage ? row.FatiguePercent : 0,
                        AdvantageExperience=row.Advantage ? row.AdvantageExperience : 0,
                        InventoryPercent=row.Advantage ? row.InventoryPercent : 0,
                        LevelGoldBonus=row.Advantage && row.GoldBonus, AdvantageCoins=row.Advantage ? row.Coins : 0,ApplyWeekdays=row.Weekdays,
                        QuestDropPercent=row.QuestDropPercent, IndependentDropPercent=row.IndependentDropPercent.ToArray() };
                if(type!=0) byType.TryAdd(type,product);
                if(item!=0 && !result.TryAdd(item,product))
                    throw new InvalidDataException($"{path} 重复注册会员物品 {item}。");
            }
        }
        return result;
    }

    // CDataManager::init 0x... sets Etc/NewCashShop.etc; CItemList::init loads
    // that table and then the three sudden shops, assigning by goods number.
    internal static NativeCeraCatalog Parse(IEnumerable<(string Path, IReadOnlyList<ScriptToken> Tokens)> files)
    {
        var all = new Dictionary<uint, NativeCeraGoods>();
        var giftOnly = new HashSet<uint>();
        var restrictCodes = new Dictionary<int,int>();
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
                        int mileageSubgroup = 0;
                        if (avatar)
                        {
                            item = Int(); expiry = Int(); sticker = Int(); featured = Int(); _ = Int();
                            if (tag == "[dont trade avatar]") { _ = Int(); continue; }
                        }
                        else if (package)
                        { item = Int(); gold = Int(); wp = Int(); cera = Int(); Text(); sticker = Int(); featured = Int(); expiry = Int(); _ = Int(); }
                        else if (group == 11)
                        { mileageSubgroup = unchecked((sbyte)Int()); item = Int(); count = Int(); mileage = Int(); Text(); sticker = Int(); }
                        else
                        { item = Int(); count = Int(); gold = Int(); wp = Int(); cera = Int(); Text(); sticker = Int(); featured = Int(); }
                        if (goods < 0) continue; // native sentinel products are not real purchasable IDs
                        if (goods == 0 || item <= 0 || count is < 1 or > ushort.MaxValue || gold < 0 || wp < 0 || cera < 0 || mileage < 0 || sticker is < 0 or > 255)
                            throw new InvalidDataException($"Invalid CERA goods {goods} in {path}.");
                        var product = new NativeCeraGoods((uint)goods, group, item, count, gold, wp, cera, mileage,
                            expiry, (byte)sticker, featured, path, MileageSubgroup: mileageSubgroup);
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
            {
                if (row.Featured != 0) restrictCodes.TryAdd(row.ItemId, row.Featured);
                all[row.GoodsNo] = row.Featured == 0 ? row : row with { GiftDisallowed = true };
            }
        }
        foreach (uint number in giftOnly)
            if (all.TryGetValue(number, out var row)) all[number] = row with { GiftOnly = true };
        if (all.Count == 0) throw new InvalidDataException("Native CERA goods catalog is empty.");
        return new(all, bonusRanges.AsReadOnly()) { RestrictedItems = restrictCodes.Keys.ToHashSet(), RestrictCodes = restrictCodes };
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
