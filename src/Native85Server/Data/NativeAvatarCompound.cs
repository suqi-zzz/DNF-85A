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
    private readonly NativeMt19937 _avatarCompoundRandom = new(unchecked((uint)Random.Shared.NextInt64()));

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
            var table = settings.AvatarCompounds.For(common,request.Kind,recipe.ItemId);
            if (table == null || left.Avatar == null || right.Avatar == null || left.EquipmentSlot != right.EquipmentSlot ||
                (uint)left.EquipmentSlot >= table.Parts.Length || left.Grade != right.Grade || left.Rarity > 1 || right.Rarity > 1 ||
                left.Grade < table.Grade || left.Grade > table.UpperGrade || !Fits(left,role.Job) || !Fits(right,role.Job) ||
                (left.Avatar.FunctionMask & right.Avatar.FunctionMask & 1) == 0 || ((first.Attributes | second.Attributes) & 32) != 0)
                return (null,[0,23]);
            var part = table.Parts[left.EquipmentSlot];
            if (request.Upper != 1 && !(left.Grade == table.Grade ? part.Normal : left.Grade == table.UpperGrade ? part.Rare : [])
                .Any(row => row.Item == request.ResultItem)) return (null,[0,1]);
            var required = table.Materials[request.Kind].Select(r => (r.Item,r.Value)).ToArray();
            if (!HasNativeEventItems(state,required,catalog)) return (null,[0,22]);
            bool permanent = first.Avatar.ExpiresUtc == 0;
            if (permanent != (second.Avatar.ExpiresUtc == 0)) return (null,[0,19]);
            int t1 = first.Avatar.Remaining(now), t2 = second.Avatar.Remaining(now);
            if (!permanent && Math.Min(t1,t2) <= 5) return (null,[0,24]);
            int ability = request.Ability;
            int result = PickCompoundAvatar(request,left.Grade,part,settings.AvatarCompounds,catalog,ref ability);
            if (result <= 0 || !catalog.Contains(result) || catalog.Get(result).Avatar is not { } avatar) return (null,[0,1]);
            if (!(avatar.AbilityKeys.Count == 0 ? ability == 0 : avatar.AbilityKeys.Contains((byte)ability))) return (null,[0,17]);
            var removed = RemoveNativeEventItems(state,required,catalog);
            if (!removed.Complete || request.Kind == 4 && required.Length != (table.Materials.GetValueOrDefault(3)?.Length ?? 0))
                return (null,[0,22]);
            if (removed.Removed.Any(r => At(r.Space == 3 ? "equipment" : "main",r.Slot)?.UnlockAtUtc != null)) return (null,[0,213]);
            var items = removed.State.Items.Where(i => i != first && i != second).ToList();
            int slot = Enumerable.Range(0,105).First(i => !items.Any(x => x.Location == "avatar" && x.Slot == i));
            var created = CreateAvatar(db,tx,catalog.Get(result),role.Id,slot,(byte)ability,new(0,0,0,0,avatar.Options.FirstOrDefault(o => o.Sockets.Length > 0)?.Sockets ?? []),now);
            created = created with { Avatar = created.Avatar! with { ExpiresUtc = permanent ? 0 : checked(now + t1 + t2) } };
            items.Add(created);
            var updated = removed.State with { Items = items.ToArray() };
            ValidateWorldState(role,updated);
            SaveWorldAndItems(db,tx,role.Id,updated);
            using var w = new PacketWriter();
            w.Byte(1); w.Byte(checked((byte)(removed.Removed.Count+2)));
            foreach (var change in removed.Removed) { w.Byte(change.Space); w.U16((ushort)change.Slot); w.I32(change.Count); }
            foreach (var original in new[] {first,second}) { w.Byte(1); w.U16((ushort)original.Slot); w.I32(1); }
            w.U16((ushort)slot); w.I32(result); w.I32(created.Avatar.Remaining(now)); w.U16((ushort)ability);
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
                    int ability=0;
                    int id=PickCompoundAvatar(new(0,0,0,0,0,0,0,1,0),grade.Grade,part,settings.AvatarCompounds,catalog,ref ability);
                    result.Add((grade.Grade,slot,id));
                }
        }
        return result;
    }

    private int PickCompoundAvatar(AvatarCompoundRequest request,int sourceGrade,AvatarCompoundPart part,
        NativeAvatarCompoundCatalog tables,NativeItemCatalog items,ref int ability)
    {
        int Draw(int limit) => NativeLibcRandom.Shared.GetRandInt(limit);
        int Mt(int limit) => checked((int)_avatarCompoundRandom.NextInclusive((uint)limit));
        static int Pick(AvatarCompoundRow[] rows,int roll) => Array.Find(rows,r => r.Value > roll)?.Item ?? 0;
        int result;
        if (request.Kind == 4) result = Pick(part.Ancient,Draw(part.Ancient.Sum(r => r.Value)));
        else if (request.Upper != 1) result = request.ResultItem;
        else
        {
            int total = part.Rare.Sum(r => r.Value);
            if (total <= 0) return 0;
            result = sourceGrade == 1 && Mt(10000) <= 4999 ? Pick(part.Normal,Mt(total)) : 0;
            if (result > 0)
            {
                if (!items.Contains(result) || items.Get(result).Avatar is not { } definition) return 0;
                int ordinal = definition.AbilityKeys.Count == 0 ? -1 : Draw(definition.AbilityKeys.Count);
                ability = (uint)ordinal < definition.AbilityKeys.Count ? definition.AbilityKeys.ElementAt(ordinal) : 0;
            }
            else
            {
                int rate = sourceGrade == 1 ? part.RareRate : part.UpperRate;
                rate += request.Kind switch { 1 => tables.UpperBonus, 2 => tables.MasterBonus,
                    3 => checked((int)(-(long)rate*tables.LowerReduction/10000)), _ => 0 };
                if (Mt(10000) < rate) result = Pick(part.Rare,Draw(total));
            }
        }
        return result == 0 ? Pick(part.Normal,Draw(part.Normal.Sum(r => r.Value))) : result;
    }
}
