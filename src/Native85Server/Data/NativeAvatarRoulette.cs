using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal readonly record struct AvatarRouletteRequest(byte Job,byte Part)
{
    internal static AvatarRouletteRequest Read(byte[] body)
    {
        var r=new PacketReader(body);
        var request=new AvatarRouletteRequest(r.Byte(),r.Byte());
        r.EndWithCipherTail();
        return request;
    }
}

internal sealed class NativeAvatarRoulette
{
    private const string Path=NativeCeraCatalog.AvatarRoulettePath;
    private readonly int _upper, _total;
    private sealed record Prize(NativeItemDefinition Item,byte[] Choices,AvatarPurchaseOption Option);
    private readonly Prize[][] _rows=new Prize[NativeJobIds.Count][];

    internal NativeAvatarRoulette(NativePvfArchive archive)
    {
        var tokens=archive.Tokens(Path);
        int Start(string tag)=>NativePvfSections.FindUnique(tokens,Path,tag)+1;
        int Rate(string tag)
        {
            int at=Start(tag);
            if(at>=tokens.Count) throw new InvalidDataException($"{Path} 缺少权重 {tag}");
            int value=tokens[at].ScanInt(Path);
            if(value<0) throw new InvalidDataException($"{Path} 权重为负 {tag}={value}");
            return value;
        }
        // VM 0x816EC90 only includes upper and normal in the draw.
        _upper=Rate("[upper avatar rate]");
        long total=(long)_upper+Rate("[normal avatar rate]");
        if(total is 0 or >int.MaxValue) throw new InvalidDataException($"{Path} 上级和普通权重之和无效 {total}");
        _total=(int)total;
        var catalog=NativeItemCatalog.For(archive);
        for(int job=0;job<_rows.Length;job++)
        {
            string tag=job==9 ? "[DemonicSwordman]" : NativeJobIds.TagFor(job).Replace("[at ","[at_");
            int start=Start(tag), end=Start(tag.Insert(1,"/"))-1;
            if(end-start<20 || (end-start)%10!=0 || end-start==20 && _total>_upper)
                throw new InvalidDataException($"{Path} {tag} 奖池长度无效 {end-start}");
            var rows=_rows[job]=new Prize[(end-start)/10*9];
            for(int i=0;i<end-start;i++)
            {
                int id=tokens[start+i].ScanInt(Path);
                if(i%10==9) continue; // The tenth column is the sticker marker.
                if(!catalog.Contains(id))
                    throw new InvalidDataException($"{Path} {tag} 第 {i/10+1} 行缺少时装 {id}");
                rows[i/10*9+i%10]=ReadPrize(catalog.Get(id),job,i%10,i/10);
            }
        }
    }

    private static Prize ReadPrize(NativeItemDefinition item,int job,int part,int group)
    {
        if(item.EquipmentSlot!=part || item.Avatar is not {} avatar ||
            !item.UsableJobs.Contains(job) && !item.UsableJobs.Contains(NativeJobIds.AllTag))
            throw new InvalidDataException($"{Path} 时装 {item.Id} 不适用职业 {job} 部位 {part}");
        IEnumerable<byte> keys=avatar.AbilityKeys;
        if(part==3 && job is 0 or 9)
            keys=keys.Where(key=>avatar.SkillJobs.GetValueOrDefault(key)==NativeJobIds.TagFor(job));
        var choices=keys.ToArray();
        if(choices.Length==0 || group>=2 && avatar.Options.Count<=3)
            throw new InvalidDataException($"{Path} 时装 {item.Id} 缺少职业 {job} 属性或普通时装选项");
        // Selector -1 uses the first socketed row. An outfit without one keeps only its default sockets.
        var sockets=group<2 ? avatar.Options.FirstOrDefault(o=>o.Sockets.Length>0)?.Sockets ?? [] : avatar.Options[3].Sockets;
        return new(item,choices,new(0,0,0,0,sockets));
    }
    internal (NativeItemDefinition Item,byte Ability,AvatarPurchaseOption Option) Pick(AvatarRouletteRequest request)
    {
        int Draw(int n)=>NativeLibcRandom.Shared.GetRandInt(n);
        var rows=_rows[request.Job];
        int group=Draw(_total)<_upper ? Draw(2) : 2+Draw(rows.Length/9-2);
        var prize=rows[group*9+request.Part];
        return (prize.Item,prize.Choices[Draw(prize.Choices.Length)],prize.Option);
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter? Owner,uint Balance,int Slot,byte[] Reply) RollAvatar(LocalCharacter role,
        NativePvfResources resources,AvatarRouletteRequest request)
    {
        if(request.Job>=NativeJobIds.Count || request.Part>=9) return (null,0,-1,[0,1]);
        lock(_gate)
        {
            using var db=Open();using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            using var debit=db.CreateCommand();debit.Transaction=tx;
            debit.CommandText="UPDATE member_avatar_coin SET avatar_coin=avatar_coin-1 WHERE m_id=$id AND avatar_coin>0 RETURNING avatar_coin";
            debit.Parameters.AddWithValue("$id",role.AccountId);
            if(debit.ExecuteScalar() is not long balance) return (null,0,-1,[0,22]);
            int slot=Enumerable.Range(0,105).FirstOrDefault(s=>!owner.State.Items.Any(i=>i.Location=="avatar" && i.Slot==s),-1);
            if(slot<0) return (null,0,-1,[0,4]);
            var prize=resources.AvatarRoulette.Pick(request);
            var avatar=CreateAvatar(db,tx,prize.Item,role.Id,slot,prize.Ability,prize.Option,_clock.GetUtcNow().ToUnixTimeSeconds());
            var state=owner.State with {Items=[..owner.State.Items,avatar]};
            ValidateWorldState(role,state);
            SaveWorldAndItems(db,tx,role.Id,state);
            using var w=new PacketWriter();w.Byte(1);w.U16((ushort)slot);w.Byte(prize.Ability);w.U16(0);
            tx.Commit();
            return (owner with {State=state},checked((uint)balance),slot,w.ToArray());
        }
    }
}
