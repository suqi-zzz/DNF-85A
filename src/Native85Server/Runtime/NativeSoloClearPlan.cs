using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record NativeSoloClearPlan(NativeDungeonResult Result, NativeDungeonMemberPreparation Member)
{
    internal static NativeSoloClearPlan Generate(TutorialRun run, PlayResultReport report, LoadedCharacter owner,
        ChannelDefinition channel, NativePvfResources resources, NativeMonsterRewardTable monsterRewards,
        NativeClearRewardEvents events, CharacterManageInfo manage)
    {
        var result = NativeDungeonResult.FromCompletedRun(run, resources.Ranks, report);
        var dungeon = resources.Dungeons.Get(result.DungeonId);
        int level = run.Scene.BasisLevel;
        int rank = resources.Ranks.RewardBonusIndex(result.GradeScore);
        var factory = NativeItemFactory.Standalone;
        var goldContext = run.Kills.GoldContext(level, 1, result.Difficulty, rank);
        int gold = resources.Economy.GenerateClearGold(resources.ClearRewards, goldContext, factory.Random).Single();
        var generator = resources.CreateClearRewardGenerator(NativeItemGeneratorRandomOwners.For(resources.Archive).ClearCards);
        int cells = run.Scene.GridTypes.Values.Count(grid => grid != 0);
        float scale = resources.ClearRewards.ItemProbabilityScale(run.MapMoves, cells);
        var context = new NativeClearItemContext(level, result.Difficulty, "default", 100, scale, 0,
            new NativeLuckContext([owner.State.LuckPoint], 0, 0));

        WorldItem? CreateItem(NativeItemGenerationRequest? generated)
        {
            if (generated == null) return null;
            return factory.CreateDefault(NativeItemCatalog.For(resources.Archive).Get(generated.ItemId),
                generated.CreationParameter, 0);
        }

        var normal = new NativeCardReward(gold, CreateItem(generator.GenerateItem(dungeon, context)));
        var paid = new NativeCardReward(0, CreateItem(generator.GenerateGoldCard(dungeon, context,
            events.FreeGoldCard, events.BlankGoldCardItem, factory.Random)));
        var expContext = run.Kills.ExperienceContext(level, owner.Character.Level, 1, result.Difficulty, 0, false);
        uint basis = resources.Economy.BaseClearExperience(dungeon, monsterRewards, expContext);
        // The standard solo run has no party members, premium card or special dungeon mode.
        var rates = new NativeClearBonusRates(DeathPenalty: 0, Rank: resources.Economy.RankBonus(rank),
            Avatar: 0, Creature: 0, PeriodItem: 0, SamePcRoom: 0, ReturnParty: 0, NewParty: 0, PcRoomBurning: 0,
            DoubleEvent: events.ExtraExperiencePercent / 100.0f, GlobalEffect: 0, Reserved: 0, Channel: channel.ClearExperienceRate(dungeon.Id),
            ServerEvent: 0, PremiumAdvantage: 0, CharacterManage: resources.CharacterManage.ClearExperienceRate(manage, owner.Character.Level),
            GrowthPower: 0, PremiumExperience: 0,
            BurningFatiguePercent: 0, UpperMemberExperience: 0, GuildSkillExperience: 0, PowerWarExperience: 0,
            ChampionPercent: 0);
        var experience = NativeClearExperience.Calculate(basis, resources.Economy.PartyWeight(1), rates);
        var member = new NativeDungeonMemberPreparation(owner.Character.AccountId, owner.Character.Id,
            experience, normal, null, paid, 0, events.FreeGoldCard ? 0 : resources.ClearRewards.GoldCardCommission(level), 0, new(false, false), false)
        { QuestClear = NativeQuestClearRewards.Generate(owner, dungeon.Id, result.Difficulty, resources.Archive, factory) };
        return new(result, member);
    }
}
