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
            items[items.IndexOf(target)] = target with { Avatar = target.Avatar with { Sockets = sockets } };
            var state = owner.State with { Items = items.ToArray() };
            ValidateWorldState(role,state);
            SaveWorldAndItems(db,tx,role.Id,state);
            tx.Commit();
            return (owner with { State = state },0,remaining);
        }
    }
}
