using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeRandomOptionGive
{
    private readonly Dictionary<(int Rarity,int Grade,int Level),int[]> _types=[];
    private readonly Dictionary<(int Rarity,int Grade,int Level),int[]> _modifiedTypes=[];
    private readonly Dictionary<(int Rarity,int Grade,string Part,int Type,int Level),(int[] Ids,int[] Weights)> _modifiedChoices=[];
    private readonly List<(int Level,int Rare,int Unique)> _changeCosts=[];
    private readonly List<int> _quantityWeights=[];
    private readonly Dictionary<(int Rarity,int Grade,int Type,int Level),(int Begin,int End)> _quantity=[];
    private readonly Dictionary<(int Rarity,int Grade,string Part,int Type,int Level),(int[] Ids,int[] Weights)> _choices=[];
    private readonly Dictionary<int,(int Id,int Weight)[]> _groups=[];
    private readonly Dictionary<(int Rarity,int Type),(int Min,int Max)> _ranges=[];
    private readonly List<(float Offset,float Range,int Weight)> _ratios=[];
    private readonly Dictionary<(int Rarity,int Level,int Grade),int> _prices=[];
    private readonly NativeMt19937[] _streams;

    internal NativeRandomOptionGive(NativePvfArchive archive)
    {
        uint seed=unchecked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        _streams=Enumerable.Range(0,13).Select(_=>new NativeMt19937(seed)).ToArray();
        foreach(string path in NativeRandomOptionCatalog.RuleFiles)
        {
            var tokens=archive.Tokens(path);
            int at=0;
            bool Numbers() => at<tokens.Count && tokens[at].Type is 2 or 3 or 4;
            int Number() => at<tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
            int Weight() { int n=Number(); return n>=0 ? n : throw new InvalidDataException(path); }
            float Float() => at<tokens.Count ? tokens[at++].ScanFloat(path) : throw new InvalidDataException(path);
            while(at<tokens.Count)
            {
                if(tokens[at++] is not {Type:5,Text:{ } tag}) continue;
                switch(tag)
                {
                    case "[option type]":
                    case "[modified option type]":
                        var types=tag=="[option type]" ? _types : _modifiedTypes;
                        while(Numbers()) types.Add((Number(),Number(),Number()),[Weight(),Weight(),Weight()]);
                        break;
                    case "[option modification]":
                        while(Numbers()) _changeCosts.Add((Number(),Weight(),Weight()));
                        break;
                    case "[quantity ratio]":
                        while(Numbers()) { _=Number(); _quantityWeights.Add(Weight()); }
                        break;
                    case "[option quantity]":
                        while(Numbers()) _quantity.Add((Number(),Number(),Number(),Number()),(Number(),Number()));
                        break;
                    case "[choose option group]":
                    case "[modified option selection]":
                        var choices=tag=="[choose option group]" ? _choices : _modifiedChoices;
                        while(Numbers())
                        {
                            int rarity=Number(),grade=Number();
                            if(at>=tokens.Count || tokens[at++] is not {Type:7,Text:{ } part}) throw new InvalidDataException(path);
                            int type=Number(),level=Number(),count=Number();
                            if(count<=0 || count>(tokens.Count-at)/2) throw new InvalidDataException(path);
                            var ids=new int[count]; var weights=new int[count];
                            for(int i=0;i<count;i++) ids[i]=Number();
                            for(int i=0;i<count;i++) weights[i]=Weight();
                            choices.Add((rarity,grade,part,type,level),(ids,weights));
                        }
                        break;
                    case "[option group]":
                        int group=Number();
                        var options=new List<(int,int)>();
                        while(Numbers()) options.Add((checked((byte)Number()),Weight()));
                        _groups.Add(group,options.ToArray());
                        break;
                    case "[different weight]":
                        while(Numbers()) _ranges.Add((Number(),Number()),(Number(),Number()));
                        break;
                    case "[option value ratio]":
                        while(Numbers()) _ratios.Add((Float(),Float(),Weight()));
                        break;
                    case "[break seal cost]":
                        while(Numbers()) _prices.Add((Number(),Number(),Number()),Weight());
                        break;
                }
            }
        }
        if(_quantity.Values.Any(q=>q.Begin<1 || q.End<q.Begin || q.End>_quantityWeights.Count) ||
            _ranges.Values.Any(r=>r.Min<0 || r.Max<=r.Min || r.Max>100) || _ratios.Count==0)
            throw new InvalidDataException("随机词条的数量或幅度区间无效。");
    }

    internal int? Price(NativeItemDefinition item) =>
        _prices.TryGetValue((item.Rarity,item.MinimumLevel,item.OptionGrade),out var cost) ? cost : null;

    private int Choose(int[] weights,int stream,bool excludeEndpoint=false)
    {
        uint total=checked((uint)weights.Sum());
        if(total==0 && excludeEndpoint) throw new InvalidDataException("随机词条分组缺少权重。");
        uint roll=_streams[stream].NextInclusive(excludeEndpoint ? total-1 : total);
        for(int index=0;index<weights.Length;index++)
        {
            if(roll<weights[index]) return index;
            roll-=(uint)weights[index];
        }
        // choose_weighted_index returns the initial index at the inclusive upper endpoint.
        return 0;
    }

    internal NativeEquipmentOptions? ForGm(NativeItemDefinition gear,NativeOptionField[] options)
    {
        if(gear.OptionPart==null) return null;
        int rarity=gear.Rarity, grade=gear.OptionGrade, level=gear.MinimumLevel;
        if(!_types.TryGetValue((rarity,grade,level),out var weights) && !_types.TryGetValue((rarity,-1,level),out weights)) return null;
        for(int type=1;type<=weights.Length;type++)
        {
            if(weights[type-1]==0 || !_ranges.ContainsKey((rarity,type))) continue;
            if(!_quantity.TryGetValue((rarity,-1,type,level),out var qty) && !_quantity.TryGetValue((rarity,grade,type,level),out qty)) continue;
            if(options.Length<qty.Begin || options.Length>qty.End || qty.Begin!=qty.End && _quantityWeights[options.Length-1]<=0) continue;
            if(!_choices.TryGetValue((rarity,-1,gear.OptionPart,type,level),out var choice) &&
                !_choices.TryGetValue((rarity,grade,gear.OptionPart,type,level),out choice)) continue;
            for(int i=0;i<choice.Ids.Length;i++)
            {
                if(choice.Weights[i]==0) continue;
                var fields=_groups[choice.Ids[i]];
                if(!options.All(option=>fields.Any(f=>f.Id==option.Index && f.Weight>0))) continue;
                byte seed=(byte)((Random.Shared.Next(64)<<2)|type);
                return new(options[0],options.ElementAtOrDefault(1),options.ElementAtOrDefault(2),seed,default,0);
            }
        }
        return null;
    }

    internal int? ChangeCost(NativeItemDefinition item)
    {
        foreach (var row in _changeCosts)
            if (row.Level>=item.MinimumLevel) return item.Rarity switch { 2=>row.Rare,3=>row.Unique,_=>null };
        return null;
    }

    internal NativeEquipmentOptions? Generate(NativeItemDefinition item,NativeEquipmentOptions? existing=null,int number=0,int[]? quantityWeights=null)
    {
        lock(_streams)
        {
            int rarity=item.Rarity, grade=item.OptionGrade, level=item.MinimumLevel;
            var typeTable=existing==null ? _types : _modifiedTypes;
            var groupTable=existing==null ? _choices : _modifiedChoices;
            if(!item.RandomOption || item.OptionPart==null ||
                !typeTable.TryGetValue((rarity,grade,level),out var types) && !typeTable.TryGetValue((rarity,-1,level),out types))
                return null;
            int type=Choose(types,4)+1;
            int count=1;
            if(existing==null)
            {
                if(!_quantity.TryGetValue((rarity,-1,type,level),out var qty) && !_quantity.TryGetValue((rarity,grade,type,level),out qty))
                    return null;
                count=qty.Begin;
                if(quantityWeights!=null)
                {
                    if(qty.End>quantityWeights.Length) return null;
                    int roll=(int)_streams[5].NextInclusive((uint)quantityWeights[(qty.Begin-1)..qty.End].Sum());
                    while(count<qty.End && roll>quantityWeights[count-1])
                    {
                        roll-=quantityWeights[count-1];
                        count++;
                    }
                }
                else if(qty.End!=qty.Begin) count+=Choose(_quantityWeights.GetRange(qty.Begin-1,qty.End-qty.Begin+1).ToArray(),5);
            }
            if(!groupTable.TryGetValue((rarity,-1,item.OptionPart,type,level),out var choice) &&
                !groupTable.TryGetValue((rarity,grade,item.OptionPart,type,level),out choice)) return null;
            int group=choice.Ids[Choose(choice.Weights,6,true)];
            if(!_groups.TryGetValue(group,out var fields) || !_ranges.TryGetValue((rarity,type),out var range)) return null;
            byte Value()
            {
                var factor=_ratios[Choose(_ratios.Select(r=>r.Weight).ToArray(),7)];
                uint width=checked((uint)((range.Max-range.Min)*(double)factor.Range));
                uint start=checked((uint)(range.Min*(double)factor.Offset));
                return unchecked((byte)(start+_streams[8].NextInclusive(width)));
            }
            var available=fields.ToList();
            if(existing!=null)
            {
                NativeOptionField[] prior=[existing.First,existing.Second,existing.Third];
                for(int i=0;i<prior.Length;i++)
                    if(i!=number && prior[i].Index!=0) available.RemoveAll(f=>f.Id==prior[i].Index);
                if(available.Count==0) return null;
            }
            var result=new NativeOptionField[3];
            for(int i=0;i<Math.Min(count,3) && available.Count>0;i++)
            {
                int pick=Choose(available.Select(row=>row.Weight).ToArray(),9);
                result[i]=new(checked((byte)available[pick].Id),Value(),Value());
                available.RemoveAt(pick);
            }
            byte seed=(byte)(((_streams[10].NextInclusive(64)&63)<<2) | (uint)((existing==null ? type : number)&3));
            if(existing!=null) return existing with { Changed=result[0],ChangedSeed=seed };
            return new(result[0],result[1],result[2],seed,default,0);
        }
    }
}
