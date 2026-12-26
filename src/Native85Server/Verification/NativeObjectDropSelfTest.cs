using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

/// <summary>Locks the PVF-owned object-drop data, random-owner isolation and START_MAP metadata.</summary>
internal static class NativeObjectDropSelfTest
{
    internal static void Run(NativePvfArchive archive)
    {
        var drops = NativeMonsterDropRules.For(archive, NativeClearRewardRules.Load(archive));
        var artifact=NativeItemCatalog.For(archive).Get(63501);
        var artifactDrop=NativeItemFactory.Standalone.CreateObjectSpecificEquipment(artifact,0,archive);
        Check(artifact.IsCreatureArtifact && artifactDrop.HasGroundEquipmentLayout(artifact) &&
            artifactDrop.Attributes==0 && artifactDrop.AmplifyType==0,"PVF creature artifact uses its own drop layout");
        Check(drops.Object.Probabilities.Count == 4 && drops.Object.PartyMemberBonusRates.Length == 20
            && drops.Object.PartyMemberBonusRates.All(rate => rate == 1.0f),
            "object-drop PVF uses four probability ranges and the native default 5x4 party rate");
        Check(NativeTutorialMonsterDropGenerator.SelectStrictWeighted(
                [new(1001, 5000), new(1002, 5000)], 0) == 1001
            && NativeTutorialMonsterDropGenerator.SelectStrictWeighted(
                [new(1001, 5000), new(1002, 5000)], 4999) == 1001
            && NativeTutorialMonsterDropGenerator.SelectStrictWeighted(
                [new(1001, 5000), new(1002, 5000)], 5000) == 1002
            && NativeTutorialMonsterDropGenerator.SelectStrictWeighted(
                [new(1001, 5000), new(1002, 5000)], 10000) == null,
            "object assignment and dungeon-specific tables use the native strict cumulative boundary");

        const uint seed = 0x6D2B79F5;
        var firstOwners = NativeItemGeneratorRandomOwners.Create(seed);
        var secondOwners = NativeItemGeneratorRandomOwners.Create(seed);
        _ = firstOwners.Monster.Normal.Draw(0, 10000);
        Check(firstOwners.Object.Normal.Draw(2, 10000) == secondOwners.Object.Normal.Draw(2, 10000)
            && firstOwners.Dungeon.Draw(1, 10000) == secondOwners.Dungeon.Draw(1, 10000),
            "monster, object and dungeon generators retain independent native random streams");

        var dungeon = NativeDungeonCatalog.For(archive).Get(1);
        Check(dungeon.SpecialPassiveObjectItems.Count != 0,
            "real DGN1 PVF exposes special passive-object item assignments");
        var maze = dungeon.Mazes.First(value => value.QuestType == -1);
        var scene = NativeDungeonSceneLoader.Load(archive, 0, dungeon, maze,
            maze.Starts[0], maze.Bosses[0], NativeMapCatalog.For(archive));
        var mapActions = scene.SpecialPassiveItemDrops.Where(pair => pair.Value.Length != 0)
            .OrderBy(pair => pair.Key).FirstOrDefault();
        Check(mapActions.Value is { Length: > 0 },
            "real DGN1 maps preserve their item-action assignment index and signed-byte counts");
        Check(mapActions.Value.Any(action => action.RandomDropCount > 0),
            "real DGN1 item action reaches the CObjectDrop random-object route");
        foreach (var action in mapActions.Value)
            Check(action.AssignmentIndex < dungeon.SpecialPassiveObjectItems.Count
                && action.PacketValue01 >= 0,
                "map item actions resolve to a DGN assignment and START_MAP action index");

        var itemFactory1 = new NativeItemFactory(1, seed, new FixedTime());
        var itemFactory2 = new NativeItemFactory(1, seed, new FixedTime());
        var generated1 = NativeTutorialMonsterDropGenerator.CreateForTest(archive, seed, itemFactory1)
            .GenerateObjectDrops(scene, mapActions.Key);
        var generated2 = NativeTutorialMonsterDropGenerator.CreateForTest(archive, seed, itemFactory2)
            .GenerateObjectDrops(scene, mapActions.Key);
        Check(generated1.SequenceEqual(generated2)
            && generated1.All(item => item.Item.Location == "ground" && item.Item.Count > 0
                && mapActions.Value.Any(action => action.PacketValue01 == item.PacketValue01)),
            "real PVF object generation is deterministic per generator seed and preserves each action index");

        var assignedSource = scene.SpecialPassiveItemDrops.OrderBy(pair => pair.Key)
            .SelectMany(pair => pair.Value.Select(action => (MapId: pair.Key, Action: action)))
            .FirstOrDefault(pair => dungeon.SpecialPassiveObjectItems[pair.Action.AssignmentIndex]
                .Items.Any(item => item.Rate > 0));
        Check(assignedSource.Action is not null,
            "real PVF includes an item action with an assigned-item distribution");
        var sourceAction = assignedSource.Action!;
        var assignment = dungeon.SpecialPassiveObjectItems[sourceAction.AssignmentIndex];
        var forcedAction = sourceAction with { AssignedItemCount = 1, RandomDropCount = 0 };
        var forcedActions = scene.SpecialPassiveItemDrops.ToDictionary(pair => pair.Key,
            pair => pair.Key == assignedSource.MapId
                ? pair.Value.Select(action => action == sourceAction ? forcedAction : action).ToArray()
                : pair.Value);
        var forcedScene = scene with { SpecialPassiveItemDrops = forcedActions };
        uint forcedSeed = FindAssignedItemSeed(assignment.Items);
        var expectedOwners = NativeItemGeneratorRandomOwners.Create(forcedSeed);
        int expectedAssignedItem = NativeTutorialMonsterDropGenerator.SelectStrictWeighted(
            assignment.Items, expectedOwners.Object.Normal.Draw(2, 10000))
            ?? throw new InvalidDataException("The deterministic assigned-item seed produced no assignment.");
        var assigned = NativeTutorialMonsterDropGenerator.CreateForTest(archive, forcedSeed,
                new NativeItemFactory(1, forcedSeed, new FixedTime()))
            .GenerateObjectDrops(forcedScene, assignedSource.MapId);
        Check(assigned.Count >= 1 && assigned[0].Item.ItemId == expectedAssignedItem
            && assigned[0].PacketValue01 == sourceAction.PacketValue01,
            "a selected native assigned item is materialized before dungeon drops with its source object's action index");

        var roomScene = forcedScene with { StartMaps = [assignedSource.MapId] };
        var roomGenerator = NativeTutorialMonsterDropGenerator.CreateForTest(archive, forcedSeed,
            new NativeItemFactory(1, forcedSeed, new FixedTime()));
        var run = new TutorialRun(roomScene, 1, monsterDrops: roomGenerator,
            startMapForTest: assignedSource.MapId);
        var assignedGround = run.Current.GroundItems.Snapshot.FirstOrDefault(drop =>
            drop.Item.ItemId == expectedAssignedItem && drop.PacketValue01 == sourceAction.PacketValue01)
            ?? throw new InvalidDataException("TutorialRun did not register the selected PVF object item.");
        byte[] startMap = WorldPackets.TutorialMap(run.Scene, run.Current);
        int itemCountOffset = 17 + checked(run.Current.Monsters.Count * 16);
        int itemCount = startMap[itemCountOffset]; bool foundAssignedRow = false;
        for (int index = 0, offset = itemCountOffset + 1; index < itemCount; index++, offset += 16)
        {
            ushort uid = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(startMap.AsSpan(offset + 1, 2));
            if (uid == assignedGround.UniqueId)
                foundAssignedRow = startMap[offset] == unchecked((byte)sourceAction.PacketValue01);
        }
        Check(foundAssignedRow,
            "TutorialRun first-room creation registers assigned object drops before START_MAP publication");

        var room = new TutorialRoom(scene.StartX, scene.StartY, mapActions.Key, 1, 100, []);
        room.GroundItems.Register(new WorldItem("ground", 0, 100260012, 1, 0, true, 999),
            0, amplifierResolved: true, packetValue01: mapActions.Value[0].PacketValue01);
        var reader = new PacketReader(WorldPackets.TutorialMap(scene, room));
        _ = reader.Byte(); _ = reader.Byte(); _ = reader.Byte(); _ = reader.I32();
        _ = reader.Byte(); _ = reader.Byte(); _ = reader.I32(); _ = reader.Byte(); _ = reader.U16();
        Check(reader.Byte() == 0 && reader.Byte() == 1
            && reader.Byte() == unchecked((byte)mapActions.Value[0].PacketValue01),
            "START_MAP publishes the native object-action packet_value_01 before its ground-item UID");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidDataException($"SELFTEST FAILED: {name}");
        Console.WriteLine($"PASS {name}");
    }

    private static uint FindAssignedItemSeed(IReadOnlyList<NativeDungeonItemRate> assignment)
    {
        for (uint seed = 1; seed < 100_000; seed++)
        {
            var owners = NativeItemGeneratorRandomOwners.Create(seed);
            if (NativeTutorialMonsterDropGenerator.SelectStrictWeighted(
                    assignment, owners.Object.Normal.Draw(2, 10000)) is not null)
                return seed;
        }
        throw new InvalidDataException("Could not find a deterministic object-assignment test seed.");
    }

    private sealed class FixedTime : TimeProvider
    {
        private readonly DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        public override DateTimeOffset GetUtcNow() => _now;
    }
}
