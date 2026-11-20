namespace Native85Server.Data;

/// <summary>Resource readers use one immutable archive generation.</summary>
internal sealed class NativePvfResources : IDisposable
{
    internal NativePvfArchive Archive { get; }
    internal IReadOnlyList<ChannelDefinition> Channels { get; }
    internal IReadOnlyDictionary<byte, CharacterTemplate> Templates { get; }
    internal TutorialScene Tutorial { get; }
    internal NativeTutorialInfo TutorialInfo { get; }
    internal NativeTutorialRewards TutorialRewards { get; }
    internal NativeQuestDialogCatalog QuestDialogs { get; }
    internal NativeQuestCatalog Quests { get; }
    internal NativeInitialQuestCatalog InitialQuests { get; }
    internal NativeQuestRewardRules QuestRewards { get; }
    internal NativeTownCatalog Towns { get; }
    internal NativeTownTravelCatalog TownTravel { get; }
    internal NativeExpertJobCatalog ExpertJobs { get; }
    internal NativeSkillCatalog Skills { get; }
    internal NativeDungeonRankRules Ranks { get; }
    internal NativeWorldMapCatalog WorldMaps { get; }
    internal NativeMapCatalog Maps => NativeMapCatalog.For(Archive);
    internal NativeDungeonCatalog Dungeons { get; }
    internal NativeGlobalTutorialCatalog GlobalTutorials { get; }
    internal NativeClearRewardRules ClearRewards { get; }
    internal NativeMonsterDropRules MonsterDrops { get; }
    internal NativeItemFarmingRules ItemFarming { get; }
    internal Native85Server.Runtime.NativeMonsterDropRandomSuite CreateMonsterDropRandomSuite(uint seedAtNormalOwner)
        => Native85Server.Runtime.NativeMonsterDropRandomSuite.Create(seedAtNormalOwner);
    internal NativeLuckRules Luck { get; }
    internal NativeChatEmoticonCatalog ChatEmoticons { get; }
    internal NativeDungeonEconomyRules Economy { get; }
    internal NativeItemDropCatalog ItemDrops => NativeItemDropCatalog.For(Archive);
    internal NativeMonsterDropScriptCatalog MonsterDropScripts => NativeMonsterDropScriptCatalog.For(Archive);
    internal NativeIndependentDropCatalog IndependentDrops => NativeIndependentDropCatalog.For(Archive);
    internal NativeClearRewardGenerator CreateClearRewardGenerator(Runtime.INativeRewardRandom random) =>
        new(ClearRewards, Luck, ItemDrops, random);
    internal byte[] ChannelScript { get; }
    internal long Generation { get; }
    internal NativePvfResources(string snapshotPath, long generation)
    {
        Generation = generation;
        Archive = new(snapshotPath);
        try
        {
            Channels = ChannelCatalog.Enabled(Archive);
            if (Channels.Count == 0) throw new InvalidDataException("PVF 没有当前希罗克大区的频道。");
            Templates = CharacterTemplates.Load(Archive);
            NativeCharacterSkillGrants.For(Archive).ValidateJobs(Templates.Keys);
            Tutorial = NativeTutorial.Load(Archive, 11, Maps);
            TutorialInfo = NativeTutorialInfo.Load(Archive, Tutorial.Job);
            TutorialRewards = NativeTutorialRewards.Load(Archive);
            QuestDialogs = NativeQuestDialogCatalog.Load(Archive);
            Quests = NativeQuestCatalog.Load(Archive);
            InitialQuests = NativeInitialQuestCatalog.For(Quests);
            QuestRewards = NativeQuestRewardRules.Load(Archive);
            Towns = NativeTownCatalog.For(Archive);
            TownTravel = NativeTownTravelCatalog.For(Archive);
            _ = NativeNpcShopCatalog.For(Archive);
            _ = NativeTownEconomyRules.For(Archive);
            _ = NativeCeraCatalog.For(Archive);
            ExpertJobs = NativeExpertJobCatalog.For(Archive);
            Skills = NativeSkillCatalog.For(Archive);
            Skills.ValidateJobs(Templates.Keys);
            Ranks = NativeDungeonRankRules.Load(Archive);
            WorldMaps = NativeWorldMapCatalog.For(Archive);
            Dungeons = NativeDungeonCatalog.For(Archive);
            GlobalTutorials = NativeGlobalTutorialCatalog.For(Archive);
            ClearRewards = NativeClearRewardRules.Load(Archive);
            MonsterDrops = NativeMonsterDropRules.For(Archive, ClearRewards);
            ItemFarming = NativeItemFarmingRules.For(Archive);
            Luck = NativeLuckRules.Load(Archive);
            ChatEmoticons = NativeChatEmoticonCatalog.Load(Archive);
            Economy = NativeDungeonEconomyRules.Load(Archive);
            ChannelScript = global::Native85Server.Data.ChannelScript.Export(Archive, ChannelCatalog.ActiveServerGroup);
        }
        catch (FileNotFoundException error)
        {
            Archive.Dispose();
            // The archive is already open. Catalog reads at this stage only
            // access its entries, so a missing resource belongs to its bytes.
            throw new InvalidDataException(error.Message, error);
        }
        catch { Archive.Dispose(); throw; }
    }
    public void Dispose() => Archive.Dispose();
}
