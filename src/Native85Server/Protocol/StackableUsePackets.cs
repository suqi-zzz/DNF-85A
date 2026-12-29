using Native85Server.Data;

namespace Native85Server.Protocol;

internal readonly record struct JumpingTicketRequest(byte Kind,byte Growth,ushort Slot)
{
    internal static JumpingTicketRequest Read(byte[] body)
    {
        var reader=new PacketReader(body);
        var request=new JumpingTicketRequest(reader.Byte(),reader.Byte(),reader.U16());
        reader.I32(); // 0x7B34EF sends an opaque client value after the material slot.
        reader.EndWithCipherTail();
        return request;
    }
}

internal readonly record struct NativeStackableUseRequest(ushort Slot, byte ItemSpace,
    int Argument1, int Argument2, int InventoryChecksum)
{
    internal byte? Action {get;init;}
}

internal static class StackableUsePackets
{
    internal static NativeStackableUseRequest ReadAction(byte[] body)
    {
        var r=new PacketReader(body);
        ushort slot=r.U16();byte space=r.Byte();int sum=r.I32();byte action=r.Byte();
        var request=new NativeStackableUseRequest(slot,space,r.I32(),r.I32(),sum){Action=action};
        r.EndWithCipherTail();return request;
    }
    internal static NativeStackableUseRequest Read(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new NativeStackableUseRequest(reader.U16(), reader.Byte(),
            reader.I32(), reader.I32(), reader.I32());
        reader.EndWithCipherTail();
        return request;
    }

    internal static byte[] Result(NativeStackableUseRequest request, byte error, ushort? consumedSlot = null)
    {
        // 0x920460 reads the slot before branching on success, then reads the inventory space on both paths.
        if(request.Action.HasValue)
            return error==0 ? [1,(byte)request.Slot,(byte)(request.Slot>>8),request.ItemSpace] :
                [0,error,(byte)request.Slot,(byte)(request.Slot>>8),request.ItemSpace];
        using var writer = new PacketWriter();
        if (error != 0)
        {
            writer.Byte(0); writer.Byte(error); writer.Byte(request.ItemSpace);
            writer.I32(request.Argument1); writer.I32(request.Argument2);
        }
        else
        {
            writer.Byte(1); writer.U16(checked((ushort)(consumedSlot ?? request.Slot)));
            writer.Byte(request.ItemSpace); writer.I32(request.Argument1); writer.I32(request.Argument2);
        }
        return writer.ToArray();
    }

    internal static byte[] ContinuousItemNotification(IReadOnlyList<WorldCoolTimeItem> items, long now)
    {
        if (items.Count > 50 || items.Any(item => item.ItemId is < 0 or > 0x7ffffffe
                || item.ExpireUtcSecond < 0 || item.ExpireUtcSecond > 0x77359400))
            throw new InvalidDataException("原生持續物品清單超出持久化範圍。");
        using var writer = new PacketWriter();
        writer.Byte(checked((byte)items.Count));
        foreach (var item in items)
        {
            writer.I32(item.ItemId);
            writer.I32(checked((int)Math.Max(0, item.ExpireUtcSecond - now)));
        }
        return writer.ToArray();
    }
}
