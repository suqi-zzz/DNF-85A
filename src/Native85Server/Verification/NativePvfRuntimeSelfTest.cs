using System.Buffers.Binary;
using System.Text;
using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativePvfRuntimeSelfTest
{
    internal static void Run(NativePvfArchive source, string directory)
    {
        Directory.CreateDirectory(directory);
        VerifySnapshotDirectoryOwnership(source, Path.Combine(directory, "snapshot-ownership"));
        string live = Path.Combine(directory, "Script.pvf");
        NativePvfFixture.Write(source, live, new Dictionary<string, byte[]>());
        bool holdCleanup = false;
        Action? changeSourceAfterParse = null;
        using var runtime = new NativePvfRuntime(live, closeResourcesForTest: resources =>
        {
            if (holdCleanup) throw new IOException("Isolated archive close failure.");
            resources.Dispose();
        }, candidateParsedForTest: () =>
        {
            var change = changeSourceAfterParse;
            changeSourceAfterParse = null;
            change?.Invoke();
        }, snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        using var old = runtime.Acquire(); string oldPath = old.Resources.Archive.Path;
        long readsBefore = runtime.ContentHashReadCount;
        using (var unchanged = runtime.Acquire())
            Check(unchanged.Resources.Generation == 1
                && runtime.ContentHashReadCount == readsBefore + (runtime.UsesLocalFileIdentityCache ? 0 : 1),
                "unchanged local identity reuses the digest and fallback verifies again");
        using var dungeonSession = new NativePvfSession(runtime);
        dungeonSession.SelectDungeon(old);
        Check(old.Resources.TutorialRewards.ForFlag(38).Single().Count == 1, "initial runtime generation reads actual reward table");
        var store = new LocalStore(Path.Combine(directory, "native85.db")); var account = store.Login("pvf-live", 20, 1);
        Check(store.Create(account, "LivePvf"u8.ToArray(), old.Resources.Templates[11]) == 0, "create actual baseline fixture before PVF replacement");
        var character = store.Characters(account.Id).Single();
        var original = store.LoadCharacter(account.Id, character.Id, old.Resources.Templates[11], old.Resources.Archive);
        const string includeParent = "equipment/character/swordman/avatar/face/601570061.equ";
        const string includeChild = "equipment/character/swordman.lay";
        const string gloveDrop = "equipment/character/fighter/weapon/boxglove/bglove_aprrentice.equ";
        const string accountCoat = "equipment/character/common/jacket/cloth/coat_10194.equ";
        var originalParent = old.Resources.Archive.Tokens(includeParent); // warm the actual child cache
        var includedInteger = originalParent.First(token => token.SourcePath == includeChild && token.Type == 2);
        var oldDropPool = old.Resources.ItemDrops.ClearPool(2, 1, 20);
        var oldFarming = NativeItemFarmingRules.For(old.Resources.Archive);
        var oldDamagePrototype = NativeItemCatalog.For(old.Resources.Archive).Get(12400);
        var activeSkill = old.Resources.Templates[11].Skills.First(skill => skill.Active);
        var passiveSkill = old.Resources.Templates[11].Skills.First(skill => !skill.Active);
        var passiveTokens = source.Tokens(passiveSkill.Resource);
        int passiveTypeAt = passiveTokens.Select((token, at) => (token, at)).First(pair => pair.token.Type == 5 && pair.token.Text == "[type]").at;
        byte[] changedSkill = NativePvfFixture.ChangeAfter(source, activeSkill.Resource, "[type]", 1, passiveTokens[passiveTypeAt + 1].Raw);
        int costAt = source.Tokens(activeSkill.Resource).Select((token, at) => (token, at))
            .First(pair => pair.token.Type == 5 && pair.token.Text == "[purchase cost]").at;
        BinaryPrimitives.WriteUInt32LittleEndian(changedSkill.AsSpan(3 + 5 * (costAt + 1)), 7);
        const string server = "etc/serverparameter.etc", potion = "stackable/tutorial/tutorial_8474.stk";
        const string clearRewards = "etc/itemdropinfo_clearreward.etc";
        const string repairTable = "equipment/pricetable.tbl", repairTag = "[repair cost]";
        const string upgradeTable = "etc/upgrade.etc", upgradeRepairTag = "[repair cost rate by upgrade level]";
        const string goldLimits = "etc/goldlimitbylevel.etc", goldLimitSection = "[gold limit from level]";
        var limitTokens = source.Tokens(goldLimits);
        int limitStart = NativePvfSections.FindUnique(limitTokens, goldLimits, goldLimitSection);
        int levelOne = Enumerable.Range(0, 100).Select(row => limitStart + 1 + row * 2)
            .Single(at => limitTokens[at].Integer == 1);
        byte[] changedGoldLimits = NativePvfFixture.ChangeTokenType(source, goldLimits,
            limitTokens[levelOne + 1], 4, BitConverter.SingleToUInt32Bits(2001.75f));
        var closeGoldLimits = limitTokens[limitStart + 201];
        Check(closeGoldLimits.Type == 5 && closeGoldLimits.Text == "[/gold limit from level]",
            "the source has exactly 100 gold limit pairs before the closing tag");
        byte[] extraPair = new byte[10];
        extraPair[0] = extraPair[5] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(extraPair.AsSpan(1), 1);
        BinaryPrimitives.WriteInt32LittleEndian(extraPair.AsSpan(6), 990000);
        changedGoldLimits = [..changedGoldLimits.AsSpan(0, closeGoldLimits.SourceOffset),
            ..extraPair, ..changedGoldLimits.AsSpan(closeGoldLimits.SourceOffset)];
        var repairTokens = source.Tokens(repairTable);
        var upgradeTokens = source.Tokens(upgradeTable);
        int repairRate = NativePvfSections.FindUnique(repairTokens, repairTable, repairTag) + 1;
        int firstUpgradeRate = NativePvfSections.FindUnique(upgradeTokens, upgradeTable, upgradeRepairTag) + 1;
        byte[] changedClearRewards = NativePvfFixture.ChangeAfter(source, clearRewards, "[gold card cost table]", 2, 77);
        var clearRewardTokens = source.Tokens(clearRewards);
        int probabilityAt = clearRewardTokens.Select((token, at) => (token, at)).Single(pair => pair.token.Text == "[drop prob]").at + 4;
        BinaryPrimitives.WriteUInt32LittleEndian(changedClearRewards.AsSpan(3 + 5 * probabilityAt), 3333);
        string dungeon = "dungeon/tutorial/tutorial_atslayer.dgn";
        var script = NativePvfFixture.ChangeAfter(source, server, "[escalade tutorial reward]", 3, 3);
        var serverTokens = source.Tokens(server);
        int luckRateAt = serverTokens.Select((token, at) => (token, at)).Single(pair => pair.token.Text == "[luck point]").at + 3;
        BinaryPrimitives.WriteUInt32LittleEndian(script.AsSpan(serverTokens[luckRateAt].SourceOffset + 1), 2500);
        script = NativePvfFixture.ChangeAfter(source, server, "[dungeon difficulty exp bonusrate]", 2,
            BitConverter.SingleToUInt32Bits(2.5f), script);
        script = NativePvfFixture.ChangeAfter(source, server, "[clear rank exp bonusrate]", 5,
            BitConverter.SingleToUInt32Bits(0.4f), script);
        int damageRatioAt = serverTokens.Select((token, at) => (token, at))
            .Single(pair => pair.token.Type == 5 && pair.token.Text == "[damaged equipment ratio]").at + 1;
        script = NativePvfFixture.ChangeTokenType(source, server, serverTokens[damageRatioAt],
            4, BitConverter.SingleToUInt32Bits(25.9f), script);
        int dungeonMultiplierAt = serverTokens.Select((token, at) => (token, at))
            .Single(pair => pair.token.Type == 5 && pair.token.Text == "[drop bonus of dungeon level increase]").at + 2;
        script = NativePvfFixture.ChangeTokenType(source, server, serverTokens[dungeonMultiplierAt],
            4, BitConverter.SingleToUInt32Bits(0.7f), script);
        var replacements = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            [server] = script,
            [includeParent] = NativePvfFixture.ChangeAfter(source, includeParent, "[equipment type]", 2, 1),
            [includeChild] = NativePvfFixture.ChangeToken(source, includeChild, includedInteger, includedInteger.Raw + 1),
            [gloveDrop] = NativePvfFixture.PrependIntegerTag(source, gloveDrop, "[creation rate]", 41),
            [accountCoat] = NativePvfFixture.ChangeAfter(source, accountCoat, "[maximum level]", 1, 50),
            [clearRewards] = changedClearRewards,
            [repairTable] = NativePvfFixture.ChangeTokenType(source, repairTable, repairTokens[repairRate], 2, 1),
            [upgradeTable] = NativePvfFixture.ChangeTokenType(source, upgradeTable, upgradeTokens[firstUpgradeRate], 3, 2),
            [goldLimits] = changedGoldLimits,
            ["etc/itemdropinfo_common.etc"] = NativePvfFixture.ChangeAfter(source,
                "etc/itemdropinfo_common.etc", "[gold drop ref table]", 2, 39),
            [potion] = NativePvfFixture.ChangeAfter(source, potion, "[stack limit]", 1, 9),
            [dungeon] = NativePvfFixture.ChangeAfter(source, dungeon, "[basis level]", 1, 4),
            ["worldmap/Lorien.wdm"] = NativePvfFixture.ChangeAfter(source, "worldmap/Lorien.wdm", "[dungeon]", 1, 3),
            ["dungeon/Act1/Lorien.dgn"] = NativePvfFixture.ChangeAfter(source, "dungeon/Act1/Lorien.dgn", "[minimum required level]", 1, 4),
            ["character/expertjob/alchemist.exj"] = NativePvfFixture.ChangeAfter(source,
                "character/expertjob/alchemist.exj", "[expertness exp]", 1, 300),
            ["n_quest/Handonmyre/SunderLandDark/epic_14_SunderLandDark_gul_1.qst"] = NativePvfFixture.ChangeAfter(source,
                "n_quest/Handonmyre/SunderLandDark/epic_14_SunderLandDark_gul_1.qst", "[depend give item]", 2, 3),
            ["n_quest/behimos/1stBackbone/epic_32_1stBackbone_hiper_1.qst"] = NativePvfFixture.ChangeAfter(source,
                "n_quest/behimos/1stBackbone/epic_32_1stBackbone_hiper_1.qst", "[reward selection int data]", 5, 2),
            [activeSkill.Resource] = changedSkill,
            ["etc/ranksysteminfo.etc"] = NativePvfFixture.ChangeAfter(source, "etc/ranksysteminfo.etc", "[rank grade]", 1, 97),
            [old.Resources.Templates[11].Town.Resource] = NativePvfFixture.ChangeAfter(source,
                old.Resources.Templates[11].Town.Resource, "[exceptional character]", 3, 3),
            [old.Resources.Templates[11].Resource.ToLowerInvariant()] = NativePvfFixture.ChangeAfter(source,
                old.Resources.Templates[11].Resource, "[initial value]", 2, BitConverter.SingleToUInt32Bits(210))
        };
        string actualBoots = NativeItemCatalog.For(source).Get(100260012).Resource;
        byte[] changedBoots = NativePvfFixture.ChangeStringAfter(source, actualBoots, "[attach type]", 1, "[sealing]");
        replacements[actualBoots] = NativePvfFixture.SetIntegerTags(source, actualBoots,
            new Dictionary<string, int> { ["[durability]"] = 31 }, changedBoots);
        replacements[actualBoots] = NativePvfFixture.AppendStringSections(source, actualBoots,
            "[impossible contents]", [["trade"], ["upgrade"]], replacements[actualBoots]);
        byte[] changedPotion = NativePvfFixture.ChangeStringAfter(source, potion, "[attach type]", 1, "[trade limit]", replacements[potion]);
        replacements[potion] = NativePvfFixture.SetIntegerTags(source, potion,
            new Dictionary<string, int> { ["[usable period]"] = 3, ["[trade limit max]"] = 5 }, changedPotion);
        const string ordinaryDungeon = "dungeon/Act1/Lorien.dgn";
        const string quest201 = "n_quest/Handonmyre/SunderLandDark/epic_14_SunderLandDark_gul_1.qst";
        replacements[quest201] = NativePvfFixture.PrependIntegerList(source, quest201, "[clear reward item]",
            [1, -1, 8474, 2, 100, 0], replacements[quest201]);
        string startMapResource = "map/" + NativeCharacterInitialData.Index(source, "map/map.lst")[61022];
        NativePvfFixture.AppendIntegerSetting(source, replacements, server, "[max monster drop per map]", 1);
        replacements[server] = NativePvfFixture.AppendNumericSetting(source, server,
            "[damaged equipment ratio]", 4, BitConverter.SingleToUInt32Bits(50.9f), replacements[server]);
        script = replacements[server];
        NativePvfFixture.AppendIntegerSetting(source, replacements, startMapResource, "[max monster count exception]", 2);
        replacements[ordinaryDungeon] = NativePvfFixture.PrependIntegerList(source, ordinaryDungeon, "[item]",
            [1004, 25, 1055, 75, 0, 50], replacements[ordinaryDungeon]);
        int noFatigueAt = source.Tokens(dungeon).Select((token, at) => (token, at)).Single(pair => pair.token.Text == "[no fatigue]").at;
        byte[] dgnBytes = replacements[dungeon];
        replacements[dungeon] = dgnBytes.Take(2 + 5 * noFatigueAt).Concat(dgnBytes.Skip(2 + 5 * (noFatigueAt + 1))).ToArray();
        int mapSpecAt = source.Tokens(dungeon).Select((token, at) => (token, at))
            .First(pair => pair.token.Text == "[map specification]").at;
        byte[] mapVariant = replacements[dungeon];
        BinaryPrimitives.WriteUInt32LittleEndian(mapVariant.AsSpan(3 + 5 * (mapSpecAt + 3)), 61022);
        byte[] secondCandidate = new byte[5]; secondCandidate[0] = 2;
        BinaryPrimitives.WriteUInt32LittleEndian(secondCandidate.AsSpan(1), 61023);
        int mapInsertAt = 2 + 5 * (mapSpecAt + 4);
        replacements[dungeon] = mapVariant.Take(mapInsertAt).Concat(secondCandidate).Concat(mapVariant.Skip(mapInsertAt)).ToArray();
        int bonusAt = source.Tokens("etc/ranksysteminfo.etc").Select((token, at) => (token, at))
            .First(pair => pair.token.Type == 5 && pair.token.Text == "[dungeon clear time reduction bonus]").at;
        BinaryPrimitives.WriteUInt32LittleEndian(replacements["etc/ranksysteminfo.etc"].AsSpan(3 + 5 * (bonusAt + 4)), 4);
        string update = Path.Combine(directory, "update.pvf"); NativePvfFixture.Write(source, update, replacements);
        File.Move(update, live, true);
        File.Copy(live, update);
        changeSourceAfterParse = () => File.Move(update, live, true);
        long parsesBeforeReplacement = runtime.ParseAttemptCount;
        var syntheticExperience = NativeDungeonEconomySelfTest.CreateSyntheticReference(Path.Combine(directory, "economy"));
        using (var changed = runtime.Acquire())
        {
            Check(changeSourceAfterParse == null && changed.Resources.Generation == 2
                && runtime.ParseAttemptCount == parsesBeforeReplacement + 1,
                "a byte-identical source replacement after parsing still publishes the candidate once");
            long readsAfterReplacement = runtime.ContentHashReadCount;
            using (var same = runtime.Acquire())
                Check(ReferenceEquals(same.Resources, changed.Resources)
                    && runtime.ContentHashReadCount == readsAfterReplacement + (runtime.UsesLocalFileIdentityCache ? 0 : 1),
                    "the published snapshot uses the final stable source identity");
            const int repairItemId = 102000001;
            var repairDefinition = NativeItemCatalog.For(old.Resources.Archive).Get(repairItemId);
            var damaged = NativeItemFactory.Standalone.CreateDefault(repairDefinition, 1, 9) with { Attributes = 0, Durability = 0 };
            using var repairLease = dungeonSession.Acquire();
            var oldRepairRules = NativeTownEconomyRules.For(repairLease.Resources.Archive);
            int beforeRepair = oldRepairRules.RepairPrice(damaged, repairDefinition);
            var changedRepairDefinition = NativeItemCatalog.For(changed.Resources.Archive).Get(repairItemId);
            var newRepairRules = NativeTownEconomyRules.For(changed.Resources.Archive);
            long fullRepair = (long)changedRepairDefinition.RepairPrice * ((long)changedRepairDefinition.Grade + 5) / 10;
            int expectedRepair = (int)((double)fullRepair / changedRepairDefinition.Durability * changedRepairDefinition.Durability * 2);
            Check(repairLease.Resources.Generation == 1 && fullRepair > 0
                && newRepairRules.RepairPrice(damaged, changedRepairDefinition) == expectedRepair
                && beforeRepair < fullRepair && oldRepairRules.RepairPrice(damaged, repairDefinition) == beforeRepair,
                "published repair tables apply the new integer rates while the pinned generation retains its original price");
            var isolatedQuestOwner = original with { State = original.State with { ActiveQuests = [new(0, 201, 1)] } };
            var beforeQuestClear = NativeQuestClearRewards.Generate(isolatedQuestOwner, 1, 0, old.Resources.Archive, new(17, 1));
            var afterQuestClear = NativeQuestClearRewards.Generate(isolatedQuestOwner, 1, 0, changed.Resources.Archive, new(17, 1));
            Check(beforeQuestClear.Items.Length == 0 && afterQuestClear.Items.Single().Item is { ItemId: 8474, Count: 2 }
                && old.Resources.Quests.Find(201)!.ClearRewards.Length == 0 && changed.Resources.Quests.Find(201)!.ClearRewards.Single().Attempts == 2,
                "a real live PVF generation update reaches native quest clear-item generation while old cached quest rules remain unchanged");
            Check(ReferenceEquals(old.Resources.Maps, NativeMapCatalog.For(old.Resources.Archive))
                && ReferenceEquals(changed.Resources.Maps, NativeMapCatalog.For(changed.Resources.Archive))
                && !ReferenceEquals(old.Resources.Maps, changed.Resources.Maps),
                "map readers share one catalog per archive and a published update has a separate catalog");
            Check(changed.Resources.Tutorial.KillRules.MaximumOrdinaryDropsPerMap == 1
                && changed.Resources.Tutorial.KillRules.MaximumForMap(61022) == 2
                && changed.Resources.Tutorial.KillRules.MaximumForMap(61023) == 1,
                "real PVF map exceptions override the updated global ordinary-kill limit while other tutorial maps use that generation's global limit");
            var oldKills = new TutorialRun(old.Resources.Tutorial, 4000,
                monsterDrops: NativeTutorialMonsterDropGenerator.For(old.Resources.Archive));
            var newKills = new TutorialRun(changed.Resources.Tutorial, 4000,
                monsterDrops: NativeTutorialMonsterDropGenerator.For(changed.Resources.Archive));
            oldKills.FinishLoading(); newKills.FinishLoading();
            foreach (var killRun in new[] { oldKills, newKills })
                foreach (ushort uid in killRun.Current.Monsters.Where(pair => pair.Value.Team == 100).Select(pair => pair.Key).ToArray())
                    Check(killRun.TryKill(new(uid, 0, 0, 0, 0, 0, 0, 0), out _), "record actual start-room enemies using pinned kill rules");
            Check(oldKills.Kills.TotalKills == 2 && newKills.Kills.TotalKills == 2 && newKills.Kills.AcceptedOrdinaryKills == 2
                && old.Resources.Tutorial.KillRules.MaximumOrdinaryDropsPerMap != 1,
                "actual room kills retain old-generation limits and consume the new map-specific override without issuing an inventory reward");
            var expContext = new NativeClearExpContext(10, 1, 1, 1, 1, 0, false);
            Check(old.Resources.Economy.BaseClearExperience(old.Resources.Dungeons.Get(1), syntheticExperience, expContext) == 1020
                && changed.Resources.Economy.BaseClearExperience(changed.Resources.Dungeons.Get(1), syntheticExperience, expContext) == 1500
                && old.Resources.Economy.RankBonus(4) == 0.2f && changed.Resources.Economy.RankBonus(4) == 0.4f,
                "actual encrypted server-parameter edits refresh the EXP calculator and rank rate while a retained run keeps its old weights");
            var goldContext = new NativeClearGoldContext(1, 1, 0, -1, 10, 2, 1);
            Check(old.Resources.ClearRewards.GoldRanges[1].Base == 19 && changed.Resources.ClearRewards.GoldRanges[1].Base == 39
                && old.Resources.Economy.GenerateClearGold(old.Resources.ClearRewards, goldContext with { RankBonusIndex = 4 }, new(1)).Single() == 26
                && changed.Resources.Economy.GenerateClearGold(changed.Resources.ClearRewards, goldContext, new(1)).Single() == 38
                && old.Resources.Economy.GenerateClearGold(changed.Resources.ClearRewards, goldContext with { RankBonusIndex = 4 }, new(1)).Single() == 55,
                "actual common gold-table edits reach both native multiplier stages independently of changed rank weights and preserve the old generation");
            Check(changed.Resources.Generation == 2 && changed.Resources.TutorialRewards.ForFlag(38).Single().Count == 3
                && changed.Resources.Tutorial.Monsters.Values.SelectMany(monsters => monsters).All(monster => monster.Level == 4)
                && NativeItemCatalog.For(changed.Resources.Archive).Get(8474).StackLimit == 9,
                "one live archive update changes reward quantity, item stack limit and monster basis level together");
            var oldFactory = new NativeItemFactory(17, 1); var newFactory = new NativeItemFactory(17, 1);
            var oldBoots = oldFactory.CreateDefault(NativeItemCatalog.For(old.Resources.Archive).Get(100260012), 1, 9);
            var newBoots = newFactory.CreateDefault(NativeItemCatalog.For(changed.Resources.Archive).Get(100260012), 1, 9);
            var oldPotion = oldFactory.CreateDefault(NativeItemCatalog.For(old.Resources.Archive).Get(8474), 1, 3);
            var newPotion = newFactory.CreateDefault(NativeItemCatalog.For(changed.Resources.Archive).Get(8474), 1, 3);
            Check(oldBoots.AdditionalInfo == newBoots.AdditionalInfo && oldBoots.Durability == 20 && newBoots.Durability == 31
                && oldBoots.SealState == 0 && newBoots.SealState == 1
                && oldPotion.Durability == 0 && newPotion.Durability != 0 && newPotion.Attributes == 160,
                "real PVF endurance/sealing/period/trade-limit edits reach default item creation while equal isolated random inputs retain the same gear seed");
            var changedCatalog = NativeItemCatalog.For(changed.Resources.Archive);
            Check(!NativeItemCatalog.For(old.Resources.Archive).Get(100260012).ImpossibleUpgrade
                && NativeItemCatalog.For(old.Resources.Archive).Get(100260012).CanNormalUpgrade
                && changedCatalog.Get(100260012).ImpossibleUpgrade && !changedCatalog.Get(100260012).CanNormalUpgrade,
                "repeated actual EQU impossible-contents blocks accumulate a later upgrade prohibition without changing the retained catalog");
            var changedFarming = NativeItemFarmingRules.For(changed.Resources.Archive);
            var oldMonsterFactory = new NativeItemFactory(17, 1);
            var newMonsterFactory = new NativeItemFactory(17, 1);
            var oldMonsterGear = oldMonsterFactory.CreateMonsterEquipment(oldDamagePrototype, 0, 23207, 0,
                oldFarming.DamagedEquipmentRatio);
            var newMonsterGear = newMonsterFactory.CreateMonsterEquipment(changedCatalog.Get(12400), 0, 23207, 0,
                changedFarming.DamagedEquipmentRatio);
            // This actual free leather prototype has endurance27. Seed1 consumes
            // make_item's first libc value, then the inclusive damage draw is77.
            var changedServerTokens = changed.Resources.Archive.Tokens(server);
            var changedRatioRows = changedServerTokens.Select((token, at) => (token, at))
                .Where(pair => pair.token.Type == 5 && pair.token.Text == "[damaged equipment ratio]")
                .Select(pair => changedServerTokens[pair.at + 1]).ToArray();
            Check(oldFarming.DamagedEquipmentRatio == 100 && changedFarming.DamagedEquipmentRatio == 50
                && changedRatioRows.Length == 2 && changedRatioRows[0].EncodedType == 4 && changedRatioRows[0].Float == 25.9f
                && changedRatioRows[1].EncodedType == 4 && changedRatioRows[1].Float == 50.9f
                && oldMonsterGear.Durability == 27 && newMonsterGear.Durability == 16
                && oldMonsterGear.AdditionalInfo == newMonsterGear.AdditionalInfo
                && oldMonsterFactory.Random.NextInt31() == 1714636915
                && newMonsterFactory.Random.NextInt31() == 1714636915,
                "encrypted repeated float ratio sections use the last value with native ScanInt truncation for type1 creation while old rules retain full endurance");
            uint gradeDrawLimit = 0; int gradeDrawCalls = 0;
            int updatedGrade = changedFarming.GenerateEquipmentGrade(20, limit =>
            { gradeDrawCalls++; gradeDrawLimit = limit; return 700; });
            Check(oldFarming.DungeonMultiplier(20) == 0.4f && changedFarming.DungeonMultiplier(20) == 0.7f
                && oldFarming.GenerateEquipmentGrade(20, 400) == 23207
                && oldFarming.GenerateEquipmentGrade(20, 401) == 4006
                && changedFarming.GenerateEquipmentGrade(20, 699) == 23207
                && updatedGrade == 4006 && gradeDrawCalls == 1 && gradeDrawLimit == 4699,
                "a real multiplier update uses the native double-promoted 699 weight and inclusive 700 boundary through the RNG owner while old weights stay cached");
            var isolatedLuckContext = new NativeLuckContext([0], 0, 0);
            Check(old.Resources.Luck.PointRate(0) == 3000 && changed.Resources.Luck.PointRate(0) == 2500
                && old.Resources.Luck.SelectRarity(old.Resources.ClearRewards.RarityThresholds, 987000, 2, isolatedLuckContext) == 2
                && changed.Resources.Luck.SelectRarity(changed.Resources.ClearRewards.RarityThresholds, 987000, 2, isolatedLuckContext) == 1,
                "the same isolated participant/draw follows edited PVF luck thresholds while the retained generation keeps its old rarity result");
            var oldRarePool = old.Resources.ItemDrops.ClearPool(2, 2, 20);
            var newMagicPool = changed.Resources.ItemDrops.ClearPool(2, 1, 20);
            var oldItemDraws = new NativeClearRewardSelfTest.ScriptedDraws((1, 10000, 0), (0, 10000, 0),
                (2, 10000, 100), (3, 1000000, 987000), (-1, oldRarePool.TotalWeight, 0));
            var newItemDraws = new NativeClearRewardSelfTest.ScriptedDraws((1, 10000, 0), (0, 10000, 0),
                (2, 10000, 100), (3, 1000000, 987000), (-1, newMagicPool.TotalWeight, 0));
            var isolatedItemContext = new NativeClearItemContext(20, 0, "default", 100, 1, 0, isolatedLuckContext);
            var oldGenerated = old.Resources.CreateClearRewardGenerator(oldItemDraws).GenerateItem(old.Resources.Dungeons.Get(1), isolatedItemContext);
            var newGenerated = changed.Resources.CreateClearRewardGenerator(newItemDraws).GenerateItem(changed.Resources.Dungeons.Get(1), isolatedItemContext);
            Check(oldGenerated is { Rarity: 2 } && newGenerated is { Rarity: 1 }
                && oldGenerated.ItemId != newGenerated.ItemId && oldItemDraws.Completed && newItemDraws.Completed,
                "complete native item selection changes the requested prototype after a real PVF luck edit under the same isolated random inputs");
            Check(old.Resources.Dungeons.Get(1).SpecifiedClearItem(24) == -2
                && changed.Resources.Dungeons.Get(1).SpecifiedClearItem(24) == 1004
                && changed.Resources.Dungeons.Get(1).SpecifiedClearItem(25) == 1055
                && changed.Resources.Dungeons.Get(1).SpecifiedClearItem(100) == -2,
                "an actual encrypted DGN item-list addition updates the native specified-item selector without fabricating an inventory grant");
            var oldSpecifiedDraws = new NativeClearRewardSelfTest.ScriptedDraws((1, 10000, 10000), (4, 100, 24));
            var newSpecifiedDraws = new NativeClearRewardSelfTest.ScriptedDraws((1, 10000, 10000), (4, 100, 24));
            Check(old.Resources.CreateClearRewardGenerator(oldSpecifiedDraws).GenerateItem(old.Resources.Dungeons.Get(1), isolatedItemContext) == null
                && changed.Resources.CreateClearRewardGenerator(newSpecifiedDraws).GenerateItem(changed.Resources.Dungeons.Get(1), isolatedItemContext)
                    is { ItemId: 1004, Specified: true }
                && oldSpecifiedDraws.Completed && newSpecifiedDraws.Completed,
                "new DGN specified-item settings reach the actual generation-request owner while the pinned old owner remains empty");
            var updatedParent = changed.Resources.Archive.Tokens(includeParent);
            var updatedInteger = updatedParent.Single(token => token.SourcePath == includeChild && token.SourceOffset == includedInteger.SourceOffset);
            Check(updatedInteger.Raw == includedInteger.Raw + 1
                && old.Resources.Archive.Tokens(includeParent).Single(token => token.SourcePath == includeChild
                    && token.SourceOffset == includedInteger.SourceOffset).Raw == includedInteger.Raw
                && updatedParent.Last(token => token.SourcePath == includeParent).Integer == 1
                && originalParent.Last(token => token.SourcePath == includeParent).Integer == 0,
                "an edited include changes new-generation expansion while old cached children and parent tail values remain isolated");
            var updatedDropPool = changed.Resources.ItemDrops.ClearPool(2, 1, 20);
            int gloveRow = updatedDropPool.Rows.Select((row, at) => (row, at)).Single(pair => pair.row.Item.Id == 30201).at;
            uint preceding = gloveRow == 0 ? 0 : updatedDropPool.Rows[gloveRow - 1].CumulativeWeight;
            Check(updatedDropPool.TotalWeight == oldDropPool.TotalWeight + 41
                && updatedDropPool.Rows.Count == oldDropPool.Rows.Count + 1
                && updatedDropPool.AtInclusiveDraw(preceding + 1)?.Id == 30201
                && !oldDropPool.Rows.Any(row => row.Item.Id == 30201),
                "a real encrypted PVF creation-rate edit rebuilds the weighted item pool and selection without changing the retained old pool");
            var higherLevelContext = original.Character with { Level = 60 }; // isolated eligibility calculation only
            Check(NativeItemCatalog.For(old.Resources.Archive).Get(10194).CanEquip(higherLevelContext, 13, original.State)
                && !NativeItemCatalog.For(changed.Resources.Archive).Get(10194).CanEquip(higherLevelContext, 13, original.State)
                && NativeItemCatalog.For(changed.Resources.Archive).Get(10194).MaximumLevel == 50,
                "an explicit PVF maximum-level edit overrides the EXE default and governs equipment without changing the retained reader");
            Check(old.Resources.WorldMaps.Maps[1].HasDungeon(1) && !old.Resources.WorldMaps.Maps[1].HasDungeon(3)
                && !changed.Resources.WorldMaps.Maps[1].HasDungeon(1) && changed.Resources.WorldMaps.Maps[1].HasDungeon(3)
                && old.Resources.Dungeons.Get(1).MinimumRequiredLevel == 1 && changed.Resources.Dungeons.Get(1).MinimumRequiredLevel == 4,
                "real world-map membership and dungeon admission edits refresh together without overwriting a retained generation");
            Check(old.Resources.ClearRewards.GoldCardCommission(1) == 100 && changed.Resources.ClearRewards.GoldCardCommission(1) == 77
                && old.Resources.ClearRewards.DropProbabilities["default"][0].Probability == 9000
                && changed.Resources.ClearRewards.DropProbabilities["default"][0].Probability == 3333,
                "card costs and level-specific reward probabilities follow real archive edits without resetting the selected generation");
            Check(changed.Resources.Tutorial.Maps[(1, 0)].SequenceEqual(new[] { 61022, 61023 }),
                "PVF map specifications retain every candidate instead of assuming three-integer rows");
            Check(old.Resources.Towns.Towns[17].CheckEntry(original) == 0
                && changed.Resources.Towns.Towns[17].CheckEntry(original) == 8,
                "edited job-specific town permission rules apply to current readers without leaking into a selected dungeon generation");
            Check(old.Resources.ExpertJobs.Level(40, 2, 250) == 2 && changed.Resources.ExpertJobs.Level(40, 2, 250) == 1,
                "professional levels follow updated PVF experience thresholds without a persisted derived level");
            Check(old.Resources.Ranks.GradeScore(98) == 90 && changed.Resources.Ranks.GradeScore(98) == 97
                && old.Resources.Ranks.TimeBonus(139000, 124000) == 0 && changed.Resources.Ranks.TimeBonus(139000, 124000) == 4,
                "rank thresholds and time bonuses reload from real PVF edits while selected old-generation rules remain intact");
            var updatedQuest = changed.Resources.Quests.Find(201)!;
            Check(old.Resources.Quests.Find(201)!.GivenItems[1] == 1 && updatedQuest.GivenItems[1] == 3
                && LocalStore.MissingQuestDependItems(original.State, updatedQuest.GivenItems,
                    NativeItemCatalog.For(changed.Resources.Archive)).Single() == (3080, 3),
                "a saved PVF dependency quantity changes the actual inventory grant plan without editing server code");
            var sword = original.Character with { Job = 0 };
            Check(old.Resources.Quests.Find(28)!.SelectableRewards.First(item => item.Matches(sword)).Count == 1
                && changed.Resources.Quests.Find(28)!.SelectableRewards.First(item => item.Matches(sword)).Count == 2,
                "typed job-specific selectable rewards also refresh as one immutable PVF generation");
            var run = new TutorialRun(changed.Resources.Tutorial, 1000,
                monsterDrops: NativeTutorialMonsterDropGenerator.For(changed.Resources.Archive));
            run.FinishLoading();
            foreach (ushort enemy in run.Current.Monsters.Where(pair => pair.Value.Team == 100).Select(pair => pair.Key).ToArray())
                Check(run.TryKill(new Native85Server.Protocol.TutorialDieMonsterRequest(enemy, 0, 0, 0, 0, 0, 0, 0), out _),
                    "clear the actual start-room enemies before a map transition");
            Check(run.Move(new Native85Server.Protocol.TutorialMoveMapRequest(1, 0, 0)) == 0 && run.Current.MapId == 61023,
                "the production map selector skips a candidate whose PVF entrance does not accept the native invade direction");
            using var pinned = dungeonSession.Acquire();
            Check(pinned.Resources.Generation == 1 && pinned.Resources.Tutorial.BasisLevel == 1
                && pinned.Resources.TutorialRewards.ForFlag(38).Single().Count == 1,
                "a selected dungeon keeps its maps, monster rules and rewards on one generation while the world refreshes");
            Check(old.Resources.TutorialRewards.ForFlag(38).Single().Count == 1
                && NativeItemCatalog.For(old.Resources.Archive).Get(8474).StackLimit == 1000 && File.Exists(oldPath),
                "an in-flight lease remains a complete immutable old generation");
            var reloaded = store.LoadCharacter(account.Id, character.Id, changed.Resources.Templates[11], changed.Resources.Archive);
            Check(BinaryPrimitives.ReadUInt32LittleEndian(original.State.Stats) == 1700
                && BinaryPrimitives.ReadUInt32LittleEndian(reloaded.State.Stats) == 2100
                && reloaded.State.Items.SequenceEqual(original.State.Items) && reloaded.Character.Id == original.Character.Id,
                "existing character derives updated PVF stats while retaining its real identity and owned inventory");
            byte activeSlot = original.State.Skills.Single(skill => skill.Id == activeSkill.Id).Slot;
            byte emptyQuick = checked((byte)Enumerable.Range(0, 6).Concat(Enumerable.Range(198, 6))
                .First(slot => !original.State.Skills.Any(skill => skill.Slot == slot)));
            Check(old.Resources.Skills.Get(11, activeSkill.Id).Active && !changed.Resources.Skills.Get(11, activeSkill.Id).Active
                && store.MoveSkillSlots(account.Id, character.Id, changed.Resources.Templates[11], changed.Resources.Archive,
                    new Native85Server.Protocol.SkillMoveRequest(0, activeSlot, emptyQuick)).Error == 19,
                "a changed PVF skill type immediately governs the real slot-move owner while the retained old reader stays unchanged");
            Check(old.Resources.Skills.Get(11, activeSkill.Id).Learning.Cost(1, 2, 0, 0) == 15
                && changed.Resources.Skills.Get(11, activeSkill.Id).Learning.Cost(1, 2, 0, 0) == 7
                && changed.Resources.Skills.Get(11, activeSkill.Id).Learning.Cost(1, 3, 0, 0) == 14,
                "a real PVF cost edit refreshes the native padded point table without leaking into the retained old generation");
            var charged = store.ConsumeDungeonFatigue(account.Id, character.Id, changed.Resources.Templates[11],
                changed.Resources.Archive, changed.Resources.Tutorial);
            Check(!changed.Resources.Tutorial.NoFatigue && charged.State.Fatigue == 1 && charged.State.UsedFatigue == 1,
                "removing the PVF no-fatigue marker changes the actual persistent dungeon-entry charge");
            var awarded = store.SetTutorialFlag(account.Id, character.Id, 38, changed.Resources.TutorialRewards, 1);
            Check(awarded.State.Items.Single(item => item.ItemId == 8474).Count == 3
                && awarded.State.Items.Single(item => item.ItemId == 8474).StackLimit == 9
                && awarded.RewardItems!.Single().Count == 3, "production reward persistence uses the updated PVF values");
            var goldPickup = store.PickupMonsterGold(account.Id, character.Id, changed.Resources.Templates[11],
                changed.Resources.Archive, 3000);
            Check(goldPickup.Error == 0 && goldPickup.Gained == 2001 && goldPickup.Loaded.State.Money == 2001
                && NativeGoldLimits.Load(pinned.Resources.Archive).AtLevel(1) == 100000,
                "gold pickup uses the truncated PVF amount within the native 100-pair block while pinned readers retain the old limit");
        }
        old.Dispose();
        Check(File.Exists(oldPath), "a dungeon lease retains its generation after the original request ends");
        Parallel.For(0, 16, _ =>
        {
            using var request = dungeonSession.Acquire();
            Check(request.Resources.Generation == 1 && request.Resources.Archive.Tokens(dungeon).Count > 0,
                "concurrent requests read the retained dungeon archive");
        });
        holdCleanup = true;
        try
        {
            dungeonSession.LeaveDungeon();
            using var refreshed = dungeonSession.Acquire();
            Check(refreshed.Resources.Generation == 2 && File.Exists(refreshed.Resources.Archive.Path)
                && File.Exists(oldPath) && runtime.DeferredSnapshotCleanupCount == 1,
                "archive close failure after release leaves the active snapshot intact");
        }
        finally { holdCleanup = false; }
        using (var refreshed = dungeonSession.Acquire())
            Check(refreshed.Resources.Generation == 2 && !File.Exists(oldPath),
                "the next acquisition reclaims the retired snapshot");
        long length = new FileInfo(live).Length;
        DateTime modified = File.GetLastWriteTimeUtc(live);
        DateTime created = File.GetCreationTimeUtc(live);
        // Preserve size and timestamp to ensure the directory/header revision
        // detects real edits instead of relying only on file metadata.
        int rewardAt = source.Tokens(server).Select((token, at) => (token, at))
            .Single(pair => pair.token.Text == "[escalade tutorial reward]").at;
        BinaryPrimitives.WriteUInt32LittleEndian(script.AsSpan(3 + 5 * (rewardAt + 3)), 5);
        NativePvfFixture.Write(source, update, replacements);
        File.SetCreationTimeUtc(update, created);
        File.SetLastWriteTimeUtc(update, modified);
        File.Move(update, live, true);
        Check(new FileInfo(live).Length == length && File.GetCreationTimeUtc(live) == created
            && File.GetLastWriteTimeUtc(live) == modified, "replacement preserves size, creation and write timestamps");
        string racingUpdate = Path.Combine(directory, "racing-update.pvf");
        File.WriteAllBytes(racingUpdate, [0]);
        changeSourceAfterParse = () =>
        {
            File.Move(live, update);
            File.Move(racingUpdate, live);
        };
        bool rejectedRacingUpdate = false;
        try { using var unexpected = runtime.Acquire(); }
        catch (InvalidDataException error)
        { rejectedRacingUpdate = error.Message.Contains("解析期间再次改变", StringComparison.Ordinal); }
        Check(changeSourceAfterParse == null && rejectedRacingUpdate,
            "a different source digest after parsing prevents candidate publication");
        File.Move(update, live, true);
        using (var third = runtime.Acquire())
        {
            Check(third.Resources.Generation == 3 && third.Resources.TutorialRewards.ForFlag(38).Single().Count == 5,
                "an edited archive with preserved length and timestamp invalidates all related cached readers");
            Check(third.Resources.Tutorial.StartMaps.SequenceEqual(new[] { 61022 }), "start map is discovered from PVF dungeon/greed/start-area ownership");
        }
        using var fallback = new NativePvfRuntime(live, forceContentHashForTest: true,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        using (var first = fallback.Acquire())
            Check(first.Resources.TutorialRewards.ForFlag(38).Single().Count == 5,
                "fallback independently reads the latest resources");
        long fallbackReads = fallback.ContentHashReadCount;
        using (var same = fallback.Acquire())
            Check(!fallback.UsesLocalFileIdentityCache && fallback.ContentHashReadCount == fallbackReads + 1,
                "fallback proves freshness by hashing every acquisition");
        // Alter a referenced .mob past the directory, preserving both metadata
        // and the entire first 4096 bytes. Header-only revision detection misses
        // this actual in-place edit and incorrectly serves stale game rules.
        byte[] header = new byte[4096];
        using (var read = File.OpenRead(live)) read.ReadExactly(header);
        string monster = old.Resources.Tutorial.MonsterResources.Values.First();
        long corruptAt;
        byte originalByte;
        using (var write = new FileStream(live, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new BinaryReader(write))
        {
            uint guidLength = reader.ReadUInt32();
            write.Position += guidLength + 4;
            uint treeLength = reader.ReadUInt32();
            corruptAt = write.Position + 8 + treeLength + source.Entries[monster].Offset;
            write.Position = corruptAt;
            originalByte = reader.ReadByte();
            write.Position = corruptAt;
            write.WriteByte((byte)(originalByte ^ 1));
        }
        File.SetLastWriteTimeUtc(live, modified);
        using (var read = File.OpenRead(live))
        {
            byte[] unchangedHeader = new byte[4096]; read.ReadExactly(unchangedHeader);
            Check(header.SequenceEqual(unchangedHeader) && new FileInfo(live).Length == length,
                "body-only corruption preserves the complete old header and size");
        }
        bool rejectedBody = false;
        try { using var stale = runtime.Acquire(); }
        catch (InvalidDataException) { rejectedBody = true; }
        Check(rejectedBody, "the next acquisition rejects a corrupted referenced entry with unchanged size and timestamps");
        using (var write = new FileStream(live, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        { write.Position = corruptAt; write.WriteByte(originalByte); }
        File.SetLastWriteTimeUtc(live, modified);
        using (var repairedBody = runtime.Acquire())
            Check(repairedBody.Resources.Generation == 3, "repairing an in-place body edit restores the valid current generation");
        File.WriteAllBytes(update, [0]); File.Move(update, live, true);
        RejectCandidate("原生 PVF 数据被截断");
        NativePvfFixture.Write(source, update, replacements); File.Move(update, live, true);
        using (var repaired = runtime.Acquire())
            Check(repaired.Resources.Generation == 3, "byte-identical restoration recovers without a duplicate generation");
        const string shopRestrictions = "etc/newcashshop_restrict.etc";
        // All tokens and CRCs are valid. Reject the business date before publication.
        var restrictionTokens = source.Tokens(shopRestrictions);
        int restrictionStart = Enumerable.Range(0, restrictionTokens.Count)
            .First(index => restrictionTokens[index].Text is "[account restrict]" or "[character restrict]"
                && index + 5 < restrictionTokens.Count && restrictionTokens[index + 5].Type == 2);
        var invalidDate = NativePvfFixture.ChangeToken(source, shopRestrictions,
            restrictionTokens[restrictionStart + 5], 13);
        NativePvfFixture.Write(source, update, new Dictionary<string, byte[]>
        {
            [shopRestrictions] = invalidDate
        });
        File.Move(update, live, true);
        bool refusedShop = false;
        try { using var rejected = runtime.Acquire(); }
        catch (InvalidDataException error) { refusedShop = error.InnerException is ArgumentOutOfRangeException; }
        Check(refusedShop, "malformed checkout configuration prevents candidate publication");
        long parsesBeforeRetry = runtime.ParseAttemptCount;
        bool refusedAgain = false;
        try { using var rejected = runtime.Acquire(); }
        catch (InvalidDataException) { refusedAgain = true; }
        Check(refusedAgain && runtime.ParseAttemptCount == parsesBeforeRetry,
            "repeated requests reject identical malformed content without parsing it again");
        byte[]? utcUnderflow = null;
        uint[] underflowDate = [1, 1, 1, 0];
        for (int part = 0; part < underflowDate.Length; part++)
            utcUnderflow = NativePvfFixture.ChangeToken(source, shopRestrictions,
                restrictionTokens[restrictionStart + 4 + part], underflowDate[part], utcUnderflow);
        RejectConfiguration(shopRestrictions, utcUnderflow!, "商城商品");
        const string questParameters = "n_quest/questparameter.etc";
        const string characterList = "character/character.lst";
        const string emoticonList = "chatemoticon/chatemoticon.lst";
        string characterScript = CharacterTemplates.Load(source)[11].Resource;
        var characterTokens = source.Tokens(characterScript);
        int initialAt = NativePvfSections.FindUnique(characterTokens, characterScript, "[initial value]");
        const string missingCharacterScript = "character/[initial value]";
        Check(!source.Entries.ContainsKey(missingCharacterScript), "missing script fixture has no matching archive entry");
        NativePvfFixture.Write(source, update, new Dictionary<string, byte[]>
        {
            [characterList] = NativePvfFixture.ChangeToken(source, characterList,
                source.Tokens(characterList)[1], characterTokens[initialAt].Raw)
        });
        File.Move(update, live, true);
        RejectCandidate(missingCharacterScript);
        var initialStats = characterTokens.Skip(initialAt + 1)
            .TakeWhile(token => token.Type != 5 || token.Text?.StartsWith("[growtype ", StringComparison.Ordinal) != true)
            .ToArray();
        int hpAt = NativePvfSections.FindUnique(initialStats, characterScript, "[HP MAX]") + 1;
        int awakeningGrant = Enumerable.Range(initialAt + initialStats.Length + 1,
                characterTokens.Count - initialAt - initialStats.Length - 2)
            .First(index => characterTokens[index].Type == 5 && characterTokens[index].Text == "[awakening skill]"
                && characterTokens[index + 1].Type == 2);
        var weightTokens = source.Tokens(server);
        int rarityStart = NativePvfSections.FindUnique(weightTokens, server, "[drop upgrade rarity]");
        int weightStart = Enumerable.Range(rarityStart + 1, weightTokens.Count - rarityStart - 1)
            .First(index => index + 4 < weightTokens.Count && weightTokens[index].Type is 6 or 7
                && Enumerable.Range(index + 1, 4).All(field => weightTokens[field].Type == 2));
        byte[] oversizedWeights = NativePvfFixture.ChangeToken(source, server, weightTokens[weightStart + 2], int.MaxValue);
        oversizedWeights = NativePvfFixture.ChangeToken(source, server, weightTokens[weightStart + 4], 1, oversizedWeights);
        RejectConfiguration(characterList,
            NativePvfFixture.ChangeToken(source, characterList, source.Tokens(characterList)[0], 256), "256");
        RejectConfiguration(characterScript,
            NativePvfFixture.ChangeTokenType(source, characterScript, initialStats[hpAt], 2, 300000000), "[HP MAX]");
        RejectConfiguration(characterScript,
            NativePvfFixture.ChangeToken(source, characterScript, characterTokens[awakeningGrant + 1], 256), "[awakening skill]");
        const byte enhancedSkillId = 210;
        Check(!old.Resources.Templates[11].Skills.Any(skill => skill.Id == enhancedSkillId),
            "prerequisite fixture uses a non-starter skill");
        var enhancedSkill = old.Resources.Skills.Get(11, enhancedSkillId);
        var jobSkillLists = NativeCharacterInitialData.Index(source, "skill/skilllist.lst");
        var jobSkills = NativeCharacterInitialData.Index(source, "skill/" + jobSkillLists[11]);
        int unknownPrerequisite = Enumerable.Range(1, byte.MaxValue).First(id => !jobSkills.ContainsKey(id));
        RejectConfiguration(enhancedSkill.Resource,
            NativePvfFixture.ChangeAfter(source, enhancedSkill.Resource, "[pre required skill]", 1, (uint)unknownPrerequisite),
            $"前置技能 {unknownPrerequisite}");
        RejectConfiguration(questParameters,
            NativePvfFixture.AppendNumericSetting(source, questParameters, "[difficulty]", 2, 0), "[difficulty]");
        RejectConfiguration(goldLimits, NativePvfFixture.ChangeTokenType(source, goldLimits,
            limitTokens[limitStart + 1], 4, BitConverter.SingleToUInt32Bits(float.NaN)), goldLimitSection);
        RejectConfiguration(upgradeTable, NativePvfFixture.ChangeTokenType(source, upgradeTable,
            upgradeTokens[firstUpgradeRate], 4, BitConverter.SingleToUInt32Bits(float.NaN)), upgradeRepairTag);
        RejectConfiguration(server, oversizedWeights, "权重总和");
        RejectConfiguration(emoticonList,
            NativePvfFixture.ChangeToken(source, emoticonList, source.Tokens(emoticonList)[0], 65536), "65536");
        var startMapTokens = source.Tokens(startMapResource);
        int monsterAt = NativePvfSections.FindUnique(startMapTokens, startMapResource, "[monster]") + 1;
        var firstMonster = startMapTokens[monsterAt];
        var nextMonster = startMapTokens[monsterAt + 10];
        Check(firstMonster.SourcePath == startMapResource && nextMonster.SourcePath == startMapResource
            && nextMonster.SourceOffset - firstMonster.SourceOffset == 50,
            "monster count fixture uses one complete inline record");
        byte[] originalMap = source.Read(startMapResource);
        byte[] monsterRow = originalMap[firstMonster.SourceOffset..nextMonster.SourceOffset];
        byte[] oversizedMap = [..originalMap.AsSpan(0, firstMonster.SourceOffset),
            ..Enumerable.Repeat(monsterRow, byte.MaxValue + 1).SelectMany(row => row),
            ..originalMap.AsSpan(nextMonster.SourceOffset)];
        RejectConfiguration(startMapResource, oversizedMap, "START_MAP monster count limit");

        void RejectConfiguration(string resource, byte[] content, string diagnostic)
        {
            NativePvfFixture.Write(source, update, new Dictionary<string, byte[]> { [resource] = content });
            File.Move(update, live, true);
            RejectCandidate(resource, diagnostic);
        }

        void RejectCandidate(string context, string? diagnostic = null)
        {
            long before = runtime.ParseAttemptCount;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                string? reason = null;
                try { using var unexpected = runtime.Acquire(); }
                catch (InvalidDataException error) { reason = error.Message; }
                Check(reason != null && reason.Contains(context, StringComparison.OrdinalIgnoreCase)
                    && (diagnostic == null || reason.Contains(diagnostic, StringComparison.Ordinal))
                    && runtime.ParseAttemptCount == before + 1,
                    $"reject and remember the invalid configuration for {context}, reason: {reason ?? "candidate accepted"}");
            }
        }
        NativePvfFixture.Write(source, update, replacements);
        File.Move(update, live, true);
        string activeSnapshot;
        using (var recoveredShop = runtime.Acquire())
        {
            Check(recoveredShop.Resources.Generation == 3, "repairing checkout configuration restores the last valid content");
            activeSnapshot = recoveredShop.Resources.Archive.Path;
        }
        holdCleanup = true;
        try
        {
            runtime.Dispose();
            Check(runtime.DeferredSnapshotCleanupCount == 1 && File.Exists(activeSnapshot),
                "shutdown retains ownership when its archive has not closed");
        }
        finally { holdCleanup = false; }
        runtime.Dispose();
        Check(runtime.DeferredSnapshotCleanupCount == 0 && !File.Exists(activeSnapshot),
            "shutdown retries the archive close and then deletes the snapshot");
        File.Delete(live);
        Console.WriteLine("PASS live PVF generations, real encrypted archive mutation, cache invalidation, old-reader isolation and invalid-update rejection");
        VerifyNestedIncludes(source, Path.Combine(directory, "nested-includes.pvf"));
        NativeChannelReadinessSelfTest.Run(source, Path.Combine(directory, "channel-readiness")).GetAwaiter().GetResult();
    }

    private static void VerifySnapshotDirectoryOwnership(NativePvfArchive source, string directory)
    {
        Directory.CreateDirectory(directory);
        string root = Path.Combine(directory, "native85-pvf-runtime");
        Directory.CreateDirectory(root);
        string live = Path.Combine(directory, "Script.pvf");
        NativePvfFixture.Write(source, live, new Dictionary<string, byte[]>());

        string abandonedDirectory = MakeOwnedDirectory(root);
        string abandonedSnapshot = Path.Combine(abandonedDirectory, "snapshot-" + Guid.NewGuid().ToString("N") + ".pvf");
        File.WriteAllBytes(abandonedSnapshot, [1, 2, 3]);

        string preservedDirectory = MakeOwnedDirectory(root);
        string preservedSnapshot = Path.Combine(preservedDirectory, "snapshot-" + Guid.NewGuid().ToString("N") + ".pvf");
        string unknownFile = Path.Combine(preservedDirectory, "operator-note.txt");
        File.WriteAllBytes(preservedSnapshot, [4, 5, 6]);
        File.WriteAllText(unknownFile, "keep");
        string unownedDirectory = Path.Combine(root, "instance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(unownedDirectory);
        string unownedFile = Path.Combine(unownedDirectory, "operator-data.pvf");
        File.WriteAllBytes(unownedFile, [7, 8, 9]);
        string legacyFlatSnapshot = Path.Combine(root, "native85-pvf-" + Guid.NewGuid().ToString("N") + ".pvf");
        File.WriteAllBytes(legacyFlatSnapshot, [10, 11, 12]);

        using var first = new NativePvfRuntime(live, snapshotTempRootForTest: root);
        using var firstReader = first.Acquire();
        string firstDirectory = Directory.GetParent(firstReader.Resources.Archive.Path)!.FullName;
        Check(File.Exists(firstReader.Resources.Archive.Path), "the first runtime owns its active snapshot");
        if (OperatingSystem.IsWindows())
        {
            Check(!File.Exists(abandonedSnapshot) && !Directory.Exists(abandonedDirectory),
                "a later runtime reclaims only a stale instance with a valid released owner lock");
            Check(!File.Exists(preservedSnapshot) && File.Exists(unknownFile) && Directory.Exists(preservedDirectory),
                "an abandoned owner loses only its named snapshot while unknown data remains");
            Check(File.Exists(unownedFile), "a directory without a valid ownership record is untouched");
        }
        Check(File.Exists(legacyFlatSnapshot), "legacy flat temporary snapshots are never swept");

        using var second = new NativePvfRuntime(live, snapshotTempRootForTest: root);
        using var secondReader = second.Acquire();
        string secondSnapshot = secondReader.Resources.Archive.Path;
        string secondDirectory = Directory.GetParent(secondSnapshot)!.FullName;
        if (OperatingSystem.IsWindows())
            Check(File.Exists(firstReader.Resources.Archive.Path), "a concurrent runtime does not reclaim a live owner's snapshot");

        second.Dispose();
        Check(File.Exists(secondSnapshot), "disposing a runtime keeps its snapshot until the last reader releases it");
        secondReader.Dispose();
        if (OperatingSystem.IsWindows())
            Check(!Directory.Exists(secondDirectory), "the last reader releases the owned temporary directory");

        first.Dispose();
        Check(File.Exists(firstReader.Resources.Archive.Path), "the first live reader pins its snapshot beyond runtime disposal");
        firstReader.Dispose();
        if (OperatingSystem.IsWindows())
            Check(!Directory.Exists(firstDirectory), "the final reader releases the remaining owned directory");
        Check(File.Exists(unknownFile) && File.Exists(unownedFile) && File.Exists(legacyFlatSnapshot),
            "owned cleanup preserves unknown, unowned and legacy flat files");

        if (OperatingSystem.IsWindows())
        {
            string contendedRoot = Path.Combine(directory, "contended-root");
            Directory.CreateDirectory(contendedRoot);
            string pendingDirectory = MakeOwnedDirectory(contendedRoot);
            string pendingSnapshot = Path.Combine(pendingDirectory, "snapshot-" + Guid.NewGuid().ToString("N") + ".pvf");
            File.WriteAllBytes(pendingSnapshot, [13, 14, 15]);
            string firstInstanceDirectory;
            using (var sweepLock = new FileStream(Path.Combine(contendedRoot, ".sweep.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None))
            using (var busy = new NativePvfRuntime(live, snapshotTempRootForTest: contendedRoot))
            {
                using var lease = busy.Acquire();
                firstInstanceDirectory = Directory.GetParent(lease.Resources.Archive.Path)!.FullName;
                Check(File.Exists(pendingSnapshot), "a concurrent startup skips orphan sweeping without failing acquisition");
                busy.Dispose(); lease.Dispose();
            }
            using (var retry = new NativePvfRuntime(live, snapshotTempRootForTest: contendedRoot))
            using (var lease = retry.Acquire())
                Check(!File.Exists(pendingSnapshot) && !Directory.Exists(pendingDirectory)
                    && !Directory.Exists(firstInstanceDirectory),
                    "the next exclusive sweeper reclaims the abandoned instance and deferred cleanup");

            int archiveCloseCount = 0;
            using var blocked = new NativePvfRuntime(live, closeResourcesForTest: resources =>
            {
                archiveCloseCount++;
                resources.Dispose();
            }, snapshotTempRootForTest: contendedRoot);
            string blockedSnapshot;
            using (var lease = blocked.Acquire()) blockedSnapshot = lease.Resources.Archive.Path;
            string blockedDirectory = Directory.GetParent(blockedSnapshot)!.FullName;
            using (var blocker = new FileStream(blockedSnapshot, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                blocked.Dispose();
                Check(archiveCloseCount == 1 && File.Exists(blockedSnapshot)
                    && blocked.DeferredSnapshotCleanupCount == 1,
                    "a deletion failure queues only the file after closing its archive");
                using var releasedOwner = new FileStream(Path.Combine(blockedDirectory, "owner.lock"), FileMode.Open,
                    FileAccess.ReadWrite, FileShare.None);
            }
            using (var retry = new NativePvfRuntime(live, snapshotTempRootForTest: contendedRoot))
            using (var lease = retry.Acquire())
                Check(!Directory.Exists(blockedDirectory) && archiveCloseCount == 1,
                    "the next sweep removes a deferred file after shutdown released its ownership lock");
            blocked.Dispose();
            Check(blocked.DeferredSnapshotCleanupCount == 0 && archiveCloseCount == 1,
                "retrying cleanup recognizes the removed directory without closing the archive again");
            Console.WriteLine("PASS PVF archive closure and blocked snapshot deletion are cleaned independently");
        }
        Console.WriteLine("PASS owned PVF snapshot directories reclaim stale files without deleting active, unknown or legacy files");

        static string MakeOwnedDirectory(string root)
        {
            Guid owner = Guid.NewGuid();
            string owned = Path.Combine(root, "instance-" + owner.ToString("N"));
            Directory.CreateDirectory(owned);
            byte[] marker = [.. "Native85PVFSnapshot/1\n"u8,
                .. Encoding.ASCII.GetBytes(owner.ToString("N"))];
            File.WriteAllBytes(Path.Combine(owned, "owner.lock"), marker);
            return owned;
        }
    }

    private static void VerifyNestedIncludes(NativePvfArchive source, string path)
    {
        const string root = "equipment/character/swordman/avatar/face/601570061.equ";
        const string middle = "equipment/character/swordman.lay";
        const string leaf = "equipment/character/fighter/weapon/boxglove/bglove_aprrentice.equ";
        byte[] middlePath = Encoding.ASCII.GetBytes(middle.Replace('/', '\\'));
        byte[] leafPath = Encoding.ASCII.GetBytes(leaf + "\0unused suffix");
        string maximumText = new string('a', 1021) + "\u53F0";
        byte[] longText = Encoding.GetEncoding(950).GetBytes(maximumText + "suffix");
        using var table = new MemoryStream();
        using (var writer = new BinaryWriter(table, Encoding.ASCII, leaveOpen: true))
        {
            const int shiftedOrigin = 4 * sizeof(int) + 7;
            writer.Write(3);
            writer.Write(shiftedOrigin);
            writer.Write(shiftedOrigin + middlePath.Length);
            writer.Write(shiftedOrigin + middlePath.Length + leafPath.Length);
            writer.Write(shiftedOrigin + middlePath.Length + leafPath.Length + longText.Length);
            writer.Write(middlePath);
            writer.Write(leafPath);
            writer.Write(longText);
            writer.Write("PAD"u8);
        }
        byte[] stringTable = table.ToArray();
        NativePvfFixture.Write(source, path, new Dictionary<string, byte[]>
        {
            ["stringtable.bin"] = stringTable,
            [root] = Script(hasHeader: true, writer =>
            {
                Number(writer, 11);
                Include(writer, 0);
                Number(writer, 12);
                Include(writer, 0);
                Number(writer, 13);
            }),
            [middle] = Script(hasHeader: false, writer =>
            {
                Number(writer, 21);
                Include(writer, 1);
                Number(writer, 22);
            }),
            [leaf] = Script(hasHeader: true, writer => Number(writer, 31))
        });

        using var archive = new NativePvfArchive(path);
        Check(archive.String(0) == middle.Replace('/', '\\') && archive.String(1) == leaf
            && archive.StringBytes(0).SequenceEqual(middlePath) && archive.StringBytes(1).SequenceEqual(leafPath),
            "text reads stop at the first NUL while raw reads preserve the full record after it");
        Check(archive.String(2) == maximumText && archive.StringBytes(2).SequenceEqual(longText),
            "compiled text limits source bytes before CP950 decoding and raw reads keep the complete entry");
        Console.WriteLine("PASS compiled string text uses the native byte limit and first NUL without truncating raw reads");
        (int Value, string? Resource, int Offset)[] expected =
        [
            (11, root, 2), (21, middle, 0), (31, leaf, 2), (22, middle, 11),
            (12, root, 13), (21, middle, 0), (31, leaf, 2), (22, middle, 11), (13, root, 24)
        ];
        foreach (string resource in new[] { root.Replace('/', '\\'), root })
            Check(archive.Tokens(resource).Select(token => (token.Integer, token.SourcePath, token.SourceOffset)).SequenceEqual(expected),
                "nested and repeated includes keep token order and source offsets when read cold or from cache");
        Console.WriteLine("PASS nested compiled includes preserve order, source offsets and cache reuse");

        string incomplete = Path.ChangeExtension(path, ".truncated.pvf");
        NativePvfFixture.Write(source, incomplete, new Dictionary<string, byte[]>
        {
            ["stringtable.bin"] = stringTable[..^5]
        });
        using (var truncated = new NativePvfArchive(incomplete))
        {
            bool rejected = false;
            try { _ = truncated.String(0); }
            catch (InvalidDataException error)
            {
                rejected = error.Message.Contains("stringtable.bin", StringComparison.Ordinal)
                    && error.Message.Contains("索引 2", StringComparison.Ordinal);
            }
            Check(rejected, "the first read rejects a truncated later string and identifies its entry");
        }
        Console.WriteLine("PASS compiled string table handles a shifted offset origin and rejects truncated data");

        static byte[] Script(bool hasHeader, Action<BinaryWriter> write)
        {
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            if (hasHeader) { writer.Write((byte)0xB0); writer.Write((byte)0xD0); }
            write(writer);
            writer.Write((byte)0);
            return bytes.ToArray();
        }

        static void Number(BinaryWriter writer, int value)
        {
            writer.Write((byte)2);
            writer.Write(value);
        }

        static void Include(BinaryWriter writer, uint index)
        {
            writer.Write((byte)11);
            writer.Write((byte)7);
            writer.Write(index);
        }
    }

    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Live PVF selftest failed: " + operation); }
}
