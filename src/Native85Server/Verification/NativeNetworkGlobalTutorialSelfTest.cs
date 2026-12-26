using System.Buffers.Binary;
using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

/// <summary>Real encrypted TCP GlobalTutorial lifecycle against an isolated store.</summary>
internal static class NativeNetworkGlobalTutorialSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var catalog = NativeGlobalTutorialCatalog.For(archive);
        Check(catalog.Definitions.Count == 9, "the native PVF configures nine GlobalTutorial jobs");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));

        foreach (var definition in catalog.Definitions.Values.OrderBy(value => value.Job))
        {
            byte job = definition.Job;
            var fixture = Create($"global-wire-{job}", $"GlobalJ{job}", job);
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            try
            {
                await client.Login(fixture.Login); await client.Select();
                var before = Load(fixture.Account, fixture.Character, job);
                ushort uid = WorldUid(client.Seen);
                var scene = catalog.LoadScene(job);
                var route = Route(scene);
                Check(route.Count == 3 && scene.Monsters.Values.Sum(rows => rows.Count(monster => monster.Team == 100)) == 17,
                    $"job {job}: current native GlobalTutorial has its real three rooms and seventeen enemies");
                int beforeStart = client.Seen.Count;
                NativePacket room = await Start(client, definition.DungeonId);
                CheckDungeonInfo(client.Seen.Skip(beforeStart), scene, job);
                int totalKills = 0;
                for (int step = 0; step < route.Count; step++)
                {
                    Check(room.Body[0] == route[step].X && room.Body[1] == route[step].Y,
                        $"job {job}: START_MAP follows native maze cell {route[step]}");
                    int mapId = BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(14));
                    Check(scene.Monsters.TryGetValue(mapId, out var rows), $"job {job}: actual map {mapId} belongs to its native scene");
                    int count = room.Body[16];
                    Check(count == rows!.Length, $"job {job}: START_MAP contains the actual PVF monster rows");
                    await Finish(client, step == 0);
                    var enemies = new List<(ushort Uid, TutorialMonster Monster)>();
                    for (int index = 0; index < count; index++)
                    {
                        int offset = 17 + 16 * index;
                        int spawn = BinaryPrimitives.ReadInt32LittleEndian(room.Body.AsSpan(offset + 2));
                        var monster = rows.Single(value => value.SpawnOrder == spawn);
                        Check(BinaryPrimitives.ReadInt32LittleEndian(room.Body.AsSpan(offset + 8)) == monster.Id,
                            $"job {job}: START_MAP template ID is the PVF-owned monster");
                        if (monster.Team == 100)
                            enemies.Add((BinaryPrimitives.ReadUInt16LittleEndian(room.Body.AsSpan(offset + 6)), monster));
                    }
                    // Ordinary enemies first makes the final boss confirmation
                    // share the real clear boundary, without inventing results.
                    foreach (var enemy in enemies.OrderBy(value => NativeDungeonKillStatistics.MonsterRole(value.Monster.Kind) == 3))
                    {
                        await client.Send(39, DieMonster(enemy.Uid));
                        var dead = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER);
                        Check(BinaryPrimitives.ReadUInt16LittleEndian(dead.Body) == enemy.Uid,
                            $"job {job}: authoritative kill notification identifies the actual room UID");
                        totalKills++;
                        if (NativeDungeonKillStatistics.MonsterRole(enemy.Monster.Kind) != 3) continue;
                        using var boss = new PacketWriter(); boss.U16(1); boss.U16(enemy.Uid); boss.U32(0);
                        await client.Send(117, Tail(boss.ToArray(), 24));
                        var acknowledged = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_BOSS_DIE_CHECK);
                        Check(acknowledged.Body.AsSpan(0, 4).SequenceEqual(new byte[] { 1, 1, (byte)enemy.Uid, (byte)(enemy.Uid >> 8) }),
                            $"job {job}: 32-byte CMD117 prefix1 confirms the actual final boss and depleted order");
                        await client.Send(117, Tail(boss.ToArray(), 24));
                        Check((await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_BOSS_DIE_CHECK))
                            .Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 }),
                            $"job {job}: GlobalTutorial boss confirmation replay is rejected");
                    }
                    if (step + 1 < route.Count)
                    {
                        await client.Send(45, Move(route[step + 1].X, route[step + 1].Y));
                        room = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
                    }
                }
                await Barrier(client);
                var runPackets = client.Seen.Skip(beforeStart).ToArray();
                Check(totalKills == 17 && runPackets.Count(packet => packet.Class == 0
                    && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ENABLE_CLEAR_DUNGEON) == 1,
                    $"job {job}: all real GlobalTutorial enemies enable exactly one final clear notification");
                CheckNoReward(runPackets, job);
                int beforeReturn = client.Seen.Count;
                await client.Send(42, []); await Barrier(client);
                var returnPackets = client.Seen.Skip(beforeReturn).ToArray();
                CheckTown(returnPackets, uid, job);
                CheckRestoredSkills(returnPackets, before.State, job, NativeSkillCatalog.For(archive));
                CheckUnchanged(before, Load(fixture.Account, fixture.Character, job), scene.NoFatigue ? 0 : route.Distinct().Count(), job,
                    NativeLuckRules.Load(archive).PointPerFatigue);
                int beforeReplay = client.Seen.Count;
                await client.Send(42, []); await client.Send(132, []); await Barrier(client);
                Check(!client.Seen.Skip(beforeReplay).Any(IsTown)
                    && !client.Seen.Skip(beforeReplay).Any(packet => packet.Class == 1 && packet.Id is 42 or 132)
                    && !client.Seen.Skip(beforeReplay).Any(IsSkills),
                    $"job {job}: town return replay cannot duplicate transitions or create an ACK");
                Check(store.PendingDungeonRounds(fixture.Account.Id, fixture.Character).Count == 0,
                    $"job {job}: tutorial did not prepare or pay a fabricated clear round");
            }
            catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
            {
                throw Failure(job, client, log, error);
            }
        }

        {
            var fixture=Create("global-life","GlobalLife",0);
            var clock=new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await using var lifeHost=new ServerHost(archive,directory,log,clock,
                snapshotTempRootForTest:Path.Combine(directory,"life-snapshots"));
            await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(lifeHost,channel,timeout.Token);
            WorldState Reload()=>Load(fixture.Account,fixture.Character,0).State;
            var seeded=Reload().CreditPaidCoins(1);
            using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                {DataSource=Path.Combine(directory,"native85.db")}.ToString()))
            {
                db.Open();using var grant=db.CreateCommand();
                grant.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
                grant.Parameters.AddWithValue("$state",JsonSerializer.Serialize(seeded));
                grant.Parameters.AddWithValue("$id",fixture.Character);grant.ExecuteNonQuery();
            }
            await client.Login(fixture.Login);await client.Select();
            ushort uid=WorldUid(client.Seen);
            await Start(client,catalog.Definitions[0].DungeonId);await Finish(client,true);
            async Task Fall()
            {
                int start=client.Seen.Count;
                await client.Send(40,[1,0,2,0]);await Barrier(client);
                Check(client.Seen.Skip(start).Count(p=>p.Class==0 && p.Id==32 && p.Body[2]==0 &&
                    BitConverter.ToUInt16(p.Body)==uid)==1,"GlobalTutorial death must identify the selected character");
            }
            await Fall();
            clock.Advance(9999);
            var frame=client.Encode(41,BitConverter.GetBytes(uid));await client.Write(frame);
            var ack=(await client.ReadUntil(1,41)).Body;
            Check(ack[0]==1 && BitConverter.ToUInt16(ack,1)==uid && ack[3]==0 &&
                client.Seen.Last(p=>p.Class==0 && p.Id==32).Body[2]==1,"GlobalTutorial revival before timeout");
            await client.Write(frame);
            Check((await client.ReadUntil(1,41)).Body[0]==0 && Reload().Coins==seeded.Coins-1,"GlobalTutorial single debit on replay");
            int mark=client.Seen.Count;
            clock.Advance(1);await Barrier(client);
            Check(!client.Seen.Skip(mark).Any(IsTown),"GlobalTutorial successful revival cancels the old deadline");
            await Fall();
            clock.Advance(10000);await Barrier(client);
            var returned=client.Seen.Skip(mark).ToArray();
            CheckTown(returned,uid,0);CheckNoReward(returned,0);
            CheckRestoredSkills(returned,seeded,0,NativeSkillCatalog.For(archive));
            Check(Reload().Coins==seeded.Coins-1 && store.PendingDungeonRounds(fixture.Account.Id,fixture.Character).Count==0,
                "GlobalTutorial defeat cannot spend another coin or create a reward");
        }

        // GlobalTutorial CMD72 is an actual native early-return exception,
        // even before a room has finished loading or a clear has been earned.
        {
            var fixture = Create("global-eplp-wire", "GlobalEarly", 0);
            var scene = catalog.LoadScene(0);
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            await client.Login(fixture.Login); await client.Select();
            var before = Load(fixture.Account, fixture.Character, 0);
            ushort uid = WorldUid(client.Seen);
            int beforeStart = client.Seen.Count;
            await Start(client, catalog.Definitions[0].DungeonId);
            await client.Send(72, Tail([1, 1], 13));
            Check((await client.ReadUntil(1, 72)).Body.AsSpan(0, 3).SequenceEqual(new byte[] { 1, 1, 1 }),
                "GlobalTutorial CMD72 accepts native early village-return without ordinary result/card preparation");
            await Barrier(client);
            var packets = client.Seen.Skip(beforeStart).ToArray();
            CheckTown(packets, uid, 0);
            CheckRestoredSkills(packets, before.State, 0, NativeSkillCatalog.For(archive));
            Check(!packets.Any(packet => packet.Class == 0
                && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ENABLE_CLEAR_DUNGEON),
                "early GlobalTutorial return does not manufacture a clear notification");
            CheckNoReward(packets, 0);
            CheckUnchanged(before, Load(fixture.Account, fixture.Character, 0), scene.NoFatigue ? 0 : 1, 0,
                NativeLuckRules.Load(archive).PointPerFatigue);
            Check(store.PendingDungeonRounds(fixture.Account.Id, fixture.Character).Count == 0,
                "early GlobalTutorial return creates no durable reward or card round");
        }

        // The PVF omits dedicated classes 9..11. Do not hand them job0's
        // local temporary skills or scene merely because the ID is known.
        foreach (byte job in templates.Keys.Where(job => !catalog.Definitions.ContainsKey(job)).Order())
        {
            var fixture = Create($"global-absent-{job}", $"NoGlobalJ{job}", job);
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            await client.Login(fixture.Login); await client.Select();
            var before = Load(fixture.Account, fixture.Character, job);
            ushort uid = WorldUid(client.Seen);
            await client.Send(15, []); await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
            int beforeUnsupported = client.Seen.Count;
            await Select(client, catalog.Definitions[0].DungeonId);
            Check((await client.ReadUntil(1, 16)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 }),
                $"job {job}: unconfigured GlobalTutorial rejects another job's dungeon");
            await Barrier(client);
            Check(!client.Seen.Skip(beforeUnsupported).Any(packet => packet.Class == 0
                && packet.Id is (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_INFO
                    or (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP),
                $"job {job}: unconfigured class receives no fabricated GlobalTutorial scene");
            int beforeReturn = client.Seen.Count;
            await client.Send(132, []); await Barrier(client);
            CheckTown(client.Seen.Skip(beforeReturn).ToArray(), uid, job);
            Check(!client.Seen.Skip(beforeReturn).Any(IsSkills),
                $"job {job}: cancelling an unstarted selector does not manufacture a GlobalTutorial skill restoration");
            CheckUnchanged(before, Load(fixture.Account, fixture.Character, job), 0, job);
        }

        Console.WriteLine("PASS encrypted GlobalTutorial PVF admission/all configured jobs, three real rooms/seventeen enemies, boss confirmation, CMD42/CMD72 return with owned skill-slot restoration, absent-job rejection and persistent overlay isolation");

        (string Login, LocalAccount Account, int Character) Create(string login, string name, byte job)
        {
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), templates[job]) == 0, $"create isolated GlobalTutorial job {job}");
            var role = store.Characters(account.Id).Single();
            var owner = Load(account, role.Id, job);
            if (catalog.Definitions.ContainsKey(job))
            {
                // A real persisted customization distinguishes restoration
                // from resetting the client's bar to its creation template.
                var active = owner.State.Skills.First(skill => NativeSkillCatalog.For(archive).Get(job, skill.Id).Active);
                byte target = checked((byte)Enumerable.Range(198, 6)
                    .First(slot => !owner.State.Skills.Any(skill => skill.Slot == slot)));
                var moved = store.MoveSkillSlots(account.Id, role.Id, templates[job], archive,
                    new SkillMoveRequest(0, active.Slot, target));
                Check(moved.Error == 0 && moved.Loaded.State.Skills.Any(skill => skill.Id == active.Id && skill.Slot == target),
                    $"job {job}: retain an actual customized skill bar before the GlobalTutorial preview");
            }
            Check(store.SetTutorialFlag(account.Id, role.Id, 31).Changed, $"persist isolated intro-complete prerequisite for job {job}");
            return (login, account, role.Id);
        }
        LoadedCharacter Load(LocalAccount account, int character, byte job) => store.LoadCharacter(account.Id, character, templates[job], archive);
    }

    private static async Task<NativePacket> Start(NativeNetworkRecoverySelfTest.Client client, int dungeon)
    {
        await client.Send(15, []); await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
        await Select(client, dungeon);
        return await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
    }
    private static async Task Select(NativeNetworkRecoverySelfTest.Client client, int dungeon)
    {
        using var select = new PacketWriter(); select.U16(checked((ushort)dungeon)); select.Byte(0); select.Byte(0); select.Byte(0);
        await client.Send(16, select.ToArray());
    }
    private static async Task Finish(NativeNetworkRecoverySelfTest.Client client, bool firstRoom)
    {
        int before = client.Seen.Count;
        await client.Send(37, Tail([0, 0, 0, 0, 0, 0, 0, 0], 7));
        await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING);
        Check(client.Seen.Skip(before).Count(p => p.Class == 1 && p.Id == 37 && p.Body[0] == 1) == (firstRoom ? 1 : 0),
            "GlobalTutorial acknowledges the start hook once and publishes each room load");
    }
    internal static byte[] DieMonster(ushort uid, bool passiveObject = false, bool suppressDrops = false)
    {
        using var fields = new PacketWriter();
        fields.U16(uid); fields.U16(1); fields.Zeros(8); fields.U32(1); fields.U32(1); fields.Byte(0);
        fields.U16(455); fields.U16(237); fields.Byte(suppressDrops ? (byte)1 : (byte)0); fields.Byte(0);
        fields.Byte(passiveObject ? (byte)1 : (byte)0);
        fields.Byte(0); fields.U16(0); fields.Byte(0); fields.Zeros(8); fields.Zeros(14);
        return Tail(fields.ToArray(), 5);
    }
    internal static byte[] Move(int x, int y)
    {
        using var fields = new PacketWriter(); fields.Byte(checked((byte)x)); fields.Byte(checked((byte)y));
        fields.I32(0); fields.I32(0); fields.Byte(0); fields.U16(0); fields.Zeros(16); fields.Zeros(32); fields.U16(0); fields.I32(0);
        return Tail(fields.ToArray(), 5);
    }
    internal static List<(int X, int Y)> Route(TutorialScene scene)
    {
        var start = (X: scene.StartX, Y: scene.StartY); var boss = (X: scene.BossX, Y: scene.BossY);
        var previous = new Dictionary<(int X, int Y), (int X, int Y)> { [start] = start };
        var pending = new Queue<(int X, int Y)>(); pending.Enqueue(start);
        while (pending.TryDequeue(out var cell) && !previous.ContainsKey(boss))
            foreach (var next in new[] { (cell.X + 1, cell.Y), (cell.X - 1, cell.Y), (cell.X, cell.Y + 1), (cell.X, cell.Y - 1) })
                if (scene.GridTypes.TryGetValue(next, out int grid) && grid != 0 && previous.TryAdd(next, cell)) pending.Enqueue(next);
        Check(previous.ContainsKey(boss), "native GlobalTutorial maze connects its start to its boss");
        var route = new List<(int X, int Y)> { boss };
        while (route[^1] != start) route.Add(previous[route[^1]]);
        route.Reverse(); return route;
    }
    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
    { await client.Send(439, []); Check((await client.ReadUntil(1, 439)).Body[0] == 1, "ordered encrypted-session response barrier"); }
    private static ushort WorldUid(IEnumerable<NativePacket> seen) => BinaryPrimitives.ReadUInt16LittleEndian(seen.Last(packet => packet.Class == 0
        && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO && packet.Body[0] == 0).Body.AsSpan(3));
    private static bool IsTown(NativePacket packet) => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS;
    private static bool IsSkills(NativePacket packet) => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO;

    private static void CheckRestoredSkills(IReadOnlyList<NativePacket> packets, WorldState state, byte job, NativeSkillCatalog catalog)
    {
        Check(packets.Count(IsSkills) == 1, $"job {job}: GlobalTutorial exit publishes one authoritative skill synchronization");
        int skillsAt = Enumerable.Range(0, packets.Count).Single(index => IsSkills(packets[index]));
        int townAt = Enumerable.Range(0, packets.Count).Single(index => IsTown(packets[index]));
        int minimumAt = Enumerable.Range(0, packets.Count).Last(index => packets[index].Class == 0
            && packets[index].Id == (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO && packets[index].Body[0] == 0);
        Check(skillsAt > townAt && skillsAt > minimumAt,
            $"job {job}: real skill slots restore after scene exit and the real character's town information");

        // Read the complete NOTI19 field grammar independently. Do not use
        // WorldPackets.Skills as the expected bytes: wrong slot/level order
        // must fail even if the production serializer has the same error.
        byte[] bytes = packets[skillsAt].Body;
        int cursor = 0;
        ushort U16()
        {
            Check(cursor + 2 <= bytes.Length, "restored skill notification is not truncated");
            ushort value = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(cursor)); cursor += 2; return value;
        }
        byte U8()
        {
            Check(cursor < bytes.Length, "restored skill record is not truncated");
            return bytes[cursor++];
        }
        for (int tree = 0; tree < 2; tree++)
        {
            var saved = state.GetSkillTree(tree);
            Check(U16() == saved.Sp, $"job {job}, tree {tree}: restore the owned SP balance");
            int count = U8();
            var restored = new List<WorldSkill>();
            for (int index = 0; index < count; index++)
            {
                byte slot = U8(), id = U8(), level = U8(), command = U8();
                restored.Add(new WorldSkill(slot, id, level));
                byte[] expected = state.SkillCommands.GetValueOrDefault(id) ?? catalog.Get(job, id).DefaultCommand;
                Check(command == expected.Length, "restored command length matches the skill");
                foreach (byte key in expected) Check(U8() == (key == 7 ? 8 : key), "restored command key");
            }
            Check(restored.OrderBy(skill => skill.Slot).SequenceEqual(saved.Skills.OrderBy(skill => skill.Slot))
                && (tree != 0 || restored.Any(skill => skill.Slot is >= 198 and <= 203)),
                $"job {job}, tree {tree}: exact persisted IDs, levels and customized slots replace preview skills");
        }
        Check(U16() == state.GetSkillTree(0).Sfp && U16() == state.GetSkillTree(1).Sfp,
            $"job {job}: both native special-skill point fields restore from the real character");
        Check(bytes.Length - cursor is >= 4 and < 20, "restored skill payload ends before only its hash and cipher tail");
    }
    private static void CheckTown(IEnumerable<NativePacket> source, ushort uid, byte job)
    {
        var packets = source.ToArray(); var state = packets.Single(packet => packet.Class == 0
            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE && packet.Body.Length >= 4 && packet.Body[3] == 0);
        Check(packets.Count(IsTown) == 1 && state.Body.Length >= 4 && state.Body[0] == 1 && state.Body[3] == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(state.Body.AsSpan(1)) == uid,
            $"job {job}: native return publishes one town entry and the same user's state0");
    }
    private static void CheckDungeonInfo(IEnumerable<NativePacket> source, TutorialScene scene, byte job)
    {
        var info = source.Single(packet => packet.Class == 0 && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_INFO);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(info.Body) == scene.DungeonId && info.Body[3] == scene.MazeIndex,
            $"job {job}: DUNGEON_INFO identifies the native GlobalTutorial dungeon/maze");
    }
    private static void CheckNoReward(IEnumerable<NativePacket> packets, byte job) => Check(!packets.Any(packet => packet.Class == 0
        && packet.Id is (ushort)NotificationType.ENUM_NOTIPACKET_PLAY_RESULT or (ushort)NotificationType.ENUM_NOTIPACKET_CLEAR_DUNGEON_REWARD
            or (ushort)NotificationType.ENUM_NOTIPACKET_CARD_SELECT_COMPLETE_STATE), $"job {job}: no fabricated ordinary result/card/reward notification");
    private static void CheckUnchanged(LoadedCharacter before, LoadedCharacter after, int fatigueCharges, byte job, int pointRate = 0)
    {
        Check(before.Character.Level == after.Character.Level && before.Character.GrowType == after.Character.GrowType,
            $"job {job}: client tutorial level/advance preview never persists over the real character");
        Check(after.State.Fatigue == Math.Min(before.State.MaximumFatigue, before.State.Fatigue + fatigueCharges)
            && after.State.UsedFatigue == unchecked((ushort)(before.State.UsedFatigue + fatigueCharges)),
            $"job {job}: each newly entered room charges fatigue according to the selected PVF");
        int actualCharge = after.State.Fatigue - before.State.Fatigue;
        Check(after.State.LuckPoint == Math.Clamp(before.State.LuckPoint!.Value + actualCharge * pointRate, 0, 99999),
            $"job {job}: ordinary fatigue uses the same PVF luck rate");
        var normalized = after.State with { Fatigue = before.State.Fatigue, UsedFatigue = before.State.UsedFatigue, LuckPoint = before.State.LuckPoint };
        Check(JsonSerializer.Serialize(before.State) == JsonSerializer.Serialize(normalized),
            $"job {job}: temporary tutorial equipment/skills/items and unpicked drops do not alter persistent inventory, skills, EXP, quests or money");
    }
    private static byte[] Tail(byte[] fields, int size) => fields.Concat(Enumerable.Repeat((byte)0xA5, size)).ToArray();
    private static InvalidDataException Failure(byte job, NativeNetworkRecoverySelfTest.Client client, StringWriter log, Exception error)
        => new($"GlobalTutorial network selftest failed for job {job}; packets={string.Join(',', client.Seen.Select(packet => $"{packet.Class}/{packet.Id}"))}; log={log}", error);
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native GlobalTutorial network selftest failed: " + operation); }
}
