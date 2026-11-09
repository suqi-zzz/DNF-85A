using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeMonsterDropRulesSelfTest
{
    internal static void Run(NativePvfArchive source, string directory)
    {
        Directory.CreateDirectory(directory);
        var clearRewards = NativeClearRewardRules.Load(source);
        var original = NativeMonsterDropRules.Load(source, clearRewards);
        Check(original.Normal.Probabilities.Count == 7
            && original.Normal.Probabilities[0].FirstLevel == 1
            && original.Normal.Probabilities[0].LastLevel == 15
            && original.Normal.Probabilities[0].Weights.SequenceEqual(new[] { 986, 60, 309, 0, 0 })
            && original.Normal.RarityDecisions.Length == 24
            && original.Normal.PartyMemberBonusRates.Length == 20
            && original.Normal.DifficultyBonusRates.Length == 25
            && original.Normal.MonsterTypeBonusRates.Length == 20
            && original.Normal.ItemReferenceRanges.Count == 201
            && original.Normal.FirstBossNamedWeights.SequenceEqual(new[] { 1, 1 })
            && original.Normal.BossConditionRates.Length == 8
            && original.Normal.BossGoldQuantities.Length == 4
            && original.Normal.BossGoldVolumes.Length == 2,
            "85A normal monster drop tables retain probability, bonus, level-reference and boss-gold grammar");
        var dropContext = new NativeMonsterDropContext(20, 0, 1, 0, 1, 0, 100);
        Check(NativeMonsterDropThresholds.Gold(original.Normal, dropContext) == 986
            && NativeMonsterDropThresholds.Item(original.Normal, dropContext, 1) == 60
            && NativeMonsterDropThresholds.Item(original.Normal, dropContext, 1, 0.1f) == 60
            && NativeMonsterDropThresholds.Item(original.Normal, dropContext, 2, 1.0f, 2.0f, 0.5f) == 61
            && NativeMonsterDropThresholds.Gold(original.Normal, dropContext with { BourgeoisRate = 60 }) == 956
            && NativeMonsterDropThresholds.PassesGoldDraw(60, 59)
            && !NativeMonsterDropThresholds.PassesGoldDraw(60, 60)
            && NativeMonsterDropThresholds.PassesInclusiveDraw(60, 60),
            "normal monster gold/item thresholds preserve native table indexes, role/party/difficulty/bourgeois math and strict-vs-inclusive draws");
        Check(original.Hell.DifficultyProbabilities.Count == 2
            && original.Hell.DifficultyProbabilities[0].FirstLevel == 1
            && original.Hell.DifficultyProbabilities[0].LastLevel == 44
            && original.Hell.DifficultyProbabilities[0].Weights.SequenceEqual(new[] { 0, 0, 0, 0, 0 })
            && original.Hell.RarityDecisions.Length == 24 && original.Hell.ItemReferenceRanges.Count == 201
            && original.Extra.Probabilities.Count == 7 && original.Extra.RarityDecisions.Length == 24
            && original.Extra.ItemReferenceRanges.Count == 201
            && ReferenceEquals(original.CommonGoldRanges, clearRewards.GoldRanges),
            "85A hell/extra monster tables and shared common gold table remain PVF-owned");
        var itemCatalog = NativeItemDropCatalog.For(source);
        var hellPool = itemCatalog.MonsterPool(original.Hell, 2, 1, 45);
        Check(NativeMonsterDropThresholds.HellItem(original.Hell, 45, 0, 100) == 335
            && NativeMonsterDropThresholds.HellItem(original.Hell, 45, 4, 100) == 1000
            && NativeMonsterDropThresholds.PassesHellItemDraw(335, 335)
            && !NativeMonsterDropThresholds.PassesHellItemDraw(335, 336)
            && hellPool.Rows.All(row => row.Item.Rarity == 1 && row.Item.MatchesDropType(2)),
            "HellParty uses its distinct difficulty row, 0..1000 inclusive gate and hell item-reference pool");
        var maps = NativeMapCatalog.Load(source);
        Check(original.MaximumMonsterDropPerMap == 0
            && maps.MonsterDropExceptions.Count == 0
            && new[] { 61022, 61023, 61024, 61025, 61026, 61027, 61028, 61029 }
                .All(mapId => maps.MonsterDropCap(mapId, original.MaximumMonsterDropPerMap) == 0),
            "spawn-time drop cap is separate from clear-count cap and native zero default disables selection");
        var limited = NativeMonsterDropLimit.Apply(2,
            [new(10, false), new(11, true), new(12, false), new(13, false)], [10, 11, 12, 13]);
        Check(!limited.Single(monster => monster.UniqueId == 10).DropLimitExcluded
            && !limited.Single(monster => monster.UniqueId == 11).DropLimitExcluded
            && !limited.Single(monster => monster.UniqueId == 12).DropLimitExcluded
            && limited.Single(monster => monster.UniqueId == 13).DropLimitExcluded
            && NativeMonsterDropLimit.Apply(0,
                [new(10, false), new(11, true), new(12, false), new(13, false)], [10, 11, 12, 13])
                .All(monster => !monster.DropLimitExcluded),
            "native drop limit expands scan for counted monsters and preserves all entries under zero limit");
        var farming = NativeItemFarmingRules.For(source);
        Check(farming.RarityTables[2].Items.Count == 11 && farming.RarityTables[2].TotalWeight == 6951
            && farming.DungeonMultiplier(20) == 0.4f && farming.DungeonMultiplier(-4) == 1.225f
            && farming.GenerateEquipmentGrade(20, 0) == 23207
            && farming.GenerateEquipmentGrade(20, 400) == 23207
            && farming.GenerateEquipmentGrade(20, 401) == 4006
            && farming.GenerateEquipmentGrade(20, 4400) == 29296
            && farming.GenerateUpgrade(2, 20, 0) == 0
            && farming.GenerateUpgrade(2, 20, 1400) == 0
            && farming.GenerateUpgrade(2, 20, 1401) == 1,
            "85A item-farming rarity weights, dungeon-level multiplier fallback and inclusive grade/upgrade draws");
        Check(original.World.Entries.Count == 200 && original.World.At(1).Items.Count == 124
            && original.World.At(1).TotalWeight == 14 && original.WorldWarArea.Entries.Count == 200
            && original.PcRoomWorld.Entries.Count == 200 && original.PcRoomWorld.At(1).TotalWeight == 1500
            && original.PcRoomWorld2.At(1).TotalWeight == 4000
            && original.PcRoomWarArea.At(1).Items.Count == 0,
            "all normal, war-area and PC-room world-drop variants load 200 variable-length PVF rows");
        var worldRow = original.World.At(3);
        uint worldThreshold = checked((uint)(100 * worldRow.TotalWeight / 100));
        Check(NativeWorldDropGenerator.Select(original.World, 3, 100, worldThreshold, 0) == 3030
            && NativeWorldDropGenerator.Select(original.World, 3, 100, worldThreshold + 1, 0) == null
            && NativeWorldDropGenerator.Select(original.World, 3, 100, worldThreshold, (uint)worldRow.TotalWeight) == null,
            "native world-drop inclusive chance gate, zero-weight rows and final lower_bound endpoint are preserved");

        var tutorialPotion = itemCatalog.Definitions[8474];
        Check(tutorialPotion.CreationRate == 0 && !tutorialPotion.CreationRateDeclared,
            "tutorial potion8474 is not in the native random monster item pool without a PVF creation rate");
        VerifyTutorialRewardOwnership(source, original, itemCatalog);
        NativeItemDropPool? samplePool = null; int sampleType = 0, sampleRarity = 0, sampleLevel = 0;
        for (int type = 1; type <= 4 && samplePool == null; type++)
        for (int rarity = 0; rarity <= 5 && samplePool == null; rarity++)
        {
            var candidate = itemCatalog.MonsterPool(original.Normal, type, rarity, 20);
            if (candidate.Rows.Count == 0) continue;
            samplePool = candidate; sampleType = type; sampleRarity = rarity; sampleLevel = 20;
        }
        if (samplePool == null) throw new InvalidDataException("当前PVF没有可用于验证的普通怪物掉落池。");
        var selectedItem = samplePool.Rows.Select(row => row.Item)
            .FirstOrDefault(item => HasLocalCreationRate(source, item.Resource));
        if (selectedItem == null) throw new InvalidDataException("当前PVF没有可直接变更生成权重的普通掉落物品脚本。");
        Check(samplePool.AtInclusiveDraw(0) == samplePool.Rows[0].Item
            && samplePool.AtInclusiveDraw(samplePool.TotalWeight) == samplePool.Rows[^1].Item
            && samplePool.Rows.All(row => row.Item.Id != 8474),
            "native monster item-rate table uses PVF grade ranges, item type, rarity and inclusive lower_bound selection");

        const string normalPath = "etc/itemdropinfo_monseter.etc";
        const string worldPath = "etc/worlddrop.etc";
        string changedPath = Path.Combine(directory, "monster-drop-variant.pvf");
        byte[] changedNormal = NativePvfFixture.ChangeAfter(source, normalPath, "[drop prob]", 3, 3333);
        byte[] changedWorld = NativePvfFixture.ChangeAfter(source, worldPath, "[world drop]", 4, 1234);
        byte[] changedItem = NativePvfFixture.ChangeAfter(source, selectedItem.Resource, "[creation rate]", 1,
            checked((uint)(selectedItem.CreationRate + 1)));
        NativePvfFixture.Write(source, changedPath, new Dictionary<string, byte[]>
        {
            [normalPath] = changedNormal,
            [worldPath] = changedWorld,
            [selectedItem.Resource] = changedItem
        });
        using (var changedArchive = new NativePvfArchive(changedPath))
        {
            var changed = NativeMonsterDropRules.Load(changedArchive,
                NativeClearRewardRules.Load(changedArchive));
            var changedPool = NativeItemDropCatalog.For(changedArchive)
                .MonsterPool(changed.Normal, sampleType, sampleRarity, sampleLevel);
            Check(changed.Normal.Probabilities[0].Weights[0] == 3333
                && changed.World.At(1).Items[0].Weight == 1234
                && changed.World.At(1).TotalWeight == 1248
                && changedPool.TotalWeight == samplePool.TotalWeight + 1
                && original.Normal.Probabilities[0].Weights[0] == 986
                && original.World.At(1).Items[0].Weight == 0,
                "new PVF archive generation reloads edited monster/world/item-rate values and preserves the old generation");
        }

        var capReplacements = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        NativePvfFixture.AppendIntegerSetting(source, capReplacements, "etc/serverparameter.etc",
            "[max monster drop per map]", 11);
        string tutorialStartMap = "map/" + NativeCharacterInitialData.Index(source, "map/map.lst")[61022];
        NativePvfFixture.AppendIntegerSetting(source, capReplacements, tutorialStartMap,
            "[max monster drop exception]", 7);
        NativePvfFixture.AppendIntegerSetting(source, capReplacements, tutorialStartMap,
            "[max monster count exception]", 3);
        string capPath = Path.Combine(directory, "monster-drop-cap-variant.pvf");
        NativePvfFixture.Write(source, capPath, capReplacements);
        using (var capArchive = new NativePvfArchive(capPath))
        {
            var capRules = NativeMonsterDropRules.Load(capArchive, NativeClearRewardRules.Load(capArchive));
            var capMaps = NativeMapCatalog.Load(capArchive);
            Check(capRules.MaximumMonsterDropPerMap == 11
                && capMaps.MonsterDropCap(61022, capRules.MaximumMonsterDropPerMap) == 7
                && capMaps.MonsterDropCap(61023, capRules.MaximumMonsterDropPerMap) == 11
                && capMaps.MonsterCountExceptions.GetValueOrDefault(61022) == 3,
                "PVF spawn-time drop cap exception overrides server default independently from clear-count exception");
        }

        string malformedPath = Path.Combine(directory, "monster-drop-malformed.pvf");
        NativePvfFixture.Write(source, malformedPath, new Dictionary<string, byte[]>
        {
            [normalPath] = NativePvfFixture.ChangeAfter(source, normalPath, "[drop prob count]", 1, 6)
        });
        bool malformedRejected = false;
        using (var malformedArchive = new NativePvfArchive(malformedPath))
        {
            try { _ = NativeMonsterDropRules.Load(malformedArchive, NativeClearRewardRules.Load(malformedArchive)); }
            catch (InvalidDataException) { malformedRejected = true; }
        }
        Check(malformedRejected, "malformed native monster-drop probability dimensions reject the PVF generation");

        const string serverParameterPath = "etc/serverparameter.etc";
        var serverTokens = source.Tokens(serverParameterPath);
        int farmingBlock = serverTokens.Select((token, at) => (token, at))
            .Single(pair => pair.token.Type == 5 && pair.token.Text == "[drop upgrade rarity]").at;
        int farmingBlockEnd = serverTokens.Select((token, at) => (token, at))
            .First(pair => pair.at > farmingBlock && pair.token.Type == 5 && pair.token.Text == "[/drop upgrade rarity]").at;
        int rareTag = Enumerable.Range(farmingBlock + 1, farmingBlockEnd - farmingBlock - 1)
            .First(at => serverTokens[at].Type == 7 && serverTokens[at].Text == "[rare]");
        byte[] farmingVariant = NativePvfFixture.ChangeToken(source, serverParameterPath,
            serverTokens[rareTag + 2], 7000);
        int bonusTag = serverTokens.Select((token, at) => (token, at))
            .First(pair => pair.token.Type == 5 && pair.token.Text == "[drop bonus of dungeon level increase]").at;
        farmingVariant = NativePvfFixture.ChangeToken(source, serverParameterPath,
            serverTokens[bonusTag + 2], BitConverter.SingleToUInt32Bits(3.0f), farmingVariant);
        string farmingPath = Path.Combine(directory, "item-farming-variant.pvf");
        NativePvfFixture.Write(source, farmingPath, new Dictionary<string, byte[]>
        { [serverParameterPath] = farmingVariant });
        using (var farmingArchive = new NativePvfArchive(farmingPath))
        {
            var updatedFarming = NativeItemFarmingRules.For(farmingArchive);
            Check(updatedFarming.RarityTables[2].TotalWeight == 10451
                && updatedFarming.DungeonMultiplier(20) == 3.0f
                && updatedFarming.GenerateEquipmentGrade(20, 6000) == 24048
                && farming.RarityTables[2].TotalWeight == 6951
                && farming.DungeonMultiplier(20) == 0.4f,
                "item-farming PVF edits reload under a new archive generation while the previous rule cache remains immutable");
        }
        string emptyFarmingPath = Path.Combine(directory, "item-farming-empty-variant.pvf");
        NativePvfFixture.Write(source, emptyFarmingPath, new Dictionary<string, byte[]>
        {
            [serverParameterPath] = NativePvfFixture.RemoveSections(source, serverParameterPath,
                "[drop upgrade rarity]", "[drop bonus of dungeon level increase]")
        });
        using (var emptyFarmingArchive = new NativePvfArchive(emptyFarmingPath))
        {
            var emptyFarming = NativeItemFarmingRules.For(emptyFarmingArchive);
            Check(emptyFarming.DungeonMultipliers.Count == 0
                && emptyFarming.RarityTables.Count == 0
                && emptyFarming.GenerateEquipmentGrade(20, uint.MaxValue) == 23207
                && emptyFarming.GenerateUpgrade(2, 20, 0) == 0,
                "native absent item-farming tables keep empty-map fallback: fixed first equipment grade and no item upgrade");
        }
        Console.WriteLine("PASS 原生 normal/hell/extra/world drop PVF tables, dynamic generations and invalid-update rejection");

        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidDataException("Native monster-drop selftest failed: " + name);
        }

        static bool HasLocalCreationRate(NativePvfArchive archive, string resource)
            => archive.Tokens(resource).Any(token => token.Type == 5 && token.Text == "[creation rate]"
                && string.Equals(token.SourcePath, resource, StringComparison.OrdinalIgnoreCase));

        static void VerifyTutorialRewardOwnership(NativePvfArchive archive,
            NativeMonsterDropRules rules, NativeItemDropCatalog items)
        {
            var ordinaryTutorialPool = items.MonsterPool(rules.Normal, 1, 0, 1);
            Check(ordinaryTutorialPool.Rows.Select(row => row.Item.Id).SequenceEqual([6003, 80006, 6004])
                && ordinaryTutorialPool.TotalWeight == 2800
                && ordinaryTutorialPool.Rows.All(row => row.Item.Stackable && row.Item.Type == "[throw]"),
                "level-one tutorial normal type1/rarity0 resolves the three PVF stackable throw-item candidates and weights");
            var equipmentRarityZero = items.MonsterPool(rules.Normal, 2, 0, 1);
            Check(equipmentRarityZero.Rows.Count == 5
                && equipmentRarityZero.Rows.All(row => !row.Item.Stackable && !row.Item.RandomOption
                    && row.Item.Rarity == 0 && row.Item.CreationRate == 500),
                "tutorial level-one equipment candidates are five ordinary rarity-zero prototypes, whose final rarity still requires character LuckPoint");
            bool unsupportedPoolsEmpty = true;
            for (int dropType = 1; dropType <= 4; dropType++)
            for (int rarity = 0; rarity <= 5; rarity++)
            {
                if (dropType == 1 && rarity == 0 || dropType == 2 && rarity == 0) continue;
                var normalPool = items.MonsterPool(rules.Normal, dropType, rarity, 1);
                var hellPool = items.MonsterPool(rules.Hell, dropType, rarity, 1);
                var specialPool = items.SpecialMonsterPool(rules.Extra, dropType, rarity, 1, 0, 0);
                unsupportedPoolsEmpty &= normalPool.Rows.Count == 0
                    && hellPool.Rows.Count == 0 && specialPool.Rows.Count == 0;
            }
            bool warAreaEmpty = rules.WorldWarArea.At(1).TotalWeight == 0;
            bool potionExcluded = ordinaryTutorialPool.Rows.All(row => row.Item.Id != 8474);
            if (!unsupportedPoolsEmpty || !warAreaEmpty || !potionExcluded)
                throw new InvalidDataException($"Tutorial drop ownership mismatch unsupportedPoolsEmpty={unsupportedPoolsEmpty} warAreaEmpty={warAreaEmpty} potionExcluded={potionExcluded}.");
            var randomOptions = NativeRandomOptionCatalog.For(archive);
            int normalizedLevel = NativeRandomOptionCatalog.NormalizeUsableLevel(1);
            bool randomOptionDisabled = Enumerable.Range(0, 6).All(rarity =>
                !randomOptions.Applications.TryGetValue(new NativeRandomOptionChanceKey(checked((byte)rarity), checked((byte)normalizedLevel)), out var application)
                || application.Percent == 0);
            Check(unsupportedPoolsEmpty && randomOptionDisabled && rules.WorldWarArea.At(1).TotalWeight == 0
                && ordinaryTutorialPool.Rows.All(row => row.Item.Id != 8474),
                "tutorial level-one type1 pool is usable while special/hell/war-area pools are empty and flag38 potion is not a monster drop candidate");

            var mapIndex = NativeCharacterInitialData.Index(archive, "map/map.lst");
            var npcIndex = NativeCharacterInitialData.Index(archive, "npc/npc.lst");
            if (!mapIndex.TryGetValue(61024, out string? mapResource)
                || !npcIndex.TryGetValue(139, out string? npcResource))
                throw new InvalidDataException("The native third tutorial map or NPC 139 is absent from the PVF indexes.");
            var map = archive.Tokens("map/" + mapResource);
            int npcTag = map.Select((token, at) => (token, at))
                .Where(pair => pair.token.Type == 5 && pair.token.Text == "[NPC]")
                .Select(pair => pair.at).SingleOrDefault(-1);
            if (npcTag < 0) throw new InvalidDataException("Native tutorial map61024 has no [NPC] section.");
            int npcEnd = npcTag + 1;
            while (npcEnd < map.Count && map[npcEnd].Text != "[/NPC]") npcEnd++;
            if (npcEnd - npcTag != 6 || map[npcTag + 1].Type != 2 || map[npcTag + 1].Integer != 139
                || map[npcTag + 2].Type != 7 || map[npcTag + 2].Text != "[right]"
                || Enumerable.Range(npcTag + 3, 3).Any(at => map[at].Type != 2))
                throw new InvalidDataException("Native tutorial map61024 NPC assignment differs from its registered PVF row.");

            var reward = NativeTutorialRewards.Load(archive).ForFlag(38);
            Check(npcResource == "Ajelia2.npc" && reward.Count == 1
                && reward[0] is { ItemId: 8474, Count: 1 }
                && archive.Tokens("npc/" + npcResource).Any(token => token.Type == 5 && token.Text == "[dialog]"),
                "third tutorial NPC resource and native flag38 HP potion reward are separate PVF-owned flows");
        }
    }
}
