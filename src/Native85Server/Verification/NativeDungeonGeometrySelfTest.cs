using Native85Server.Data;

namespace Native85Server.Verification;

/// <summary>Native fixed-count ScanInt semantics and actual GlobalTutorial map coverage.</summary>
internal static class NativeDungeonGeometrySelfTest
{
    internal static void Run(NativePvfArchive archive)
    {
        ScriptToken[] fields =
        [
            new(5, 0, "[pathgate pos]"),
            new(2, 26, null), new(2, 241, null), new(2, 921, null), new(2, 265, null),
            new(5, 0, "[sound]"), new(7, 0, "M_GRAKKARAK"), new(7, 0, "AMB_FOREST_03"), new(5, 0, "[/sound]"),
            new(5, 0, "[monster]")
        ];
        int cursor = 0;
        Check(NativeDungeonSceneLoader.ReadPathGateGeometry(fields, ref cursor)
                .SequenceEqual(new[] { 26, 241, 921, 265, 0, 0, 0, 0 })
            && cursor == 8 && fields[cursor + 1].Text == "[monster]",
            "four numeric coordinates consume four following nonnumeric tokens as zero without swallowing the next section");

        ScriptToken[] numeric =
        [
            new(5, 0, "[pathgate recognize range]"),
            new(3, 0xFFFFFFFF, null), new(4, BitConverter.SingleToUInt32Bits(-17.75f), null),
            new(2, 0, null), new(2, 10, null), new(2, 20, null), new(2, 30, null), new(2, 40, null), new(2, 50, null),
            new(5, 0, "[monster]")
        ];
        cursor = 0;
        Check(NativeDungeonSceneLoader.ReadPathGateGeometry(numeric, ref cursor)
                .SequenceEqual(new[] { -1, -17, 0, 10, 20, 30, 40, 50 })
            && cursor == 8 && numeric[cursor + 1].Text == "[monster]",
            "native ScanInt accepts signed hexadecimal and truncates floating values toward zero");
        cursor = 0;
        Check(NativeDungeonSceneLoader.ReadPathGateGeometry([new(5, 0, "[pathgate pos]"), new(2, 77, null)], ref cursor)
                .SequenceEqual(new[] { 77, 0, 0, 0, 0, 0, 0, 0 }) && cursor == 1,
            "repeated native EOF scans contribute zero without reading beyond the token list");

        var dungeon = NativeDungeonCatalog.For(archive).Get(3506);
        var maze = dungeon.Mazes.Single(value => value.QuestType == -1);
        var scene = NativeDungeonSceneLoader.Load(archive, 0, dungeon, maze,
            maze.Starts.Single(), maze.Bosses.Single(), NativeMapCatalog.For(archive));
        Check(scene.Monsters.Keys.Order().SequenceEqual(new[] { 25205, 25206, 25207 })
            && scene.Monsters[25205].Length == 5 && scene.Monsters[25206].Length == 6 && scene.Monsters[25207].Length == 6
            && scene.Monsters[25207].Any(monster => monster.Id == 62026 && monster.Kind == 3),
            "actual GlobalTutorial PVF loads all three rooms and the native boss after its short gate coordinate block");
        Check(scene.Geometry[25206].PathGatePositions.SequenceEqual(new[] { 26, 241, 921, 265, 0, 0, 0, 0 })
            && scene.Geometry[25205].PathGatePositions.SequenceEqual(new[] { 12, 242, 1110, 255, 878, 138, 88, 683 })
            && scene.Geometry[25207].PathGatePositions.SequenceEqual(new[] { 12, 242, 1110, 255, 913, 137, 143, 353 })
            && scene.Geometry.Values.All(geometry => geometry.PathGateRecognizeRanges.All(value => value == 0)),
            "real four-coordinate and eight-coordinate map geometry preserve native zero defaults for omitted recognition ranges");
        Console.WriteLine("PASS native pathgate ScanInt token consumption, numeric conversion, EOF and real GlobalTutorial three-room scene loading; gameplay remains separate");
    }

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native dungeon geometry selftest failed: " + operation);
    }
}
