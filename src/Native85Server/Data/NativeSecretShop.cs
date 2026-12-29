using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record SecretShopOffer(int Item, byte Rule, int Price, int Limit, int Material, int MaterialCount);
internal sealed class NativeSecretShop
{
    private sealed record Sale(int Item, byte Rule, int Cost, int MaterialCount, int Limit, int Weight);
    private sealed record Table(int Count, SortedDictionary<int, Sale> Sales);
    private readonly Dictionary<(bool Dungeon, int Key), List<(int Npc, int Weight)>> _merchants = [];
    private readonly SortedDictionary<int, (int Min, int Max)> _levels = [];
    private readonly Dictionary<(int Npc, bool Dungeon, int Key), Table> _tables = [];
    private readonly int _pricePercent;
    internal int WaitMinutes { get; }

    internal NativeSecretShop(NativePvfArchive archive)
    {
        const string path = "etc/secretshop.etc";
        var tokens = archive.Tokens(path);
        int at = 0, npc = 0;
        int Read() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        bool Data() => at < tokens.Count && tokens[at].Type != 5;
        while (at < tokens.Count)
        {
            var header = tokens[at++];
            if (header.Type != 5) continue;
            switch (header.Text)
            {
                case "[price random]": _pricePercent = Read(); break;
                case "[eplp wait time]": WaitMinutes = Read(); break;
                case "[level section]":
                    while (Data()) _levels.TryAdd(Read(), (Read(), Read()));
                    break;
                case "[npc]": npc = Read(); break;
                case "[dungeon npc]": case "[level npc]":
                    while (Data())
                    {
                        var key = (header.Text == "[dungeon npc]", Read());
                        int merchant = Read(), weight = Read();
                        for (int i = 0; i < 4; i++) Read(); // 85A importSecretShopScript advances over the other four weights.
                        if (weight < 0) throw new InvalidDataException(path);
                        if (!_merchants.TryGetValue(key, out var merchants)) _merchants.Add(key, merchants = []);
                        merchants.Add((merchant, weight));
                    }
                    break;
                case "[dungeon]": case "[level]": case "[event item]":
                    bool evt = header.Text == "[event item]";
                    int selector = evt ? 0 : Read();
                    var table = new Table(Read(), []);
                    if (table.Count < 0) throw new InvalidDataException(path);
                    while (Data())
                    {
                        var row = new Sale(Read(), checked((byte)Read()), Read(), Read(), Read(), Read());
                        if (row.Rule > 1 || row.Weight < 0 || row.Limit < 0) throw new InvalidDataException(path);
                        table.Sales.TryAdd(row.Item, row);
                    }
                    _tables.TryAdd((evt ? 0 : npc, header.Text == "[dungeon]", selector), table);
                    break;
            }
        }
    }
    private int Section(int level) => _levels.FirstOrDefault(e => e.Value.Min <= level && e.Value.Max >= level).Key;

    internal int Merchant(NativeDungeonDefinition dungeon, NativeMt19937 random)
    {
        int roll = (int)random.NextInclusive(10000);
        int? Select(bool exact, int key)
        {
            if (!_merchants.TryGetValue((exact, key), out var list)) return null;
            int total = 0;
            foreach (var row in list)
                if (checked(total += row.Weight) > roll) return row.Npc;
            return null;
        }
        return Select(true, dungeon.Id) ?? Select(false, Section(dungeon.BasisLevel)) ?? 1000;
    }
    internal List<(SecretShopOffer Offer, bool Event)> Stock(int npc, NativeDungeonDefinition dungeon,
        NativeMt19937 random, bool eventActive)
    {
        var stock = new List<(SecretShopOffer, bool)>();
        void Draw(Table table, bool evt)
        {
            var selected = new HashSet<int>();
            void Add(Sale row)
            {
                if (!selected.Add(row.Item)) return;
                int price = 0;
                if (row.Rule == 0)
                {
                    int delta = checked((int)((long)row.Cost * _pricePercent / 100));
                    price = (NativeLibcRandom.Shared.NextInt31() % 3) switch {
                        0 => checked(row.Cost + delta), 1 => checked(row.Cost - delta), _ => row.Cost };
                }
                stock.Add((new(row.Item, row.Rule, price, row.Limit, row.Rule == 1 ? row.Cost : 0,
                    row.Rule == 1 ? row.MaterialCount : 0), evt));
            }
            if (table.Sales.Count < table.Count) { foreach (var row in table.Sales.Values) Add(row); return; }
            int total = table.Sales.Values.Sum(e => e.Weight);
            if (total == 0) return;
            for (int i = 0; i <= 10000 && selected.Count < table.Count; i++)
            {
                long roll = random.NextInclusive((uint)total);
                foreach (var row in table.Sales.Values)
                {
                    if (roll < row.Weight) { Add(row); break; }
                    roll -= row.Weight;
                }
            }
        }
        var table = _tables.GetValueOrDefault((npc, true, dungeon.Id)) ?? _tables.GetValueOrDefault((npc, false, Section(dungeon.BasisLevel)));
        if (table != null)
        {
            Draw(table, false);
            if (eventActive && _tables.TryGetValue((0,false,0), out var extra)) Draw(extra, true);
        }
        return stock;
    }
}

