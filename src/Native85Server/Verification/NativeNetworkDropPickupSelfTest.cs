using System.Buffers.Binary;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeNetworkDropPickupSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var template = templates[11];
        var account = store.Login("wire-drop-pickup", 20, 1);
        if (store.Create(account, "WireDropPickup"u8.ToArray(), template) != 0)
            throw new InvalidDataException("Could not create isolated TCP drop-pickup character.");
        var character = store.Characters(account.Id).Single();
        var before = store.LoadCharacter(account.Id, character.Id, template, archive);

        uint seed = FindSeedForEveryStartingMap(archive);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log,
            tutorialDropGenerator: currentArchive => NativeTutorialMonsterDropGenerator.CreateForTest(currentArchive, seed),
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
        await client.Login("wire-drop-pickup");
        await client.Select();

        await client.Send(15, []);
        await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
        using (var request = new PacketWriter())
        {
            request.U16(10003); request.Byte(0); request.Byte(0); request.Byte(0);
            await client.Send(16, request.ToArray());
        }
        var startMapPacket = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
        var monster = ParseFirstEnemy(startMapPacket.Body);

        using (var request = new PacketWriter())
        {
            request.U32(0); request.U32(0);
            await client.Send(37, request.ToArray());
        }
        await client.ReadUntil(1, 37);
        await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING);

        await client.Send(39, DieMonster(monster.Uid, monster.TemplateId));
        var death = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER);
        var dropCatalog = NativeItemCatalog.For(archive);
        var stackable = ParseStackableDrop(death.Body, dropCatalog);
        ushort worldUid = ReadWorldUid(client.Seen);

        byte[] pickup = Pickup(stackable.DropUid);
        await client.Send(43, pickup);
        var gained = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_GET_ITEM);
        var ack = await client.ReadUntil(1, 43);
        Check(ack.Body.Length > 0 && ack.Body[0] == 1,
            "successful CMD43 returns the native success byte after NOTI39, with cipher alignment tail permitted");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(gained.Body) == stackable.DropUid
            && BinaryPrimitives.ReadUInt16LittleEndian(gained.Body.AsSpan(2)) == worldUid,
            "actual TCP CMD43 publishes NOTI39 for the server-owned UID and selected world UID");

        var reloaded = new LocalStore(database).LoadCharacter(account.Id, character.Id, template, archive);
        int originalCount = before.State.Items.Where(item => item.ItemId == stackable.ItemId).Sum(item => item.Count);
        int afterCount = reloaded.State.Items.Where(item => item.ItemId == stackable.ItemId).Sum(item => item.Count);
        Check(afterCount >= originalCount + stackable.Count,
            "successful TCP pickup persists the server-selected stackable in the SQLite inventory transaction");

        await client.Send(43, pickup);
        var replay = await client.ReadUntil(1, 43);
        Check(replay.Body.Length >= 2 && replay.Body[0] == 0 && replay.Body[1] == 21,
            "replaying a consumed map UID is rejected and cannot duplicate the persisted item");
        var afterReplay = new LocalStore(database).LoadCharacter(account.Id, character.Id, template, archive);
        Check(afterReplay.State.Items.Where(item => item.ItemId == stackable.ItemId).Sum(item => item.Count) == afterCount,
            "replayed CMD43 leaves the persisted item unchanged");

        Console.WriteLine($"PASS 真实加密TCP CMD39→NOTI38→CMD43→NOTI39/ACK、SQLite库存提交与UID重放拒绝 item={stackable.ItemId} uid={stackable.DropUid}");
    }

    private static uint FindSeedForEveryStartingMap(NativePvfArchive archive)
    {
        var dungeon = NativeDungeonCatalog.For(archive).Get(10003);
        var maps = NativeMapCatalog.For(archive);
        var scenes = dungeon.Mazes.Where(maze => maze.QuestType == -1)
            .SelectMany(maze => maze.Starts.SelectMany(start => maze.Bosses.Select(boss =>
                NativeDungeonSceneLoader.Load(archive, 11, dungeon, maze, start, boss, maps))))
            .ToArray();
        if (scenes.Length == 0) throw new InvalidDataException("No native tutorial scene variant is available for the network drop test.");

        for (uint seed = 1; seed <= 4096; seed++)
        {
            bool allStartMapsDrop = true;
            foreach (var scene in scenes)
            foreach (int mapId in scene.StartMaps)
            {
                var monster = scene.Monsters[mapId].FirstOrDefault(value => value.Team == 100)
                    ?? throw new InvalidDataException($"Native tutorial start map {mapId} has no enemy to test.");
                try
                {
                    var generated = NativeTutorialMonsterDropGenerator.CreateForTest(archive, seed)
                        .Generate(scene, mapId, monster, suppressRandomDrop: 0, characterLevel: 1, characterMoney: 0);
                    if (!generated.Any(item => item.ItemId != 0 && item.Stackable))
                    {
                        allStartMapsDrop = false;
                        break;
                    }
                }
                catch (NotSupportedException)
                {
                    allStartMapsDrop = false;
                    break;
                }
            }
            if (allStartMapsDrop) return seed;
        }
        throw new InvalidDataException("No deterministic native seed produced a normal stackable drop on every tutorial starting map.");
    }

    private static (ushort Uid, ushort TemplateId) ParseFirstEnemy(byte[] body)
    {
        using var input = new MemoryStream(body);
        using var reader = new BinaryReader(input);
        _ = reader.ReadByte(); _ = reader.ReadByte(); _ = reader.ReadByte();
        _ = reader.ReadInt32(); _ = reader.ReadByte(); _ = reader.ReadByte(); _ = reader.ReadInt32();
        _ = reader.ReadByte(); _ = reader.ReadUInt16();
        int count = reader.ReadByte();
        for (int i = 0; i < count; i++)
        {
            _ = reader.ReadUInt16(); _ = reader.ReadInt32();
            ushort uid = reader.ReadUInt16();
            int templateId = reader.ReadInt32();
            _ = reader.ReadByte(); byte kind = reader.ReadByte();
            _ = reader.ReadByte(); _ = reader.ReadByte();
            if (kind == 0) return (uid, checked((ushort)templateId));
        }
        throw new InvalidDataException("Native START_MAP contained no ordinary enemy for the CMD39 test.");
    }

    private static (ushort DropUid, int ItemId, int Count) ParseStackableDrop(byte[] body, NativeItemCatalog items)
    {
        if (body.Length < 6) throw new InvalidDataException("Native NOTI38 test body is truncated.");
        int count = body[2];
        for (int i = 0; i < count; i++)
        {
            int at = 3 + i * 29;
            if (body.Length < at + 29) throw new InvalidDataException("Native NOTI38 drop row is truncated.");
            ushort uid = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(at));
            int itemId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(at + 2));
            int itemCount = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(at + 7));
            if (itemId != 0 && itemCount > 0 && items.Get(itemId).Stackable) return (uid, itemId, itemCount);
        }
        throw new InvalidDataException("The seeded native CMD39 did not publish a stackable NOTI38 row.");
    }

    private static ushort ReadWorldUid(IReadOnlyList<NativePacket> packets)
    {
        var state = packets.FirstOrDefault(packet => packet.Class == 0
            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE)
            ?? throw new InvalidDataException("The actual character selection did not publish USER_STATE.");
        if (state.Body.Length < 4) throw new InvalidDataException("USER_STATE world UID is truncated.");
        return BinaryPrimitives.ReadUInt16LittleEndian(state.Body.AsSpan(1));
    }

    private static byte[] DieMonster(ushort uid, ushort templateId)
    {
        using var writer = new PacketWriter();
        writer.U16(uid); writer.U16(templateId); writer.U32(0); writer.U32(0);
        writer.U32(0); writer.U32(0); writer.Byte(0);
        writer.U16(0); writer.U16(0); writer.Byte(0); writer.Byte(0); writer.Byte(0); writer.Byte(0);
        writer.U16(0); writer.Byte(0); writer.I32(0); writer.I32(0);
        for (int i = 0; i < 7; i++) writer.U16(0);
        return writer.ToArray();
    }

    private static byte[] Pickup(ushort uid)
    {
        using var writer = new PacketWriter();
        writer.U16(uid); writer.Byte(0); writer.Byte(0);
        writer.U16(0); writer.U16(0); writer.U16(0);
        writer.U16(0); writer.U16(0); writer.U16(0);
        return writer.ToArray();
    }

    private static void Check(bool condition, string operation)
    {
        if (!condition) throw new InvalidDataException("Native network drop-pickup selftest failed: " + operation);
    }
}
