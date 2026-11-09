using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeClearRewardSelfTest
{
    internal static void Run(NativePvfArchive archive)
    {
        var mt = new NativeMt19937(5489);
        var vectors = new Dictionary<int, uint> { [0] = 3499211612u, [1] = 581869302u, [2] = 3890346734u,
            [3] = 3586334585u, [4] = 545404204u, [623] = 4020325887u, [624] = 4178893912u,
            [999] = 1341017984u, [1247] = 2538210759u };
        for (int index = 0; index <= 1247; index++)
        {
            uint actual = mt.NextUInt32();
            if (vectors.TryGetValue(index, out uint expected)) Check(actual == expected, "CMTRand matches independent MT19937 vectors across two reload boundaries");
        }
        var zero = new NativeMt19937(5489);
        Check(zero.NextInclusive(0) == 0 && zero.NextUInt32() == 581869302u,
            "a zero-limit native draw still consumes one random value");
        var streams = new NativeRewardRandom(5489, 5489);
        Check(streams.Next(0, uint.MaxValue) == 3499211612u, "first clear-reward stream starts at its own seed");
        _ = streams.Next(1, uint.MaxValue);
        Check(streams.Next(0, uint.MaxValue) == 581869302u && streams.NextItem(uint.MaxValue) == 3499211612u,
            "another reward stream and the independent item table cannot consume stream0 values");

        const uint monsterSeed = 8123;
        var monsterStreams = NativeMonsterDropRandomSuite.Create(monsterSeed);
        Check(monsterStreams.Normal.StreamCount == 3 && monsterStreams.Hell.StreamCount == 2
            && monsterStreams.Extra.StreamCount == 3 && monsterStreams.NextGeneratorSeed == monsterSeed + 8
            && monsterStreams.Normal.Draw(0, uint.MaxValue) == new NativeMt19937(monsterSeed).NextUInt32()
            && monsterStreams.Normal.Draw(2, uint.MaxValue) == new NativeMt19937(monsterSeed + 2).NextUInt32()
            && monsterStreams.Hell.Draw(0, uint.MaxValue) == new NativeMt19937(monsterSeed + 3).NextUInt32()
            && monsterStreams.Extra.Draw(2, uint.MaxValue) == new NativeMt19937(monsterSeed + 7).NextUInt32(),
            "native CMonsterDrop owns disjoint normal/hell/extra CMTRand seed ranges independent of clear rewards");
        var randomOptionStreams = NativeMonsterDropRandomSuite.CreateRepeatedSeedOwner(13, monsterSeed);
        Check(randomOptionStreams.StreamCount == 13
            && randomOptionStreams.Draw(0, uint.MaxValue) == new NativeMt19937(monsterSeed).NextUInt32()
            && randomOptionStreams.Draw(12, uint.MaxValue) == new NativeMt19937(monsterSeed).NextUInt32(),
            "native CRandomOptionItemHandle initializes all thirteen separate CMTRand streams from the same time seed");

        var rules = NativeClearRewardRules.Load(archive); var luck = NativeLuckRules.Load(archive);
        var items = NativeItemDropCatalog.For(archive); var dungeon = NativeDungeonCatalog.For(archive).Get(1);
        Check(luck.PointRates.Count == 8 && luck.PointRate(1499) == 3000 && luck.PointRate(1500) == 7000
            && luck.PointRate(25000) == 40000 && luck.PointRate(1000000) == 0
            && luck.DeductionGaps.SequenceEqual(new[] { 11, 6, -5 })
            && luck.RareDeduction(19, 11) == 2000 && luck.RareDeduction(19, 6) == 3500 && luck.RareDeduction(19, 0) == 5000,
            "actual luck probability and level-gap deduction rows retain native file ordering and lookup bounds");
        // Explicitly isolated synthetic participant contexts; no points or
        // rewards are added to real characters by any calculation below.
        var noMembers = new NativeLuckContext([], 0, 0); var lowLuck = new NativeLuckContext([0], 0, 0);
        Check(luck.SelectRarity(rules.RarityThresholds, 987000, 2, lowLuck) == 2
            && luck.SelectRarity(rules.RarityThresholds, 987000, 2, noMembers) == 1
            && luck.SelectRarity(rules.RarityThresholds, 981000, 2, new([0, 5000], 0, 0)) == 1
            && luck.SelectRarity(rules.RarityThresholds, 999999, 2, new([0], 50, 0)) == 3,
            "native luck uses the member average, signed low-dword arithmetic and the original saturated unique threshold rule");
        bool missingLuckRejected = false;
        try { luck.SelectRarity(rules.RarityThresholds, 900000, 2, new([null], 0, 0)); }
        catch (InvalidDataException) { missingLuckRejected = true; }
        Check(missingLuckRejected, "an unknown saved luck point cannot silently become a synthetic zero");

        var context = new NativeClearItemContext(20, 0, "default", 100, 0.5f, 0, lowLuck);
        var selectedPool = items.ClearPool(2, 1, 20);
        var draws = new ScriptedDraws((1, 10000, 0), (0, 10000, 3999), (2, 10000, 100), (3, 1000000, 900000), (-1, selectedPool.TotalWeight, 0));
        var generator = new NativeClearRewardGenerator(rules, luck, items, draws);
        var request = generator.GenerateItem(dungeon, context);
        Check(request is { CreationParameter: 1, DropType: 2, Rarity: 1, Specified: false }
            && request.ItemId == selectedPool.Rows[0].Item.Id && draws.Completed,
            "the actual selection owner consumes native streams in order and returns the real weighted prototype for item creation");
        var miss = new ScriptedDraws((1, 10000, 0), (0, 10000, 4000));
        Check(new NativeClearRewardGenerator(rules, luck, items, miss).GenerateItem(dungeon, context) == null && miss.Completed,
            "the exact configured probability boundary ends selection without consuming type or rarity rolls");
        var restricted = new ScriptedDraws((1, 10000, 0), (0, 10000, 0));
        Check(new NativeClearRewardGenerator(rules, luck, items, restricted).GenerateItem(dungeon,
            context with { StandardDropRate = 50 }) == null && restricted.Completed,
            "the native integer standard-rate factor is preserved rather than replaced with a floating multiplier");
        var penalty = new ScriptedDraws((1, 10000, 0), (0, 10000, 2000));
        Check(new NativeClearRewardGenerator(rules, luck, items, penalty).GenerateItem(dungeon,
            context with { DeathPenalty = 0.5f }) == null && penalty.Completed,
            "member death penalty scales the already weighted probability at its native stage");
        var bonus = new ScriptedDraws((1, 10000, 0), (0, 10000, 599), (2, 10000, 100), (3, 1000000, 900000), (-1, selectedPool.TotalWeight, 0));
        var bonusGenerator = new NativeClearRewardGenerator(rules, luck, items, bonus); bonusGenerator.SetDropRatio(0);
        Check(bonusGenerator.GenerateItem(dungeon, context with { Difficulty = 1 })?.ItemId == selectedPool.Rows[0].Item.Id
            && bonus.Completed, "PVF difficulty bonus retains its separate position after the configurable base drop ratio");

        var specifiedFixture = dungeon with { ClearItemRates = [new(1004, 25), new(1055, 75), new(0, 50)] };
        Check(dungeon.SpecifiedClearItem(0) == -2 && specifiedFixture.SpecifiedClearItem(24) == 1004
            && specifiedFixture.SpecifiedClearItem(25) == 1055 && specifiedFixture.SpecifiedClearItem(99) == 1055
            && specifiedFixture.SpecifiedClearItem(100) == -2,
            "the isolated specified-item fixture uses native cumulative lookup plus one and skips item0 rows");
        var specifiedDraws = new ScriptedDraws((1, 10000, 10000), (4, 100, 24));
        Check(new NativeClearRewardGenerator(rules, luck, items, specifiedDraws).GenerateItem(specifiedFixture, context)
            is { ItemId: 1004, Specified: true, CreationParameter: 1 } && specifiedDraws.Completed,
            "the inclusive maximum kind draw enters the real specified-item owner without ordinary-pool rolls");
        Console.WriteLine("PASS 原生MT随机流、PVF幸运点/稀有度、普通/指定翻牌选择与物品创建请求；未替代实际物品生成和领奖事务");
    }

    internal sealed class ScriptedDraws(params (int Stream, uint Limit, uint Value)[] draws) : INativeRewardRandom
    {
        private int _cursor;
        internal bool Completed => _cursor == draws.Length;
        public uint Next(int stream, uint inclusiveLimit)
        {
            Check(_cursor < draws.Length, "isolated scripted random fixture has an unexpected extra draw");
            var expected = draws[_cursor++];
            Check(expected.Stream == stream && expected.Limit == inclusiveLimit && expected.Value <= inclusiveLimit,
                "isolated scripted draw matches the native stream and limit");
            return expected.Value;
        }
        public uint NextItem(uint inclusiveLimit)
        {
            return Next(-1, inclusiveLimit);
        }
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native clear reward selftest failed: " + operation); }
}
