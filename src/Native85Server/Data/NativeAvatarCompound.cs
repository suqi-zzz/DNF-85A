using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record AvatarCompoundRequest(ushort Recipe, ushort First, int FirstItem, ushort Second, int SecondItem,
    int ResultItem, ushort Ability, byte Upper, byte Kind)
{
    internal static AvatarCompoundRequest Read(byte[] bytes)
    {
        var r = new PacketReader(bytes);
        var request = new AvatarCompoundRequest(r.U16(),r.U16(),r.I32(),r.U16(),r.I32(),r.I32(),r.U16(),r.Byte(),r.Byte());
        r.EndWithCipherTail();
        return request;
    }
}

internal sealed partial class LocalStore
{
    private NativeMt19937 _avatarCompoundRandom=new(unchecked((uint)Random.Shared.NextInt64()));
    internal void SeedAvatarCompoundForTest(uint seed)=>_avatarCompoundRandom=new(seed);

    internal (LoadedCharacter? Owner,byte[] Reply) CompoundAvatars(LocalCharacter role, AvatarCompoundRequest request,
        NativePvfResources settings, long now)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var state = owner.State;
            WorldItem? At(string location,int slot) => state.Items.SingleOrDefault(i => i.Location == location && i.Slot == slot);
            var first = At("avatar",request.First);
            var second = At("avatar",request.Second);
            var recipe = At("main",request.Recipe);
            if (first?.UnlockAtUtc != null || second?.UnlockAtUtc != null || recipe?.UnlockAtUtc != null) return (null,[0,213]);
            if (first?.Avatar == null || second?.Avatar == null || first.ItemId != request.FirstItem ||
                second.ItemId != request.SecondItem || request.Ability > 255) return (null,[0,17]);
            if (first.Slot == second.Slot) return (null,[0,22]);
            if (first.AdditionalInfo <= 0 || second.AdditionalInfo <= 0) return (null,[0,1]);
            if (recipe == null || request.Kind == 4 && recipe.ItemId != 2660548) return (null,[0,17]);
            var catalog = NativeItemCatalog.For(settings.Archive);
            var left = catalog.Get(first.ItemId);
            var right = catalog.Get(second.ItemId);
            bool Fits(NativeItemDefinition item,int job) => item.UsableJobs.Contains(job) || item.UsableJobs.Contains(NativeJobIds.AllTag);
            int common = Enumerable.Range(0,NativeJobIds.Count).FirstOrDefault(j => Fits(left,j) && Fits(right,j),-1);
            int kind=request.Kind==5 ? 2 : request.Kind;
            // CMD99 uses both master codes. The old gold cube has the same table as the TW gold cube.
            bool oldGold=kind==1 && recipe.ItemId==899;
            var table = settings.AvatarCompounds.For(common,kind,oldGold ? 690001103 : recipe.ItemId);
            if (table == null || left.Avatar == null || right.Avatar == null || left.EquipmentSlot != right.EquipmentSlot ||
                (uint)left.EquipmentSlot >= table.Parts.Length || left.Grade != right.Grade || left.Rarity > 1 || right.Rarity > 1 ||
                left.Grade < table.Grade || left.Grade > table.UpperGrade || !Fits(left,role.Job) || !Fits(right,role.Job) ||
                (left.Avatar.FunctionMask & right.Avatar.FunctionMask & 1) == 0 || ((first.Attributes | second.Attributes) & 32) != 0)
                return (null,[0,23]);
            var part = table.Parts[left.EquipmentSlot];
            if(request.Upper>1) return (null,[0,17]);
            bool selected=request.Upper==0;
            var pool=kind==4 ? part.Ancient : SameGrade(part,left.Grade,catalog);
            if(selected && !pool.Any(r=>r.Item==request.ResultItem)) return (null,[0,1]);
            var required = table.Materials[kind].Select(r => (oldGold && r.Item==690001103 ? 899 : r.Item,r.Value)).ToArray();
            if (!HasNativeEventItems(state,required,catalog)) return (null,[0,22]);
            bool permanent = first.Avatar.ExpiresUtc == 0;
            if (permanent != (second.Avatar.ExpiresUtc == 0)) return (null,[0,19]);
            int t1 = first.Avatar.Remaining(now), t2 = second.Avatar.Remaining(now);
            if (!permanent && Math.Min(t1,t2) <= 5) return (null,[0,24]);
            int result=selected && kind!=4 ? request.ResultItem : PickCompoundAvatar(pool);
            if(result==0) return (null,[0,1]);
            int bonus=kind==4 ? 0 : CompoundBonus(kind,left.Grade==table.Grade,part,settings.AvatarCompounds,catalog);
            var removed = RemoveNativeEventItems(state,required,catalog);
            if (!removed.Complete || request.Kind == 4 && required.Length != (table.Materials.GetValueOrDefault(3)?.Length ?? 0))
                return (null,[0,22]);
            if (removed.Removed.Any(r => At(r.Space == 3 ? "equipment" : "main",r.Slot)?.UnlockAtUtc != null)) return (null,[0,213]);
            var items = removed.State.Items.Where(i => i != first && i != second).ToList();
            WorldItem? Add(int id,byte ability,bool explicitChoice)
            {
                var definition=catalog.Get(id);
                if(definition.Avatar is not {} avatar || definition.EquipmentSlot!=left.EquipmentSlot || !Fits(definition,role.Job))
                    throw new InvalidDataException($"时装合成结果 {id} 与职业 {role.Job}、部位 {left.EquipmentSlot} 不匹配");
                if(avatar.AbilityKeys.Count==0) ability=0;
                else if(!avatar.AbilityKeys.Contains(ability))
                {
                    if(explicitChoice) return null;
                    ability=avatar.AbilityKeys.ElementAt(NativeLibcRandom.Shared.GetRandInt(avatar.AbilityKeys.Count));
                }
                int free=Enumerable.Range(0,105).First(i=>!items.Any(x=>x.Location=="avatar" && x.Slot==i));
                var item=CreateAvatar(db,tx,definition,role.Id,free,ability,
                    new(0,0,0,0,avatar.Options.FirstOrDefault(o=>o.Sockets.Length>0)?.Sockets ?? []),now);
                item=item with {Avatar=item.Avatar! with {ExpiresUtc=permanent ? 0 : checked(now+t1+t2)}};
                items.Add(item);
                return item;
            }
            var created=Add(result,(byte)request.Ability,selected);
            if(created==null) return (null,[0,17]);
            if(bonus!=0) created=Add(bonus,(byte)created.Durability,false)!;
            var updated = removed.State with { Items = items.ToArray() };
            ValidateWorldState(role,updated);
            SaveWorldAndItems(db,tx,role.Id,updated);
            using var w = new PacketWriter();
            w.Byte(1); w.Byte(checked((byte)(removed.Removed.Count+2)));
            foreach (var change in removed.Removed) { w.Byte(change.Space); w.U16((ushort)change.Slot); w.I32(change.Count); }
            foreach (var original in new[] {first,second}) { w.Byte(1); w.U16((ushort)original.Slot); w.I32(1); }
            w.U16((ushort)created.Slot); w.I32(created.ItemId); w.I32(created.Avatar!.Remaining(now)); w.U16((ushort)created.Durability);
            w.I32(30); w.Bytes(created.Avatar.Sockets); w.I32(4); w.U32(created.Avatar.Expansion);
            var body = w.ToArray();
            tx.Commit();
            return (owner with { State=updated },body);
        }
    }

    internal IReadOnlyList<(int Grade,int Part,int Item)> PreviewAvatarCompounds(byte job, NativePvfResources settings)
    {
        var result=new List<(int,int,int)>();
        var catalog=NativeItemCatalog.For(settings.Archive);
        lock(_gate)
        {
            foreach(var grade in settings.AvatarCompounds.PreviewGrades(job))
                for(int slot=0;slot<grade.Parts.Length;slot++)
                {
                    var part=grade.Parts[slot];
                    if(part.Normal.Length==0 || part.Rare.Length==0 || !grade.Materials.ContainsKey(0)) continue;
                    int id=PickCompoundAvatar(SameGrade(part,grade.Grade,catalog));
                    result.Add((grade.Grade,slot,id));
                    int bonus=CompoundBonus(0,true,part,settings.AvatarCompounds,catalog);
                    if(bonus!=0) result.Add((grade.Grade,slot,bonus));
                }
        }
        return result;
    }

    private static AvatarCompoundRow[] SameGrade(AvatarCompoundPart part,int grade,NativeItemCatalog items) =>
        part.Normal.Concat(part.Upper).Where(r=>items.Get(r.Item).Grade==grade).ToArray();

    private static int PickCompoundAvatar(AvatarCompoundRow[] pool)
    {
        int total=pool.Sum(r=>r.Value);
        if(total==0) return 0;
        int roll=NativeLibcRandom.Shared.GetRandInt(total);
        foreach(var row in pool)
        {
            roll-=row.Value;
            if(roll<0) return row.Item;
        }
        return 0;
    }

    private int CompoundBonus(int kind,bool normal,AvatarCompoundPart part,NativeAvatarCompoundCatalog tables,NativeItemCatalog items)
    {
        long rate=normal ? part.RareRate : part.UpperRate;
        rate+=kind switch {1=>tables.UpperBonus,2=>tables.MasterBonus,3=>-rate*tables.LowerReduction/10000,_=>0};
        if(_avatarCompoundRandom.NextInclusive(10000)>=Math.Clamp(rate,0,10000)) return 0;
        int id=PickCompoundAvatar(part.Rare);
        if(id==0 || items.Get(id) is not {Avatar:not null,Rarity:>1} rare)
            throw new InvalidDataException($"时装合成稀有奖池无有效结果，物品 {id}");
        if(part.Clone!=0 && items.Get(part.Clone) is {Avatar:not null,Rarity:>1} clone &&
            clone.Grade==rare.Grade && _avatarCompoundRandom.NextInclusive(10000)<=4999) return part.Clone;
        return id;
    }
}
