using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeBoosterChoice(int Item,int Count,byte Period,byte Ability,int Forced);

internal sealed class NativeBoosterSelection
{
    private readonly Dictionary<(int,int),List<NativeBoosterChoice>> _categories=[];
    private int _selectCount;
    internal int GrowType { get; private set; } = -1;

    internal NativeBoosterSelection(NativePvfArchive archive,NativeItemDefinition item)
    {
        var tokens=archive.Tokens(item.Resource);
        int at=0;
        int Number()=> at<tokens.Count ? tokens[at++].ScanInt(item.Resource) : throw new InvalidDataException(item.Resource);
        while(at<tokens.Count)
        {
            if (tokens[at++] is not {Type:5,Text:{ } tag}) continue;
            if(tag=="[usable first growtype]") GrowType=unchecked((sbyte)Number());
            else if(tag=="[booster selection num]") _selectCount=Number();
            else if(tag=="[booster select category]")
            {
                var key=(Number(),Number());
                var candidates=new List<NativeBoosterChoice>();
                var forced=new Dictionary<int,int>();
                int upgrade=0;
                while(at<tokens.Count && tokens[at].Text!="[/booster select category]")
                {
                    string? kind=tokens[at++].Text;
                    if(kind=="[force insert avatar option]")
                    {
                        while(at<tokens.Count && tokens[at].Type!=5) forced.TryAdd(Number(),Number());
                    }
                    else if(kind=="[booster equipment upgrade]") upgrade=Number();
                    else if(kind is "[avatar]" or "[special avatar]" or "[equipment]" or "[stackable]" or "[etc]" or
                        "[cera]" or "[creature]" or "[special creature]")
                    {
                        while(at<tokens.Count && tokens[at].Type!=5)
                        {
                            int id=Number(),count=Number();
                            byte period=byte.MaxValue,ability=0;
                            if(kind is "[avatar]" or "[special avatar]") {period=unchecked((byte)Number());ability=unchecked((byte)Number());}
                            if(id<=0 || count is <=0 or >ushort.MaxValue) throw new InvalidDataException(item.Resource);
                            candidates.Add(new(id,count,period,ability,kind=="[equipment]" && upgrade!=0 ? int.MinValue : forced.GetValueOrDefault(id,-1)));
                        }
                    }
                    else if(kind is "[default select]" or "[recommend]" or "[random probability]")
                    {
                        while(at<tokens.Count && tokens[at].Type!=5) _=Number();
                    }
                    else if(kind?.StartsWith("[/",StringComparison.Ordinal)!=true) throw new InvalidDataException(item.Resource+" "+kind);
                }
                if (at>=tokens.Count) throw new InvalidDataException(item.Resource);
                at++;
                _categories[key]=candidates;
            }
        }
    }

    internal NativeBoosterChoice[]? Choose(PacketReader r,NativeItemCatalog items)
    {
        if(!_categories.TryGetValue((r.Byte(),r.Byte()),out var rows)) return null;
        int count=_selectCount==0 ? rows.Count : _selectCount;
        if (count is <1 or >20 || count>rows.Count) return null;
        var chosen=new NativeBoosterChoice[count];
        var avatars=new Dictionary<int,NativeItemDefinition>();
        var seen=new HashSet<int>();
        for(int i=0;i<count;i++)
        {
            int id=r.I32();
            var candidates=rows.Where(c=>c.Item==id).ToArray();
            if (!seen.Add(id) || candidates.Length!=1 || candidates[0].Forced==int.MinValue || (id!=1 && !items.Contains(id))) return null;
            chosen[i]=candidates[0];
            if (id!=1 && items.Get(id) is {Avatar:not null} outfit) avatars.Add(id,outfit);
        }
        int options=r.Byte();
        if(options!=(avatars.Values.Any(a=>a.Avatar!.AbilityKeys.Count>0) ? avatars.Count : 0)) return null;
        for(int i=0;i<options;i++)
        {
            int id=r.I32(); byte ability=r.Byte();
            if (!avatars.Remove(id,out var item) || !(ability==255 ? item.EquipmentSlot is 9 or 10 : item.Avatar!.AbilityKeys.Contains(ability)))
                return null;
            int index=Array.FindIndex(chosen,c=>c.Item==id);
            if(chosen[index].Forced>=0 && chosen[index].Forced!=ability) return null;
            chosen[index]=chosen[index] with {Ability=ability};
        }
        r.EndWithCipherTail();
        return chosen;
    }
}
