using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeMonsterDropScriptSelfTest
{
    internal static void Run(NativePvfArchive source, string directory)
    {
        Directory.CreateDirectory(directory);
        var catalog = NativeMonsterDropScriptCatalog.For(source);
        var goblin = catalog.Get(1);
        var globalIndependent = NativeIndependentDropCatalog.For(source).ForBaseMonster(1);
        Check(goblin.Resource == "monster/Goblin/Goblin.mob"
            && goblin.DropKind(0).SequenceEqual(new[]
            {
                new NativeMonsterSpecificDrop(1000, 50),
                new NativeMonsterSpecificDrop(1047, 200),
                new NativeMonsterSpecificDrop(1004, 100)
            })
            && goblin.BaseIndependentDrops.Select(entry => (entry.DungeonId, entry.MonsterScriptIndex))
                .SequenceEqual(globalIndependent.Select(entry => (entry.DungeonId, entry.MonsterScriptIndex)))
            && goblin.DropKind(1).Count == 0 && !goblin.UsesSpecificRateItems,
            "native monster [item] rows retain PVF item/weight pairs and distinct champion kinds");
        Check(goblin.SelectSpecificItem(0, 49, 0) == 1000
            && goblin.SelectSpecificItem(0, 50, 0) == 1047
            && goblin.SelectSpecificItem(0, 250, 0) == 1004
            && goblin.SelectSpecificItem(0, 350, 0) == -2,
            "native mob weighted selection uses strict random_value < cumulative_weight and -2 miss sentinel");

        var swordspear = catalog.Get(62246);
        var seria = catalog.Get(62525);
        var timegate = catalog.Get(64005);
        var catchMob = catalog.Get(61733);
        Check(swordspear.DropKinds.Values.All(rows => rows.Length == 0)
            && swordspear.SpecificRateItems.Count == 0
            && seria.DropKind(0).Count == 0 && seria.DropKind(1).Count == 0
            && timegate.DropKinds.Values.All(rows => rows.Length == 0)
            && swordspear.CatchItems.Count == 0 && seria.CatchItems.Count == 0 && timegate.CatchItems.Count == 0
            && catchMob.CatchItems.SequenceEqual(new[] { new NativeMonsterCatchItem(10002121, 1, 100.0f) }),
            "actual DGN10003 monster scripts do not define a deterministic HP-potion item drop");
        var catchHit = NativeMonsterAuxiliaryDropPlan.ResolveCatch(catchMob.CatchItems, [99]);
        Check(catchHit.SequenceEqual(new[] { new NativeCatchDropPlan(10002121, 1) })
            && NativeMonsterAuxiliaryDropPlan.ResolveCatch(catchMob.CatchItems, [100]).Length == 0,
            "native catch item uses one strict probability > inclusive get_rand_int(100) draw per row");

        string changedPath = Path.Combine(directory, "monster-specific-drop-variant.pvf");
        const string resource = "monster/Goblin/Goblin.mob";
        NativePvfFixture.Write(source, changedPath, new Dictionary<string, byte[]>
        {
            [resource] = NativePvfFixture.ChangeAfter(source, resource, "[item]", 2, 88)
        });
        using (var changedArchive = new NativePvfArchive(changedPath))
        {
            var changed = NativeMonsterDropScriptCatalog.For(changedArchive).Get(1);
            Check(changed.DropKind(0)[0] == new NativeMonsterSpecificDrop(1000, 88)
                && catalog.Get(1).DropKind(0)[0] == new NativeMonsterSpecificDrop(1000, 50),
                "new PVF generation reloads mob-specific weights without mutating the previous script owner");
        }

        string extendedPath = Path.Combine(directory, "monster-avatar-drop-variant.pvf");
        NativePvfFixture.Write(source, extendedPath, new Dictionary<string, byte[]>
        {
            [resource] = NativePvfFixture.PrependAvatarDrop(source, resource,
                [1, 0.5f, 1, 1], [0.1f, 0.2f, 0.3f, 0.4f, 0.5f], 1500, 3,
                [(1000, 25, 1), (1047, 75, 2)])
        });
        using (var extendedArchive = new NativePvfArchive(extendedPath))
        {
            var avatar = NativeMonsterDropScriptCatalog.For(extendedArchive).Get(1).AvatarDrop
                ?? throw new InvalidDataException("synthetic PVF avatar-drop block was not parsed");
            Check(avatar.PartRates.SequenceEqual(new[] { 1f, 0.5f, 1f, 1f })
                && avatar.GradeRates.SequenceEqual(new[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f })
                && avatar.BaseRate == 1500 && avatar.DropCount == 3
                && avatar.Items.SequenceEqual(new[]
                {
                    new NativeMonsterAvatarDropItem(1000, 25, 1, 25),
                    new NativeMonsterAvatarDropItem(1047, 75, 2, 100)
                }),
                "PVF variant parses native avatar part/grade rates, attempts, weighted IDs and cumulative ranges");
            var avatarDrops = NativeMonsterAuxiliaryDropPlan.ResolveAvatar(avatar, 2, 2, [225, 0, 25, 100]);
            Check(avatarDrops.SequenceEqual(new[]
                {
                    new NativeAvatarDropPlan(1000, 1),
                    new NativeAvatarDropPlan(1047, 2)
                })
                && NativeMonsterAuxiliaryDropPlan.ResolveAvatar(avatar, 2, 2, [226]).Length == 0,
                "native avatar plan truncates rate product, accepts threshold equality, selects strict cumulative rows and misses at total weight");
        }

        string floatWeightPath = Path.Combine(directory, "monster-float-weight-variant.pvf");
        var goblinTokens = source.Tokens(resource);
        int itemTag = goblinTokens.Select((token, at) => (token, at))
            .First(pair => pair.token.Type == 5 && pair.token.Text == "[item]").at;
        var originalWeight = goblinTokens[itemTag + 2];
        NativePvfFixture.Write(source, floatWeightPath, new Dictionary<string, byte[]>
        {
            [resource] = NativePvfFixture.ChangeTokenType(source, resource, originalWeight, 4,
                BitConverter.SingleToUInt32Bits(50.9f))
        });
        using (var floatArchive = new NativePvfArchive(floatWeightPath))
            Check(NativeMonsterDropScriptCatalog.For(floatArchive).Get(1).DropKind(0)
                    .First(item => item.ItemId == 1000).Weight == 50,
                "mob-specific pair weights use native ScanInt float-to-int truncation");

        string specificRatePath = Path.Combine(directory, "monster-specific-rate-variant.pvf");
        NativePvfFixture.Write(source, specificRatePath, new Dictionary<string, byte[]>
        {
            [resource] = NativePvfFixture.PrependMonsterSpecificRate(source, resource, 30, [(2000, 10), (3000, 20)])
        });
        using (var specificArchive = new NativePvfArchive(specificRatePath))
        {
            var specific = NativeMonsterDropScriptCatalog.For(specificArchive).Get(1);
            Check(specific.SpecificDropTotalRate == 30
                && specific.SelectSpecificItem(0, 0, 9) == 2000
                && specific.SelectSpecificItem(3, 0, 10) == 3000
                && specific.SelectSpecificItem(0, 0, 30) == -2,
                "specific gen rate item overrides each normal drop-kind list and uses its own draw/cumulative weights");
        }
        Console.WriteLine("PASS native monster .mob specific-drop catalogs, tutorial resources and generation isolation");

        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidDataException("Native monster-drop-script selftest failed: " + name);
        }
    }
}
