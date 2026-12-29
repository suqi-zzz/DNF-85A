using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed class NativeSoloClearPlan(PlayResultReport report, long retryAtMilliseconds)
{
    internal PlayResultReport Report { get; } = report;
    internal long? RetryAtMilliseconds { get; set; } = retryAtMilliseconds;
    internal NativeDungeonResult? PublishedScore { get; set; }
    internal NativeDungeonMemberPreparation? Member { get; set; }

    internal NativeDungeonMemberPreparation GenerateMember(TutorialRun run, NativeDungeonResult result, LoadedCharacter owner,
        ChannelDefinition channel, NativePvfResources resources, NativeMonsterRewardTable monsterRewards,
        NativeClearRewardEvents events, CharacterManageInfo manage, ushort worldUid,
        IReadOnlyList<int?>? partyLuck = null, int? shareGold = null, float globalExperience=0,bool pcRoom=false,bool samePcRoom=false)
    {
        var dungeon = resources.Dungeons.Get(result.DungeonId);
        int level = run.Scene.BasisLevel;
        int rank = resources.Ranks.RewardBonusIndex(result.GradeScore);
        var factory = NativeItemFactory.Standalone;
        int members = partyLuck?.Count ?? 1;
        if(run.Scene.Aincrad)
            return resources.AincradRewards.Cards(owner.Character,
                ClearExperience(run,owner,channel,resources,monsterRewards,events,manage,members,rank,globalExperience),
                resources.ClearRewards.GoldCardCommission(level));
        var goldContext = run.Kills.GoldContext(level, members, result.Difficulty, rank);
        int gold = shareGold ?? resources.Economy.GenerateClearGold(resources.ClearRewards, goldContext, factory.Random).Single();
        var generator = resources.CreateClearRewardGenerator(NativeItemGeneratorRandomOwners.For(resources.Archive).ClearCards);
        int cells = run.Scene.GridTypes.Values.Count(grid => grid != 0);
        float scale = resources.ClearRewards.ItemProbabilityScale(run.MapMoves, cells);
        // VM ResolveClearRewardItemLevel caps only equipment rolls, not gold or experience.
        int itemLevel=dungeon.RiskDungeon ? Math.Min(level,NativeExperience.MaximumLevel) : level;
        var context = new NativeClearItemContext(itemLevel, result.Difficulty, pcRoom?"pcroom default":"default", 100, scale, 0,
            new NativeLuckContext(partyLuck ?? [owner.State.LuckPoint], 0, 0));

        WorldItem? CreateItem(NativeItemGenerationRequest? generated)
        {
            if (generated == null) return null;
            return factory.CreateDefault(NativeItemCatalog.For(resources.Archive).Get(generated.ItemId),
                generated.CreationParameter, 0);
        }

        var normal = new NativeCardReward(gold, CreateItem(generator.GenerateItem(dungeon, context)));
        var paid = new NativeCardReward(0, dungeon.GoldCardDisabled ? null : CreateItem(generator.GenerateGoldCard(dungeon, context,
            events.FreeGoldCard, events.BlankGoldCardItem, factory.Random)));
        var experience = ClearExperience(run,owner,channel,resources,monsterRewards,events,manage,members,rank,globalExperience,samePcRoom);
        // CParty::addDungeonClear uses the first matching UID and the member's own revival history.
        bool dimension=dungeon.DeclaredTags.Contains("[dimension dungeon]");
        uint hitLimit=dungeon.CirculationClass!=0 ? 30u : dimension ? 50u : 10u;
        int seat=Array.FindIndex(Report.Members,row=>row.Shots==worldUid);
        bool qualifies=seat>=0 && Report.Members[seat].Value<=hitLimit && !run.Life.WasRevived(worldUid);
        var member = new NativeDungeonMemberPreparation(owner.Character.AccountId, owner.Character.Id,
            experience, normal, pcRoom ? new NativeCardReward(0,CreateItem(generator.PcRoomBonus(dungeon,context,events.PcRoomBlank,factory.Random))) : null,
            paid, 0, events.FreeGoldCard || run.ChampionSuccess ? 0 : resources.ClearRewards.GoldCardCommission(level), 0, new(false, false), false)
        {
            GoldCardDisabled=dungeon.GoldCardDisabled,
            ChampionBuff=run.ChampionSuccess ? resources.ChampionBreak.Roll(run.ChampionKills,factory.Random) : null,
            QuestClear = NativeQuestClearRewards.Generate(owner, dungeon.Id, result.Difficulty, resources.Archive, factory),
            UnlockedDifficulty = dungeon.EventDungeon ? (byte)0 : resources.Ranks.UnlockedDifficulty(result,
                qualifies,dungeon.CirculationClass!=0 || dimension)
        };
        return member;
    }
    internal static NativeClearExperienceResult ClearExperience(TutorialRun run, LoadedCharacter owner, ChannelDefinition channel,
        NativePvfResources resources, NativeMonsterRewardTable monsterRewards, NativeClearRewardEvents events,
        CharacterManageInfo manage,int members,int rank,float globalExperience,bool samePcRoom=false)
    {
        var dungeon=resources.Dungeons.Get(run.Scene.DungeonId);
        int level=run.Scene.BasisLevel;
        double partyBonus=events.PartyBonus(members);
        var expContext = run.Kills.ExperienceContext(level, owner.Character.Level, members, run.Scene.Difficulty, partyBonus, dungeon.RiskDungeon);
        uint basis = resources.Economy.BaseClearExperience(dungeon, monsterRewards, expContext);
        // The standard solo run has no party members, premium card or special dungeon mode.
        var rates = new NativeClearBonusRates(DeathPenalty: 0, Rank: resources.Economy.RankBonus(rank),
            Avatar: members == 1 && owner.State.HasEquippedAvatar ? 0.02f : 0, Creature: owner.State.EquippedCreature == null ? 0 : 0.05f,
            PeriodItem: NativeStackableUseCatalog.For(resources.Archive).PeriodExperienceRate(owner.State, run.CurrentUtcSecond),
            SamePcRoom: samePcRoom ? resources.Economy.PcRoomPartyRate : 0, ReturnParty: 0, NewParty: 0,
            PcRoomBurning:owner.Character.PcRoomUntil>run.CurrentUtcSecond ? events.PcRoomBurningPercent/100f : 0,
            DoubleEvent: events.ExtraExperiencePercent / 100.0f, GlobalEffect: globalExperience, Reserved: 0, Channel: channel.ClearExperienceRate(dungeon.Id),
            ServerEvent: 0, PremiumAdvantage: owner.Character.AdvantageExperience/100f, CharacterManage: resources.CharacterManage.ClearExperienceRate(manage, owner.Character.Level),
            GrowthPower: 0, PremiumExperience: (owner.Character.GrowthContract(resources.Archive,run.CurrentUtcSecond)?.ExperiencePercent ?? 0)/100f,
            BurningFatiguePercent: events.BurningFatigue ? resources.Fatigue.BurningBonus(owner.State.UsedFatigue) : 0,
            UpperMemberExperience: 0, GuildSkillExperience: checked((uint)((long)basis *
                NativeSkillCatalog.For(resources.Archive).GuildExperienceRate(owner.Character) / 100)), PowerWarExperience: 0,
            ChampionPercent: run.Scene.ChampionRate(owner.Character.Id,"dungeon_clear_exp_rate"));
        return NativeClearExperience.Calculate(basis, resources.Economy.PartyWeight(members)+partyBonus, rates);
    }
}
