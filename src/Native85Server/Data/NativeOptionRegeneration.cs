using Native85Server.Runtime;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal readonly record struct RegenerateRequest(ushort Left,ushort Right,ushort Part,ushort Mode)
{
    internal static RegenerateRequest Read(byte[] body)
    {
        var r=new PacketReader(body);
        var request=new RegenerateRequest(r.U16(),r.U16(),r.U16(),r.U16());
        r.EndWithCipherTail();
        return request;
    }
}

internal sealed class NativeOptionRegeneration
{
    private readonly Dictionary<int,int[]> _parts=[];
    private readonly Dictionary<(int Group,int Level),(int Kind,int Price)> _prices=[];
    private readonly NativeRandomOptionCatalog _catalog;
    private readonly NativeMt19937 _random=new(unchecked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
    internal int[] QuantityWeights { get; }

    internal NativeOptionRegeneration(NativePvfArchive archive)
    {
        const string path="etc/randomoption/regenerationrandomoption.etc";
        _catalog=NativeRandomOptionCatalog.For(archive);
        var t=archive.Tokens(path);
        int at=0;
        int Number()=>at<t.Count ? t[at++].ScanInt(path) : throw new InvalidDataException(path);
        int Weight()=>Number() is >=0 and var n ? n : throw new InvalidDataException(path+" negative weight");
        while(at<t.Count)
        {
            var token=t[at++];
            if(token.Type!=5) continue;
            if(token.Text is "[choose part]" or "[adjust quantity ratio]")
            {
                int group=Number();
                if(at+1>=t.Count || t[at].Type!=9 || t[at+1].Type!=10) throw new InvalidDataException(path+" group name");
                at+=2;
                if(token.Text=="[adjust quantity ratio]")
                {
                    if(group!=101) throw new InvalidDataException($"{path} quantity mode {group}");
                    QuantityWeights=[Weight(),Weight(),Weight()];
                    continue;
                }
                var ids=new List<int>();
                while(at<t.Count && t[at] is {Type:7,Text:{ } part})
                {
                    if(!_catalog.ItemGroupNames.TryGetValue(part,out int id)) throw new InvalidDataException($"{path} group {part}");
                    ids.Add(id); at++;
                }
                if(ids.Count==0) throw new InvalidDataException($"{path} empty group {group}");
                _parts.Add(group,ids.ToArray());
            }
            if(token.Text=="[regeneration price]")
            {
                int max=Number();
                while(at<t.Count && t[at].Type==2)
                {
                    int group=Number(),level;
                    do
                    {
                        level=Number();
                        _prices.Add((group,level),(Number(),Weight()));
                    } while(level<max);
                }
            }
        }
        if(QuantityWeights==null || QuantityWeights.Sum()==0 || _parts.Count==0 || _prices.Count==0)
            throw new InvalidDataException(path+" incomplete regeneration rules");
    }

    internal int? Cost(RegenerateRequest request,int left,int right)
    {
        if(request.Mode is not (0 or 101) || request.Part!=0 && !_parts.ContainsKey(request.Part)) return null;
        int cost=0;
        foreach(int group in new[]{request.Part,request.Mode})
        {
            if(group==0) continue;
            if(!_prices.TryGetValue((group,left),out var a) || !_prices.TryGetValue((group,right),out var b)) return null;
            int component=a.Kind==0 ? a.Price : 0;
            cost=checked(cost+(b.Kind==0 ? checked(component+b.Price)/2 : component));
        }
        return cost;
    }

    internal int? Choose(int part,int left,int right)
    {
        int low=(Math.Min(left,right)+4)/5,high=Math.Max(left,right)/5;
        if(low>high) return null;
        int level=5*(low+(int)_random.NextInclusive((uint)(high-low)));
        if(level>10 && level%10!=0) level+=5;
        if(_catalog.LevelLimits.TryGetValue(new(2,(byte)level),out var limit))
            level=NativeRandomOptionCatalog.SelectLevelLimit(level,limit,_random.NextInclusive(limit.DrawLimit));
        if(!_catalog.PartSelections.TryGetValue(level,out var parts) ||
            !_catalog.BaseSelections.TryGetValue(new(2,(byte)level),out var grades)) return null;
        int group=0;
        if(part==0) group=parts.Select(_random.NextInclusive(parts.TotalWeight));
        else
        {
            // _get_part_type_by_ItemGroup uses the cumulative field itself as a weight.
            var choices=_parts[part].Select(id=>parts.Fields.FirstOrDefault(f=>f.ItemGroup==id)).OfType<NativeRandomOptionPartField>().ToArray();
            uint total=0;
            foreach(var row in choices) total=checked(total+row.CumulativeWeight);
            uint roll=_random.NextInclusive(total);
            foreach(var row in choices)
            {
                if(roll<row.CumulativeWeight) {group=row.ItemGroup;break;}
                roll-=row.CumulativeWeight;
            }
        }
        int ordinal=grades.Select(_random.NextInclusive(grades.TotalWeight));
        if(!_catalog.BaseItems.TryGetValue(new(2,(byte)level,(ushort)group),out var pool)) return null;
        return NativeRandomOptionCatalog.ResolveBaseItemPool(pool.ItemIds,ordinal,2).ItemId;
    }
}

internal sealed partial class LocalStore
{
    internal (int Error,LoadedCharacter? Owner,int Slot) RegenerateEquipment(LocalCharacter role,NativePvfResources settings,RegenerateRequest request)
    {
        lock(_gate)
        {
            if(request.Left==request.Right) return (17,null,0);
            using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var items=owner.State.Items;
            var catalog=NativeItemCatalog.For(settings.Archive);
            WorldItem? At(int slot)=>items.SingleOrDefault(i=>i.Location=="main" && i.Slot==slot);
            var a=At(request.Left); var b=At(request.Right);
            if(a?.RandomOptions?.First.Index is not >0 || b?.RandomOptions?.First.Index is not >0) return (17,null,0);
            if(a.UnlockAtUtc.HasValue || b.UnlockAtUtc.HasValue) return (213,null,0);
            var first=catalog.Get(a.ItemId); var second=catalog.Get(b.ItemId);
            if(!first.RandomOption || !second.RandomOption) return (19,null,0);
            var rules=settings.OptionRegeneration;
            if(rules.Cost(request,first.MinimumLevel,second.MinimumLevel) is not int cost) return (17,null,0);
            if(owner.State.Money<cost) return (10,null,0);
            if(rules.Choose(request.Part,first.MinimumLevel,second.MinimumLevel) is not int id) return (17,null,0);
            var definition=catalog.Get(id);
            if(settings.OptionGive.Generate(definition,quantityWeights:request.Mode==101 ? rules.QuantityWeights : null) is not { } options)
                return (19,null,0);
            var reward=NativeItemFactory.Standalone.CreateRandomOptionEquipment(definition,0,options) with {
                Attributes=(byte)((((a.Attributes>>5)+(b.Attributes>>5)+1)/2)<<5),
                SealState=(byte)(a.SealState==1 && b.SealState==1 ? 1 : 0) };
            var spent=owner.State with {Money=owner.State.Money-cost, Items=items.Where(i=>i!=a && i!=b).ToArray()};
            if(!TryInsertPreparedItems(spent,[reward],catalog,out var result)) return (17,null,0);
            SaveWorldAndItems(db,tx,role.Id,result.State); tx.Commit();
            return (0,owner with {State=result.State},result.Changed.Single().Slot);
        }
    }
}
