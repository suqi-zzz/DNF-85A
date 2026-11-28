using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record AltarPurchase(int Type, int Id, short Level, short Price);
internal sealed record AltarSlot(int Type, byte Number, bool Locked, int Item);
internal sealed record AltarShopLevel(int Index, int Price);
internal sealed record AltarShopItem(int Type, int Id, int Unlock, bool Settable, IReadOnlyDictionary<int,AltarShopLevel> Levels);
internal sealed record AltarRidable(int FreeTickets, long RefillDay, int FirstStage, AltarPurchase[] Purchases, AltarSlot[] Slots)
{
    public int EarnedStars { get; init; }
    public ushort StarResets { get; init; }
    public int AvailableStars { get; init; }
    public Dictionary<int,int> StageStars { get; init; } = new() { [FirstStage] = -1 };
    public Dictionary<int,bool> Achievements { get; init; } = [];
    public bool UnlockEffect { get; init; }
    internal static byte[] Entry(int error, AltarRidable? data = null)
    {
        using var w = new PacketWriter();
        w.Byte(1); w.I32(0); w.I32(error);
        if (data == null) return w.ToArray();
        w.I32(1); // one ridable
        WriteProfile(w,data);
        return w.ToArray();
    }

    internal byte[] UpdatedProfile()
    {
        using var w=new PacketWriter();
        w.Byte(0);
        WriteProfile(w,this);
        return w.ToArray();
    }

    private static void WriteProfile(PacketWriter w,AltarRidable data)
    {
        w.I32(1); w.I32(data.FreeTickets); w.I32(0); w.I32(data.EarnedStars); w.I32(0); w.I32(data.AvailableStars);
        w.U16(0); w.U16(data.StarResets); w.I32(0); w.Byte(data.UnlockEffect ? (byte)1 : (byte)0);
        w.I32(data.StageStars.Count);
        foreach (var (id,stars) in data.StageStars.OrderBy(p => p.Key)) { w.I32(id); w.I32(stars); }
        for (int type = 0; type < 3; type++)
        {
            var items = data.Purchases.Where(p => p.Type == type).OrderBy(p => p.Id).ToArray();
            w.I32(items.Length);
            foreach (var row in items)
            {
                w.I32(type); w.I32(row.Id);
                w.U16(unchecked((ushort)row.Level)); w.U16(unchecked((ushort)row.Price));
            }
        }
        for (int type = 1; type <= 2; type++)
        {
            var slots = data.Slots.Where(s => s.Type == type).OrderBy(s => s.Number).ToArray();
            w.I32(slots.Length);
            foreach (var slot in slots)
            {
                w.Byte(slot.Locked ? (byte)1 : (byte)0); w.I32(type); w.Byte(slot.Number); w.I32(slot.Item);
            }
        }
        w.I32(data.Achievements.Count);
        foreach (var (id,received) in data.Achievements.OrderBy(p => p.Key)) { w.I32(id); w.Byte(received ? (byte)1 : (byte)0); }
    }
}

internal sealed class NativeAltarShop
{
    private readonly SortedDictionary<int,int> _resetFees=[];
    internal int ResetFee(int count) => _resetFees.TryGetValue(count,out int fee) ? fee : _resetFees.Values.LastOrDefault();
    internal int DailyTickets { get; }
    private readonly (int Cap, int Rate)[] _gauge = new (int,int)[4];
    private readonly float _upgradeFraction;
    internal int GaugeMultiplier => _gauge[0].Rate;
    internal int IncreaseGauge(int level, int current)
    {
        int cap = checked(_gauge[level].Cap * GaugeMultiplier);
        return current < cap ? checked(current + _gauge[level].Rate) : cap;
    }
    internal int GaugeUpgradeCost(int level) => checked((int)(_gauge[level].Cap * (double)_upgradeFraction) * GaugeMultiplier);
    internal IReadOnlyList<AltarShopItem> Items { get; }

