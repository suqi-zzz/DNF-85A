using Native85Server.Data;

namespace Native85Server.Verification;

/// <summary>
/// Regression for the all-class tutorial catalogue.
///
/// The tutorial used to be female-slayer only: NativeTutorialInfo rejected any
/// job other than 11 and NativeTutorial.Load hardcoded dungeon 10003. Both are
/// now derived from data — the dialogue table has one section per class, and
/// the client's own sub_1377730 job switch selects the tutorial dungeon.
/// These checks pin both mappings so a future edit cannot quietly narrow the
/// tutorial back to a single class.
/// </summary>
internal static class NativeTutorialCatalogSelfTest
{
    internal static void Run(NativePvfArchive archive)
    {
        // Dialogue sections: every class must resolve to a non-empty block.
        // The female slayer's block is 7 lines and the class-advance jobs have
        // short 2-line blocks, so the counts themselves are asserted to catch a
        // section being read across its own boundary.
        var expectedSays = new Dictionary<byte, int>
        {
            [0] = 7, [1] = 7, [2] = 7, [3] = 7, [4] = 8, [5] = 10,
            [6] = 9, [7] = 7, [8] = 7, [9] = 2, [10] = 2, [11] = 7
        };
        foreach (var (job, count) in expectedSays)
        {
            var info = NativeTutorialInfo.Load(archive, (byte)job);
            Check(info.Job == job && info.Says.Count == count,
                $"class {NativeJobIds.TagFor(job)} tutorial dialogue must have {count} lines, got {info.Says.Count}");
            Check(info.Says.All(say => say.StringType == 4 && say.TextKey.Length != 0),
                $"class {NativeJobIds.TagFor(job)} tutorial dialogue keeps the native string type and text key");
        }
        // The three headings that differ in spelling from n_quest must resolve
        // through the tutorial table's own names, not the quest tags.
        Check(NativeTutorialInfo.SectionNameFor(5) == "[atgunner]"
            && NativeTutorialInfo.SectionNameFor(7) == "[atfighter]"
            && NativeTutorialInfo.SectionNameFor(8) == "[atmage]",
            "tutorial sections use the table's own spellings for the three reworked classes");
        Check(NativeJobIds.TagFor(5) == "[at gunner]" && NativeJobIds.TagFor(7) == "[at fighter]"
            && NativeJobIds.TagFor(8) == "[at mage]",
            "quest scripts keep the spaced spellings; the two tables differ and must not share one literal");

        // Dungeon selection mirrors the client's sub_1377730 switch.
        Check(NativeTutorial.DungeonIdFor(9) == 10001
            && NativeTutorial.DungeonIdFor(10) == 10002
            && NativeTutorial.DungeonIdFor(11) == 10003,
            "class-advance jobs own the three dedicated tutorial dungeons");
        Check(NativeTutorial.IsInitialModeFourSelection(9, 1, 0, true, 10001, 0, 4, 0)
            && NativeTutorial.IsInitialModeFourSelection(10, 1, 0, true, 10002, 0, 4, 0),
            "the VM accepts client mode4 for the matching level-1 first-run job9/job10 tutorials");
        Check(!NativeTutorial.IsInitialModeFourSelection(9, 1, 0, true, 10002, 0, 4, 0)
            && !NativeTutorial.IsInitialModeFourSelection(10, 2, 0, true, 10002, 0, 4, 0)
            && !NativeTutorial.IsInitialModeFourSelection(9, 1, 1, true, 10001, 0, 4, 0)
            && !NativeTutorial.IsInitialModeFourSelection(9, 1, 0, false, 10001, 0, 4, 0)
            && !NativeTutorial.IsInitialModeFourSelection(9, 1, 0, true, 10001, 1, 4, 0)
            && !NativeTutorial.IsInitialModeFourSelection(9, 1, 0, true, 10001, 0, 4, 1),
            "initial mode4 normalization rejects wrong job/map, noninitial state, closed selection, difficulty or flag");
        Check(NativeTutorial.LevelUpMapIdFor(0) == 61001
            && NativeTutorial.LevelUpMapIdFor(9) == 61009
            && NativeTutorial.LevelUpMapIdFor(10) == 61016
            && NativeTutorial.LevelUpMapIdFor(11) == 61023,
            "tutorial level-up maps follow each client-selected tutorial dungeon");
        for (int job = 0; job < NativeJobIds.Count; job++)
            if (job is not (9 or 10 or 11))
            {
                Check(NativeTutorial.DungeonIdFor((byte)job) == 10000,
                    $"class {NativeJobIds.TagFor(job)} shares the generic tutorial dungeon");
                Check(NativeTutorial.LevelUpMapIdFor((byte)job) == 61001,
                    $"class {NativeJobIds.TagFor(job)} levels up in generic tutorial room 61001");
            }

        // Every selectable tutorial dungeon must load for the class that uses
        // it, otherwise the entry check would reject the character at CMD15.
        var maps = NativeMapCatalog.Load(archive);
        foreach (int job in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 })
        {
            var scene = NativeTutorial.Load(archive, (byte)job, maps);
            Check(scene.Job == job && scene.DungeonId == NativeTutorial.DungeonIdFor((byte)job)
                && scene.Monsters.Count > 0 && scene.Width > 0,
                $"class {NativeJobIds.TagFor(job)} tutorial scene loads from dungeon {NativeTutorial.DungeonIdFor((byte)job)}");
            Check(scene.MinimumRequiredLevel == 1 && scene.NoFatigue,
                $"class {NativeJobIds.TagFor(job)} tutorial stays a level-1 no-fatigue introduction");
            Check(scene.Maps.Values.Any(mapsInRoom => mapsInRoom.Contains(NativeTutorial.LevelUpMapIdFor((byte)job))),
                $"class {NativeJobIds.TagFor(job)} scene contains level-up room {NativeTutorial.LevelUpMapIdFor((byte)job)}");
        }

        Console.WriteLine("PASS native all-class tutorial dialogue and dungeon catalogue");
    }

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native tutorial catalogue selftest failed: " + operation);
    }
}
