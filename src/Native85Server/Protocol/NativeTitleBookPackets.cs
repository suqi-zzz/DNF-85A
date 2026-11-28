using Native85Server.Data;

namespace Native85Server.Protocol;

internal static class NativeTitleBookPackets
{
    internal static byte[] Response(TitleMove request, byte error, int output)
    {
        using var w = new PacketWriter(); w.Byte((byte)(error == 0 ? 1 : 0));
        if (error != 0) w.Byte(error);
        w.I32(request.Space);
        if (error == 0) w.I32(output);
        w.I32(request.Category);
        if (error == 0) w.I32(request.Slot);
        return w.ToArray();
    }

    internal static IEnumerable<byte[]> List(WorldState state, NativeTitleBook rules, ushort uid = 0)
    {
        var titles = state.BookTitles.AsEnumerable();
        var equipped = state.Items.SingleOrDefault(i => i.Location == "equipment" && i.Slot == 12);
        if (uid != 0 && equipped != null && rules.Find(equipped.ItemId) is { } fit)
            titles = titles.Append(new(fit.Category, fit.Slot, equipped));
        for (int tab = 0; tab < 5; tab++)
        {
            var rows = titles.Where(t => t.Category == tab).OrderBy(t => t.Slot).ToArray();
            using var w = new PacketWriter();
            w.Byte((byte)(uid == 0 ? 0 : 1)); w.U16(uid); w.I32(tab); w.I32(rows.Length);
            foreach (var entry in rows)
            {
                var item = entry.Item;
                w.U16(checked((ushort)entry.Slot)); w.I32(item.ItemId); w.I32(item.WireAddInfo);
                w.Byte(item.Attributes); w.U16(checked((ushort)item.Durability)); w.Byte(item.SealState);
                w.I32(item.Enchantment); w.Byte(item.DisplayAmplifyType); w.U16(item.DisplayAmplifyValue);
            }
            yield return w.ToArray();
        }
    }
}
