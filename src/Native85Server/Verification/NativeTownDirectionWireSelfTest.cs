using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

/// <summary>Preserve native town direction bytes through actual encrypted dispatch and storage.</summary>
internal static class NativeTownDirectionWireSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var town = NativeTownCatalog.For(archive).Towns[1];
        Check(town.Areas.ContainsKey(0) && town.Areas[1].Type == "[gate]",
            "the real Elvengard normal area and Seria gate exist in the current PVF");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));

        // The native reader stores a char rather than a left/right boolean.
        // Exercise every possible byte at that boundary, independently of
        // the representative real TCP directions below.
        for (int value = byte.MinValue; value <= byte.MaxValue; value++)
        {
            byte direction = checked((byte)value);
            var area = SessionReports.TownArea(Area(0, direction));
            var position = SessionReports.TownPosition(Position(direction));
            Check(area.Direction == direction && position.Direction == direction,
                $"town request readers preserve direction byte {value}");
        }

        foreach (byte job in templates.Keys.Order())
        {
            string login = $"town-dir-{job}";
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"DirJ{job}"), templates[job]) == 0,
                $"job {job}: create isolated native direction fixture");
            var role = store.Characters(account.Id).Single();
            _ = Load();
            var levelTwo = store.TutorialLevelUp(account.Id, role.Id, templates[job], archive,
                NativeTutorial.LevelUpMapIdFor(job));
            _ = store.SetTutorialFlag(account.Id, role.Id, 31);

            // Explicit synthetic fixture in this test-owned database only:
            // begin each profession in the real Seria room and satisfy only
            // its current PVF town-entry prerequisites. This tests direction
            // handling without weakening production admission or pretending
            // these completions happened to a player's saved character.
            var fixture = Load();
            var requirement = town.JobPermissions.GetValueOrDefault(job) ?? town.Permission;
            Check(levelTwo.Character.Level >= requirement.MinimumLevel,
                $"job {job}: the ordinary real level2 fixture satisfies the selected town level requirement");
            byte[] completed = fixture.State.ClearedQuests.ToArray();
            foreach (int quest in requirement.CompletedQuests) completed[quest] = 1;
            SaveFixture(fixture.State with
            {
                Village = 1, Area = 1, X = 200, Y = 250, Direction = 0, ClearedQuests = completed
            });
            Check(town.CheckEntry(Load()) == 0, $"job {job}: retain the production PVF admission owner");

            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            try
            {
                await client.Login(login); await client.Select(); await Barrier(client);
                ushort uid = WorldUid(client.Seen);

                int first = client.Seen.Count;
                // Exact observed application fields: village1/area0,
                // x785/y158, direction5, original gate village1/area1.
                await client.Send(36, Area(0, 5));
                await Barrier(client);
                var moved = client.Seen.Skip(first).ToArray();
                Check(!moved.Any(packet => packet.Class == 1 && packet.Id == 36),
                    $"job {job}: legitimate direction5 does not create a town-entry error ACK");
                CheckArea(moved, uid, 785, 158, 5, job);
                var afterArea = Load();
                Check(afterArea.State.Village == 1 && afterArea.State.Area == 0
                    && afterArea.State.X == 785 && afterArea.State.Y == 158 && afterArea.State.Direction == 5,
                    $"job {job}: real CMD36 persists the complete observed direction byte and location");

                foreach (byte direction in new byte[] { 2, 5, 8, 9, 255, 8 })
                {
                    first = client.Seen.Count;
                    await client.Send(35, Position(direction));
                    await Barrier(client);
                    var notification = client.Seen.Skip(first).Single(packet => packet.Class == 0
                        && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_POSITION);
                    Check(notification.Body.AsSpan(0, 9).SequenceEqual(new byte[]
                        { (byte)uid, (byte)(uid >> 8), 0x12, 3, 160, 0, direction, 0x34, 0x12 }),
                        $"job {job}: NOTI22 preserves direction byte {direction} and the native position context");
                    Check(Load().State.Direction == direction && Load().State.X == 786 && Load().State.Y == 160,
                        $"job {job}: CMD35 direction byte {direction} survives a real database reload");
                }

                string beforeInvalid = JsonSerializer.Serialize(Load());
                first = client.Seen.Count;
                await client.Send(36, Area(byte.MaxValue, 9));
                var denied = await client.ReadUntil(1, 36); await Barrier(client);
                Check(denied.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 })
                    && beforeInvalid == JsonSerializer.Serialize(Load())
                    && !client.Seen.Skip(first).Any(packet => packet.Class == 0
                        && packet.Id is (ushort)NotificationType.ENUM_NOTIPACKET_USER_AREA
                            or (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS),
                    $"job {job}: accepting native directions does not admit an undefined PVF area");

                await client.Send(7, []); await client.ReadUntil(1, 7);
                first = client.Seen.Count;
                await client.Select(); await Barrier(client);
                var gate = town.Areas[town.GateArea];
                var entry = client.Seen.Skip(first).Single(packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS);
                var restored = new LocalStore(database).LoadCharacter(account.Id, role.Id, templates[job], archive);
                Check(entry.Body[0] == town.Id && entry.Body[1] == gate.Id
                    && BinaryPrimitives.ReadUInt16LittleEndian(entry.Body.AsSpan(6)) == gate.Arguments[0]
                    && BinaryPrimitives.ReadUInt16LittleEndian(entry.Body.AsSpan(8)) == gate.Arguments[1]
                    && entry.Body[10] == 8 && restored.State.Area == gate.Id
                    && restored.State.X == gate.Arguments[0] && restored.State.Y == gate.Arguments[1]
                    && restored.State.Direction == 8,
                    $"job {job}: reselection publishes and persists the current town's PVF gate and coordinates");
                var potion = NativeItemCatalog.For(archive).Get(NativeStackableUseCatalog.TeleportPotionId);
                var pickup = store.PickupMonsterStackable(account.Id, role.Id, templates[job], archive,
                    NativeItemFactory.Standalone.CreateDefault(potion, 2, 0));
                Check(pickup.Error == 0, "prepare owned teleport potions in the isolated inventory");
                using var request = new PacketWriter();
                request.U16(checked((ushort)pickup.DestinationSlot)); request.U32((uint)potion.Id);
                request.Byte(0); request.Byte((byte)town.Id);
                await client.Send(237, request.ToArray()); await Barrier(client);
                Check(Load().State.Items.Single(item => item.ItemId == potion.Id).Count == 2,
                    "actor below the potion's required level keeps both doses");
                using var fixtureDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
                fixtureDb.Open();
                using var fixtureSql = fixtureDb.CreateCommand();
                fixtureSql.CommandText = "UPDATE characters SET level=$lv WHERE id=$id";
                fixtureSql.Parameters.AddWithValue("$id", role.Id);
                fixtureSql.Parameters.AddWithValue("$lv", potion.MinimumLevel);
                Check(fixtureSql.ExecuteNonQuery() == 1, "set this isolated user to the required potion level");
                await client.Send(36, Area(0, 5)); await Barrier(client);
                var beforeTravel = JsonSerializer.Serialize(Load());
                fixtureSql.CommandText = "CREATE TRIGGER deny_potion_consume BEFORE UPDATE OF document ON character_world_state BEGIN SELECT RAISE(ABORT,'test'); END";
                fixtureSql.ExecuteNonQuery();
                try
                {
                    await client.Send(237, request.ToArray());
                    Check((await client.ReadUntil(1, 237)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 17 })
                        && beforeTravel == JsonSerializer.Serialize(Load()), "failed potion transaction preserves inventory and location");
                }
                finally { fixtureSql.CommandText = "DROP TRIGGER deny_potion_consume"; fixtureSql.ExecuteNonQuery(); }
                first = client.Seen.Count;
                byte[] frame = client.Encode(237, request.ToArray());
                await client.Write(frame);
                var teleportAck = await client.ReadUntil(1, 237);
                var afterTravel = Load();
                var center = NativeTownTravelCatalog.For(archive).Areas[(town.Id, gate.Id)].GateCenter();
                var published = client.Seen.Skip(first).Select(p => (p.Class, p.Id)).ToList();
                Check(teleportAck.Body.AsSpan(0, 7).SequenceEqual(NativeTeleportPackets.Success((ushort)pickup.DestinationSlot, potion.Id))
                    && published.IndexOf((1, (ushort)CommandType.ENUM_CMDPACKET_USE_STACKABLE)) >= 0
                    && published.IndexOf((0, 24)) > published.IndexOf((1, (ushort)CommandType.ENUM_CMDPACKET_USE_STACKABLE))
                    && published.IndexOf((0, 14)) > published.IndexOf((0, 24))
                    && afterTravel.State.Area == gate.Id && (afterTravel.State.X, afterTravel.State.Y) == center
                    && afterTravel.State.Items.Single(item => item.ItemId == potion.Id).Count == 1,
                    "CMD237 publishes use, gate arrival, inventory and ACK after committing the PVF center and one dose");
                await client.Write(frame); await Barrier(client);
                Check(JsonSerializer.Serialize(Load()) == JsonSerializer.Serialize(afterTravel),
                    "replaying the same teleport frame cannot consume the second dose");
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
            {
                throw new InvalidDataException($"Town direction wire selftest failed job={job}; "
                    + $"packets={string.Join(',', client.Seen.Select(packet => $"{packet.Class}/{packet.Id}"))}; log={log}", error);
            }

            LoadedCharacter Load() => store.LoadCharacter(account.Id, role.Id, templates[job], archive);
            void SaveFixture(WorldState state)
            {
                using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
                db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
                command.Parameters.AddWithValue("$id", role.Id);
                command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
                Check(command.ExecuteNonQuery() == 1, "save only this isolated synthetic permission/location fixture");
                transaction.Commit();
            }
        }
        Console.WriteLine("PASS all-12-job encrypted Seria exit with native direction5, byte-valued town movement, exact area notifications, unknown-area rejection and direction8 reselection persistence");
    }

    internal static byte[] Area(byte area, byte direction)
    {
        using var packet = new PacketWriter();
        packet.Byte(1); packet.Byte(area); packet.U16(785); packet.U16(158); packet.Byte(direction);
        packet.U16(1); packet.U16(1); packet.Bytes(Enumerable.Repeat((byte)0xA7, 5).ToArray());
        return packet.ToArray();
    }
    private static byte[] Position(byte direction)
    {
        using var packet = new PacketWriter();
        packet.U16(786); packet.U16(160); packet.Byte(direction); packet.U16(0x1234);
        packet.Bytes(Enumerable.Repeat((byte)0xA7, 9).ToArray()); return packet.ToArray();
    }
    private static ushort WorldUid(IEnumerable<NativePacket> seen)
        => BinaryPrimitives.ReadUInt16LittleEndian(seen.Last(packet => packet.Class == 0
            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO && packet.Body[0] == 0).Body.AsSpan(3));
    private static void CheckArea(IReadOnlyList<NativePacket> packets, ushort uid, ushort x, ushort y, byte direction, byte job)
    {
        var area = packets.Single(packet => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_AREA);
        var users = packets.Single(packet => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS);
        Check(area.Body.AsSpan(0, 9).SequenceEqual(new byte[]
            { (byte)uid, (byte)(uid >> 8), 1, 0, (byte)x, (byte)(x >> 8), (byte)y, (byte)(y >> 8), direction })
            && users.Body.AsSpan(0, 11).SequenceEqual(new byte[]
            { 1, 0, 1, 0, (byte)uid, (byte)(uid >> 8), (byte)x, (byte)(x >> 8), (byte)y, (byte)(y >> 8), direction }),
            $"job {job}: NOTI23/24 attach the actual town actor with its unmodified direction byte");
    }
    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
    { await client.Send(439, []); Check((await client.ReadUntil(1, 439)).Body[0] == 1, "ordered real encrypted response barrier"); }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native town direction wire selftest failed: " + operation); }
}
