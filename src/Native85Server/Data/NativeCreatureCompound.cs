using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record PetCompoundRequest(ushort Material,ushort First,ushort Second)
{
    internal static PetCompoundRequest Read(byte[] bytes)
    {
        var r=new PacketReader(bytes); var result=new PetCompoundRequest(r.U16(),r.U16(),r.U16());
        r.EndWithCipherTail();return result;
    }
}
internal sealed class NativeCreatureCompound
{
    private readonly int _rare;
    private readonly int[] _egg;
    private readonly (int Id,int Weight)[] _normal,_rarePool;
    internal NativeCreatureCompound(NativePvfArchive archive)
    {
        const string path="etc/compoundcreaturejpn.etc"; var t=archive.Tokens(path);
        int[] Section(string tag)=>t.Skip(NativePvfSections.FindUnique(t,path,tag)+1).TakeWhile(row=>row.Type!=5)
            .Select(row=>row.ScanInt(path)).ToArray();
        (int,int)[] Pool(string tag)
        {
            var output=Section(tag).Chunk(2).Select(row=>row.Length==2 && row[0]>0 && row[1]>0
                ? (row[0],row[1]) : throw new InvalidDataException(path+" "+tag)).ToArray();
            if(output.Length==0 || output.Select(r=>r.Item1).Distinct().Count()!=output.Length || output.Sum(r=>r.Item2)<=0)
                throw new InvalidDataException(path+" "+tag);
            return output;
        }
        _rare=Section("[rare rate]").Single();_egg=Section("[egg rate]");
        if(_egg.Length!=3) throw new InvalidDataException(path);
        _normal=Pool("[Creature]");_rarePool=Pool("[Rare Creature]");
    }
    internal (int Item,bool Rare) Draw(int eggs,NativeMt19937 random)
    {
        int threshold=Math.Clamp(checked(_rare+(eggs==0 ? 0 : _egg[eggs-1])),0,10000);
        bool rare=random.NextInclusive(9999)<threshold;
        var pool=rare ? _rarePool : _normal;
        int roll=(int)random.NextInclusive((uint)(pool.Sum(r=>r.Weight)-1));
        foreach(var row in pool) { if(roll<row.Weight) return (row.Id,rare);roll-=row.Weight; }
        throw new InvalidDataException("宠物合成奖池权重无效。");
    }
}

internal sealed partial class LocalStore
{
    private readonly NativeMt19937 _petCompoundRandom=new(unchecked((uint)Random.Shared.NextInt64()));
    internal (LoadedCharacter? Owner,byte Error,byte[] Reply) CompoundPets(LocalCharacter role,NativePvfResources resources,
        PetCompoundRequest request)
    {
        if(request.First==request.Second || request.First==238 || request.Second==238) return (null,23,[]);
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var items=owner.State.Items.ToList();var catalog=NativeItemCatalog.For(resources.Archive);
        var tool=items.Find(i=>i.Location=="main" && i.Slot==request.Material);
        if(tool is not { ItemId:2675001,Stackable:true,Count:>0 }) return (null,17,[]);
        var first=items.Find(i=>i.Location=="creature" && i.Slot==request.First);
        var second=items.Find(i=>i.Location=="creature" && i.Slot==request.Second);
        if(first?.UnlockAtUtc!=null || second?.UnlockAtUtc!=null || tool.UnlockAtUtc!=null) return (null,213,[]);
        long now=_clock.GetUtcNow().ToUnixTimeSeconds();
        bool Valid(WorldItem? item)=>item?.Creature is { } pet && item.AdditionalInfo>0 && item.Slot<140 &&
            (pet.ExpiresAt<=0 || pet.ExpiresAt>=now) && catalog.Get(item.ItemId) is
                {InventoryCategory:5,CreatureSubtype:0 or 1,Uncompoundable:false};
        if(!Valid(first) || !Valid(second) || first!.AdditionalInfo==second!.AdditionalInfo) return (null,23,[]);
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.Parameters.AddWithValue("$owner",role.Id);cmd.Parameters.AddWithValue("$one",first.AdditionalInfo);
        cmd.Parameters.AddWithValue("$two",second.AdditionalInfo);
        cmd.CommandText="SELECT count(*) FROM creature_item_ids WHERE charac_no=$owner AND ui_id IN ($one,$two)";
        if((long)cmd.ExecuteScalar()! != 2) return (null,23,[]);
        int eggs=(first.Creature!.Egg ? 1 : 0)+(second.Creature!.Egg ? 1 : 0);
        (int Item,bool Rare) drawn;
        lock(_petCompoundRandom) drawn=resources.CreatureCompound.Draw(eggs,_petCompoundRandom);
        if(!catalog.Contains(drawn.Item) || catalog.Get(drawn.Item) is not { InventoryCategory:5,CreatureSubtype:1 } def)
            return (null,22,[]);
        cmd.CommandText="INSERT INTO creature_item_ids(charac_no) VALUES($owner) RETURNING ui_id";
        int uid=checked((int)(long)cmd.ExecuteScalar()!);
        long expiry=def.PeriodDays>0 ? now+86400L*def.PeriodDays : def.ExpirationDate;
        var egg=new WorldItem("creature",request.First,def.Id,1,def.Durability) { AdditionalInfo=uid,Creature=new(true,100,0,expiry),
            SealState=def.AttachType=="[sealing]" ? (byte)1 : (byte)0 };
        items.Remove(first);items.Remove(second);items.Add(egg);
        if(tool.Count==1) items.Remove(tool);else items[items.IndexOf(tool)]=tool with {Count=tool.Count-1};
        cmd.CommandText="DELETE FROM creature_item_ids WHERE charac_no=$owner AND ui_id IN ($one,$two)";
        if(cmd.ExecuteNonQuery()!=2) return (null,23,[]);
        var state=owner.State with {Items=items.ToArray()};
        ValidateWorldState(role,state);SaveWorldAndItems(db,tx,role.Id,state);
        using var w=new PacketWriter();w.Byte(1);w.Byte(3);
        foreach(var item in new[]{tool,first,second}) { w.Byte(item.ItemSpace);w.U16((ushort)item.Slot);w.I32(1); }
        w.U16(request.First);w.I32(def.Id);w.Byte(drawn.Rare ? (byte)1 : (byte)0);
        tx.Commit();return (owner with {State=state},0,w.ToArray());
    }
}
