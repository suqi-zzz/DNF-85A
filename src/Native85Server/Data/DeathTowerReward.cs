using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record DeathTowerPrize(int Id, int Amount, WorldItem? Item);
internal sealed record DeathTowerReward(int Experience, DeathTowerPrize[] Prizes, int? LuckAfter)
{
    internal byte[] DisplayPacket(bool bossTower=false)
    {
        using var packet = new PacketWriter();
        packet.I32(Experience);
        packet.Byte(checked((byte)Prizes.Length));
        foreach (var prize in Prizes)
        {
            packet.I32(prize.Id);
            packet.I32(prize.Amount);
        }
        if(!bossTower) packet.Zeros(3); // Death tower includes the other three seats.
        return packet.ToArray();
    }

    internal static DeathTowerReward Generate(NativePvfResources resources, LoadedCharacter owner,
        NativeDungeonDefinition dungeon, int stage, int recordBonus, uint levelReward,
        NativeClearRewardEvents events, ChannelDefinition channel, CharacterManageInfo manage, long now)
    {
        var rules = dungeon.IsBossTower ? resources.DeathTowerStages.BossRules(dungeon.Id) : resources.DeathTowerRules;
        byte level = owner.Character.Level;
        int count = rules.CardCount(dungeon, stage, recordBonus);
        var thresholds = rules.ProbabilityThresholds(stage);
        uint basis = rules.BaseClearExperience(dungeon,stage,levelReward);
        return GeneratePrizes(resources,owner,dungeon,count,thresholds.Gold,thresholds.Item,rules.GoldWeight,basis,1100000,events,channel,manage,now);
    }

    internal static DeathTowerReward GeneratePrizes(NativePvfResources resources, LoadedCharacter owner,
        NativeDungeonDefinition dungeon,int count,int goldThreshold,int itemThreshold,float goldWeight,uint basis,uint cap,
        NativeClearRewardEvents events,ChannelDefinition channel,CharacterManageInfo manage,long now)
    {
        byte level=owner.Character.Level;
        var generator = resources.CreateClearRewardGenerator(NativeItemGeneratorRandomOwners.For(resources.Archive).ClearCards);
        var prizes = new DeathTowerPrize[count];
        var factory = NativeItemFactory.Standalone;
        var catalog = NativeItemCatalog.For(resources.Archive);
        int? luck = owner.State.LuckPoint;
        for (int i = 0; i < count; i++)
        {
            int roll = factory.Random.GetRandInt(1000);
            if (roll < goldThreshold)
            {
                int gold = resources.Economy.GenerateClearGold(resources.ClearRewards, new(level,1,0,1,1,1,1),factory.Random)[0];
                prizes[i] = new(0,checked((int)(gold * goldWeight)),null);
                continue;
            }
            prizes[i] = new(-1,0,null);
            if (roll >= itemThreshold) continue;
            var context = new NativeClearItemContext(level,0,"default",100,1,0,new NativeLuckContext([luck],0,0));
            var generated = generator.GenerateItem(dungeon,context);
            if (generated == null) continue;
            var definition = catalog.Get(generated.ItemId);
            var item = factory.CreateDefault(definition,generated.CreationParameter,0);
            prizes[i] = new(item.ItemId,item.WireAddInfo,item);
            if (!item.Stackable && definition.Rarity == 2 && luck is int current)
            {
                int rate = resources.Luck.RareDeduction(level,Math.Abs(definition.Grade-level));
                int target = unchecked(current-current*rate/10000);
                luck = target-current == 100000 ? 100000 : Math.Clamp(target,0,99999);
            }
        }
        // CBossPlay passes a zero-initialized bonus parameter. Guild skill EXP is added separately by CParty.
        if(dungeon.IsBossTower)
        {
            long guildBonus=(long)basis*NativeSkillCatalog.For(resources.Archive).GuildExperienceRate(owner.Character)/100;
            return new(checked((int)Math.Min(cap,basis+guildBonus)),prizes,luck);
        }
        var rates = new NativeClearBonusRates(DeathPenalty:0, Rank:0, Avatar:owner.State.HasEquippedAvatar ? 0.02f : 0, Creature:owner.State.EquippedCreature == null ? 0 : 0.05f,
            PeriodItem:NativeStackableUseCatalog.For(resources.Archive).PeriodExperienceRate(owner.State,now),
            // Unlike ordinary dungeons the tower and altar owners divide before casting to float.
            SamePcRoom:0, ReturnParty:0, NewParty:0, PcRoomBurning:owner.Character.PcRoomUntil>now ? events.PcRoomBurningPercent/100 : 0,
            DoubleEvent:events.ExtraExperiencePercent/100f,
            GlobalEffect:0, Reserved:0, Channel:channel.ClearExperienceRate(dungeon.Id), ServerEvent:0, PremiumAdvantage:owner.Character.AdvantageExperience/100f,
            CharacterManage:resources.CharacterManage.ClearExperienceRate(manage,level), GrowthPower:0,
            PremiumExperience:(owner.Character.GrowthContract(resources.Archive,now)?.ExperiencePercent ?? 0)/100f,
            BurningFatiguePercent:events.BurningFatigue ? resources.Fatigue.BurningBonus(owner.State.UsedFatigue) : 0,
            UpperMemberExperience:0, GuildSkillExperience:checked((uint)((long)basis *
                NativeSkillCatalog.For(resources.Archive).GuildExperienceRate(owner.Character) / 100)), PowerWarExperience:0, ChampionPercent:0);
        int experience = (int)Math.Min(cap,NativeClearExperience.Calculate(basis,resources.Economy.PartyWeight(1),rates).Total);
        return new(experience,prizes,luck);
    }
}
