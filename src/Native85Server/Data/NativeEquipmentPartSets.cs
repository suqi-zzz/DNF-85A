using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed class NativeEquipmentPartSets
{
    private static readonly ConditionalWeakTable<NativePvfArchive,Lazy<NativeEquipmentPartSets>> Books=new();
    private readonly Dictionary<int,string[]> _parts=[];
    private readonly Dictionary<int,int> _membership=[];
    private readonly Dictionary<int,List<int>> _members=[];
    private readonly NativeItemCatalog _items;
    internal static NativeEquipmentPartSets For(NativePvfArchive archive) =>
        Books.GetValue(archive,a=>new(()=>new(a))).Value;

    private NativeEquipmentPartSets(NativePvfArchive archive)
    {
        _items=NativeItemCatalog.For(archive);
        const string path="etc/equipmentpartset.etc";
        var tokens=archive.Tokens(path);
        for(int i=0;i<tokens.Count;i++)
        {
            if(tokens[i].Text!="[equipment part set]") continue;
            if(i+2>=tokens.Count || tokens[i+2].Type!=7) throw new InvalidDataException(path);
            int set=tokens[++i].ScanInt(path);
            i++;
            var parts=new List<string>();
            while(++i<tokens.Count && tokens[i].Text!="[/equipment part set]")
            {
                if(tokens[i].Type==9 && i+1<tokens.Count && tokens[i+1].Type==10) i++;
                else if(tokens[i].Type!=7) throw new InvalidDataException($"{path} 套装 {set} 的部件名称错误。");
                if(i+3>=tokens.Count || tokens[++i] is not {Type:7,Text:{ } part}) throw new InvalidDataException(path);
                parts.Add(part);
                _=tokens[++i].ScanInt(path);
                _=tokens[++i].ScanInt(path);
            }
            if(i==tokens.Count || parts.Count==0 || !_parts.TryAdd(set,parts.Distinct().ToArray()))
                throw new InvalidDataException($"{path} 套装 {set} 缺少部件、结束标记或编号重复。");
        }
        foreach(var (id,relative) in _items.EquipmentIndex.OrderBy(p=>p.Key))
        {
            string? resource=archive.ResolveServerScript("equipment/"+relative);
            if(resource==null) continue; // The 0828 index retains removed equipment, which cannot be granted.
            var script=archive.Tokens(resource);
            int field=NativePvfSections.FindUnique(script,resource,"[part set index]",false);
            if(field<0) continue;
            if(field+1>=script.Count) throw new InvalidDataException(resource+" [part set index]");
            int set=script[field+1].ScanInt(resource);
            if(!_parts.ContainsKey(set)) continue; // Unregistered sets have no list of parts to deliver.
            _membership.Add(id,set);
            if(!_members.TryGetValue(set,out var members)) _members.Add(set,members=[]);
            members.Add(id);
        }
    }

    internal NativeItemDefinition[]? Resolve(int topId,byte job)
    {
        if(!_membership.TryGetValue(topId,out int set)) return null;
        var top=_items.Get(topId);
        bool Wearable(NativeItemDefinition item)=>item.UsableJobs.Contains(job) || item.UsableJobs.Contains(NativeJobIds.AllTag);
        if(top.EquipmentType is not ("[coat]" or "[coat avatar]") || !Wearable(top)) return null;
        var needed=_parts[set].ToHashSet(StringComparer.Ordinal);
        if(!needed.Remove(top.EquipmentType)) return null;
        var result=new List<NativeItemDefinition>{top};
        foreach(int id in _members[set])
        {
            var item=_items.Get(id);
            if(Wearable(item) && (item.Avatar!=null)==(top.Avatar!=null) && needed.Remove(item.EquipmentType)) result.Add(item);
            if(needed.Count==0) return result.ToArray();
        }
        return null;
    }
}
