using Native85Server.Data;

namespace Native85Server.Verification;

/// <summary>Actual PVF admission, map ownership and archive generation isolation.</summary>
internal static class NativeGlobalTutorialSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory)
    {
        Directory.CreateDirectory(directory);
        var catalog = NativeGlobalTutorialCatalog.For(archive);
        Check(ReferenceEquals(catalog, NativeGlobalTutorialCatalog.For(archive))
            && catalog.Definitions.Keys.Order().SequenceEqual(Enumerable.Range(0, 9).Select(job => (byte)job)),
            "the real character list configures exactly its nine listed professions and shares one archive-owned catalog");
        var maps = NativeMapCatalog.For(archive);
        for (byte job = 0; job < 9; job++)
        {
            Check(catalog.TryGet(job, out var tutorial) && tutorial.Job == job && tutorial.DungeonId == 3506
                && tutorial.Resource.StartsWith("etc/globaltutorialinfo/", StringComparison.Ordinal),
                $"listed native profession {job} keeps its own script and PVF dungeon index");
            var scene = catalog.LoadScene(job, maps);
            Check(scene.Job == job && scene.DungeonId == 3506 && scene.Width == 3 && scene.Height == 1
                && scene.StartX == 0 && scene.StartY == 0 && scene.BossX == 2 && scene.BossY == 0
                && scene.Monsters.Keys.Order().SequenceEqual(new[] { 25205, 25206, 25207 })
                && scene.Monsters.Values.Sum(monsters => monsters.Length) == 17,
                $"listed native profession {job} builds all three GlobalTutorial rooms from its archive");
        }
        foreach (byte job in new byte[] { 9, 10, 11, byte.MaxValue })
        {
            Check(!catalog.TryGet(job, out _), $"unconfigured profession {job} has no fabricated GlobalTutorial");
            bool rejected = false;
            try { _ = catalog.LoadScene(job, maps); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, $"unconfigured profession {job} cannot load another profession's scene");
        }
        Check(catalog.IsDungeon(3506) && !catalog.IsDungeon(10000) && !catalog.IsDungeon(0),
            "GlobalTutorial membership follows configured indices rather than all existing dungeons");

        // One explicitly isolated, CRC-valid archive variant removes a list
        // entry and configures a previously absent profession with another
        // real dungeon. No production PVF or stored role is changed.
        const string listPath = "etc/globaltutorialinfo/characterlist.lst";
        const string classPath = "etc/globaltutorialinfo/fighter.etc";
        var listTokens = archive.Tokens(listPath);
        var removed = listTokens.Single(token => token.Type == 7 && token.Text == "swordman.etc");
        byte[] listBytes = archive.Read(listPath);
        byte[] reducedList = listBytes.Take(removed.SourceOffset).Concat(listBytes.Skip(removed.SourceOffset + 5)).ToArray();
        var classTokens = archive.Tokens(classPath);
        var remappedTag = archive.Tokens("etc/tutorialinfo.etc").Single(token => token.Type == 5 && token.Text == "[at swordman]");
        byte[] changedClass = NativePvfFixture.ChangeToken(archive, classPath, classTokens[0], remappedTag.Raw);
        changedClass = NativePvfFixture.ChangeAfter(archive, classPath, "[dungeonindex]", 1, 10003, changedClass);
        string changedPath = Path.Combine(directory, "globaltutorial-generation-variant.pvf");
        NativePvfFixture.Write(archive, changedPath, new Dictionary<string, byte[]>
        {
            [listPath] = reducedList,
            [classPath] = changedClass
        });
        using (var changedArchive = new NativePvfArchive(changedPath))
        {
            var changed = NativeGlobalTutorialCatalog.For(changedArchive);
            Check(!ReferenceEquals(catalog, changed) && !changed.TryGet(0, out _) && !changed.TryGet(1, out _)
                && changed.TryGet(11, out var tutorial) && tutorial.DungeonId == 10003
                && changed.Definitions.Count == 8,
                "new generation uses list membership and actual job headings, including a newly configured profession");
            var scene = changed.LoadScene(11);
            Check(scene.Job == 11 && scene.DungeonId == 10003 && scene.Monsters.ContainsKey(61022)
                && changed.IsDungeon(10003) && catalog.TryGet(0, out var original) && original.DungeonId == 3506
                && catalog.TryGet(1, out var fighter) && fighter.DungeonId == 3506 && !catalog.TryGet(11, out _),
                "new generation loads its changed dungeon while the previous catalog keeps its original profession mapping");
        }
        Console.WriteLine("PASS PVF GlobalTutorial list/job/dungeon admission, all nine native three-room scenes, absent-job rejection and generation isolation");
    }

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native GlobalTutorial selftest failed: " + operation);
    }
}