internal sealed class DungeonMerchant(NativePvfResources resources, NativeDungeonDefinition dungeon)
{
    private readonly NativeMt19937 _random = new(unchecked((uint)Random.Shared.NextInt64()));
    private readonly Dictionary<(int Character,int Npc), List<(SecretShopOffer Offer, bool Event)>> _stock = [];
    private readonly Dictionary<(int Character, int Item), int> _purchases = [];
    private readonly HashSet<int> _shopping = [];
    private readonly object _gate = new();
    private int _npc = -1;
    private bool _cleared;
    internal (byte[] Message,NativePacket? Menu) GmStock(int character,bool evt)
    {
        lock(_gate)
        {
            var menu=StockPacket(character,evt);
            string text=menu==null ? "已关闭秘密商人，恢复默认通关商人。" :
                _stock[(character,_npc)].Count==0 ? $"通关商人已切换为 {_npc}，当前副本没有可售商品。" :
                _cleared ? $"通关商人已切换为 {_npc}，可购买商品。" : $"通关商人已切换为 {_npc}，通关后出现。";
            using var w=new PacketWriter();w.U32(0);
            w.Dstr(System.Text.Encoding.UTF8.GetBytes(text));
            return (w.ToArray(),menu);
        }
    }
    internal NativePacket? GmChangeNpc(int npc)
    {
        lock (_gate)
        {
            if (dungeon.BloodDungeonType != 0 || npc is not (1000 or 1002 or 1003 or 1004)) return null;
            if (_npc != npc)
            {
                _npc = npc;
                _shopping.Clear();
            }
            return Spawn();
        }
    }
    internal NativePacket Spawn()
    {
        lock (_gate)
        {
            if (_npc == -1) _npc = resources.SecretShop.Merchant(dungeon, _random);
            using var w = new PacketWriter(); w.I32(_npc);
            return new(0, (ushort)NotificationType.ENUM_NOTIPACKET_SECRET_SHOP_NPC, w.ToArray());
        }
    }
    internal NativePacket? OpenStock(int character, bool evt)
    {
        lock (_gate)
        {
            _cleared = true;
            return StockPacket(character,evt);
        }
    }
    private NativePacket? StockPacket(int character, bool evt)
    {
        if (_npc is -1 or 0 or 1000) return null;
        if (!_stock.TryGetValue((character,_npc), out var stock))
            _stock.Add((character,_npc), stock = resources.SecretShop.Stock(_npc, dungeon, _random, evt));
        using var w = new PacketWriter(); w.I32(stock.Count);
        foreach (var (offer, special) in stock)
        {
            w.I32(offer.Item); w.Byte(offer.Rule); w.I32(offer.Price);
            w.I32(Math.Max(0,offer.Limit-_purchases.GetValueOrDefault((character,offer.Item))));
            w.I32(offer.Material); w.I32(offer.MaterialCount); w.Byte((byte)(special ? 1 : 0));
        }
        return new(0, (ushort)NotificationType.ENUM_NOTIPACKET_SECRET_SHOP_ITEM_LIST, w.ToArray());
    }
    internal void SetShopping(int character, bool open)
    {
        lock (_gate)
        {
            if (_cleared && open && _stock.ContainsKey((character,_npc))) _shopping.Add(character);
            else _shopping.Remove(character);
        }
    }
    internal bool Shopping { get { lock (_gate) return _shopping.Count != 0; } }
    internal int ReturnWaitMinutes { get { lock (_gate) return _npc is -1 or 0 or 1000 ? 1 : resources.SecretShop.WaitMinutes; } }
    internal (LoadedCharacter? Owner, byte[] Reply) Buy(LocalStore store, LocalCharacter role, int item, int count)
    {
        lock (_gate)
        {
            if (!_cleared || !_stock.TryGetValue((role.Id,_npc), out var stock) || stock.Find(s => s.Offer.Item == item).Offer is not { } offer)
                return (null, [0,17]);
            if (!NativeItemCatalog.For(resources.Archive).Get(item).Stackable) count = 1;
            var key = (role.Id, item);
            int bought = _purchases.GetValueOrDefault(key);
            if (count <= 0 || count > offer.Limit - bought) return (null, [0,95]);
            var result = store.BuySecretShop(role, resources, offer, count, offer.Limit - bought - count);
            if (result.Owner != null) _purchases[key] = bought + count;
            return result;
        }
    }
}
