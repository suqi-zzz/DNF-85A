using System.Text;

namespace Native85Server.Protocol;

internal readonly record struct TutorialSelectDungeonRequest(ushort DungeonId, byte Difficulty, byte Mode, byte Flag);
internal readonly record struct TutorialFlagRequest(uint Flag, byte Reward);
internal readonly record struct TutorialFinishLoadingRequest(uint InventoryChecksum, uint SkillChecksum);
internal readonly record struct TutorialStoryPauseRequest(byte PauseState, byte StoryType);
internal readonly record struct TutorialSkillRequest(byte Kind, byte SkillId, ushort SkillValue, ushort Roll);
internal readonly record struct TutorialLevelUpRequest;
internal readonly record struct TutorialBossCheckRequest(ushort ClientReportedMonsterId, ushort MonsterUid, uint SkillChecksum);
internal readonly record struct TutorialEplpRequest(byte Request, byte Command);
internal static class GameMasterPackets
{
    internal static string ReadDebugCommand(byte[] body)
    {
        var reader = new PacketReader(body);
        byte[] text = reader.Dstr(255);
        reader.EndWithCipherTail();
        if (text.Length <= 2 || text[0] != '/' || text[1] != '/')
            throw new InvalidDataException("GM debug command must use the native // prefix.");
        string command;
        try { command = new UTF8Encoding(false, true).GetString(text, 2, text.Length - 2); }
        catch (DecoderFallbackException e) { throw new InvalidDataException("GM 命令文本编码无效。", e); }
        if (command.Any(char.IsControl)) throw new InvalidDataException("GM 命令含有控制字符。");
        return command;
    }
}

/// <summary>Field readers shared by live dispatch and native protocol regression fixtures.</summary>
internal static class TutorialRequests
{
    internal static (ushort Reason, ushort Value) ReadCharacterDeath(byte[] body)
    {
        var reader = new PacketReader(body);
        var reason = reader.U16();
        var value = reader.U16();
        reader.EndWithCipherTail();
        return (reason, value);
    }

    internal static ushort ReadRevivalTarget(byte[] body)
    {
        var reader = new PacketReader(body);
        var uid = reader.U16();
        reader.EndWithCipherTail();
        return uid;
    }
    internal static TutorialBossCheckRequest ReadBossCheck(byte[] body)
    {
        // Native Dispatcher_BossDieCheck::read (0x81CD642) consumes these
        // eight bytes without requiring PacketBuf exhaustion. The current
        // client sent a 32-byte decrypted body at tutorial completion; its
        // remaining bytes are not yet identified as application fields or
        // cipher padding. Do not reject that bounded frame as a cipher tail.
        var r = new PacketReader(body);
        return new TutorialBossCheckRequest(r.U16(), r.U16(), r.U32());
    }
    internal static TutorialEplpRequest ReadEplp(byte[] body)
    {
        // 85A Dispatcher_EPLPCommand consumes exactly request:u8/command:u8.
        var r = new PacketReader(body);
        var request = new TutorialEplpRequest(r.Byte(), r.Byte());
        r.EndWithCipherTail(); return request;
    }
    internal static TutorialSelectDungeonRequest ReadSelectDungeon(byte[] body)
    {
        // DisPatcher_SelectDungeon::read: u16 + three u8 fields.
        var r = new PacketReader(body);
        var request = new TutorialSelectDungeonRequest(r.U16(), r.Byte(), r.Byte(), r.Byte());
        r.EndWithCipherTail();
        return request;
    }

    internal static TutorialFlagRequest ReadFlag(byte[] body)
    {
        // Dispatcher_ChangeTutorialFlag::dispatch_sig owns these fields.
        var r = new PacketReader(body);
        var request = new TutorialFlagRequest(r.U32(), r.Byte());
        r.EndWithCipherTail();
        return request;
    }

    internal static TutorialFinishLoadingRequest ReadFinishLoading(byte[] body)
    {
        // DisPatcher_FinishLoad::read consumes both checksum dwords.
        var r = new PacketReader(body);
        var request = new TutorialFinishLoadingRequest(r.U32(), r.U32());
        r.EndWithCipherTail();
        return request;
    }

    internal static TutorialStoryPauseRequest ReadStoryPause(byte[] body)
    {
        // Client 0x871230/0x8705F0 and native dispatch_sig agree on two u8s.
        var r = new PacketReader(body);
        var request = new TutorialStoryPauseRequest(r.Byte(), r.Byte());
        r.EndWithCipherTail();
        return request;
    }

    internal static TutorialSkillRequest ReadSkill(byte[] body)
    {
        var r = new PacketReader(body);
        var request = new TutorialSkillRequest(r.Byte(), r.Byte(), r.U16(), r.U16());
        r.EndWithCipherTail();
        return request;
    }

    internal static TutorialLevelUpRequest ReadLevelUp(byte[] body)
    {
        // Client 0x1377A60 constructs CMD481 and flushes without a body.
        // The native dispatcher also reads no application fields.
        var r = new PacketReader(body);
        r.EndWithCipherTail();
        return new TutorialLevelUpRequest();
    }
}
