namespace Native85Server.Data;

internal sealed record NativeClearRewardEvents(bool FreeGoldCard, bool BlankGoldCardItem, int ExtraExperiencePercent,
    bool BurningFatigue = false,bool PcRoomBlank=false,int PcRoomBurningPercent=0,int PartyBonusPercent=0)
{
    internal double PartyBonus(int members) => members>1 ? PartyBonusPercent/100.0 : 0;
}

// These rates are required inputs from their real ownership/party/event
// owners. The calculator does not grant premium, guild or event eligibility.
internal sealed record NativeClearBonusRates(float DeathPenalty, float Rank, float Avatar, float Creature,
    float PeriodItem, float SamePcRoom, float ReturnParty, float NewParty, float PcRoomBurning,
    float DoubleEvent, float GlobalEffect, float Reserved, float Channel, float ServerEvent,
    float PremiumAdvantage, float CharacterManage, float GrowthPower, float PremiumExperience,
    uint BurningFatiguePercent, uint UpperMemberExperience, uint GuildSkillExperience,
    uint PowerWarExperience, int ChampionPercent);

internal sealed record NativeClearExperienceResult(uint Total, uint BaseAfterDeathPenalty, byte EventType,
    IReadOnlyList<uint> Components);

/// <summary>CParty::getClearRewardBonusExp and the NOTI35 component projection.</summary>
internal static class NativeClearExperience
{
    internal static NativeClearExperienceResult Calculate(uint basis, double partyWeight, NativeClearBonusRates rates)
    {
        float[] allRates = [rates.DeathPenalty, rates.Rank, rates.Avatar, rates.Creature, rates.PeriodItem,
            rates.SamePcRoom, rates.ReturnParty, rates.NewParty, rates.PcRoomBurning, rates.DoubleEvent,
            rates.GlobalEffect, rates.Reserved, rates.Channel, rates.ServerEvent, rates.PremiumAdvantage,
            rates.CharacterManage, rates.GrowthPower, rates.PremiumExperience];
        if (allRates.Any(rate => !float.IsFinite(rate) || rate < 0) || rates.DeathPenalty > 1
            || !double.IsFinite(partyWeight) || partyWeight < 0 || rates.ChampionPercent < 0)
            throw new InvalidDataException("原生结算经验奖励上下文无效。");
        if (rates.DeathPenalty != 0) basis = Scale(basis, 1.0f - rates.DeathPenalty);
        uint rank = Scale(basis, rates.Rank), avatar = Scale(basis, rates.Avatar), creature = Scale(basis, rates.Creature);
        if (rates.Avatar != 0) avatar = Math.Max(avatar, 1);
        if (rates.Creature != 0) creature = Math.Max(creature, 1);
        uint period = Scale(basis, rates.PeriodItem), pc = Scale(basis, rates.SamePcRoom);
        uint returning = Scale(basis, rates.ReturnParty), fresh = Scale(basis, rates.NewParty);
        uint eventExperience = 0; byte eventType = 0;
        if (rates.PcRoomBurning == 0)
        {
            if (rates.DoubleEvent != 0) { eventExperience = Scale(basis, rates.DoubleEvent); eventType = 1; }
        }
        else { eventExperience = Scale(basis, rates.PcRoomBurning); eventType = 2; }
        if (rates.GlobalEffect != 0)
        {
            uint global = Scale(basis, rates.GlobalEffect);
            if (eventType < 1 || eventType > 2 && eventType != 3 || eventType is 1 or 2 && eventExperience < global)
            { eventExperience = global; eventType = 4; }
        }
        uint reserved = Scale(basis, rates.Reserved), burning = 0;
        if (rates.BurningFatiguePercent != 0)
        {
            burning = unchecked(basis * rates.BurningFatiguePercent) / 100;
            eventType = 1;
        }
        uint channel = Scale(basis, rates.Channel), server = Scale(basis, rates.ServerEvent);
        uint premium = Scale(basis, rates.PremiumAdvantage), manage = Scale(basis, rates.CharacterManage);
        uint growth = Scale(basis, rates.GrowthPower), premiumExperience = Scale(basis, rates.PremiumExperience);
        uint champion = checked((uint)((ulong)basis * (uint)rates.ChampionPercent / 100));
        uint total = checked(basis + rank + avatar + creature + period + pc + returning + fresh + eventExperience
            + reserved + burning + channel + server + premium + manage + growth + premiumExperience
            + rates.UpperMemberExperience + rates.GuildSkillExperience + rates.PowerWarExperience + champion);
        int partyBonus = partyWeight == 0 ? 0 : checked((int)basis - (int)(basis / partyWeight));
        if (basis != 0)
        {
            uint scale = checked(premium + server + reserved + burning + eventExperience + avatar + rank + channel);
            partyBonus = checked(partyBonus * ((int)(scale / basis) + 1));
        }
        uint[] components = [checked(basis + reserved), rank, unchecked((uint)partyBonus), avatar,
            eventExperience, period, premium, pc, channel, rates.UpperMemberExperience, creature, returning,
            fresh, manage, growth, premiumExperience, server, 0, burning, champion, 0];
        return new(total, basis, eventType, components);
    }

    private static uint Scale(uint value, float factor)
    {
        // uint32 * positive binary32 has at most56 significant bits. Native
        // x87 retains that exact product before truncation; decode the float
        // instead of rounding a large product through binary64 first.
        uint bits = BitConverter.SingleToUInt32Bits(factor), fraction = bits & 0x7FFFFF;
        int exponent = (int)((bits >> 23) & 255);
        if (exponent == 0) exponent = -149;
        else { fraction |= 0x800000; exponent -= 150; }
        ulong product = (ulong)value * fraction;
        if (product == 0) return 0;
        if (exponent < 0) return -exponent >= 64 ? 0 : checked((uint)(product >> -exponent));
        if (exponent >= 32 || product > (uint.MaxValue >> exponent))
            throw new InvalidDataException("原生经验奖励倍率超出整数范围。");
        return (uint)(product << exponent);
    }
}
