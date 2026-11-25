namespace Native85Server.Data;

/// <summary>Resource readers use one immutable archive generation.</summary>
internal sealed class NativePvfResources : IDisposable
{
    internal NativePvfArchive Archive { get; }
    internal IReadOnlyList<ChannelDefinition> Channels { get; }
    internal NativePvpChannelRules PvpChannels { get; }
    internal NativePvpMatchingRules PvpMatching { get; }
    internal NativePvpArenaMaps PvpMaps { get; }
    internal NativePvpGrades PvpGrades { get; }
    internal NativeCharacterManageRules CharacterManage { get; }
    internal IReadOnlyDictionary<byte, CharacterTemplate> Templates { get; }
    internal TutorialScene Tutorial { get; }
    internal NativeTutorialInfo TutorialInfo { get; }
    internal NativeTutorialRewards TutorialRewards { get; }
    internal NativeQuestDialogCatalog QuestDialogs { get; }
    internal NativeQuestCatalog Quests { get; }
    internal NativeQuestRewardRules QuestRewards { get; }
    internal NativeTownCatalog Towns { get; }
    internal NativeTownTravelCatalog TownTravel { get; }
    internal NativeExpertJobCatalog ExpertJobs { get; }
    internal NativeSkillCatalog Skills { get; }
    internal NativeDungeonRankRules Ranks { get; }
    internal NativeWorldMapCatalog WorldMaps { get; }
    internal NativeAuctionCatalog Auction { get; }
    internal NativeAmplificationCatalog Amplification { get; }
    internal NativeMapCatalog Maps => NativeMapCatalog.For(Archive);
    internal NativeDungeonCatalog Dungeons { get; }
    internal NativeGlobalTutorialCatalog GlobalTutorials { get; }
    internal NativeClearRewardRules ClearRewards { get; }
    internal NativeMonsterDropRules MonsterDrops { get; }
    internal NativeItemFarmingRules ItemFarming { get; }
    internal Native85Server.Runtime.NativeMonsterDropRandomSuite CreateMonsterDropRandomSuite(uint seedAtNormalOwner)
        => Native85Server.Runtime.NativeMonsterDropRandomSuite.Create(seedAtNormalOwner);
    internal NativeFatigueRules Fatigue { get; }
    internal NativeCharacterNames CharacterNames { get; }
    internal NativeBlacklistRules Blacklist { get; }
    internal NativeLuckRules Luck { get; }
    internal NativeChatEmoticonCatalog ChatEmoticons { get; }
    internal NativeDungeonEconomyRules Economy { get; }
    internal NativeEquipmentUpgradeRules EquipmentUpgrade { get; }
    internal NativeItemDropCatalog ItemDrops => NativeItemDropCatalog.For(Archive);
    internal NativeMonsterDropScriptCatalog MonsterDropScripts => NativeMonsterDropScriptCatalog.For(Archive);
    internal NativeIndependentDropCatalog IndependentDrops => NativeIndependentDropCatalog.For(Archive);
    internal NativeClearRewardGenerator CreateClearRewardGenerator(Runtime.INativeRewardRandom random) =>
        new(ClearRewards, Luck, ItemDrops, random);
    internal byte[] ChannelScript { get; }
    internal long Generation { get; }
    internal uint LoginScriptVersion { get; }
    internal NativePvfResources(string snapshotPath, long generation)
    {
        Generation = generation;
        Archive = new(snapshotPath);
        try
        {
            LoginScriptVersion = ReadLoginScriptVersion(Archive);
            Channels = ChannelCatalog.Enabled(Archive);
            PvpChannels = new NativePvpChannelRules(Archive);
            PvpMatching = new NativePvpMatchingRules(Archive);
            PvpMaps = new NativePvpArenaMaps(Archive);
            PvpGrades = new NativePvpGrades(Archive);
            CharacterManage = new NativeCharacterManageRules(Archive);
            if (Channels.Count == 0) throw new InvalidDataException("PVF 没有当前希罗克大区的频道。");
            Templates = CharacterTemplates.Load(Archive);
            NativeCharacterSkillGrants.For(Archive).ValidateJobs(Templates.Keys);
            Tutorial = NativeTutorial.Load(Archive, 11, Maps);
            TutorialInfo = NativeTutorialInfo.Load(Archive, Tutorial.Job);
            TutorialRewards = NativeTutorialRewards.Load(Archive);
            QuestDialogs = NativeQuestDialogCatalog.Load(Archive);
            Quests = NativeQuestCatalog.Load(Archive);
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
            Auction = NativeAuctionCatalog.For(Archive);
            Dungeons = NativeDungeonCatalog.For(Archive);
            GlobalTutorials = NativeGlobalTutorialCatalog.For(Archive);
            ClearRewards = NativeClearRewardRules.Load(Archive);
            MonsterDrops = NativeMonsterDropRules.For(Archive, ClearRewards);
            ItemFarming = NativeItemFarmingRules.For(Archive);
            Fatigue = NativeFatigueRules.Load(Archive);
            CharacterNames = new NativeCharacterNames(Archive);
            Blacklist = NativeBlacklistRules.Load(Archive);
            Luck = NativeLuckRules.Load(Archive);
            ChatEmoticons = NativeChatEmoticonCatalog.Load(Archive);
            Economy = NativeDungeonEconomyRules.Load(Archive);
            EquipmentUpgrade = NativeEquipmentUpgradeRules.For(Archive);
            _ = NativeEquipmentUpgradeRules.For(Archive, amplified: true);
            Amplification = NativeAmplificationCatalog.For(Archive);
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
    private static uint ReadLoginScriptVersion(NativePvfArchive archive)
    {
        const string path = "etc/serverparameter.etc";
        var tokens = archive.Tokens(path);
        uint? version = null;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type != 5 || tokens[i].Text != "[script version]") continue;
            if (++i >= tokens.Count) throw new InvalidDataException($"{path} 的 [script version] 缺少数值。");
            var value = tokens[i];
            version = value.Type switch
            {
                2 => value.Raw,
                4 when (double)value.Float is >= int.MinValue and <= int.MaxValue => unchecked((uint)(int)value.Float),
                _ => throw new InvalidDataException($"{path} 的 [script version] 不是有效的原生整数。")
            };
        }
        return version ?? throw new InvalidDataException($"{path} 缺少 [script version]。");
    }
    public void Dispose() => Archive.Dispose();
}
