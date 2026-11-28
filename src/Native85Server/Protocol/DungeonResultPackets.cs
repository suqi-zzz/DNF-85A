using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Protocol;

internal static class DungeonResultPackets
{
    internal static byte[] Permissions(IEnumerable<KeyValuePair<int, byte>> entries)
    {
        var sorted = entries.OrderBy(pair => pair.Key).ToArray();
        using var writer = new PacketWriter();
        writer.U16(checked((ushort)sorted.Length));
        foreach (var (dungeon, difficulty) in sorted)
        {
            writer.U16(checked((ushort)dungeon));
            writer.Byte(difficulty);
        }
        return writer.ToArray();
    }
    internal static byte[] SoloPlayResult(NativeDungeonResult result, NativeDungeonBestTimeResult best, ushort uid)
        => PlayResult(result, [(uid,best)]);

    internal static byte[] PlayResult(NativeDungeonResult result, IReadOnlyList<(ushort Uid, NativeDungeonBestTimeResult Best)> members)
    {
        // Current client NOTI34 reader 0x582DA0 / native SendResult +
        // makeBestClearTimePacket. The grade threshold and rank input are
        // separate fields; zero member-count is not a successful solo result.
        using var w = new PacketWriter(); w.Byte(unchecked((byte)result.GradeScore));
        w.I32(result.ClearMilliseconds); w.Byte(result.TimeBonus); w.Byte(result.RankPoint);
        w.Byte(result.QuestMaze ? (byte)1 : (byte)0); w.Byte(checked((byte)members.Count));
        foreach (var (uid,best) in members)
        {
            w.U16(uid); w.I32(best.BestMilliseconds); w.Byte(best.NewRecord ? (byte)1 : (byte)0);
        }
        return w.ToArray();
    }
}
