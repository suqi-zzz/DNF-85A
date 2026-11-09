namespace Native85Server.Protocol;

internal sealed record TutorialDieMonsterRequest(
    ushort MonsterUniqueId,
    ushort ReportedMonsterType,
    uint DamageHistory,
    uint HitHistory,
    byte SuppressRewards,
    byte MarkCompleted,
    byte PassiveObject,
    byte MonsterMoveHack);

internal sealed record TutorialMoveMapRequest(byte X, byte Y, byte LayeredMap,
    ushort TrapBits = 0, ushort FirstClearCount = 0, uint FirstMapPlayTime = 0,
    ushort MapClearCount = 0, int Dword4D = 0);

/// <summary>85A client-owned combat reports used by the native dungeon dispatchers.</summary>
internal static class TutorialCombatPackets
{
    internal static TutorialDieMonsterRequest ReadDieMonster(byte[] body)
    {
        var r = new PacketReader(body);
        ushort uniqueId = r.U16();
        ushort monsterType = r.U16();
        _ = r.U32(); // MSG_MONSTER_DIE +0x11
        _ = r.U32(); // MSG_MONSTER_DIE +0x15
        uint damageHistory = r.U32();
        uint hitHistory = r.U32();
        byte entryCount = r.Byte();
        for (int i = 0; i < entryCount; i++)
        {
            _ = r.U16();
            _ = r.U16();
            _ = r.U32();
            _ = r.U16();
        }
        _ = r.U16(); // reported x
        _ = r.U16(); // reported y
        byte suppressRewards = r.Byte();
        byte markCompleted = r.Byte();
        byte passiveObject = r.Byte();
        byte monsterMoveHack = r.Byte();
        _ = r.U16();
        _ = r.Byte();
        _ = r.I32();
        _ = r.I32();
        for (int i = 0; i < 7; i++) _ = r.U16();
        r.EndWithCipherTail();
        return new TutorialDieMonsterRequest(uniqueId, monsterType, damageHistory,
            hitHistory, suppressRewards, markCompleted, passiveObject, monsterMoveHack);
    }

    internal static TutorialMoveMapRequest ReadMoveMap(byte[] body)
    {
        var r = new PacketReader(body);
        byte x = r.Byte(); byte y = r.Byte();
        _ = r.I32(); _ = r.I32();
        byte layeredMap = r.Byte();
        // Native read() consumes the u16 trap_bits and stores get_short's
        // success flag in MSG_MOVE_MAP+0x1a; trap_bits_read is not an extra
        // wire byte.
        ushort trapBits = r.U16(); // native success flag is not part of the body
        ushort firstClearCount = r.U16();
        for (int i = 1; i < 8; i++) _ = r.U16();
        uint firstMapPlayTime = r.U32();
        for (int i = 1; i < 8; i++) _ = r.U32();
        ushort mapClearCount = r.U16();
        int dword4D = r.I32();
        r.EndWithCipherTail();
        return new TutorialMoveMapRequest(x, y, layeredMap, trapBits,
            firstClearCount, firstMapPlayTime, mapClearCount, dword4D);
    }

    internal static byte[] DieMonsterNotification(ushort uniqueId, byte monsterKind)
    {
        using var w = new PacketWriter();
        w.U16(uniqueId);
        w.Byte(0); // drop generation is not implemented; no map items have been created
        w.Byte(0); // normal dungeon death branch
        // Native convertAPCRoleType2MonsterRoleType maps APC kinds 5..8
        // to roles 0..3. Every nonzero role publishes key_count, including
        // the tutorial boss (kind 3); ordinary role 0 uses the -1 sentinel.
        int role = monsterKind is >= 5 and <= 8 ? monsterKind - 5 : monsterKind;
        w.Byte(role != 0 ? (byte)0 : byte.MaxValue);
        w.Byte(0); // PVF map monsters do not use no-hit animation
        return w.ToArray();
    }

    internal static byte[] RejectedDieMonster(ushort uniqueId)
    {
        using var w = new PacketWriter();
        w.Byte(0); w.Byte(5); w.U16(uniqueId);
        return w.ToArray();
    }
}
