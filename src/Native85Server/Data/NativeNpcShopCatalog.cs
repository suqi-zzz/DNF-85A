using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeNpcShopDefinition(int Id, int NpcId, int Type, bool OnlyBuy,
    int[] Items, int[] LimitedItems, long RotationStart, int[][] DailyItems)
{
    internal bool OneADay => DailyItems.Length != 0;
    internal int RotationIndex(long now)
    {
        long day = (now - RotationStart) / 86400;
        return day > 0 && day < DailyItems.Length ? (int)day : 0;
    }

    internal bool Sells(int itemId, long now) =>
        Array.BinarySearch(OneADay ? DailyItems[RotationIndex(now)] : Items, itemId) >= 0;
    internal bool Sells(int itemId) => Sells(itemId, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
}

internal sealed class NativeNpcShopCatalog
{
    internal const int OneADayEventId = 109;
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeNpcShopCatalog> Catalogs = new();
    internal IReadOnlyDictionary<int, NativeNpcShopDefinition> Shops { get; }
    private readonly HashSet<int> _productionRecipes=[];
    internal bool IsProductionRecipe(int id)=>_productionRecipes.Contains(id);
    internal int CraneProduct { get; }
    private readonly (int Id, int Count)[] _cranePrices;
    internal byte CraneIndex(int seed) => unchecked((byte)((uint)seed % (uint)_cranePrices.Length));
    internal (int Id, int Count) CranePrice(int seed) => _cranePrices[CraneIndex(seed)];
    internal static NativeNpcShopCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));

    private NativeNpcShopCatalog(NativePvfArchive archive)
    {
        var shops = new Dictionary<int, NativeNpcShopDefinition>();
        const string cranePath = "etc/craneminigameitem.etc";
        var crane = archive.Tokens(cranePath);
        var prices = new List<(int, int)>();
        for (int i = 0; i < crane.Count; i++)
        {
            if (crane[i].Type != 5) continue;
            if (crane[i].Text == "[material]" && i + 2 < crane.Count)
                CraneProduct = ReadNumber(crane[i + 1], 0, cranePath);
            if (crane[i].Text != "[need material]") continue;
            while (i + 1 < crane.Count && crane[i + 1].Type is 2 or 4)
            {
                if (i + 2 >= crane.Count) throw new InvalidDataException(cranePath);
                int item = ReadNumber(crane[++i], 0, cranePath);
                int count = ReadNumber(crane[++i], 0, cranePath);
                prices.Add((item, count));
            }
        }
        if (CraneProduct <= 0 || prices.Count == 0)
            throw new InvalidDataException($"Missing crane shop material policy in {cranePath}.");
        _cranePrices = prices.ToArray();
        foreach (var (id, relative) in NativeCharacterInitialData.Index(archive, "itemshop/itemshop.lst"))
        {
            var tokens = archive.Tokens("itemshop/" + relative.Replace('\\', '/'));
            int npc = -1, type = -1; bool onlyBuy = false;
            long rotationStart = 0;
            var dailyItems = new List<int[]>();
            int[] items = [];
            int[] limitedItems = [];
            for (int at = 0; at < tokens.Count;)
            {
                if (tokens[at].Type != 5) { at++; continue; }
                string tag = tokens[at].Text ?? "";
                int end = at + 1;
                while (end < tokens.Count && tokens[end].Type != 5) end++;
                var row = tokens.Skip(at + 1).Take(end - at - 1).ToArray();
                switch (tag)
                {
                    case "[NPC]":
                        npc = ReadOneInt(row, id, tag);
                        break;
                    case "[type]":
                        type = row.FirstOrDefault(token => token.Type == 7)?.Text switch
                        {
                            "[etc shop]" => 0,
                            "[weapon shop]" => 1,
                            "[disjoint shop]" => 2,
                            _ => 0
                        };
                        break;
                    case "[only buy]":
                        onlyBuy = ReadOneInt(row, id, tag) != 0;
                        break;
                    case "[sell item]":
                        items = ReadItems(row, id, tag);
                        break;
                    case "[sell limit item]":
                        limitedItems = ReadItems(row, id, tag);
                        break;
                    case "[one a day start time]":
                        if (row.Length != 4) throw new InvalidDataException($"NPC 店铺 {id} 的活动日期字段数量无效。");
                        try
                        {
                            var localStart = new DateTime(ReadNumber(row[0], id, tag), ReadNumber(row[1], id, tag),
                                ReadNumber(row[2], id, tag), ReadNumber(row[3], id, tag), 0, 0, DateTimeKind.Unspecified);
                            rotationStart = new DateTimeOffset(localStart, TimeZoneInfo.Local.GetUtcOffset(localStart)).ToUnixTimeSeconds();
                        }
                        catch (ArgumentOutOfRangeException error)
                        { throw new InvalidDataException($"NPC 店铺 {id} 的活动日期无效。", error); }
                        break;
                    case "[one a day item]":
                        dailyItems.Add(ReadItems(row, id, tag));
                        break;
                }
                at = end;
            }
            if (npc < 0) throw new InvalidDataException($"原生 NPC 店铺 {id} 缺少 NPC 索引。");
            shops.Add(id, new(id, npc, type, onlyBuy, items, limitedItems, rotationStart, dailyItems.ToArray()));
        }
        Shops = shops;
        foreach(var relative in NativeCharacterInitialData.Index(archive,"npc/npc.lst").Values)
        {
            string path="npc/"+relative.Replace('\\','/');
            var npc=archive.Tokens(path);
            bool roles=false;
            for(int i=0;i<npc.Count;i++)
            {
                if(npc[i].Type==5) { roles=npc[i].Text=="[role]";continue; }
                if(!roles || npc[i].Text!="[product item]") continue;
                if(++i>=npc.Count || !shops.TryGetValue(npc[i].ScanInt(path),out var shop))
                    throw new InvalidDataException($"{path} [product item] 缺少生产商店");
                _productionRecipes.UnionWith(shop.Items);
            }
        }
    }

    private static int[] ReadItems(ScriptToken[] row, int id, string tag) =>
        row.TakeWhile(token => token.Type is 2 or 4).Select(token => ReadNumber(token, id, tag))
            .Where(value => value > 0).Distinct().Order().ToArray();

    private static int ReadOneInt(ScriptToken[] row, int shopId, string tag)
    {
        if (row.Length != 1) throw new InvalidDataException($"NPC 店铺 {shopId} 的 {tag} 必须有且只有一个数值。");
        return ReadNumber(row[0], shopId, tag);
    }

    private static int ReadNumber(ScriptToken token, int shopId, string tag) => token.Type switch
    {
        2 => token.Integer, // The archive normalizes hexadecimal integers to type 2.
        4 when (double)token.Float is >= int.MinValue and <= int.MaxValue => (int)token.Float,
        _ => throw new InvalidDataException($"NPC 店铺 {shopId} 的 {tag} 数值无效。")
    };
}
