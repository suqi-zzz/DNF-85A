using System.Buffers.Binary;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record AvatarEmblemUse(ushort Slot, int Item, byte Socket);
internal sealed record AvatarEmblemRequest(ushort AvatarSlot, int AvatarItem, AvatarEmblemUse[] Uses)
{
    internal static AvatarEmblemRequest Read(byte[] body)
    {
        var reader = new PacketReader(body);
        ushort avatar = reader.U16();
        int item = reader.I32();
        int count = reader.Byte();
        if (count is < 1 or > 5) throw new InvalidDataException("徽章数量超出五孔范围。");
        var uses = new AvatarEmblemUse[count];
        for (int i = 0; i < count; i++)
            uses[i] = new(reader.U16(), reader.I32(), reader.Byte());
        reader.EndWithCipherTail();
        return new(avatar, item, uses);
    }
}

internal sealed partial class LocalStore
{
    private const string RechargePath="etc/emblemrenewal/avatar_recharge_jpn.etc";
    // Inven_Item +0x0f is the high word of extend_info. +0x0b holds the chosen avatar ability.
    private static int ChargeOf(WorldItem item)=>item.Enchantment >>> 16;
    private static WorldItem SetCharge(WorldItem item,int value)=>item with {Enchantment=(item.Enchantment&0xffff)|(value<<16)};
    private static int AvatarChargeLimit(IReadOnlyList<ScriptToken> tokens,byte[] sockets)
    {
        int index=NativePvfSections.FindUnique(tokens,RechargePath,"[avatar recharge limit]")+1;
        if (index>=tokens.Count) throw new InvalidDataException($"{RechargePath} 缺少单孔填充上限。");
        int limit=tokens[index].ScanInt(RechargePath);
        if (limit is <=0 or >ushort.MaxValue/5) throw new InvalidDataException($"{RechargePath} 单孔上限 {limit} 无效。");
        int count=0;
        while (count<5 && BinaryPrimitives.ReadUInt16LittleEndian(sockets.AsSpan(count*6))!=0) count++;
        return count*limit;
    }

    private static int AvatarChargeAmount(IReadOnlyList<ScriptToken> tokens,string tag,int key)
    {
        int index=NativePvfSections.FindUnique(tokens,RechargePath,tag)+1;
        while (index<tokens.Count && tokens[index].Type!=5)
        {
            if (index+1>=tokens.Count) throw new InvalidDataException($"{RechargePath} {tag} 记录截断。");
            int id=tokens[index++].ScanInt(RechargePath), gain=tokens[index++].ScanInt(RechargePath);
            if (gain<=0) throw new InvalidDataException($"{RechargePath} {tag} {id} 的填充值无效。");
            if (id==key) return gain;
        }
        return 0; // Unlisted emblem grades have no recharge effect.
    }

    internal (LoadedCharacter? Owner,byte Error,int Value,int Added) RechargeAvatar(LocalCharacter role,
        NativePvfResources resources,ushort stoneSlot,ushort avatarSlot)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var items=owner.State.Items.ToList();
        var stone=items.Find(i=>i.Location=="main" && i.Slot==stoneSlot);
        if (stone==null) return (null,22,0,0);
        var tokens=resources.Archive.Tokens(RechargePath);
        int amount=AvatarChargeAmount(tokens,"[emblem recharge stone info]",stone.ItemId);
        if (!stone.Stackable || amount==0) return (null,17,0,0);
        var gear=items.Find(i=>i.Location=="avatar" && i.Slot==avatarSlot);
        if (gear?.Avatar==null) return (null,4,0,0);
        if (stone.UnlockAtUtc.HasValue || gear.UnlockAtUtc.HasValue) return (null,213,0,0);
        int maximum=AvatarChargeLimit(tokens,gear.Avatar.Sockets);
        int previous=ChargeOf(gear);
        if (previous>=maximum) return (null,216,0,0);
        int added=Math.Min(amount,maximum-previous);
        int current=previous+added;
        items[items.IndexOf(gear)]=SetCharge(gear,current);
        if (stone.Count==1) items.Remove(stone);
        else items[items.IndexOf(stone)]=stone with {Count=stone.Count-1};
        var state=owner.State with { Items=items.ToArray() };
        SaveWorldAndItems(db,tx,role.Id,state);
        tx.Commit();
        return (owner with {State=state},0,current,added);
    }

    internal (LoadedCharacter? Owner, byte Error, List<(ushort Slot, int Left)> Materials) InlayEmblems(
        LocalCharacter role, NativePvfResources resources, AvatarEmblemRequest request)
    {
        if (request.AvatarSlot >= 105) return (null,17,[]);
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var items = owner.State.Items.ToList();
            var target = items.Find(i => i.Location == "avatar" && i.Slot == request.AvatarSlot);
            if (target == null || target.ItemId != request.AvatarItem || target.UnlockAtUtc.HasValue) return (null,4,[]);
            var catalog = NativeItemCatalog.For(resources.Archive);
            if (target.Avatar == null || target.AdditionalInfo <= 0 || target.Avatar.Sockets.Length != 30 ||
                catalog.Get(target.ItemId).Avatar == null) return (null,17,[]);
            var sockets = target.Avatar.Sockets.ToArray();
            var recharge=resources.Archive.Tokens(RechargePath);
            int maximum=AvatarChargeLimit(recharge,sockets);
            int charge=ChargeOf(target);
            var seen = new HashSet<byte>();
            var counts = new Dictionary<ushort,int>();
            var firstSeen = new List<WorldItem>();
            foreach (var use in request.Uses)
            {
                if (use.Socket >= 5 || !seen.Add(use.Socket) || use.Slot is 0 or >= 352) return (null,17,[]);
                var material = items.Find(i => i.Location == "main" && i.Slot == use.Slot);
                if (material == null || material.ItemId != use.Item) return (null,4,[]);
                if (material.UnlockAtUtc.HasValue) return (null,213,[]);
                var definition = catalog.Get(material.ItemId);
                int offset = use.Socket * 6;
                if (!material.Stackable || definition.StackableType != "[avatar emblem]" ||
                    (definition.EmblemTargetMask & BinaryPrimitives.ReadUInt16LittleEndian(sockets.AsSpan(offset))) == 0)
                    return (null,17,[]);
                if (!counts.ContainsKey(use.Slot)) firstSeen.Add(material);
                counts[use.Slot] = counts.GetValueOrDefault(use.Slot) + 1;
                BinaryPrimitives.WriteInt32LittleEndian(sockets.AsSpan(offset + 2), use.Item);
                int gain=AvatarChargeAmount(recharge,"[recharge use emblem info]",definition.Grade);
                charge=(int)Math.Min(maximum,(long)charge+gain);
            }
            var remaining = new List<(ushort Slot,int Left)>();
            foreach (var material in firstSeen)
            {
                ushort slot = checked((ushort)material.Slot);
                int left = material.Count - counts[slot];
                if (left < 0) return (null,4,[]);
                if (left == 0) items.Remove(material);
                else items[items.IndexOf(material)] = material with { Count = left };
                remaining.Add((slot,left));
            }
            items[items.IndexOf(target)] = SetCharge(target,charge) with { Avatar = target.Avatar with { Sockets = sockets } };
            var state = owner.State with { Items = items.ToArray() };
            ValidateWorldState(role,state);
            SaveWorldAndItems(db,tx,role.Id,state);
            tx.Commit();
            return (owner with { State = state },0,remaining);
        }
    }
}
