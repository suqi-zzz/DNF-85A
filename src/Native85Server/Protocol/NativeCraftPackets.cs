using Native85Server.Data;

namespace Native85Server.Protocol;

internal readonly record struct NativeCraftRequest(int Slot, bool DirectRecipe, ushort Count);
internal static class NativeCraftPackets
{
    internal static NativeCraftRequest Read(byte[] body)
    {
        var r = new PacketReader(body);
        int slot=r.I32();byte direct=r.Byte();
        if(direct>1) throw new InvalidDataException($"制作来源应为 0 或 1，实际 {direct}");
        var request = new NativeCraftRequest(slot,direct==1,r.U16());
        if (request.Count == 0 || r.Byte() != 0 || r.Byte() != 1) throw new InvalidDataException("图纸制作请求尾部或数量无效。");
        r.EndWithCipherTail(); return request;
    }
    internal static byte[] Result(NativeCraftResult result)
    {
        if (result.Error != 0) return [0, result.Error];
        using var w = new PacketWriter(); w.Byte(1);
        if (result.ProfessionProducts is { } products)
        {
            w.Byte(checked((byte)products.Length));
            foreach (var product in products) { w.I32(product.Id); w.I32(product.Count); }
            w.I32(result.SuccessfulAttempts); w.I32(result.FailedAttempts); w.Byte(unchecked((byte)result.ExtraSuccesses));
        }
        w.Byte((byte)result.Costs.Count);
        foreach (var row in result.Costs) { w.Byte(row.Space); w.U16((ushort)row.Slot); w.I32(row.Count); }
        w.Byte((byte)result.Outputs.Count);
        foreach (var row in result.Outputs)
        {
            var item = result.Owner.State.Items.Single(i => i.Location == "main" && i.Slot == row.Slot);
            w.Byte(0); w.U16((ushort)row.Slot); w.I32(row.ItemId); w.I32(item.Stackable ? row.Count : item.WireAddInfo);
            w.Byte((byte)(item.Attributes & 31)); w.U16((ushort)item.Durability); w.Byte(item.DisplayAmplifyType);
            w.U16(item.DisplayAmplifyValue); w.Byte(item.SealState); w.I32(0); w.Byte(0); w.Byte(0); w.Byte(0); w.U16(0); w.Byte(0);
        }
        return w.ToArray();
    }

    internal static NativeCraftRequest ReadProfession(byte[] body)
    {
        var r = new PacketReader(body);
        var request = new NativeCraftRequest(r.I32(),false,r.U16());
        r.EndWithCipherTail();
        if (request.Count == 0) throw new InvalidDataException("副职业制作数量无效。");
        return request;
    }
}
