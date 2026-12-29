using System.Runtime.CompilerServices;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal readonly record struct HiddenOptionRequest(ushort Material,ushort Avatar)
{
    internal static HiddenOptionRequest Read(byte[] bytes)
    {
        var r=new PacketReader(bytes);
        var request=new HiddenOptionRequest(r.U16(),r.U16());
        r.EndWithCipherTail();
        return request;
    }
}

internal sealed class NativeAvatarHiddenOptions
{
    private const string Path="etc/avatar_roulette/avatarfixedhiddenoptionlist.etc";
    private static readonly ConditionalWeakTable<NativePvfArchive,NativeAvatarHiddenOptions> Tables=new();
    internal static NativeAvatarHiddenOptions For(NativePvfArchive archive)=>Tables.GetValue(archive,a=>new(a));
    private readonly int _material;
    private readonly Dictionary<int,int[]> _pools=[];
    private NativeAvatarHiddenOptions(NativePvfArchive archive)
    {
        var rows=archive.Tokens(Path);
        int at=0;
        int Number()=>at<rows.Count ? rows[at++].ScanInt(Path) : throw new InvalidDataException(Path+" 记录截断");
        while(at<rows.Count)
        {
            string? tag=rows[at++].Text;
            if(tag=="[mystic circle]")
            {
                _material=Number();
                if(_material<=0 || at>=rows.Count || rows[at++].Text!="[/mystic circle]")
                    throw new InvalidDataException(Path+" 变更材料无效");
                continue;
            }
            int grade=tag switch {"[upper]"=>2,"[rare]"=>3,_=>throw new InvalidDataException($"{Path} 未知分组 {tag}")};
            var limits=new List<int>();
            int total=0;
            string close="[/"+tag[1..];
            while(at<rows.Count && rows[at].Text!=close)
            {
                var ability=rows[at++];
                if(ability.Type!=5 || at>=rows.Count) throw new InvalidDataException($"{Path} 选项格式无效 @{at}");
                if(ability.Text is "[equipment magical defence]" or "[equipment physical defence]") _=Number();
                if(at>=rows.Count) throw new InvalidDataException($"{Path} 缺少属性值 @{at}");
                _=rows[at++].ScanFloat(Path);
                int weight=Number();
                if(weight<0 || weight>int.MaxValue-total) throw new InvalidDataException($"{Path} 权重无效 @{at}");
                limits.Add(total+=weight);
            }
            if(at>=rows.Count || limits.Count>ushort.MaxValue || total<=0 || !_pools.TryAdd(grade,limits.ToArray()))
                throw new InvalidDataException($"{Path} {tag} 缺少结束标记、重复或权重无效");
            at++;
        }
        if(_material==0) throw new InvalidDataException(Path+" 缺少 [mystic circle]");
    }
    internal bool IsMaterial(int item)=>item==_material;
    internal ushort Draw(int grade)
    {
        if(!_pools.TryGetValue(grade,out var limits)) throw new InvalidDataException($"{Path} 缺少时装等级 {grade} 的潜能池");
        int draw=NativeLibcRandom.Shared.GetRandInt(limits[^1]);
        int index=Array.FindIndex(limits,v=>v>draw);
        if(index<0) throw new InvalidDataException($"{Path} 随机值 {draw} 超出权重 {limits[^1]}");
        return checked((ushort)(index+1));
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter? Owner,byte Error,ushort Option) ChangeHiddenOption(LocalCharacter role,
        NativePvfResources resources,HiddenOptionRequest request)
    {
        var rules=NativeAvatarHiddenOptions.For(resources.Archive);
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var items=owner.State.Items.ToList();
        var tool=items.Find(i=>i.Location=="main" && i.Slot==request.Material);
        if(tool is not {Stackable:true,Count:>0} || !rules.IsMaterial(tool.ItemId)) return (null,17,0);
        var outfit=items.Find(i=>i.Location=="avatar" && i.Slot==request.Avatar);
        if(outfit?.Avatar is not {} avatar) return (null,22,0);
        var catalog=NativeItemCatalog.For(resources.Archive);
        long now=_clock.GetUtcNow().ToUnixTimeSeconds();
        if(tool.UnlockAtUtc.HasValue || outfit.UnlockAtUtc.HasValue || IsExpiredDailyItem(tool,catalog,now) ||
            avatar.ExpiresUtc>0 && avatar.ExpiresUtc<=now) return (null,19,0);
        var definition=catalog.Get(outfit.ItemId);
        if(definition.Avatar is not {} style || !style.HasHiddenOption && (avatar.Expansion&0xffff)==0) return (null,209,0);
        ushort option=rules.Draw(definition.Grade);
        items[items.IndexOf(outfit)]=outfit with {Avatar=avatar with {Expansion=(avatar.Expansion&0xffff0000u)|option}};
        if(tool.Count==1) items.Remove(tool);
        else items[items.IndexOf(tool)]=tool with {Count=tool.Count-1};
        var state=owner.State with {Items=items.ToArray()};
        ValidateWorldState(owner.Character,state);SaveWorldAndItems(db,tx,role.Id,state);tx.Commit();
        return (owner with {State=state},0,option);
    }
}
