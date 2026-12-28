namespace Native85Server.Data;

/// <summary>Resource readers use one immutable archive generation.</summary>
internal sealed class NativePvfResources : IDisposable
{
    internal NativePvfArchive Archive { get; }
    internal IReadOnlyList<ChannelDefinition> Channels { get; }
    internal NativeWarRoomSchedule WarRooms { get; }
    internal NativeAvatarDisassembly AvatarDisassembly {get;}
    internal NativeBloodRewardRules BloodRewards { get; }
    internal NativeHellParty HellParty {get;}
    internal NativePvpChannelRules PvpChannels { get; }
    internal NativePvpMatchingRules PvpMatching { get; }
    internal NativePvpArenaMaps PvpMaps { get; }
    internal NativePvpGrades PvpGrades { get; }
    internal NativePvpMissionBook PvpMissions { get; }
    internal NativeCharacterManageRules CharacterManage { get; }
    internal NativeMercenaryRules Mercenaries { get; }
    internal NativeFatigueAcceleration Acceleration { get; }
    internal NativeChampionBreak ChampionBreak {get;}
    internal IReadOnlyDictionary<byte, CharacterTemplate> Templates { get; }
    internal TutorialScene Tutorial { get; }
    internal NativeTutorialInfo TutorialInfo { get; }
    internal NativeTutorialRewards TutorialRewards { get; }
    internal NativeQuestDialogCatalog QuestDialogs { get; }
    internal NativeQuestCatalog Quests { get; }
    internal NativeQuestRewardRules QuestRewards { get; }
    internal NativeTownCatalog Towns { get; }
    internal NativeTownTravelCatalog TownTravel { get; }
    internal NativeNpcFavor NpcFavor { get; }
    internal NativeSecretShop SecretShop { get; }
    internal NativeDungeonMissionRules DungeonMissions { get; }
    internal NativeGameMasterCommands GameMasterCommands { get; }
    internal NativeExpertJobCatalog ExpertJobs { get; }
    internal NativeSkillCatalog Skills { get; }
    internal NativeDungeonRankRules Ranks { get; }
    internal NativeWorldMapCatalog WorldMaps { get; }
    internal NativeAccountCargoRules AccountCargo { get; }
    internal NativeCargoTransportRules CargoTransport { get; }
    internal NativeAuctionCatalog Auction { get; }
    internal NativeAmplificationCatalog Amplification { get; }
    internal NativeReseal Reseal { get; }
    internal NativeForging Forging { get; }
    internal NativeMapCatalog Maps => NativeMapCatalog.For(Archive);
    internal NativeDungeonCatalog Dungeons { get; }
    internal NativeTimeSpiral? TimeSpiral { get; }
    internal NativeDeathTowerStages DeathTowerStages { get; }
    internal NativeDeathTowerRules DeathTowerRules { get; }
    internal NativeGlobalTutorialCatalog GlobalTutorials { get; }
    internal NativeClearRewardRules ClearRewards { get; }
    internal NativeMonsterDropRules MonsterDrops { get; }
    internal NativeItemFarmingRules ItemFarming { get; }
    internal Native85Server.Runtime.NativeMonsterDropRandomSuite CreateMonsterDropRandomSuite(uint seedAtNormalOwner)
        => Native85Server.Runtime.NativeMonsterDropRandomSuite.Create(seedAtNormalOwner);
    internal NativeFatigueRules Fatigue { get; }
    internal NativeRainbowRewards RainbowRewards { get; }
    internal int GrowthCapsuleItem { get; }
    internal NativeCharacterNames CharacterNames { get; }
    internal NativeCharacterLinkRules CharacterLinks { get; }
    internal NativeStrikerRules Strikers { get; }
    internal NativeCollectionBox CollectionBox { get; }
    internal NativeQuickPartyRules QuickParties { get; }
    internal NativeUpgradeRoomRules? UpgradeRooms { get; }
    internal NativeDespairTower Tower { get; }
    internal NativeDespairTower Aincrad { get; }
    internal NativeAincradRewards AincradRewards { get; }
    internal NativeBlacklistRules Blacklist { get; }
    internal NativeLuckRules Luck { get; }
    internal NativeChatEmoticonCatalog ChatEmoticons { get; }
    internal NativeTownChatRules TownChat { get; }
    internal NativeTitleBook TitleBook { get; }
    internal NativeQuestShop QuestShop { get; }
    internal NativeVendingMachines VendingMachines { get; }
    internal NativeCraneGame CraneGame { get; }
    internal NativeEmblemCompound EmblemCompound { get; }
    internal NativeCreatureCompound CreatureCompound { get; }
    internal NativeGoldenCommerce GoldenCommerce { get; }
    internal NativeMarbleBoard MarbleBoard { get; }
    internal NativeKiriCargoRules KiriCargo { get; }
    internal NativeRandomOptionGive OptionGive { get; }
    internal NativeOptionRegeneration OptionRegeneration { get; }
    internal NativeEquipmentGradeSamples EquipmentGradeSamples { get; }
    internal NativeAvatarCompoundCatalog AvatarCompounds { get; }
    internal NativeAvatarRoulette AvatarRoulette { get; }
    internal NativeDisjointMachineRules Machines { get; }
    internal IReadOnlySet<int> RentalEquipment { get; }
    internal NativeDimensionRental DimensionRental { get; }
    internal NativeDimensionRental PcRoomRental { get; }
    internal NativeGuildGrowth GuildGrowth { get; }
    internal NativeGrowthEquipmentRules GrowthEquipment { get; }
    internal NativeLotteryUpgrades LotteryUpgrades { get; }
    internal NativeDailySchedules Schedules { get; }
    internal NativeAltarStages AltarStages { get; }
    internal NativeAltarShop AltarShop { get; }
    internal NativeAltarSummons AltarSummons { get; }
    internal NativeAltarAchievements AltarAchievements { get; }
    internal NativeOptionResetRules OptionReset { get; }
    internal int GuildCreateCost => GuildGrowth.CreateCost;
    internal NativeDungeonEconomyRules Economy { get; }
    internal NativeEquipmentUpgradeRules EquipmentUpgrade { get; }
    internal NativeItemDropCatalog ItemDrops => NativeItemDropCatalog.For(Archive);
    internal NativeMonsterDropScriptCatalog MonsterDropScripts => NativeMonsterDropScriptCatalog.For(Archive);
    internal NativeIndependentDropCatalog IndependentDrops => NativeIndependentDropCatalog.For(Archive);
    internal NativeClearRewardGenerator CreateClearRewardGenerator(Runtime.INativeRewardRandom random) =>
        new(ClearRewards, Luck, ItemDrops, random);
    internal long Generation { get; }
    internal uint LoginScriptVersion { get; }
    internal IReadOnlySet<int> LightServerGroups { get; }
    internal NativePvfResources(string snapshotPath, long generation, IReadOnlyList<ChannelDefinition>? channels = null)
    {
        Generation = generation;
        Archive = new(snapshotPath);
        try
        {
            (LoginScriptVersion, LightServerGroups) = ReadServerParameters(Archive);
            Channels = channels ?? LocalChannelTable.Channels;
            WarRooms = new(Archive, Channels, LightServerGroups);
            AvatarDisassembly = new(Archive);
            PvpChannels = new NativePvpChannelRules(Archive);
            PvpMatching = new NativePvpMatchingRules(Archive);
            PvpMaps = new NativePvpArenaMaps(Archive);
            PvpGrades = new NativePvpGrades(Archive);
            PvpMissions = NativePvpMissionBook.For(Archive);
            CharacterManage = new NativeCharacterManageRules(Archive);
            Mercenaries = new NativeMercenaryRules(Archive);
            Acceleration = NativeFatigueAcceleration.For(Archive);
            ChampionBreak=new(Archive);
            Templates = CharacterTemplates.Load(Archive);
            NativeCharacterSkillGrants.For(Archive).ValidateJobs(Templates.Keys);
            Tutorial = NativeTutorial.Load(Archive, 11, Maps);
            TutorialInfo = NativeTutorialInfo.Load(Archive, Tutorial.Job);
            TutorialRewards = NativeTutorialRewards.Load(Archive);
            QuestDialogs = NativeQuestDialogCatalog.Load(Archive);
            Quests = NativeQuestCatalog.Load(Archive);
            Quests.ValidateMonsterRewards(NativeItemCatalog.For(Archive), LightServerGroups.Contains(ChannelCatalog.ActiveServerGroup));
            QuestRewards = NativeQuestRewardRules.Load(Archive);
            RainbowRewards = new(Archive);
            Towns = NativeTownCatalog.For(Archive);
            TownTravel = NativeTownTravelCatalog.For(Archive);
            NpcFavor = new(Archive);
            SecretShop = new(Archive);
            _ = NativeDungeonEntryCounts.For(Archive);
            DungeonMissions = new(Archive);
            GameMasterCommands = NativeGameMasterCommands.Load(Archive);
            _ = NativeNpcShopCatalog.For(Archive);
            _ = NativeTownEconomyRules.For(Archive);
            _ = NativeCeraCatalog.For(Archive);
            ExpertJobs = NativeExpertJobCatalog.For(Archive);
            Skills = NativeSkillCatalog.For(Archive);
            Skills.ValidateJobs(Templates.Keys);
            _ = NativeFairSkillRules.For(Archive);
            Ranks = NativeDungeonRankRules.Load(Archive);
            WorldMaps = NativeWorldMapCatalog.For(Archive);
            AccountCargo = new(Archive);
            CargoTransport = new(Archive);
            Auction = NativeAuctionCatalog.For(Archive);
            Dungeons = NativeDungeonCatalog.For(Archive);
            if(Dungeons.Index.ContainsKey(NativeTimeSpiral.DungeonId) && Dungeons.Get(NativeTimeSpiral.DungeonId).DeclaredTags.Contains("[time spiral]"))
            {
                var spiral=Dungeons.Get(NativeTimeSpiral.DungeonId);
                TimeSpiral=new NativeTimeSpiral(Archive,spiral,Maps);
                var maze=spiral.Mazes.Single();
                _=NativeDungeonSceneLoader.Load(Archive,0,spiral,maze,maze.Starts.Single(),maze.Bosses.Single(),Maps,timeSpiral:TimeSpiral);
            }
            DeathTowerStages = new NativeDeathTowerStages(Archive);
            DeathTowerRules = new NativeDeathTowerRules(Archive);
            GlobalTutorials = NativeGlobalTutorialCatalog.For(Archive);
            ClearRewards = NativeClearRewardRules.Load(Archive);
            MonsterDrops = NativeMonsterDropRules.For(Archive, ClearRewards);
            ItemFarming = NativeItemFarmingRules.For(Archive);
            Fatigue = NativeFatigueRules.Load(Archive);
            _=NativeFatigueBattery.For(Archive);
            const string capsule = "event/growthcapsule.evt";
            var capsuleTokens = Archive.Tokens(capsule);
            for (int at = 0; at < capsuleTokens.Count; at++)
                if (capsuleTokens[at] is { Type: 5, Text: "[capsule id]" })
                {
                    if (++at >= capsuleTokens.Count) throw new InvalidDataException($"成长胶囊编号截断：{capsule}");
                    GrowthCapsuleItem = capsuleTokens[at].ScanInt(capsule);
                }
            CharacterNames = new NativeCharacterNames(Archive);
            CharacterLinks = new(Archive);
            Strikers = new(Archive);
            CollectionBox = new(Archive);
            QuickParties = new(Archive);
            UpgradeRooms = NativeUpgradeRoomRules.Load(Archive);
            Tower = NativeDespairTower.For(Archive);
            Aincrad = new(Archive,true);
            AincradRewards = new(Archive);
            _ = NativeBloodAdmission.For(Archive);
            BloodRewards = new(Archive);
            HellParty = new(Archive);
            Blacklist = NativeBlacklistRules.Load(Archive);
            Luck = NativeLuckRules.Load(Archive);
            ChatEmoticons = NativeChatEmoticonCatalog.Load(Archive);
            TownChat = NativeTownChatRules.Load(Archive);
            TitleBook = NativeTitleBook.For(Archive);
            QuestShop = NativeQuestShop.For(Archive);
            VendingMachines = new(Archive);
            CraneGame = new(Archive);
            EmblemCompound = new(Archive);
            CreatureCompound = new(Archive);
            GoldenCommerce = NativeGoldenCommerce.For(Archive);
            MarbleBoard = new(Archive);
            KiriCargo = new(Archive);
            OptionGive = new(Archive);
            OptionRegeneration = new(Archive);
            EquipmentGradeSamples = new(Archive);
            AvatarCompounds = new(Archive);
            AvatarRoulette = new(Archive);
            Machines = new(Archive);
            DimensionRental = new(Archive,"event/dimensionactivationevent.evt");
            PcRoomRental = new(Archive,"etc/pcbangrentalservice.etc");
            RentalEquipment = ReadRentalEquipment(Archive).Concat(PcRoomRental.Items).Concat(DimensionRental.Items).ToHashSet();
            GuildGrowth = new(Archive);
            GrowthEquipment = new(Archive);
            LotteryUpgrades = new(Archive);
            Schedules = new(Archive);
            _ = NativeDailyItemRules.For(Archive);
            AltarStages = new(Archive);
            AltarShop = new(Archive);
            AltarSummons = new(Archive);
            AltarAchievements = new(Archive);
            OptionReset = new(Archive);
            Economy = NativeDungeonEconomyRules.Load(Archive);
            EquipmentUpgrade = NativeEquipmentUpgradeRules.For(Archive);
            _ = NativeEquipmentUpgradeRules.For(Archive, amplified: true);
            Amplification = NativeAmplificationCatalog.For(Archive);
            Reseal = new NativeReseal(Archive);
            Forging = new NativeForging(Archive);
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
    internal static (uint Version, IReadOnlySet<int> LightGroups) ReadServerParameters(NativePvfArchive archive)
    {
        const string path = "etc/serverparameter.etc";
        var tokens = archive.Tokens(path);
        uint? version = null;
        var lightGroups = new HashSet<int>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i] is { Type: 5, Text: "[light server no]" })
            {
                while (i + 1 < tokens.Count && tokens[i + 1].Type is 2 or 3 or 4)
                    lightGroups.Add(tokens[++i].ScanInt(path));
                continue;
            }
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
        return (version ?? throw new InvalidDataException($"{path} 缺少 [script version]。"), lightGroups);
    }
    private static IReadOnlySet<int> ReadRentalEquipment(NativePvfArchive archive)
    {
        var equipment = new HashSet<int>();
        const string path="etc/tw_rentalweapon.etc";
        if (archive.ResolveServerScript(path) != null)
        {
            var tokens = archive.Tokens(path);
            for (int index = 0; index < tokens.Count; index++)
            {
                if (tokens[index] is not { Type: 5, Text: "[package selection]" }) continue;
                while (++index < tokens.Count && tokens[index].Type != 5)
                {
                    if (index + 3 >= tokens.Count || tokens[index + 3].Type != 7)
                        throw new InvalidDataException($"租赁装备记录截断：{path}");
                    equipment.Add(tokens[index].ScanInt(path));
                    _ = tokens[index + 1].ScanInt(path);
                    _ = tokens[index + 2].ScanInt(path);
                    index += 3;
                }
                if (index >= tokens.Count || tokens[index].Text != "[/package selection]")
                    throw new InvalidDataException($"租赁装备组未闭合：{path}");
            }
        }
        return equipment;
    }

    public void Dispose() => Archive.Dispose();
}
