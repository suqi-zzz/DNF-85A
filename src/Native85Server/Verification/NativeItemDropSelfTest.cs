using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeItemDropSelfTest
{
    internal static void Run(NativePvfArchive archive)
    {
        const string parent = "equipment/character/swordman/avatar/face/601570061.equ";
        const string included = "equipment/character/swordman.lay";
        var expanded = archive.Tokens(parent);
        int typeAt = expanded.Select((token, at) => (token, at)).Single(pair => pair.token.Type == 5 && pair.token.Text == "[equipment type]").at;
        Check(archive.Read(parent).Length == 438 && expanded.Any(token => token.SourcePath == included)
            && expanded[typeAt].SourcePath == parent && expanded[typeAt].SourceOffset == 423
            && expanded[typeAt + 1].Text == "[face avatar]" && expanded[typeAt + 2].Integer == 0,
            "a real variable-width include expands its child and resumes the original parent at the correct equipment-type byte");
        var catalog = NativeItemDropCatalog.For(archive); var items = catalog.Definitions;
        int declared = items.Values.Count(item => item.CreationRateDeclared), positive = items.Values.Count(item => item.CreationRate > 0);
        Console.WriteLine($"ITEM_DROP_AUDIT prototypes={items.Count} declaredCreationRates={declared} positiveCreationRates={positive}");
        var glove = items[30201]; var alchemist = items[22234];
        Check(glove.Grade == 19 && glove.Rarity == 1 && glove.CreationRate == 0 && !glove.CreationRateDeclared
            && alchemist.Grade == 44 && alchemist.Type == "[wrist]" && items[1004].Grade == 3,
            "item drop metadata reads native grade independently of minimum usable level and preserves absent-rate defaults");
        var heroSpecialDrop = items[14149];
        Check(heroSpecialDrop.Resource == "equipment/character/common/shoulder/cloth/shd_insaneengineer_jin.equ"
            && heroSpecialDrop.SpecialMonsterDrop && heroSpecialDrop.SpecialDropDifficultyMask == (1 << 4)
            && heroSpecialDrop.SpecialDropDungeonTypeMask == 0x07,
            "special monster equipment parses native hero difficulty and all dungeon-type flags from its PVF block");
        var recipe = items.Values.First(item => item.Stackable && item.Type == "[recipe]");
        var artifact = items.Values.First(item => !item.Stackable && item.Type == "[artifact red]");
        Check(recipe.MatchesDropType(1) && recipe.MatchesDropType(3) && !recipe.MatchesDropType(2)
            && artifact.MatchesDropType(2) && artifact.MatchesDropType(4) && !artifact.MatchesDropType(1),
            "real recipe and creature prototypes retain overlapping native drop-type membership");
        var definitions = NativeItemCatalog.For(archive);
        Check(definitions.Get(recipe.Id).InventoryCategory == 2 && definitions.Get(recipe.Id).StorageSlots(0).Contains(65)
            && definitions.Get(2660294).InventoryCategory == 2
            && definitions.Get(2660294).StorageSlots(0).Where(slot => slot >= 9).SequenceEqual(Enumerable.Range(65, 40)),
            "real recipe/refund-token subtypes resolve the native consumable page instead of the expert-material page");
        Check(catalog.ClearPool(2, 0, 0).Rows.Count == 0, "native level-zero clear-reward pool is empty");
        var pool = catalog.ClearPool(2, 1, 20);
        if (pool.Rows.Count != 0)
        {
            Check(pool.AtInclusiveDraw(0) == pool.Rows[0].Item && pool.AtInclusiveDraw(pool.TotalWeight) == pool.Rows[^1].Item,
                "actual weighted pool keeps the original inclusive first/last draw endpoints");
            if (pool.Rows.Count > 1)
                Check(pool.AtInclusiveDraw(pool.Rows[0].CumulativeWeight) == pool.Rows[0].Item
                    && pool.AtInclusiveDraw(pool.Rows[0].CumulativeWeight + 1) == pool.Rows[1].Item,
                    "adjacent real item weights meet at the native lower_bound boundary without changing ownership");
        }
        int totalPools = 0, nonemptyPools = 0; var representedItems = new HashSet<int>();
        for (int dropType = 1; dropType <= 4; dropType++)
        for (int rarity = 0; rarity <= 5; rarity++)
        for (int level = 1; level <= 200; level++)
        {
            var current = catalog.ClearPool(dropType, rarity, level); totalPools++;
            if (current.Rows.Count == 0) continue;
            nonemptyPools++;
            Check(current.AtInclusiveDraw(0) == current.Rows[0].Item
                && current.AtInclusiveDraw(current.TotalWeight) == current.Rows[^1].Item,
                "every populated native type/rarity/level pool remains selectable at both original endpoints");
            foreach (var row in current.Rows)
            {
                representedItems.Add(row.Item.Id);
            }
        }
        string randomOptionFixture = Path.Combine(Path.GetTempPath(), "native-item-drop-random-option-" + Guid.NewGuid().ToString("N") + ".pvf");
        var monsterRules = NativeMonsterDropRules.Load(archive, NativeClearRewardRules.Load(archive));
        NativeItemDropDefinition? randomOptionCandidate = null;
        int randomOptionDropType = 2, randomOptionLevel = 0;
        for (int candidateLevel = 1; candidateLevel <= 200 && randomOptionCandidate == null; candidateLevel++)
        {
            var candidatePool = catalog.MonsterPool(monsterRules.Normal, randomOptionDropType, 2, candidateLevel);
            randomOptionCandidate = candidatePool.Rows.Select(row => row.Item)
                .FirstOrDefault(item => item.CreationRateDeclared && !item.RandomOption && !item.SpecialMonsterDrop);
            if (randomOptionCandidate != null) randomOptionLevel = candidateLevel;
        }
        if (randomOptionCandidate == null) throw new InvalidDataException("PVF lacks a base equipment item-rate candidate for random-option table comparison.");
        var randomOptionReplacement = new Dictionary<string, byte[]>();
        NativePvfFixture.AppendIntegerSetting(archive, randomOptionReplacement,
            randomOptionCandidate.Resource, "[random option]", 1);
        byte[] randomOptionBytes = randomOptionReplacement[randomOptionCandidate.Resource];
        NativePvfFixture.Write(archive, randomOptionFixture,
            new Dictionary<string, byte[]> { [randomOptionCandidate.Resource] = randomOptionBytes });
        try
        {
            using var randomOptionArchive = new NativePvfArchive(randomOptionFixture);
            var randomOptionCatalog = NativeItemDropCatalog.For(randomOptionArchive);
            var randomOption = randomOptionCatalog.Definitions[randomOptionCandidate.Id];
            var monsterPool = randomOptionCatalog.MonsterPool(
                NativeMonsterDropRules.Load(randomOptionArchive, NativeClearRewardRules.Load(randomOptionArchive)).Normal,
                randomOptionDropType, randomOption.Rarity, randomOptionLevel);
            var clearPool = randomOptionCatalog.ClearPool(randomOptionDropType, randomOption.Rarity, randomOptionLevel);
            Check(randomOption.RandomOption && monsterPool.Rows.Any(row => row.Item.Id == randomOptionCandidate.Id)
                && clearPool.Rows.All(row => row.Item.Id != randomOptionCandidate.Id)
                && monsterRules.Normal.ItemReferenceRanges[20] == NativeMonsterDropRules.Load(archive,
                    NativeClearRewardRules.Load(archive)).Normal.ItemReferenceRanges[20],
                $"native monster generation table includes random-option equipment while CClearReward disables its random-option handle (id={randomOptionCandidate.Id} grade={randomOptionCandidate.Grade} rarity={randomOptionCandidate.Rarity} option={randomOption.RandomOption} monster={monsterPool.Rows.Any(row => row.Item.Id == randomOptionCandidate.Id)} clear={clearPool.Rows.Any(row => row.Item.Id == randomOptionCandidate.Id)})");
        }
        finally
        {
            if (File.Exists(randomOptionFixture)) File.Delete(randomOptionFixture);
        }
        Console.WriteLine($"PASS 原生掉落目录 {items.Count} 项，翻牌池 {totalPools} 个（非空 {nonemptyPools}），覆盖物品 {representedItems.Count}；未据此发放奖励");
    }
    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native item drop selftest failed: " + operation);
    }
}
