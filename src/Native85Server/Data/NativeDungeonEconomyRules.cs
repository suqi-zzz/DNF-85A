namespace Native85Server.Data;

internal sealed record NativeClearExpContext(int KilledMonsters, int StandardLevel, int CharacterLevel,
    int Members, byte Difficulty, double PartyEventWeight, bool RiskDungeon);
internal sealed record NativeClearGoldContext(int StandardLevel, int Members, byte Difficulty,
    int RankBonusIndex, ushort OrdinaryWeight, ushort EliteWeight, ushort BossWeight);
internal readonly record struct NativeHuntingExperience(int Total, int PartyBonus, int WeekendBonus, int AccelerationBonus = 0, int PremiumBonus = 0);

/// <summary>PVF server-parameter economy weights and the supplied native clear
/// formulas. Required database values are supplied explicitly by their owner.</summary>
internal sealed class NativeDungeonEconomyRules
{
    internal IReadOnlyList<float> PartyExperience { get; }
    internal IReadOnlyList<float> DifficultyExperience { get; }
    internal IReadOnlyList<float> RankExperience { get; }
    internal float MonsterExperience { get; }
    internal float ClearExperience { get; }
    private readonly float[] _monsterKind;
    private readonly int _weekendExperiencePercent;
    internal float PcRoomPartyRate {get;private init;}
    private NativeDungeonEconomyRules(float[] party, float[] difficulty, float[] rank, float monster, float clear,
        float[] monsterKind, int weekendExperiencePercent)
    {
        PartyExperience = party; DifficultyExperience = difficulty; RankExperience = rank;
        MonsterExperience = monster; ClearExperience = clear;
        _monsterKind = monsterKind; _weekendExperiencePercent = weekendExperiencePercent;
    }
    internal static NativeDungeonEconomyRules Load(NativePvfArchive archive)
    {
        const string resource = "etc/serverparameter.etc";
        var tokens = archive.Tokens(resource);
        float[] Row(string tag, int count, bool required = true)
        {
            var values = new float[count];
            bool found = false;
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Type != 5 || tokens[i].Text != tag) continue;
                if (tokens.Count - i - 1 < count) throw new InvalidDataException($"原生副本经验参数截断：{tag}");
                for (int field = 0; field < count; field++)
                {
                    values[field] = tokens[++i].ScanFloat(tag);
                    if (values[field] < 0) throw new InvalidDataException($"原生副本经验倍率为负：{tag}");
                }
                found = true;
            }
            if (!found && required) throw new InvalidDataException($"缺少副本经验参数：{tag}");
            return values;
        }
        int weekend = 0;
        for (int i = 0; i < tokens.Count; i++)
            if (tokens[i] is { Type: 5, Text: "[weekend bonus exp]" })
            {
                if (++i >= tokens.Count) throw new InvalidDataException("周末经验倍率截断。");
                weekend = tokens[i].ScanInt(resource);
            }
        return new(Row("[party user number exp bonusrate]", 4), Row("[dungeon difficulty exp bonusrate]", 5),
            Row("[clear rank exp bonusrate]", 5), Row("[monster exp bonusrate]", 1)[0], Row("[clear exp bonusrate]", 1)[0],
            Row("[drop bonusrate of monster kind]", 4, required: false), weekend)
            { PcRoomPartyRate=Row("[pc room party exp bonus rate]",1)[0] };
    }
    internal float RankBonus(int index) => index is >= 0 and <= 4 ? RankExperience[index] : 0;
    internal int TowerBaseExperience(uint basis,byte kind) => Truncate(basis / 2.0 * DifficultyExperience[0] * (kind>3 ? 1 : _monsterKind[kind]));
    internal float PartyWeight(int members) => members == 0 ? MonsterExperience
        : members is >= 1 and <= 4 ? PartyExperience[members - 1] : 0;

    internal NativeHuntingExperience SoloMonsterExperience(NativeDungeonDefinition dungeon, byte difficulty,
        TutorialMonster monster, int characterLevel, NativeMonsterRewardTable table, bool weekendEvent, int members = 1,
        bool accelerated = false, int guildRate = 0, int premiumRate = 0, int advantageRate=0,int championRate=0,
        float partyEventWeight=0)
    {
        // CParty::kill_monster uses the character-level reference in dungeon 100.
        bool characterBased = dungeon.Id == 100;
        uint basis = table.AtLevel(characterBased ? characterLevel : monster.Level);
        float kindRate = monster.Kind < _monsterKind.Length ? _monsterKind[monster.Kind] : 1;
        if (!characterBased && monster.IsNamed) kindRate *= 3;
        float partyWeight = PartyWeight(members)+partyEventWeight;
        int monsterTotal = Truncate(basis / 2.0 * partyWeight * DifficultyExperience[difficulty] * dungeon.ExperienceWeight * kindRate);
        int earned = characterBased || dungeon.RiskDungeon ? monsterTotal / members :
            Truncate(monsterTotal * (double)BaseLevelPenalty(characterLevel, dungeon.BasisLevel) / members);
        int weekend = weekendEvent ? checked((int)((long)earned * _weekendExperiencePercent / 100)) : 0;
        earned=checked(earned+(int)((long)earned*advantageRate/100));
        int partyBonus = partyWeight == 0 ? 0 : checked(earned - Truncate(earned / (double)partyWeight));
        int acceleration = accelerated ? checked((int)((long)earned*30/100)) : 0;
        int guild = checked((int)((long)earned * guildRate / 100));
        int premium = checked((int)((long)earned * premiumRate / 100));
        int champion=checked((int)((long)earned*championRate/100));
        return new(checked(earned + weekend + acceleration + guild + premium + champion), partyBonus, weekend, acceleration, premium);
    }

    internal uint BaseClearExperience(NativeDungeonDefinition dungeon, NativeMonsterRewardTable table, NativeClearExpContext context)
    {
        if (context.KilledMonsters < 0 || context.Members is < 1 or > 4 || context.Difficulty > 4
            || !double.IsFinite(context.PartyEventWeight) || PartyWeight(context.Members) + context.PartyEventWeight < 0)
            throw new InvalidDataException("原生副本经验上下文无效。");
        double total = context.KilledMonsters * (double)table.AtLevel(context.StandardLevel) / 2.0
            * (PartyWeight(context.Members) + context.PartyEventWeight)
            * DifficultyExperience[context.Difficulty] * dungeon.ExperienceWeight;
        double penalty = context.RiskDungeon ? 1.0 : BaseLevelPenalty(context.CharacterLevel, context.StandardLevel);
        double perMember = total * penalty / context.Members;
        if (!double.IsFinite(perMember) || perMember < 0 || perMember > uint.MaxValue)
            throw new InvalidDataException("原生结算经验超出数值范围。");
        return (uint)perMember;
    }
    internal static float BaseLevelPenalty(int characterLevel, int standardLevel)
    {
        int difference = standardLevel - characterLevel;
        if (difference < -6) return 0.05f;
        if (difference < -5) return 0.2f;
        return difference switch
        {
            -5 => 0.5f, -4 => 0.75f, >= -3 and <= 0 => 1.0f, >= 1 and <= 3 => 1.12f,
            4 or 5 => 1.0f, 6 => 0.75f, 7 => 0.7f, 8 => 0.6f, 9 => 0.5f, _ => 0.05f
        };
    }

    internal int[] GenerateClearGold(NativeClearRewardRules rewards, NativeClearGoldContext context, Runtime.NativeLibcRandom random)
    {
        if (context.Members is < 1 or > 4 || context.Difficulty > 4)
            throw new InvalidDataException("原生金币奖励队伍或难度上下文尚未核验。");
        var gold = rewards.GoldRanges[context.StandardLevel is >= 0 and <= 200 ? context.StandardLevel : 0];
        // VM 0x810E11B uses the actual member count. The four-member slot is the
        // same word the PVF importer fills with the first rarity threshold at 0x810F476.
        float partyRate = context.Members == 4 ? BitConverter.Int32BitsToSingle(rewards.RarityThresholds[0])
            : rewards.PartyGoldBonuses[context.Members];
        float multiplier = (float)((1.0 + RankBonus(context.RankBonusIndex))
            * rewards.DifficultyGoldBonuses[context.Difficulty] * partyRate);
        int basis = checked(175 * gold.Base) / 1000;
        int weightedKills = checked(context.OrdinaryWeight + 2 * (2 * context.BossWeight + context.EliteWeight));
        int firstWeight = checked(basis * weightedKills) / 2;
        int goldWeight = Truncate(firstWeight * (double)multiplier);
        int perMember = Truncate(goldWeight / 2.0 / context.Members * multiplier);
        var result = new int[context.Members];
        for (int member = 0; member < result.Length; member++)
            result[member] = checked((100 + random.Range(-gold.Deviation, gold.Deviation)) * perMember) / 100;
        return result;
    }
    private static int Truncate(double value)
    {
        if (!double.IsFinite(value) || value < int.MinValue || value > int.MaxValue)
            throw new InvalidDataException("原生金币奖励数值无效。");
        return (int)value;
    }
}
