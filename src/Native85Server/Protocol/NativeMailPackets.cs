using Native85Server.Data;

namespace Native85Server.Protocol;

internal sealed record NativeMailSendRequest(byte[] Name, uint Money, byte Space, short Slot,
    uint ItemId, int AddInfo, byte[] Text, uint Guild);
internal sealed record NativeMultiMailItem(byte Space, short Slot, uint ItemId, int AddInfo);
internal sealed record NativeMultiMailSendRequest(byte[] Name, uint Money,
    IReadOnlyList<NativeMultiMailItem> Items, byte[] Text);
internal static class NativeMailPackets
{
    internal static NativeMailSendRequest ReadSend(byte[] body)
    {
        var r = new PacketReader(body);
        var result = new NativeMailSendRequest(r.Dstr(29), r.U32(), r.Byte(),
            unchecked((short)r.U16()), r.U32(), r.I32(), r.Dstr(511), r.U32());
        r.EndWithCipherTail(); return result;
    }
    internal static NativeMultiMailSendRequest ReadMultiSend(byte[] body)
    {
        var reader = new PacketReader(body);
        byte[] name = reader.Dstr(29);
        uint money = reader.U32();
        int count = reader.Byte();
        if (count > 10) throw new InvalidDataException("批量邮件物品数量超出原生范围。");
        var items = new NativeMultiMailItem[count];
        for (int index = 0; index < count; index++)
            items[index] = new(reader.Byte(), unchecked((short)reader.U16()), reader.U32(), reader.I32());
        byte[] text = reader.Dstr(255);
        reader.EndWithCipherTail();
        return new(name, money, items, text);
    }
    internal static uint ReadId(byte[] body)
    { var r = new PacketReader(body); uint id = r.U32(); r.EndWithCipherTail(); return id; }
    internal static (uint Id, ushort State) ReadState(byte[] body)
    { var r = new PacketReader(body); var result = (r.U32(), r.U16()); r.EndWithCipherTail(); return result; }
    internal static byte[] ReadName(byte[] body)
    { var r = new PacketReader(body); var name = r.Dstr(29); r.EndWithCipherTail(); return name; }
    internal static byte[] Count(int count)
    { using var w = new PacketWriter(); w.U16(checked((ushort)Math.Min(ushort.MaxValue, count))); return w.ToArray(); }
    internal static byte[] Open(int pending) => [1, ..Count(pending)];
    internal static byte[] Claimed(uint id)
    { using var w = new PacketWriter(); w.Byte(1); w.U32(id); return w.ToArray(); }
    internal static byte[] LetterState(uint id, ushort state)
    { using var w = new PacketWriter(); w.Byte(1); w.U32(id); w.U16(state); return w.ToArray(); }
    internal static byte[] Recipient(NativeMailRecipient role)
    {
        using var w = new PacketWriter(); w.Byte(1); w.Dstr(role.Character.Name);
        w.U16(role.Character.Level); w.Byte(role.Character.Job); w.Byte(role.Character.GrowType);
        w.Byte(role.Sex); return w.ToArray();
    }
    // Current EXE 5AEDA0: package count/mode, item rows, pending count,
    // letter count/rows. Item Chronicle dword occurs exactly once.
    internal static byte[] List(NativeMailPage page, long now)
    {
        static byte[] DisplayText(NativeMailRow row, byte[] bytes, int limit)
        {
            // Existing system letters may retain PVF bytes, while auctions already store UTF-8.
            if (row.SenderId != 0 || System.Text.Unicode.Utf8.IsValid(bytes)) return bytes;
            return NativeScriptStrings.ClientText(bytes,limit);
        }
        using var w = new PacketWriter();
        var packages = page.Rows.Where(row => LocalStore.MailAttachmentAvailable(row, now)).ToArray();
        w.Byte(checked((byte)packages.Length)); w.Byte(page.Incremental ? (byte)1 : (byte)0);
        foreach (var row in packages)
        {
            var item = row.Item;
            w.I32(row.Id); w.Dstr(DisplayText(row,row.SenderName,29)); w.I32(row.Money); w.I32(item?.ItemId ?? 0);
            w.Byte(item?.SealState is > 0 ? (byte)1 : (byte)0); w.I32(item?.Avatar?.Remaining(now) ?? item?.WireAddInfo ?? 0);
            w.U16(checked((ushort)(item?.Durability ?? 0))); w.Byte(item?.Attributes ?? 0);
            w.I32(item?.Enchantment ?? 0); w.Byte(item?.DisplayAmplifyType ?? 0); w.U16(item?.DisplayAmplifyValue ?? 0);
            WorldPackets.ItemTail(w, item);
            if (item?.Avatar != null) WorldPackets.WriteAvatarData(w, item.Avatar);
            // The database keeps the exact expiration. Bound only the display duration.
            w.I32(row.ExpiresUtc == 0 ? 0 : (int)Int128.Clamp((Int128)row.ExpiresUtc - now, 1, int.MaxValue));
            w.I32(row.LetterId);
        }
        w.U16(checked((ushort)Math.Min(ushort.MaxValue, page.Pending)));
        var packageIds = packages.Select(row => row.LetterId).ToHashSet();
        var letters = page.Rows.Where(row => row.LetterState is 1 or 2)
            .OrderBy(row => !packageIds.Contains(row.Id)).Concat(page.SavedLetters).ToArray();
        w.U16(checked((ushort)letters.Length));
        foreach (var row in letters)
        {
            w.I32(row.Id); w.I32(row.SenderId); w.Dstr(DisplayText(row,row.SenderName,29)); w.Dstr(DisplayText(row,row.Text,511));
            w.I32(row.ExpiresUtc == 0 ? 0 : row.CreatedUtc); w.U16(row.LetterState);
        }
        return w.ToArray();
    }
}
