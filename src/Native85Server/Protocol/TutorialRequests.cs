namespace Native85Server.Protocol;

internal readonly record struct TutorialSelectDungeonRequest(ushort DungeonId, byte Difficulty, byte Mode, byte Flag);
internal readonly record struct TutorialFlagRequest(uint Flag, byte Reward);
internal readonly record struct TutorialFinishLoadingRequest(uint InventoryChecksum, uint SkillChecksum);
internal readonly record struct TutorialStoryPauseRequest(byte PauseState, byte StoryType);
internal readonly record struct TutorialSkillRequest(byte Kind, byte Slot, ushort SkillId, ushort Value);
internal readonly record struct TutorialLevelUpRequest;
internal readonly record struct TutorialBossCheckRequest(ushort MonsterId, ushort MonsterUid, uint SkillChecksum);
internal readonly record struct TutorialEplpRequest(byte Request, byte Command);

/// <summary>Field readers shared by live dispatch and native protocol regression fixtures.</summary>
internal static class TutorialRequests
{
    internal static TutorialBossCheckRequest ReadBossCheck(byte[] body)
    {
        var r = new PacketReader(body);
        var request = new TutorialBossCheckRequest(r.U16(), r.U16(), r.U32());
        r.EndWithCipherTail(); return request;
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
