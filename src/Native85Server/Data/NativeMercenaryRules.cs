using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeMercenaryRules
{
    private sealed record RewardGroup(int Weight, string Message)
    {
        internal List<(int Weight, int Value)> Monsters { get; } = [];
        internal List<(int Weight, int Value)> Items { get; } = [];
    }
    private sealed class Area
    {
        internal int WorldMap = -1;
        internal int Level;
        internal List<RewardGroup> Groups { get; } = [];
    }
    private readonly List<Area> _areas = [];
    private readonly List<(int Term,float Rate)> _periods = [];
    private readonly List<float> _avatars = [];
    private readonly List<(int Weight,float Value)> _critical = [];
    private readonly SortedDictionary<int,(int Gold,int ItemChance)> _levels = [];
    private int _unit;

    internal NativeMercenaryRules(NativePvfArchive archive)
    {
        const string path = "etc/mercenary.etc";
        var tokens = archive.Tokens(path);
        int index = 0;
        ScriptToken Next() => index < tokens.Count ? tokens[index++] : throw new InvalidDataException($"佣兵配置截断：{path}");
        int Number() => Next().ScanInt(path);
        float Rate() => Next().ScanFloat(path);
        bool HasNumber() => index < tokens.Count && tokens[index].Type is 2 or 3 or 4;
        string Label() => Next().Text ?? throw new InvalidDataException($"佣兵配置缺少文本：{path}");
        while (index < tokens.Count)
        {
            var token = Next();
            if (token.Type != 5) continue;
            switch (token.Text)
            {
                case "[base time unit]": _unit = Number(); break;
                case "[level base GoldItem Prob]": _levels[Number()] = (Number(),Number()); break;
                case "[mercenary reward per period]":
                    while (HasNumber()) _periods.Add((Number(),Rate()));
                    break;
                case "[mercenary reward avatar bonus]":
                    while (HasNumber()) { Number(); _avatars.Add(Rate()); }
                    break;
                case "[mercenary reward critical]":
                    Label();
                    while (HasNumber()) _critical.Add((Number(),Rate()));
                    break;
                case "[competition area]":
                    var area = new Area();
                    for (string key = Label(); key != "[/competition area]"; key = Label())
                    {
                        switch (key)
                        {
                            case "[world map]": area.WorldMap = Number(); break;
                            case "[area level]": area.Level = Number(); break;
                            case "[reward group]":
                                var group = new RewardGroup(Number(),Label());
                                for (string part = Label(); part != "[/reward group]"; part = Label())
                                {
                                    if (part is "[/mob index]" or "[/item index]") continue;
                                    var rows = part switch { "[mob index]" => group.Monsters, "[item index]" => group.Items,
                                        _ => throw new InvalidDataException($"无法读取佣兵奖励分组 {part}") };
                                    while (HasNumber()) { int value = Number(); rows.Add((Number(),value)); }
                                }
                                area.Groups.Add(group);
                                break;
                            default: throw new InvalidDataException($"无法读取佣兵区域字段 {key}");
                        }
                    }
                    _areas.Add(area);
                    break;
            }
        }
        if (_unit <= 0 || _periods.Any(p => p.Term <= 0)) throw new InvalidDataException("佣兵派遣时间无效。");
    }

    internal (int Area,long Duration)? Select(byte area, byte period, int level, NativeMt19937 random)
    {
        if (area >= _areas.Count || period >= _periods.Count || _areas[area].Level > level) return null;
        int selected = area;
        if (unchecked((ushort)_areas[selected].WorldMap) == ushort.MaxValue)
        {
            var candidates = Enumerable.Range(0,_areas.Count).Where(i => _areas[i].Level != 0 && _areas[i].Level <= level).ToArray();
            if (candidates.Length == 0) return null;
            selected = candidates[random.NextInclusive((uint)candidates.Length-1)];
        }
        return (selected,checked((long)_periods[period].Term*_unit));
    }

    private static T Pick<T>(IReadOnlyList<(int Weight,T Value)> rows,NativeMt19937 random)
    {
        if (rows.Count == 0 || rows.Any(r=>r.Weight<0)) throw new InvalidDataException("佣兵奖励权重表无效。");
        long draw = random.NextInclusive(checked((uint)rows.Sum(r=>r.Weight)));
        foreach (var row in rows) { draw -= row.Weight; if (draw <= 0) return row.Value; }
        return rows[0].Value;
    }

    internal (int Base,int Extra,int Item,string Message) Reward(NativePvfArchive archive,int area,int period,
        int level,int avatar,long elapsed,NativeMt19937 random)
    {
        if ((uint)period >= _periods.Count || (uint)area >= _areas.Count || (uint)avatar >= _avatars.Count || _levels.Count == 0)
            throw new InvalidDataException("佣兵派遣记录与绑定的资源不符。");
        var plan = _periods[period];
        int terms = checked((int)Math.Clamp(elapsed/_unit,0,plan.Term));
        var basis = _levels.LastOrDefault(pair=>pair.Key<=level).Value;
        float bonus = _avatars[avatar];
        double baseGold = basis.Gold*(double)plan.Rate*terms;
        float critical = Pick(_critical,random);
        int baseline = checked((int)(baseGold*critical+0.01));
        int total = checked((int)((int)(baseGold*bonus+0.01)*(double)critical+0.01));
        int item = 0;
        string message = "game_server_msg_222";
        var region = _areas[area];
        if (region.Level==0) region=_areas[0];
        if (total>0 && random.NextInclusive(10000)<(long)(basis.ItemChance*(double)plan.Rate*bonus*terms)
            && region.Groups.Count!=0)
        {
            var group=Pick(region.Groups.Select(g=>(g.Weight,g)).ToArray(),random);
            if (group.Monsters.Count!=0)
            {
                int index=Pick(group.Monsters,random);
                if (NativeIndependentDropCatalog.For(archive).Lists.TryGetValue(index,out var list) && list.Items.Count!=0)
                    item=Pick(list.Items.Select(row=>(row.Weight,row.ItemId)).ToArray(),random);
            }
            else if (group.Items.Count!=0) item=Pick(group.Items,random);
            if (item!=0) message=group.Message;
        }
        return (baseline,total-baseline,item,message);
    }
}
