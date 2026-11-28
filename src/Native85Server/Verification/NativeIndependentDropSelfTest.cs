using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeIndependentDropSelfTest
{
    internal static void Run(NativePvfArchive archive)
    {
        var drops = NativeIndependentDropCatalog.For(archive);
        Check(drops.Lists.Count == 142 && drops.Lists.ContainsKey(1) && drops.Lists.ContainsKey(160)
            && !drops.Lists.ContainsKey(109)
            && drops.Lists[1].Items[0] == new NativeIndependentDropItem(290000, 1)
            && drops.Lists[1].TotalWeight > 1,
            "independentdrop.lst file keys stay sparse and resolve their separate weighted files");
        Check(drops.Entries.Count == 2619 && drops.Entries.Count(entry => entry.DungeonId == 0) == 2468
            && drops.Entries.All(entry => entry.DifficultyRates.Length == 5 && entry.AttemptsByPartyCount.Length == 4
                && entry.MaximumAccepted >= 0 && entry.ListFlag is >= 0 and <= 2)
            && drops.RateControls.Count != 0,
            "independent_drop.etc parses native 17-integer records, four party attempt counts, flags and rate controls");
        Check(drops.ForBaseMonster(62246).Count == 0
            && drops.ForBaseMonster(62525).Count == 0
            && drops.ForBaseMonster(64005).Count == 0,
            "DGN10003 monster script IDs have no matching dungeon-zero independent-drop rows");
        Console.WriteLine("PASS sparse independent-drop list references, native record grammar and tutorial monster lookup");

        static void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidDataException("Native independent-drop selftest failed: " + name);
        }
    }
}
