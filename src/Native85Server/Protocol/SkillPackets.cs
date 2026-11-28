namespace Native85Server.Protocol;

internal readonly record struct SkillMoveRequest(byte Tree, byte Source, byte Destination);
internal readonly record struct SkillCommandChange(ushort Skill, byte[] Keys);
internal readonly record struct SkillBuyEntry(byte Id, byte Kind, byte Amount);
internal sealed record SkillBuyRequest(byte Tree, SkillBuyEntry[] Entries);
internal readonly record struct SkillTokenRefundRequest(int ItemId, byte Tree, byte Skill, byte Amount);
internal static class SkillPackets
{
    internal static byte[] PointReturn(Native85Server.Data.NativeTreeRefund refund)
    {
        using var writer = new PacketWriter();
        writer.Byte(refund.Tree); writer.I32(refund.Rows.Sum(row => row.Sfp)); writer.I32(refund.Rows.Sum(row => row.Sp));
        writer.U16(checked((ushort)refund.Rows.Count));
        foreach (var row in refund.Rows)
        {
            writer.U16(row.Skill); writer.U16(checked((ushort)row.Levels)); writer.I32(row.Sp); writer.I32(row.Sfp);
        }
        return writer.ToArray();
    }
    internal static sbyte ReadSelectedTree(byte[] body)
    {
        var reader = new PacketReader(body);
        sbyte expected = unchecked((sbyte)reader.Byte());
        reader.EndWithCipherTail();
        return expected;
    }
    internal static SkillCommandChange[] ReadCommands(byte[] body)
    {
        var reader = new PacketReader(body);
        int count = reader.Byte();
        var changes = new SkillCommandChange[count];
        for (int index = 0; index < count; index++)
            changes[index] = new(reader.U16(), reader.Bytes(reader.Byte()));
        reader.EndWithCipherTail();
        return changes;
    }

    internal static byte[] CommandResult(ushort error) =>
        error == 0 ? [1] : [0, (byte)error, (byte)(error >> 8)];

    internal static void WriteCommand(PacketWriter writer, byte[] keys)
    {
        writer.Byte(checked((byte)keys.Length));
        foreach (byte key in keys) writer.Byte(key == 7 ? (byte)8 : key);
    }
    internal static SkillTokenRefundRequest ReadTokenRefund(byte[] body)
    {
        var r = new PacketReader(body);
        var request = new SkillTokenRefundRequest(r.I32(), r.Byte(), r.Byte(), r.Byte());
        r.EndWithCipherTail(); return request;
    }
    internal static byte[] TokenRefundResult(SkillTokenRefundRequest request, Native85Server.Data.NativeSkillTokenRefundResult result)
    {
        if (result.Error != 0) return [0, result.Error];
        if (result.Change == null) throw new InvalidDataException("技能退款成功结果缺少真实技能变化。");
        using var w = new PacketWriter(); w.Byte(1); w.Byte(result.Special ? (byte)1 : (byte)0);
        w.Byte(unchecked((byte)result.Loaded.State.SkillTreeIndex));
        w.U16(unchecked((ushort)(result.Special ? result.Loaded.State.Sfp : result.Loaded.State.Sp)));
        w.Byte(result.Change.Slot); w.Byte(result.Change.Id); w.Byte(result.Change.Level);
        w.I32(request.ItemId); w.Byte(request.Amount); return w.ToArray();
    }
    internal static SkillBuyRequest ReadBuy(byte[] body)
    {
        var r = new PacketReader(body); byte tree = r.Byte(), count = r.Byte();
        if (count is 0 or > 70) throw new InvalidDataException("原生技能学习请求数量无效。");
        var entries = new SkillBuyEntry[count];
        for (int i = 0; i < count; i++)
        {
            byte id = r.Byte(), kind = r.Byte(), amount = r.Byte();
            if (kind > 1) throw new InvalidDataException("原生技能学习/退款动作无效。");
            entries[i] = new(id, kind, amount == 0 ? (byte)1 : amount);
        }
        r.EndWithCipherTail(); return new(tree, entries);
    }
    internal static byte[] BuyResult(Native85Server.Data.NativeSkillBuyResult result)
    {
        if (result.Error != 0) return [0, result.Error, result.FailedSkill];
        using var w = new PacketWriter();
        w.Byte(1); w.Byte(unchecked((byte)result.Loaded.State.SkillTreeIndex));
        w.U16(unchecked((ushort)result.Loaded.State.Sp)); w.U16(unchecked((ushort)result.Loaded.State.Sfp));
        w.Byte(checked((byte)result.Changes.Count));
        foreach (var skill in result.Changes)
        {
            w.Byte(skill.Slot); w.Byte(skill.Id); w.Byte(skill.Level);
            bool customized = result.Loaded.State.SkillCommands.TryGetValue(skill.Id, out var keys);
            w.Byte(customized ? (byte)1 : (byte)0);
            if (customized) WriteCommand(w, keys!);
        }
        return w.ToArray();
    }
    internal static SkillMoveRequest ReadMove(byte[] body)
    {
        var r = new PacketReader(body);
        var request = new SkillMoveRequest(r.Byte(), r.Byte(), r.Byte());
        r.EndWithCipherTail(); return request;
    }
    internal static byte[] MoveResult(SkillMoveRequest request, sbyte tree, byte error) =>
        error == 0 ? [1, unchecked((byte)tree), request.Source, request.Destination] : [0, error];
}
