using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeAuctionItem(int Id, byte Rarity, byte Level, string Name, ushort Category);
internal sealed record NativeAuctionLimit(int ItemId, int StartUtc, int EndUtc);

/// <summary>The current PVF owns item categories and registration windows.</summary>
internal sealed class NativeAuctionCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeAuctionCatalog> Catalogs = new();
    internal IReadOnlyDictionary<int, NativeAuctionItem> Items { get; }
    internal IReadOnlyList<NativeAuctionLimit> Limits { get; }
    // Auction.cpp constructor and Inter_AuctionResultAskRegistedItemNum:
    // these constants are native service policy, not PVF item settings.
    internal const int RegistrationDeposit = 10000;
    internal const int OrdinaryListingLimit = 10;
    internal const int LifetimeSeconds = 864000;
    internal const double OrdinaryCommission = 5.0;
    internal static NativeAuctionCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));
    private NativeAuctionCatalog(NativePvfArchive archive)
    {
        var tokens = archive.Tokens("etc/iteminfo.dat");
        if (tokens.Count % 6 != 0) throw new InvalidDataException("原生拍卖物品目录记录截断。");
        var items = new Dictionary<int, NativeAuctionItem>();
        for (int at = 0; at < tokens.Count; at += 6)
        {
            if (tokens[at].Type != 2 || tokens[at + 1].Type != 2 || tokens[at + 2].Type != 2
                || tokens[at + 3].Type != 7 || tokens[at + 4].Type != 7 || tokens[at + 5].Type != 2)
                throw new InvalidDataException("原生拍卖物品目录字段类型无效。");
            int id = tokens[at].Integer;
            var item = new NativeAuctionItem(id, checked((byte)tokens[at + 1].Integer), checked((byte)tokens[at + 2].Integer),
                tokens[at + 3].Text!, checked((ushort)tokens[at + 5].Integer));
            items.TryAdd(id, item); // Native CNRDItemInfoList keeps the first row.
        }
        Items = items;
        var limits = new List<NativeAuctionLimit>();
        tokens = archive.Tokens("etc/serverparameter.etc");
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at].Type != 5 || tokens[at].Text != "[auction register item limit]") continue;
            for (at++; at < tokens.Count && tokens[at].Type != 5; at += 3)
            {
                if (at + 2 >= tokens.Count || Enumerable.Range(at, 3).Any(i => tokens[i].Type != 2))
                    throw new InvalidDataException("原生拍卖限售时间窗截断。");
                limits.Add(new(tokens[at].Integer, tokens[at + 1].Integer, tokens[at + 2].Integer));
            }
            at--;
        }
        Limits = limits;
    }
    internal NativeAuctionLimit? Blocked(int id, long now) => Limits.FirstOrDefault(limit =>
        (limit.ItemId == -1 || limit.ItemId == id) && limit.StartUtc < now && limit.EndUtc > now);
    internal static bool StackableCategory(ushort category) => category is > 12999 and <= 13006
        or > 29999 and <= 30104 or > 30999 and <= 31305 or > 32999 and <= 33004;
}
