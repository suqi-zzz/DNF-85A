using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeDisjointMachineRules
{
    private sealed record Extra(int Minimum, int Maximum, int Item, int Weight, float Divisor);
    private sealed record Output(int Item,float Multiplier,Extra[] Ordinary,Extra[] Jackpot,int JackpotRate);
    private readonly Dictionary<(int Grade,int Rarity,int Unidentified),Output> _outputs = [];
    private readonly Dictionary<int,int> _ownBonus = [];
    private int _base, _selfChance, _selfItem, _selfCount;
    internal int MaximumFee { get; private set; }
    internal (int Lower,int Upper) Wear { get; private set; }
    internal (int Lower,int Upper) Experience { get; private set; }
    internal NativeDisjointMachineRules(NativePvfArchive archive)
    {
        string path = "character/" + NativeCharacterInitialData.Index(archive,"character/expertjob.lst")[3];
        var t = archive.Tokens(path);
        var extra = new Dictionary<int,List<Extra>>();
        var jackpot = new Dictionary<int,List<Extra>>();
        int Read(ref int i) => ++i<t.Count ? t[i].ScanInt(path) : throw new InvalidDataException(path);
        float Float(ref int i) => ++i<t.Count ? t[i].ScanFloat(path) : throw new InvalidDataException(path);
        for (int i=0;i<t.Count;i++)
        {
            if (t[i].Type!=5) continue;
            switch(t[i].Text)
            {
                case "[limit disjoint gold]": MaximumFee=Read(ref i); break;
                case "[base const]": _base=Read(ref i); break;
                case "[endurance reduce]": Wear=(Read(ref i),Read(ref i)); break;
                case "[gain exp]": Experience=(Read(ref i),Read(ref i)); break;
                case "[disjoint self service]": _selfChance=Read(ref i); _selfItem=Read(ref i); _selfCount=Read(ref i); break;
                case "[additional result]":
                case "[big win result]":
                    var target=t[i].Text=="[additional result]" ? extra : jackpot;
                    target.Clear();
                    while(i+1<t.Count && t[i+1].Type is 2 or 3 or 4)
                    {
                        int group=Read(ref i);
                        if(!target.TryGetValue(group,out var rows)) target.Add(group,rows=[]);
                        rows.Add(new(Read(ref i),Read(ref i),Read(ref i),Read(ref i),Float(ref i)));
                    }
                    break;
                case "[disjoint result]":
                    _outputs.Clear();
                    while(i+1<t.Count && t[i+1].Type is 2 or 3 or 4)
                    {
                        var key=(Read(ref i),Read(ref i),Read(ref i));
                        int item=Read(ref i); float rate=Float(ref i);
                        int additional=Read(ref i), big=Read(ref i), chance=Read(ref i);
                        if (additional!=0 && !extra.ContainsKey(additional) || big!=0 && !jackpot.ContainsKey(big))
                            throw new InvalidDataException($"分解机引用缺少产物分组：{path}");
                        _outputs.Add(key,new(item,rate,extra.GetValueOrDefault(additional)?.ToArray()??[],
                            jackpot.GetValueOrDefault(big)?.ToArray()??[],chance));
                    }
                    break;
            }
        }
        const string global = "character/expertjob.etc";
        var etc = archive.Tokens(global);
        for (int i=0;i<etc.Count;i++)
            if (etc[i] is {Type:5,Text:"[disjointer big win rate]"})
                while (i+1<etc.Count && etc[i+1].Type is 2 or 3 or 4)
                {
                    int grade=etc[++i].ScanInt(global);
                    if (++i>=etc.Count) throw new InvalidDataException(global);
                    _ownBonus[grade]=etc[i].ScanInt(global);
                }
    }

    internal List<WorldItem>? Generate(NativePvfResources resources,NativeItemDefinition equipment,
        WorldItem source,int grade,bool self,float resultPercent)
    {
        if (_base==0 || !_outputs.TryGetValue((grade,equipment.Rarity,source.Identified?0:1),out var rule)) return null;
        var catalog=NativeItemCatalog.For(resources.Archive);
        var rewards=new List<WorldItem>();
        void Add(int id,int quantity)
        {
            int adjusted = checked(quantity + (int)(quantity * (resultPercent / 100f)));
            if (id>0 && adjusted>0) rewards.Add(new("main",0,id,adjusted,0,true,catalog.Get(id).StackLimit));
        }
        int sell=NativeTownEconomyRules.For(resources.Archive).ApplySellRate(checked((int)(equipment.SellPrice*1.1)),equipment.RandomOption);
        int basis=checked(1000*sell)/_base;
        Add(rule.Item,Math.Max(1,checked((int)(basis*(double)rule.Multiplier/1000))));
        int chance=100*(rule.JackpotRate+(self?_ownBonus.GetValueOrDefault(grade+1):0));
        var random=NativeLibcRandom.Shared;
        var pool=random.GetRandInt(10000)>=chance ? rule.Ordinary : rule.Jackpot;
        int draw=random.GetRandInt(10000);
        foreach(var row in pool)
        {
            if (equipment.Grade<row.Minimum || equipment.Grade>row.Maximum) continue;
            if (draw<=row.Weight)
            {
                if(row.Divisor<=0) throw new InvalidDataException("分解机材料等级除数为零。");
                Add(row.Item,Math.Max(1,checked((int)(equipment.Grade/row.Divisor)))); break;
            }
            draw-=row.Weight;
        }
        if (self && equipment.Rarity>1 && random.GetRandInt(100)<_selfChance) Add(_selfItem,_selfCount);
        return rewards;
    }
}