    internal NativeAltarShop(NativePvfArchive archive)
    {
        const string config = "etc/advancealtar/advancealtarconfig.etc";
        var rules = archive.Tokens(config);
        int tickets = NativePvfSections.FindUnique(rules,config,"[daily refill ticket]") + 1;
        if (tickets >= rules.Count || (DailyTickets = rules[tickets].ScanInt(config)) < 0) throw new InvalidDataException(config);
        int fraction = NativePvfSections.FindUnique(rules,config,"[gage upgrade cost percent]") + 1;
        if (fraction >= rules.Count || (_upgradeFraction = rules[fraction].ScanFloat(config)) < 0) throw new InvalidDataException(config);
        int rate = NativePvfSections.FindUnique(rules,config,"[gage up rate]") + 1;
        var seen = new HashSet<int>();
        while (rate < rules.Count && rules[rate].Type != 5)
        {
            if (rules.Count - rate < 3) throw new InvalidDataException(config);
            int level = rules[rate++].ScanInt(config), cap = rules[rate++].ScanInt(config), gain = rules[rate++].ScanInt(config);
            if ((uint)level >= 4 || !seen.Add(level) || cap < 0 || gain < 0) throw new InvalidDataException(config);
            _gauge[level] = (cap,gain);
        }
        if (seen.Count != 4) throw new InvalidDataException(config);
        const string path = "etc/advancealtar/advancealtarshop.etc";
        var tokens = archive.Tokens(path);
        var items = new List<AltarShopItem>();
        int at = 0, ridable = 0, type = -1, item = 0, unlock = 0;
        bool settable = true;
        var fields = new List<string>();
        var levels = new Dictionary<int,AltarShopLevel>();
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        while (at < tokens.Count)
        {
            var token = tokens[at++];
            if (token.Type != 5) continue;
            if (token.Text == "[star reset fee gold]")
            {
                while(at<tokens.Count && tokens[at].Type!=5)
                {
                    int count=Number(),gold=Number();
                    if(count<0 || gold<0) throw new InvalidDataException(path);
                    _resetFees.TryAdd(count,gold);
                }
                continue;
            }
            if (token.Text == "[ridable id]") { ridable = Number(); continue; }
            if (ridable != 1) continue;
            switch (token.Text)
            {
                case "[/ridable id]": ridable = 0; break;
                case "[unit]": type = 0; break;
                case "[skill]": type = 1; break;
                case "[tower]": type = 2; break;
                case "[id]":
                    item = Number(); unlock = 0; settable = true; fields.Clear(); levels = [];
                    break;
                case "[unlock stage index]": unlock = Number(); break;
                case "[is settable slot]": settable = Number() != 0; break;
                case "[field name]":
                    while (at < tokens.Count && tokens[at].Type == 7) fields.Add(tokens[at++].Text!);
                    break;
                case "[list]":
                    if (!fields.Contains("level") || !fields.Contains("index") || !fields.Contains("price")) throw new InvalidDataException(path);
                    while (at < tokens.Count && tokens[at].Type != 5)
                    {
                        int level = 0, price = 0, index = 0;
                        foreach (string field in fields)
                        {
                            if (field is "name" or "explain" or "type explain")
                            {
                                if (at < tokens.Count && tokens[at].Type == 9) at++;
                                if (at >= tokens.Count || tokens[at++].Type is not (7 or 10)) throw new InvalidDataException(path);
                            }
                            else
                            {
                                int value = Number();
                                if (field == "level") level = value;
                                if (field == "price") price = value;
                                if (field == "index") index = value;
                            }
                        }
                        levels.TryAdd(level,new(index,price));
                    }
                    break;
                case "[/id]":
                    if (type < 0 || levels.Count == 0) throw new InvalidDataException(path);
                    items.Add(new(type,item,unlock,settable,levels));
                    break;
            }
        }
        Items = items;
    }

    internal AltarRidable Create(int firstStage, long day)
    {
        if (firstStage == 0) throw new InvalidDataException("祭坛舞台列表没有首关。");
        var slots = new List<AltarSlot>();
        for (int type = 1; type <= 2; type++)
            for (byte i = 0; i < 6; i++) slots.Add(new(type,i,type == 2 && i >= 4,0));
        return Unlock(new(DailyTickets,day,firstStage,[],slots.ToArray()),0);
    }

    internal AltarRidable Unlock(AltarRidable data, int stage)
    {
        var purchases = data.Purchases.ToList();
        var slots = data.Slots.ToList();
        foreach (var item in Items.Where(i => i.Unlock == stage))
        {
            if (purchases.Any(p => p.Type == item.Type && p.Id == item.Id)) continue;
            short level = item.Levels.ContainsKey(0) ? (short)0 : (short)1;
            if (!item.Levels.TryGetValue(level,out var row)) continue;
            purchases.Add(new(item.Type,item.Id,level,checked((short)row.Price)));
            if (level == 0 || !item.Settable || item.Type == 2) continue;
            int index = slots.FindIndex(s => s.Type == item.Type + 1 && !s.Locked && s.Item == 0);
            if (index >= 0) slots[index] = slots[index] with { Item = item.Id };
        }
        return data with { Purchases = purchases.ToArray(), Slots = slots.ToArray() };
    }
}

internal sealed partial class LocalStore
{
    internal LoadedCharacter EnterAltar(LocalCharacter role, NativePvfResources settings, long day)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var data = owner.State.Altar;
            if (data == null) data = settings.AltarShop.Create(settings.AltarStages.First,day);
            else if (data.RefillDay < day) data = data with { FreeTickets = settings.AltarShop.DailyTickets, RefillDay = day };
            else return owner;
            var state = owner.State with { Altar = data };
            SaveWorldDocument(db,tx,role.Id,state); tx.Commit();
            return owner with { State = state };
        }
    }
}
