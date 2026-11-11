namespace Native85Server.Protocol;

internal readonly record struct CharacterStatistics(int HpConsumed, int Hits, int AverageDamage,
    int MpConsumed, int HpRecovered, int MpRecovered);
internal sealed record PlayResultReport(byte ReportKind, ushort ShotCount, (ushort Shots, uint Value, byte Auxiliary)[] Members,
    byte RankPoint, int ClaimedBossClear, int ReportValue, int[] Integrity, byte Mode);
internal readonly record struct TownPositionRequest(ushort X, ushort Y, byte Direction, ushort Context);
internal readonly record struct TownAreaRequest(byte Village, byte Area, ushort X, ushort Y, byte Direction,
    ushort GateVillage, ushort GateArea);

internal static class SessionReports
{
    internal static uint[] ReadQuestNotify(byte[] body)
    {
        var reader = new PacketReader(body);
        byte count = reader.Byte();
        if (count >= 6) throw new InvalidDataException("CMD504 quest-notify count exceeds the native five-item limit.");
        var result = new uint[10];
        for (int index = 0; index < count; index++) result[index] = reader.U32();
        reader.EndWithCipherTail();
        return result;
    }

    internal static TownAreaRequest TownArea(byte[] body)
    {
        // DisPatcher_SetArea::read's historical field names are misleading:
        // GameWorld::move_area receives village, area, X, Y, direction.
        var r = new PacketReader(body);
        var request = new TownAreaRequest(r.Byte(), r.Byte(), r.U16(), r.U16(), r.Byte(), r.U16(), r.U16());
        r.EndWithCipherTail(); return request;
    }
    internal static TownPositionRequest TownPosition(byte[] body)
    {
        var r = new PacketReader(body); var request = new TownPositionRequest(r.U16(), r.U16(), r.Byte(), r.U16());
        r.EndWithCipherTail(); return request;
    }
    internal static ushort SecurityStatus(byte[] body)
    {
        var r = new PacketReader(body); ushort status = r.U16(); r.EndWithCipherTail(); return status;
    }
    internal static byte EquipmentUse(byte[] body)
    {
        var r = new PacketReader(body); byte slot = r.Byte(); r.EndWithCipherTail(); return slot;
    }
    internal static CharacterStatistics Statistics(byte[] body)
    {
        var r = new PacketReader(body);
        var report = new CharacterStatistics(r.I32(), r.I32(), r.I32(), r.I32(), r.I32(), r.I32());
        r.EndWithCipherTail(); return report;
    }
    internal static PlayResultReport PlayResult(byte[] body)
    {
        // Current 85A sub_AD8A40, confirmed against the repaired native
        // DisPatcher_SetPlayResult. Each member contributes seven bytes.
        var r = new PacketReader(body);
        byte kind = r.Byte(); ushort shots = r.U16(); byte count = r.Byte();
        // The native dispatcher requires these two fixed guard fields and
        // accepts up to the four CParty result slots in the variable list.
        if (kind != 1 || shots != 1 || count > 4)
            throw new InvalidDataException("副本结果报告头或成员数量不符合原生校验。");
        var members = new (ushort, uint, byte)[count];
        for (int i = 0; i < count; i++) members[i] = (r.U16(), r.U32(), r.Byte());
        byte rank = r.Byte(); int boss = r.I32(), value = r.I32();
        var integrity = new int[5]; for (int i = 0; i < integrity.Length; i++) integrity[i] = r.I32();
        byte mode = r.Byte(); r.EndWithCipherTail();
        return new(kind, shots, members, rank, boss, value, integrity, mode);
    }
}
