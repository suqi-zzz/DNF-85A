using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeTownTravelSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory)
    {
        Directory.CreateDirectory(directory);
        var travel = NativeTownTravelCatalog.For(archive);
        var towns = NativeTownCatalog.For(archive);
        Check(ReferenceEquals(travel, NativeTownTravelCatalog.For(archive))
            && travel.Areas.Count == towns.Towns.Values.Sum(town => town.Areas.Count),
            "every real town area belongs to its own immutable archive travel catalog");
        const string pairedSkill = "skill/thief/nicolasblackareaex.skl";
        Check(archive.Entries.ContainsKey("skill/thief/(r)nicolasblackareaex.skl")
            && archive.Tokens(pairedSkill).First().SourcePath == pairedSkill,
            "LoadStreamFromPack selects an existing unprefixed script before its server variant");
        Check(travel.TryGetArea(1, 1, out var seria) && seria.ServerMap.Resource == "map/elvengard/(r)gate.map"
            && seria.HasRouteTo(1, 0) && !seria.HasRouteTo(3, 0),
            "Seria's logical Gate.map uses the native server variant and its declared town route");
        Check(seria!.ServerMap.MovablePaths.Any(path => path.DestinationVillage == 1
                && path.DestinationArea == 0 && path.Rectangle == new NativeTownTravelRectangle(330, 324, 289, 24))
            && seria.ServerMap.MovablePaths.Any(path => path.DestinationVillage == -2 && path.DestinationArea == -2),
            "the actual server gate retains its ordinary and specialized destinations without invented defaults");
        Check(travel.TryGetArea(1, 0, out var outside) && outside.ContainsVirtualPosition(785, 158)
            && outside.ServerMap.VirtualAreas.Any(area => area.Rectangle == new NativeTownTravelRectangle(729, 157, 109, 40))
            && !outside.ContainsVirtualPosition(785, 100),
            "the client's observed destination coordinate belongs to the PVF virtual walkway, not a hard-coded server spawn");
        Check(travel.TryGetArea(2, 1, out var hendon)
            && hendon.ServerMap.MovablePaths.Any(path => path.QuestConditions.SequenceEqual(new[] { 4652 }))
            && hendon.ServerMap.VirtualAreas.Any(area => area.QuestConditions.SequenceEqual(new[] { 4652 })),
            "travel and virtual-area quest conditions remain attached to their own PVF rows");
        var fallbackTown = towns.Towns.Values.FirstOrDefault(town => town.Areas.ContainsKey(1)
            && !town.Areas.Values.Any(area => area.Type == "[gate]"));
        if (fallbackTown == null)
            throw new InvalidDataException("The current PVF has no town fixture for native area-1 gate fallback.");
        using (var fallbackArchive = new NativePvfArchive(archive.Path))
        {
            var fallbackCatalog = NativeTownCatalog.For(fallbackArchive);
            Check(fallbackCatalog.Towns[fallbackTown.Id].Areas[1].Type != "[gate]"
                && fallbackCatalog.Towns[fallbackTown.Id].GateArea == 1,
                "the actual PVF town without a gate uses the native area-1 fallback");
            string database = Path.Combine(directory, "town-without-explicit-gate.db");
            var store = new LocalStore(database);
            var template = CharacterTemplates.Load(fallbackArchive)[0];
            var account = store.Login("town-no-gate", 20, 1);
            Check(store.Create(account, "TownNoGate"u8.ToArray(), template) == 0,
                "create an isolated owner for the PVF gate fallback");
            var character = store.Characters(account.Id).Single();
            var loaded = store.LoadCharacter(account.Id, character.Id, template, fallbackArchive);
            var moved = loaded with { State = loaded.State with
                { Village = fallbackTown.Id, Area = 0, X = 432, Y = 217, Direction = 5 } };
            using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={database}"))
            {
                db.Open(); using var update = db.CreateCommand();
                update.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$character";
                update.Parameters.AddWithValue("$document", System.Text.Json.JsonSerializer.Serialize(moved.State));
                update.Parameters.AddWithValue("$character", character.Id);
                Check(update.ExecuteNonQuery() == 1, "persist the isolated changed-town arrival position");
            }
            var restored = store.EnterTownOnSelection(account.Id, character.Id, template, fallbackArchive,
                fallbackCatalog, 86400, 156, NativeBlacklistRules.Load(fallbackArchive), 1_000_000);
            Check(restored.State is { Area: 1, X: 432, Y: 217, Direction: 5 },
                "selection returns to the native fallback area while preserving coordinates when PVF defines no gate spawn");
        }
        Check(!travel.TryGetArea(1, 254, out _) && !seria.HasRouteTo(-2, -2),
            "unknown areas and specialized negative route sentinels are not fabricated ordinary town destinations");

        const string gatePath = "map/elvengard/(r)gate.map";
        const string clientGate = "map/elvengard/(f)gate.map";
        const string outsidePath = "map/elvengard/elvengard.map";
        byte[] changedGate = NativePvfFixture.ChangeAfter(archive, gatePath, "[town movable area]", 1, 500);
        byte[] changedOutside = NativePvfFixture.ChangeAfter(archive, outsidePath, "[virtual movable area]", 5, 1200);
        const string townPath = "town/elvengard.twn";
        var townTokens = archive.Tokens(townPath);
        int gate = Enumerable.Range(0, townTokens.Count).First(index =>
            townTokens[index].Type == 7 && townTokens[index].Text == "[gate]");
        int gateStart = Enumerable.Range(0, gate).Last(i => townTokens[i].Text == "[area]");
        int gateEnd = Enumerable.Range(gate, townTokens.Count - gate).First(i => townTokens[i].Text == "[/area]");
        var replacementGate = townTokens.Skip(gateStart + 1).Take(gateEnd - gateStart).ToArray();
        replacementGate[gate - gateStart] = new ScriptToken(3, 511, null);
        byte[] changedTown = NativePvfFixture.AppendCopiedSection(archive, townPath, "[area]", replacementGate, archive.Read(townPath));
        string changedPath = Path.Combine(directory, "town-travel-generation.pvf");
        NativePvfFixture.Write(archive, changedPath, new Dictionary<string, byte[]>
        { [gatePath] = changedGate, [outsidePath] = changedOutside, [townPath] = changedTown, [clientGate] = [0] });
        using (var changedArchive = new NativePvfArchive(changedPath))
        {
            var changed = NativeTownTravelCatalog.For(changedArchive);
            Check(NativeCharacterInitialData.Town(changedArchive, 1).X == 511 &&
                NativeCharacterInitialData.Town(archive, 1).X != 511,
                "a later definition of the same area replaces its spawn and accepts a native hexadecimal ScanInt");
            Check(changed.TryGetArea(1, 1, out var changedSeria)
                && changedSeria.ServerMap.MovablePaths[0].Rectangle.X == 500
                && seria.ServerMap.MovablePaths[0].Rectangle.X == 330
                && changedArchive.Tokens(seria.RequestedMapResource).First().SourcePath == gatePath,
                "the logical script and geometry use the current server map even if the client variant cannot be parsed");
            Check(changed.TryGetArea(1, 0, out var changedArea) && !changedArea.ContainsVirtualPosition(785, 158)
                && changedArea.ContainsVirtualPosition(1250, 158) && outside!.ContainsVirtualPosition(785, 158),
                "updated PVF walkway coordinates control diagnostic membership without changing previous generations or clamping requests");
        }

        // Repoint one real area at a nonexistent exact relative map path.
        // A reader must reject that resource instead of inventing a route.
        var twn = archive.Tokens("town/elvengard.twn");
        var missing = archive.Tokens("dungeon/tutorial/tutorial.dgn").First(token => token.Type == 7
            && token.Text != null && token.Text.EndsWith(".ani", StringComparison.OrdinalIgnoreCase));
        var mapToken = twn.First(token => token.Type == 7
            && string.Equals(token.Text, "Elvengard/Elvengard.map", StringComparison.OrdinalIgnoreCase));
        string invalidPath = Path.Combine(directory, "town-travel-missing-resource.pvf");
        NativePvfFixture.Write(archive, invalidPath, new Dictionary<string, byte[]>
        { ["town/elvengard.twn"] = NativePvfFixture.ChangeToken(archive, "town/elvengard.twn", mapToken, missing.Raw) });
        using (var invalid = new NativePvfArchive(invalidPath))
        {
            bool rejected = false;
            try { _ = NativeTownTravelCatalog.For(invalid); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "a missing or non-map town resource is rejected rather than silently replaced by another map");
        }
        Console.WriteLine("PASS native PVF town travel rectangles/routes, exact map variants, quest metadata and encrypted generation isolation; diagnostics do not clamp or add native admission rules");
    }

    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native town travel selftest failed: " + operation); }
}
