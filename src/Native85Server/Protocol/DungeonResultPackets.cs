using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Protocol;

internal static class DungeonResultPackets
{
    internal static byte[] SoloPlayResult(NativeDungeonResult result, NativeDungeonBestTimeResult best, ushort uid)
    {
        // Current client NOTI34 reader 0x582DA0 / native SendResult +
        // makeBestClearTimePacket. The grade threshold and rank input are
        // separate fields; zero member-count is not a successful solo result.
        using var w = new PacketWriter(); w.Byte(unchecked((byte)result.GradeScore));
        w.I32(result.ClearMilliseconds); w.Byte(result.TimeBonus); w.Byte(result.RankPoint);
        w.Byte(result.QuestMaze ? (byte)1 : (byte)0); w.Byte(1); w.U16(uid);
        w.I32(best.BestMilliseconds); w.Byte(best.NewRecord ? (byte)1 : (byte)0); return w.ToArray();
    }
}
