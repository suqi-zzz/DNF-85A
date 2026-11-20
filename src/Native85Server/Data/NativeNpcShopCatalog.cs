using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeNpcShopDefinition(int Id, int NpcId, int Type, bool OnlyBuy,
    bool OneADay, int[] Items)
{
    internal bool Sells(int itemId) => !OneADay && Array.BinarySearch(Items, itemId) >= 0;
}

internal sealed class NativeNpcShopCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeNpcShopCatalog> Catalogs = new();
    internal IReadOnlyDictionary<int, NativeNpcShopDefinition> Shops { get; }
    internal static NativeNpcShopCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));

    private NativeNpcShopCatalog(NativePvfArchive archive)
    {
        var shops = new Dictionary<int, NativeNpcShopDefinition>();
        foreach (var (id, relative) in NativeCharacterInitialData.Index(archive, "itemshop/itemshop.lst"))
        {
            var tokens = archive.Tokens("itemshop/" + relative.Replace('\\', '/'));
            int npc = -1, type = -1; bool onlyBuy = false, oneADay = false;
            var items = new SortedSet<int>();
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
                        items.Clear(); // ImportItemShopScript replaces the list at every section.
                        foreach (var token in row)
                        {
                            if (token.Type != 2) break; // native ScanInt stops at the first non-integer row token
                            if (token.Integer > 0) items.Add(token.Integer);
                        }
                        break;
                    case "[one a day item]":
                        oneADay = true;
                        break;
                }
                at = end;
            }
            if (npc < 0) throw new InvalidDataException($"原生 NPC 店铺 {id} 缺少 NPC 索引。");
            shops.Add(id, new(id, npc, type, onlyBuy, oneADay, items.ToArray()));
        }
        Shops = shops;
    }

    private static int ReadOneInt(ScriptToken[] row, int shopId, string tag)
    {
        if (row.Length != 1 || row[0].Type != 2)
            throw new InvalidDataException($"NPC 店铺 {shopId} 的 {tag} 记录无效。");
        return row[0].Integer;
    }
}
