using Native85Server.Data;

namespace Native85Server.Protocol;

internal sealed record NativeQuestClearItem(ushort Slot, WorldItem Item, byte AmplifyType, ushort AmplifyValue);
internal sealed record NativeClearRewardPresentation(NativeClearExperienceResult Experience,
    IReadOnlyList<NativeQuestClearItem> QuestItems, IReadOnlyList<NativeCardReward?> NormalCards,
    int PaidCardCost, IReadOnlyList<NativeCardReward?> SpecialCards, int HellPartyPercent,
    bool ReturnParty, bool EventCharacterParty, bool DeathPenalty);
internal sealed record NativeCardSelectionRow(byte NormalOwner, byte PaidOwner, NativeCardReward? PaidReward, byte MemberState)
{
    internal int ChampionBuff {get;init;}
}
internal sealed record NativeCardSelectRequest(byte Type, byte Card);

/// <summary>Current EXE NOTI35/CMD70/CMD71 grammar. Callers must first finish
/// the native business/preflight owners; encoding is not a reward commit.</summary>
internal static class DungeonRewardPackets
{
    internal static byte[] ClearReward(NativeClearRewardPresentation value)
    {
        if (value.Experience.Components.Count != 21 || value.QuestItems.Count > byte.MaxValue
            || value.NormalCards.Count != 4 || value.SpecialCards.Count != 4 || value.PaidCardCost < 0)
            throw new InvalidDataException("原生结算展示上下文不完整。");
        using var writer = new PacketWriter();
        for (int index = 0; index < 21; index++)
        {
            writer.U32(value.Experience.Components[index]);
            if (index == 3) writer.Byte(value.Experience.EventType);
        }
        writer.Byte(checked((byte)value.QuestItems.Count));
        foreach (var quest in value.QuestItems)
        {
            writer.U16(quest.Slot); writer.I32(quest.Item.ItemId); writer.I32(quest.Item.WireAddInfo);
            writer.U16(checked((ushort)quest.Item.Durability)); writer.Byte(quest.AmplifyType); writer.U16(quest.AmplifyValue);
        }
        foreach (var card in value.NormalCards) WriteReward(writer, card);
        writer.Zeros(4); // eight UI slots, four authoritative party seats
        writer.I32(value.PaidCardCost);
        writer.Zeros(8); // the independent empty group in the native owner
        foreach (var card in value.SpecialCards) WriteReward(writer, card);
        writer.Zeros(4);
        writer.I32(value.HellPartyPercent); writer.Byte(value.ReturnParty ? (byte)1 : (byte)0);
        writer.Byte(value.EventCharacterParty ? (byte)1 : (byte)0); writer.Byte(value.DeathPenalty ? (byte)1 : (byte)0);
        return writer.ToArray();
    }

    internal static byte[] OrdinaryCardRights(IReadOnlyList<LoadedCharacter?> members,bool champion=false)
    {
        if (members.Count != 4) throw new InvalidDataException("原生翻牌权限须有四个真实队伍席位。");
        using var writer = new PacketWriter(); writer.Byte(1);
        foreach (var member in members)
            writer.U16(member == null ? ushort.MaxValue : !champion && member.State.Fatigue == member.State.MaximumFatigue ? (ushort)0 : (ushort)1);
        foreach(var member in members) writer.U16(!champion ? (ushort)0 : member==null ? ushort.MaxValue : (ushort)1);
        return writer.ToArray();
    }

    internal static byte[] SelectedCards(IReadOnlyList<NativeCardSelectionRow> rows)
    {
        if (rows.Count != 4) throw new InvalidDataException("原生翻牌归属须有四张卡片。");
        using var writer = new PacketWriter(); writer.Byte(1);
        foreach (var row in rows)
        {
            if (row.NormalOwner is > 3 and < 255 || row.PaidOwner is > 3 and < 255
                || (row.PaidOwner == byte.MaxValue) != (row.PaidReward == null))
                throw new InvalidDataException("翻牌归属与真实成员奖励不符。");
            writer.Byte(row.NormalOwner); writer.Byte(row.PaidOwner); WriteReward(writer, row.PaidReward,row.ChampionBuff);
            writer.Byte(row.MemberState);
        }
        for (int index = 4; index < 8; index++)
        { writer.Byte(byte.MaxValue); writer.Byte(byte.MaxValue); writer.Byte(0); writer.Byte(0); }
        return writer.ToArray();
    }

    internal static NativeCardSelectRequest ReadSelect(byte[] body)
    {
        var reader = new PacketReader(body);
        // Dispatcher_Select_Card (0x8561170) maps keyboard row codes above one to the paid row.
        var request = new NativeCardSelectRequest(reader.Byte()==0 ? (byte)0 : (byte)1, reader.Byte());
        if (request.Card > 3) throw new InvalidDataException("普通翻牌卡片编号无效。");
        reader.EndWithCipherTail(); return request;
    }

    private static void WriteReward(PacketWriter writer, NativeCardReward? reward,int championBuff=0)
    {
        if (reward == null) { writer.Byte(0); return; }
        if (reward.Gold < 0 || reward.Item is { ItemId: <= 0 }) throw new InvalidDataException("原生成品奖励无效。");
        writer.Byte((byte)((reward.Item == null ? 1 : 2)+(championBuff>0 ? 1 : 0)));
        writer.I32(0); writer.I32(reward.Gold);
        if (reward.Item != null) { writer.I32(reward.Item.ItemId); writer.I32(reward.Item.WireAddInfo); }
        if(championBuff>0) {writer.I32(-1);writer.I32(championBuff);}
    }
}
