using System.Buffers.Binary;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeAvatarDisassembly
{
    private readonly Dictionary<int,int[]> _jobs=[];
    private readonly int[] _parts;

    internal NativeAvatarDisassembly(NativePvfArchive archive)
    {
        const string path="etc/disjoint.etc";
        var tokens=archive.Tokens(path);
        int at=NativePvfSections.FindUnique(tokens,path,"[avatar disjoint info]")+1;
        while(at<tokens.Count && tokens[at].Text!="[/avatar disjoint info]")
        {
            string tag=tokens[at++].Text ?? throw new InvalidDataException(path);
            int job=NativeJobIds.FromTag(tag);
            var values=new int[15];
            for(int i=0;i<values.Length;i++) values[i]=tokens[at++].ScanInt(path);
            if(at>=tokens.Count || tokens[at++].Text!="[/"+tag[1..] || !_jobs.TryAdd(job,values)) throw new InvalidDataException(path);
        }
        at=NativePvfSections.FindUnique(tokens,path,"[avatar disjoint for parts info]")+1;
        // The VM importer at 0x827ADD0 consumes three consecutive rows of ten.
        _parts=tokens.Skip(at).Take(30).Select(t=>t.ScanInt(path)).ToArray();
        if(_parts.Length!=30) throw new InvalidDataException(path);
    }

    internal int Reward(NativeItemDefinition definition,byte[] sockets)
    {
        if(sockets.Length!=30 || definition.Grade is <1 or >3) return 0;
        var weights=new int[5];
        for(int slot=0;slot<5;slot++)
        {
            ushort mask=BinaryPrimitives.ReadUInt16LittleEndian(sockets.AsSpan(slot*6));
            if(mask is >0 and <=16) weights[System.Numerics.BitOperations.Log2(mask)]++;
        }
        int total=weights.Sum(),color=-1;
        if(total>0 && definition.EquipmentSlot!=9)
        {
            int scale=10000/total;
            int draw=NativeLibcRandom.Shared.GetRandInt(scale*total);
            for(int i=0;i<weights.Length;i++) if((draw-=weights[i]*scale)<0) {color=i;break;}
        }
        if(color<0)
        {
            int index=(definition.Grade-1)*10+definition.EquipmentSlot;
            return (uint)index<_parts.Length ? _parts[index] : 0;
        }
        int job=Enumerable.Range(0,NativeJobIds.Count).LastOrDefault(j=>definition.UsableJobs.Contains(j) ||
            definition.UsableJobs.Contains(NativeJobIds.AllTag),-1);
        return _jobs.TryGetValue(job,out var row) ? row[(definition.Grade-1)*5+color] : 0;
    }
}

internal sealed partial class LocalStore
{
    internal BoosterUseResult DisassembleAvatar(LocalCharacter role,NativePvfResources resources,ushort slot,int id)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var state=owner.State;
        var source=state.Items.SingleOrDefault(i=>i.Location=="avatar" && i.Slot==slot);
        if(source?.UnlockAtUtc!=null) return new(213);
        if(source?.Avatar==null || source.ItemId!=id || source.AdditionalInfo<=0) return new(17);
        var catalog=NativeItemCatalog.For(resources.Archive);
        var item=catalog.Get(id);
        if(item.Grade is <1 or >3) return new(19);
        if(item.Avatar==null || (item.Avatar.FunctionMask&2)==0 || source.Avatar.ExpiresUtc!=0 || (source.Attributes&32)!=0)
            return new(23);
        int pool=resources.AvatarDisassembly.Reward(item,source.Avatar.Sockets);
        if(!catalog.Contains(pool) || catalog.Get(pool).StackableType!="[booster]") return new(22);
        var prizes=NativeBooster.Read(resources.Archive,catalog.Get(pool)).Draw().ToArray();
        var occupied=state.Items.Where(i=>i.Location=="main").Select(i=>i.Slot).ToHashSet();
        if(NativeItemDefinition.StorageSlots(9,state.InventoryCapacity).Count(s=>!occupied.Contains(s))<prizes.Length)
            return new(4);
        var rows=new List<ItemGrant>();
        state=state with {Items=state.Items.Where(i=>i!=source).ToArray()};
        foreach(var prize in prizes)
        {
            if(!catalog.Contains(prize.ItemId)) return new(22);
            var def=catalog.Get(prize.ItemId);
            if(!def.Stackable || def.InventoryCategory!=9) return new(22);
            if(!TryInsertNativeItems(state,[(prize.ItemId,prize.Count)],catalog,out var inserted)) return new(4);
            state=inserted.State;rows.AddRange(inserted.Changed);
        }
        using var remove=db.CreateCommand();remove.Transaction=tx;
        remove.CommandText="DELETE FROM avatar_item_ids WHERE character_id=$role AND ui_id=$key";
        remove.Parameters.AddWithValue("$role",role.Id);remove.Parameters.AddWithValue("$key",source.AdditionalInfo);
        if(remove.ExecuteNonQuery()!=1) return new(22);
        ValidateWorldState(role,state);SaveWorldAndItems(db,tx,role.Id,state);
        using var w=new PacketWriter();w.Byte(1);w.U16(slot);w.U16(checked((ushort)rows.Count));
        foreach(var row in rows){w.U16(checked((ushort)row.Slot));w.I32(row.ItemId);w.I32(row.Count);}
        tx.Commit();
        return new(0,owner with {State=state},rows.Select(r=>r.Slot).Distinct().ToArray(),w.ToArray());
    }
}
