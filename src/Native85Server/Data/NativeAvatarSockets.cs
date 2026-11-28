using Native85Server.Protocol;

namespace Native85Server.Data;

internal readonly record struct AvatarSocketRequest(ushort AvatarSlot, int ItemId, ushort MaterialSlot)
{
    internal static AvatarSocketRequest Read(byte[] body)
    {
        var r = new PacketReader(body);
        var request = new AvatarSocketRequest(r.U16(), r.I32(), r.U16());
        r.EndWithCipherTail();
        return request;
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter? Owner, byte Error) OpenAvatarSockets(LocalCharacter role, NativePvfResources resources,
        AvatarSocketRequest request)
    {
        if (request.AvatarSlot >= 105 || request.MaterialSlot == 0) return (null,17);
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var items = owner.State.Items.ToList();
            var avatar = items.Find(i => i.Location == "avatar" && i.Slot == request.AvatarSlot);
            if (avatar == null || avatar.ItemId != request.ItemId || avatar.UnlockAtUtc.HasValue) return (null,4);
            var material = items.Find(i => i.Location == "main" && i.Slot == request.MaterialSlot);
            if (material == null || material.UnlockAtUtc.HasValue) return (null,22);
            if (!material.Stackable || avatar.Avatar == null || avatar.AdditionalInfo <= 0) return (null,17);
            var catalog = NativeItemCatalog.For(resources.Archive);
            var tool = catalog.Get(material.ItemId);
            if (tool.AvatarSocketMachine is not int kind) return (null,4);
            var definition = catalog.Get(avatar.ItemId);
            if (definition.Avatar is not {} style || definition.Grade != tool.Grade ||
                tool.SocketAvatarAllowlist is { Count: > 0 } allowed && !allowed.Contains(avatar.ItemId)) return (null,17);
            bool skin = definition.EquipmentSlot == 8;
            bool matches = kind switch
            {
                0 => !skin && !style.Clone,
                1 => !skin && style.Clone,
                2 => !skin,
                3 => skin && style.SkinSockets,
                _ => false
            };
            if (!matches) return (null,17);
            if (avatar.Avatar.Sockets.Length != 30) throw new InvalidDataException("时装孔位记录长度无效。");
            if (System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(avatar.Avatar.Sockets) != 0) return (null,19);
            if (style.MachineSockets() is not {} sockets) return (null,17);
            items[items.IndexOf(avatar)] = avatar with { Avatar = avatar.Avatar with { Sockets = sockets } };
            if (material.Count == 1) items.Remove(material);
            else items[items.IndexOf(material)] = material with { Count = material.Count - 1 };
            var state = owner.State with { Items = items.ToArray() };
            ValidateWorldState(role,state);
            SaveWorldAndItems(db,tx,role.Id,state);
            tx.Commit();
            return (owner with { State = state },0);
        }
    }
}
