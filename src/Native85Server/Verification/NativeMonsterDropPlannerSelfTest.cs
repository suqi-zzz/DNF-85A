using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeMonsterDropPlannerSelfTest
{
    internal static void Run(NativePvfArchive archive)
    {
        var rules = NativeMonsterDropRules.Load(archive, NativeClearRewardRules.Load(archive));
        var items = NativeItemDropCatalog.For(archive);
        var luck = NativeLuckRules.Load(archive);
        var noPartyLuck = new NativeLuckContext([], 0, 0);
        var context = new NativeMonsterDropContext(20, 0, 20, 0, 1, 0, 100);
        var randomOptions = NativeRandomOptionCatalog.For(archive);

        foreach (int dropType in Enumerable.Range(1, 4))
        {
            int probability = NativeMonsterDropThresholds.Item(rules.Normal, context, dropType);
            if (probability is <= 0 or >= 10000) continue;
            int[] rarityThresholds = rules.Normal.RarityDecisions
                .Skip((dropType - 1) * 6).Take(6).ToArray();
            foreach (int rarityDraw in rarityThresholds.Append(1).Where(value => value is >= 1 and <= 1_000_000).Distinct())
            {
                int rarity = luck.SelectRarity(rarityThresholds, rarityDraw, dropType, noPartyLuck);
                var pool = items.MonsterPool(rules.Normal, dropType, rarity, context.CharacterLevel);
                if (pool.Rows.Count == 0) continue;

                var randomOptionDraws = dropType == 2
                    && randomOptions.Applications.TryGetValue(new(checked((byte)rarity), checked((byte)context.CharacterLevel)), out var application)
                        ? new NativeRandomOptionDraws(Application: checked((uint)application.Remain))
                        : null;
                var miss = NativeMonsterDropPlanner.SelectNormal(rules.Normal, items, luck,
                    context, dropType, noPartyLuck, 1, 1, 1,
                    new NativeMonsterDropAttemptDraws(checked((uint)(probability + 1)), null, null, null));
                Check(miss.Outcome == NativeMonsterDropAttemptOutcome.ProbabilityMiss
                    && miss.ProbabilityThreshold == probability && miss.Rarity == null && miss.ItemSelection == null,
                    "a probability miss consumes no rarity, random-option or weighted-item draw");

                var selected = NativeMonsterDropPlanner.SelectNormal(rules.Normal, items, luck,
                    context, dropType, noPartyLuck, 1, 1, 1,
                    new NativeMonsterDropAttemptDraws(checked((uint)probability), checked((uint)rarityDraw),
                        randomOptionDraws, 0));
                Check(selected.ProbabilityPassed && selected.Rarity == rarity
                    && selected.ItemSelection?.Item == pool.Rows[0].Item
                    && selected.Outcome == NativeMonsterDropAttemptOutcome.Selected,
                    $"native normal-drop attempt joins PVF threshold, rarity and item selection type={dropType} rarity={rarity}");
                Console.WriteLine($"PASS native normal-drop PVF selection type={dropType} rarity={rarity} item={selected.ItemSelection?.Item?.Id}");
                VerifyTutorialGeneration(archive);
                return;
            }
        }
        throw new InvalidDataException("No populated real normal monster pool has a passing PVF probability and rarity boundary for plan regression.");
    }

    private static void VerifyTutorialGeneration(NativePvfArchive archive)
    {
        var scene = NativeTutorial.Load(archive, 11, NativeMapCatalog.For(archive));
        TutorialMonster monster = scene.Monsters[61022].First(value => value.Team == 100);
        IReadOnlyList<WorldItem>? generated = null;
        for (uint seed = 1; seed <= 1024; seed++)
        {
            var generator = NativeTutorialMonsterDropGenerator.CreateForTest(archive, seed);
            try
            {
                generated = generator.Generate(scene, 61022, monster, suppressRandomDrop: 0,
                    characterLevel: 1, characterMoney: 0, characterLuckPoint: 0);
            }
            catch (NotSupportedException)
            {
                continue;
            }
            if (generated.Any(item => item.ItemId != 0)) break;
        }
        if (generated is not { Count: > 0 } || !generated.Any(item => item.ItemId != 0))
            throw new InvalidDataException("Tutorial normal type1 generator did not produce a PVF weighted stackable in 1024 independent native seeds.");
        var supportedStackables = new HashSet<int> { 6003, 80006, 6004 };
        Check(generated.All(item => item.ItemId == 0 && item.Count > 0
                || supportedStackables.Contains(item.ItemId) && item.Stackable && item.Count == 1)
            && generated.All(item => item.ItemId != 8474),
            "tutorial CMD39 generator materializes only PVF-enabled currency/throw stacks and keeps flag38 potion out of monster drops");
        Console.WriteLine($"PASS native tutorial CMD39 stackable/currency generation seed-search stackable={generated.Count(item => item.ItemId != 0)} currency={generated.Count(item => item.ItemId == 0)}");
        VerifyEquipmentOmission(archive, scene);
    }

    private static void VerifyEquipmentOmission(NativePvfArchive archive, TutorialScene scene)
    {
        var monsters = scene.Monsters.SelectMany(pair => pair.Value
            .Where(monster => monster.Team == 100)
            .Select(monster => (MapId: pair.Key, Monster: monster))).ToArray();
        bool omitted = false;
        string? details = null;
        for (uint seed = 1; seed <= 512 && !omitted; seed++)
        {
            var generator = NativeTutorialMonsterDropGenerator.CreateForTest(archive, seed);
            foreach (var (mapId, monster) in monsters)
            {
                try
                {
                    _ = generator.Generate(scene, mapId, monster, suppressRandomDrop: 0,
                        characterLevel: 1, characterMoney: 0, characterLuckPoint: 0,
                        onUnsupportedEquipment: value => { omitted = true; details = value; });
                }
                catch (NotSupportedException) { }
                if (omitted) break;
            }
        }
        Check(omitted && !string.IsNullOrWhiteSpace(details),
            "a fixed tutorial PVF/seed hits an unsupported equipment candidate");
        Console.WriteLine($"PASS tutorial CMD39 records and skips unsupported equipment without rejecting the kill: {details}");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidDataException("Native monster-drop planner selftest failed: " + name);
    }
}
