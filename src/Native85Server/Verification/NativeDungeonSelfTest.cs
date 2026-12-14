using System.Buffers.Binary;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDungeonSelfTest
{
    internal static void Run(NativePvfArchive archive, LoadedCharacter fixture, string directory, CharacterTemplate template)
    {
        VerifyBossCheckReader();
        VerifyBossCheckAuthority(archive);
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database); var account = store.Login("isolated-dungeon-records", 20, 1);
        var worlds = NativeWorldMapCatalog.For(archive); var towns = NativeTownCatalog.For(archive);
        Check(worlds.Maps.Count == 23 && worlds.Maps[1].Dungeons.Count == 8
            && worlds.Maps[1].Dungeons.Where(row => row.DungeonId == 1500).Select(row => row.ConditionId)
                .SequenceEqual(new[] { 428, 4705 })
            && worlds.Maps[2].Dungeons.Any(row => row.DungeonId == 521 && row.InProgress && row.ConditionId == 7803),
            "world-map rows retain duplicate dungeon conditions and inline in-progress markers");
        Check(worlds.AtArea(towns, 1, 2)?.Id == 1 && worlds.AtArea(towns, 17, 2)?.Id == 20
            && worlds.AtArea(towns, 17, 0) == null && worlds.Maps[1].HasDungeon(1500) && !worlds.Maps[1].HasDungeon(3),
            "actual town dungeon gates resolve their own world map and membership");
        var catalog = NativeDungeonCatalog.For(archive); var lorien = catalog.Get(1);
        VerifyChampionRooms(archive, fixture, worlds, towns, catalog);
        VerifyBossRoomHunts(archive, fixture, worlds, towns, catalog);
        var rollingStone = catalog.Get(130);
        var saintHorn = fixture with { Character = fixture.Character with { Level = 4 },
            State = fixture.State with { Village = 17, Area = 2 } };
        Check(NativeSoloDungeon.CheckEntry(archive, saintHorn, rollingStone, 0) == 0,
            "Rolling Stone admits a character above its displayed recommended range at the actual Saint Horn gate");
        foreach (var layout in rollingStone.SoloMazeCandidates(saintHorn, 0))
        {
            var scene = NativeDungeonSceneLoader.Load(archive, saintHorn.Character.Job, rollingStone, layout,
                layout.Starts[0], layout.Bosses[0]);
            var room = new TutorialRun(scene, 1000, monsterDrops: NativeTutorialMonsterDropGenerator.For(archive)).Current;
            Check(WorldPackets.TutorialMap(scene, room).Length > 17, "Rolling Stone start room serializes its native map");
        }
        var lorienOwner = fixture with { State = fixture.State with { Village = 1, Area = 2 } };
        Check(NativeSoloDungeon.CheckEntry(archive, lorienOwner, lorien, 0) == 0
            && NativeSoloDungeon.CheckEntry(archive, lorienOwner with { State = lorienOwner.State with { Area = 0 } }, lorien, 0) == 8
            && NativeSoloDungeon.CheckEntry(archive, lorienOwner, lorien, 1) == 19,
            "ordinary Lorien admission binds the character gate, world-map membership, level and PVF fixed difficulty");
        var rewardRules = NativeClearRewardRules.Load(archive); var rankRules = NativeDungeonRankRules.Load(archive);
        Check(rewardRules.DropProbabilities.Count == 6 && rewardRules.DropProbabilities["default"][0] == new NativeClearDropProbability(1, 15, 9000)
            && rewardRules.ItemTypeProbabilities.SequenceEqual(new[] { 0, 9500, 0, 500 })
            && rewardRules.GoldRanges[1] == (19, 15) && rewardRules.ItemLevelRanges[1] == (0, 4)
            && rewardRules.GoldCardCommission(1) == 100 && rewardRules.GoldCardCommission(5) == 580
            && rewardRules.RewardRateForMapCount(5) == 6000 && rewardRules.RewardRateForMapCount(6) == 0
            && Math.Abs(rewardRules.ItemProbabilityScale(2, 5) - 0.36f) < 0.0001f
            && Math.Abs(rewardRules.ItemProbabilityScale(2, 6) - 0.5f) < 0.0001f,
            "clear reward probabilities, gold/item level ranges, card costs and map-completion scaling read actual PVF tables");
        Check(rankRules.RewardBonusIndex(99) == 4 && rankRules.RewardBonusIndex(98) == 3
            && rankRules.RewardBonusIndex(50) == 0 && rankRules.RewardBonusIndex(49) == -1,
            "reward multiplier indices remain distinct from rank score thresholds and grade ordinals");
        var parseFailures = new List<string>();
        foreach (int id in catalog.Index.Keys)
        {
            try { _ = catalog.Get(id); }
            catch (InvalidDataException e) { parseFailures.Add($"{id}: {e.Message}"); }
        }
        Check(parseFailures.Count == 0, "all indexed DGN common fields: " + string.Join("; ", parseFailures));
        Console.WriteLine($"PASS 读取全部 {catalog.Index.Count} 个原生地下城的公共字段与原始迷宫序号；特殊玩法尚不代表可运行");
        var maze = lorien.Mazes.Single(); maze.RequireCoordinateLayout();
        Check(catalog.Index.Count == 451 && lorien.MinimumRequiredLevel == 1 && lorien.BasisLevel == 1
            && Math.Abs(lorien.ExperienceWeight - 1.2f) < 0.0001f && lorien.FixedDifficulty == 0
            && maze.Width == 2 && maze.Height == 3 && maze.Grids.Count == 6
            && maze.Starts.SequenceEqual(new[] { (0, 0), (1, 0) })
            && maze.Bosses.SequenceEqual(new[] { (0, 2), (1, 2) }),
            "ordinary Lorien layout preserves all native start and boss candidates");
        var vilmark = catalog.Get(1500);
        Check(vilmark.Mazes.Count == 2 && vilmark.Mazes[0].Index == 0 && vilmark.Mazes[1].Index == 1
            && vilmark.Mazes[1].QuestType == 0 && vilmark.Mazes[1].QuestId == 4708
            && vilmark.RequiredItem == (3209, 1, true) && vilmark.BasisLevel == 58,
            "quest mazes retain the original full DGN ordinal and actual admission item");
        // Explicit isolated state variants exercise selection only. They do
        // not grant quests, levels or items to any persisted player.
        var activeQuest = fixture with { State = fixture.State with { ActiveQuests = [new(0, 4708, 0)] } };
        Check(vilmark.SoloMazeCandidates(fixture, 0).Single().Index == 0
            && vilmark.SoloMazeCandidates(activeQuest, 0).Single().Index == 1,
            "real active-quest ownership selects the matching maze before the normal fallback");

        var maps = NativeMapCatalog.Load(archive);
        var classified = new NativeDungeonKillStatistics();
        foreach (byte role in new byte[] { 0, 5, 2, 7, 6, 8 }) classified.Record(role, 1);
        Check(classified.TotalKills == 6 && classified.OtherKills == 4 && classified.RoleOneKills == 1
            && classified.BossKills == 1 && classified.AcceptedOrdinaryKills == 1 && classified.CurrentRoomCandidates == 4
            && classified.GoldContext(1, 1, 0, 4) == new NativeClearGoldContext(1, 1, 0, 4, 1, 1, 1)
            && classified.ExperienceContext(1, 2, 1, 0, 0, false).KilledMonsters == 6,
            "isolated native/APC roles classify every successful kill while only accepted ordinary kills enter gold weights");
        classified.BeginRoom(); classified.Record(0, 2); classified.Record(5, 2);
        Check(classified.TotalKills == 8 && classified.AcceptedOrdinaryKills == 3 && classified.CurrentRoomCandidates == 2,
            "a room transition resets its ordinary candidates without erasing cumulative reward weights or total EXP kills");
        var lowWord = new NativeDungeonKillStatistics();
        for (int index = 0; index < 65536; index++) lowWord.Record(0, 0);
        Check(lowWord.TotalKills == 65536 && lowWord.GoldContext(1, 1, 0, -1).OrdinaryWeight == 0,
            "gold inputs use native low words while clear EXP keeps the full kill count");
        bool cardRoundVerified = false;
        foreach (var start in maze.Starts)
        foreach (var boss in maze.Bosses)
        {
            var scene = NativeDungeonSceneLoader.Load(archive, fixture.Character.Job, lorien, maze, start, boss, maps)
                with { OrdinaryDungeon = true };
            Check(scene.DungeonId == 1 && scene.StartX == start.X && scene.StartY == start.Y
                && scene.BossX == boss.X && scene.BossY == boss.Y && scene.Monsters.Count > 0,
                $"build real ordinary map and monster candidates for start {start} / boss {boss}");
            var time = new ManualDungeonTime();
            var run = new TutorialRun(scene, 1000, time,
                NativeTutorialMonsterDropGenerator.For(archive));
            var report = new PlayResultReport(0, 0, [(0, 0, 95)], 95, 1, 9999, new int[5], 0);
            bool earlyResultRejected = false;
            try { NativeDungeonResult.FromCompletedRun(run, rankRules, report); }
            catch (InvalidDataException) { earlyResultRejected = true; }
            Check(earlyResultRejected, "a client report cannot produce a result before the server confirms completion");
            time.Advance(5000);
            Clear(run);
            time.Advance(1000);
            Check(!run.FinishLoading() && run.Clock.PlayingMilliseconds == 1000,
                "initial loading is excluded once and repeated load completion does not erase play time");
            // This real fixture's right top cell is a dead end. Traverse
            // its connected left column, then enter the selected endpoint.
            if (start.X != 0) Move(0, 0);
            for (int y = 1; y <= boss.Y; y++) Move(0, y);
            if (boss.X != 0) Move(boss.X, boss.Y);
            Check(run.RecordDeath(50, 12000) && run.DefeatDue == 22000, "solo member falls before the clear notification");
            Check(run.TryComplete() && !run.TryComplete() && run.DefeatDue == null && run.CanRevive(51),
                "late victory cancels the fail timer, preserves the fallen member and publishes one boss-room clear");
            if (!cardRoundVerified)
            {
                NativeDungeonCardSelfTest.Run(archive, run, fixture);
                NativeDungeonClearStoreSelfTest.Run(archive, run, Path.Combine(directory, "clear-store"), template);
                NativeQuestClearRewardSelfTest.Run(archive, Path.Combine(directory, "quest-clear"), template);
                NativeDungeonRecoverySelfTest.Run(archive, run, Path.Combine(directory, "durable-recovery"), template);
                cardRoundVerified = true;
            }
            long expected = 1000 + 500 * run.MapMoves;
            Check(run.Clock.PlayingMilliseconds == expected,
                "whole-dungeon time accumulates every room while excluding all map loading intervals");
            time.Advance(9000);
            Check(run.Clock.PlayingMilliseconds == expected, "the server clear boundary freezes time before reports or reward selection");
            var result = NativeDungeonResult.FromCompletedRun(run, rankRules, report);
            Check(result.ClearMilliseconds == expected && result.GradeScore == 90 && result.RankPoint == 95 && result.TimeBonus == 0,
                "result preparation uses frozen server time and distinct PVF grade/rank fields");
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"Record{start.X}{boss.X}"), template) == 0,
                "create a clearly isolated owner for simulated dungeon record persistence");
            var recordRole = store.Characters(account.Id).Last();
            NativeDungeonBestTimeResult Record(NativeDungeonResult value) =>
                store.RecordDungeonBestTime(account.Id, recordRole.Id, template, archive, value);
            var firstRecord = Record(result);
            byte[] packet = DungeonResultPackets.SoloPlayResult(result, firstRecord, 42);
            Check(firstRecord.NewRecord && firstRecord.BestMilliseconds == expected && packet.Length == 16
                && packet[0] == 90 && BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(1)) == expected
                && packet.AsSpan(5, 6).SequenceEqual(new byte[] { 0, 95, 0, 1, 42, 0 })
                && BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(11)) == expected && packet[15] == 1,
                "native NOTI34 contains an actual solo member and its committed personal best");
            Check(!Record(result).NewRecord && !Record(result with { ClearMilliseconds = checked((int)expected + 1000) }).NewRecord,
                "duplicate and slower results preserve the saved best without claiming a new record");
            var faster = Record(result with { ClearMilliseconds = checked((int)expected - 1) });
            var quest = Record(result with { ClearMilliseconds = checked((int)expected - 2), QuestMaze = true });
            Check(faster.NewRecord && quest.BestMilliseconds == expected - 1 && !quest.NewRecord,
                "a faster ordinary clear updates the best while a quest-maze clear cannot replace it");
            // Alternate difficulty is synthetic test input confined to this
            // temporary record store, not permission to enter fixed DGN1.
            Check(Record(result with { Difficulty = 1 }).NewRecord
                && new LocalStore(database).LoadCharacter(account.Id, recordRole.Id, template, archive).State.DungeonBestTimes.Length == 2,
                "dungeon/difficulty records survive reloading the isolated database independently");
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
            {
                db.Open(); using var command = db.CreateCommand();
                command.CommandText = "CREATE TRIGGER dungeon_result_fixture_abort BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT, 'isolated dungeon result write failure'); END";
                command.ExecuteNonQuery(); bool rolledBack = false;
                try { Record(result with { ClearMilliseconds = checked((int)expected - 2) }); }
                catch (SqliteException) { rolledBack = true; }
                finally { command.CommandText = "DROP TRIGGER dungeon_result_fixture_abort"; command.ExecuteNonQuery(); }
                Check(rolledBack && Record(result).BestMilliseconds == expected - 1,
                    "a failed best-time commit rolls back and leaves the old record available");
            }

            void Move(int x, int y)
            {
                int previousKills = run.Kills.TotalKills;
                byte error = run.Move(new(checked((byte)x), checked((byte)y), 0));
                Check(error == 0, $"move start {start} / boss {boss} from ({run.Current.X},{run.Current.Y}) to ({x},{y}), error {error}");
                Check(run.Kills.TotalKills == previousKills && run.Kills.CurrentRoomCandidates == 0,
                    "a real successful room move resets only the current-room candidate counter");
                time.Advance(2000);
                Clear(run);
                time.Advance(500);
            }
        }
        Console.WriteLine("PASS 普通副本多入口/Boss候选、完整加载计时、结算字段与隔离最佳时间持久化/回滚；未开放普通领奖业务");
    }

    private static void VerifyBossRoomHunts(NativePvfArchive archive, LoadedCharacter owner, NativeWorldMapCatalog worlds,
        NativeTownCatalog towns, NativeDungeonCatalog catalog)
    {
        foreach (int id in new[] { 35, 37 })
        {
            var dungeon = catalog.Get(id);
            var gate = (from town in towns.Towns.Values from area in town.Areas.Values
                where worlds.AtArea(towns, town.Id, area.Id)?.HasDungeon(id) == true
                select (Village: town.Id, Area: area.Id)).First();
            var adventurer = owner with { Character = owner.Character with { Level = (byte)dungeon.MinimumRequiredLevel },
                State = owner.State with { Village = gate.Village, Area = gate.Area } };
            Check(NativeSoloDungeon.CheckEntry(archive, adventurer, dungeon, 0) == 0, $"admit dungeon {id} with its boss room hunts");
            foreach (var maze in dungeon.Mazes)
            {
                var start = maze.Starts[0]; var boss = maze.Bosses[0];
                var scene = NativeDungeonSceneLoader.Load(archive, owner.Character.Job, dungeon, maze, start, boss);
                var run = new TutorialRun(scene, 1000, monsterDrops: NativeTutorialMonsterDropGenerator.For(archive));
                var visited = new HashSet<(int, int)>();
                var killed = new Dictionary<int, int>();
                bool reachedBoss = false;
                void Explore()
                {
                    var cell = (X: run.Current.X, Y: run.Current.Y);
                    visited.Add(cell);
                    _ = WorldPackets.TutorialMap(scene, run.Current);
                    var actors = run.Current.Monsters.Values.ToArray();
                    Clear(run);
                    foreach (var actor in actors) killed[actor.Id] = killed.GetValueOrDefault(actor.Id) + 1;
                    bool open = dungeon.BossRoomHunts.All(h => killed.GetValueOrDefault(h.Monster) >= h.Required);
                    var bossMove = new TutorialMoveMapRequest((byte)boss.X, (byte)boss.Y, 0);
                    if (!open) Check(run.ValidateMove(bossMove) == 7, "boss door returns its native missing-condition error");
                    else if (run.ValidateMove(bossMove) == 0)
                    {
                        Check(run.Move(bossMove) == 0 && WorldPackets.TutorialMap(scene, run.Current).Length > 17,
                            "the completed seal objectives allow the real boss room to load");
                        reachedBoss = true;
                        return;
                    }
                    foreach (var step in new[] { (1, 0), (0, 1), (-1, 0), (0, -1) })
                    {
                        var next = (X: cell.X + step.Item1, Y: cell.Y + step.Item2);
                        if (next == boss || visited.Contains(next) || maze.Grids.GetValueOrDefault(next) == 0) continue;
                        if (run.Move(new((byte)next.X, (byte)next.Y, 0)) != 0) continue;
                        Explore();
                        if (reachedBoss) return;
                        Check(run.Move(new((byte)cell.X, (byte)cell.Y, 0)) == 0 && run.FinishLoading(),
                            "revisit a cleared room without respawning seal monsters");
                    }
                    // A branch may have killed the final seal since this room was first visited.
                    if (run.ValidateMove(bossMove) == 0)
                    {
                        Check(run.Move(bossMove) == 0, "return through the now-open boss door");
                        reachedBoss = true;
                    }
                }
                Explore();
                if (!reachedBoss)
                {
                    // Retrace cleared rooms after collecting a seal on a different branch.
                    visited.Clear();
                    Explore();
                }
                Check(reachedBoss && dungeon.BossRoomHunts.Count == (id == 35 ? 4 : 1)
                    && dungeon.BossRoomHunts.All(h => killed.GetValueOrDefault(h.Monster) >= h.Required),
                    $"all real PVF seal objectives and the boss room for dungeon {id} maze {maze.Index}");
            }
        }
        Console.WriteLine("PASS ordinary Dark Elf Cemetery and Shadow Maze seal hunts, gate refusal, room revisits and boss entry");
    }

    private static void VerifyChampionRooms(NativePvfArchive archive, LoadedCharacter owner, NativeWorldMapCatalog worlds,
        NativeTownCatalog towns, NativeDungeonCatalog catalog)
    {
        var dungeon = catalog.Get(3);
        var (village, area) = (from town in towns.Towns.Values from entry in town.Areas.Values
            where worlds.AtArea(towns, town.Id, entry.Id)?.HasDungeon(dungeon.Id) == true
            select (town.Id, entry.Id)).First();
        var character = owner with { Character = owner.Character with { Level = checked((byte)dungeon.MinimumRequiredLevel) },
            State = owner.State with { Village = village, Area = area } };
        Check(dungeon.Champions[0] > 0 && NativeSoloDungeon.CheckEntry(archive, character, dungeon, 0) == 0,
            "ordinary Mirkwood admits a character at its real world gate with a positive champion rate");
        var maze = dungeon.SoloMazeCandidates(character, 0).First();
        var scene = NativeDungeonSceneLoader.Load(archive, character.Character.Job, dungeon, maze, maze.Starts[0], maze.Bosses[0],
            NativeMapCatalog.For(archive));
        var run = new TutorialRun(scene, 1000, monsterDrops: NativeTutorialMonsterDropGenerator.For(archive));
        Check(WorldPackets.TutorialMap(scene, run.Current).Length > 17 && run.Current.EnemiesRemaining > 0,
            "Mirkwood's initial map publishes its real monster roster");
        foreach (int dungeonId in new[] { 8, 11 })
        {
            var eventDungeon = catalog.Get(dungeonId);
            var gate = (from candidateTown in towns.Towns.Values from entry in candidateTown.Areas.Values
                where worlds.AtArea(towns, candidateTown.Id, entry.Id)?.HasDungeon(dungeonId) == true
                select (Village: candidateTown.Id, Area: entry.Id)).First();
            var adventurer = owner with { Character = owner.Character with { Level = checked((byte)eventDungeon.MinimumRequiredLevel) },
                State = owner.State with { Village = gate.Village, Area = gate.Area } };
            Check(eventDungeon.EventMonsters.Count > 0 && NativeSoloDungeon.CheckEntry(archive, adventurer, eventDungeon, 0) == 0,
                $"native dungeon {dungeonId} can be selected at its own gate with an event monster section");
            var eventMaze = eventDungeon.SoloMazeCandidates(adventurer, 0).First();
            var inactive = NativeDungeonSceneLoader.Load(archive, adventurer.Character.Job, eventDungeon, eventMaze,
                eventMaze.Starts[0], eventMaze.Bosses[0]);
            var entered = new TutorialRun(inactive, 1000, monsterDrops: NativeTutorialMonsterDropGenerator.For(archive));
            Check(inactive.EventMonsters.Count == 0 && WorldPackets.TutorialMap(inactive, entered.Current).Length > 17,
                $"inactive event publishes an ordinary initial room in dungeon {dungeonId}");
        }

        var normal = new TutorialMonster(1, 1, 0, 100, 0);
        var named = normal with { Id = 50000, SpawnOrder = 1 };
        var boss = normal with { Id = 2, Kind = 3, SpawnOrder = 2 };
        var box = normal with { Id = 1, Kind = 1, SpawnOrder = 0, SpecialObjectIndex = 4 };
        var scripted = normal with { Kind = 2, SpawnOrder = 3 };
        var source = new[] { normal, named, boss, scripted, box };
        Dictionary<ushort, TutorialMonster> Roster() => source.Select((m, i) => (Uid: (ushort)(i + 1), m)).ToDictionary(x => x.Uid, x => x.m);
        var fixedRoom = Roster();
        TutorialRun.PromoteChampions(fixedRoom, new(0, true), 1000, 2, 2, new NativeLibcRandom(5));
        Check(fixedRoom[1] == normal, "fixed champion rooms suppress the random addition");
        TutorialRun.PromoteChampions(fixedRoom, new(9, true), 0, 2, 2, new NativeLibcRandom(5));
        Check(fixedRoom[1].Kind == 1 && fixedRoom[2] == named && fixedRoom[3] == boss && fixedRoom[4] == scripted && fixedRoom[5] == box,
            "fixed count only promotes eligible ordinary monsters and stops at roster exhaustion");
        var drawn = Roster();
        TutorialRun.PromoteChampions(drawn, new(0, false), 100, 2, 2, new NativeLibcRandom(5));
        Check(drawn[1].Kind == 1, "positive PVF rate makes a separate random promotion");
        int mapId = run.Current.MapId;
        var testScene = scene with { Monsters = new Dictionary<int, TutorialMonster[]> { [mapId] = source } };
        var room = new TutorialRoom(0, 0, mapId, 7, 10, drawn);
        byte[] packet = WorldPackets.TutorialMap(testScene, room);
        Check(packet[17 + 13] == 1 && packet[17 + 4 * 16 + 14] == 1 && packet[17 + 4 * 16 + 15] == 4
            && room.EnemiesRemaining == 4, "START_MAP carries the promoted kind and special-object index");
        foreach (ushort uid in new ushort[] { 1, 2, 3, 4 }) drawn.Remove(uid);
        Check(room.Cleared && room.Monsters.Single().Value == box, "an untriggered object monster does not hold the room door closed");
        Console.WriteLine("PASS normal champion admission and spawn, native START_MAP ranks and optional object clear");
    }

    private static void VerifyBossCheckReader()
    {
        byte[] prefix = [1, 0, 0x3F, 0x8D, 0x78, 0x56, 0x34, 0x12];
        var expected = new TutorialBossCheckRequest(1, 0x8D3F, 0x12345678);
        Check(TutorialRequests.ReadBossCheck(prefix) == expected,
            "native boss check accepts its complete eight-byte prefix");
        byte[] clientBody = Enumerable.Repeat((byte)0xA7, 32).ToArray();
        prefix.CopyTo(clientBody, 0);
        Check(TutorialRequests.ReadBossCheck(clientBody) == expected,
            "the observed 32-byte boss frame preserves its prefix without interpreting its nonzero suffix");
        for (int length = 0; length < prefix.Length; length++)
        {
            bool rejected = false;
            try { _ = TutorialRequests.ReadBossCheck(prefix.AsSpan(0, length).ToArray()); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, $"boss check rejects a prefix truncated to {length} bytes");
        }
    }

    private static void VerifyBossCheckAuthority(NativePvfArchive archive)
    {
        for (byte job = 0; job < 12; job++)
        {
            var native = NativeTutorial.Load(archive, job);
            int bossMap = native.BossMaps[(native.BossX, native.BossY)].First();
            // Explicit isolated room fixture: retain the class's real PVF
            // boss actors while beginning directly in their room. No player
            // database, live scene or tutorial progress is modified.
            var scene = native with { StartX = native.BossX, StartY = native.BossY, StartMaps = [bossMap] };
            var run = new TutorialRun(scene, 1000, monsterDrops: NativeTutorialMonsterDropGenerator.For(archive));
            run.FinishLoading();
            var bosses = run.Current.Monsters.Where(pair => pair.Value.Team == 100
                && NativeDungeonKillStatistics.MonsterRole(pair.Value.Kind) == 3).ToArray();
            Check(bosses.Length != 0, $"job {job}: actual PVF boss-room fixture contains a boss");
            Check(!run.CheckBossDeath(new(1, ushort.MaxValue, 0)).Accepted && run.BossResolutionDue == null,
                $"job {job}: a foreign UID cannot start boss cleanup");
            foreach (var boss in bosses)
                Check(run.TryKill(new(boss.Key, 0, 0, 0, 0, 0, 0, 0), out _),
                    $"job {job}: preserve real boss-death authority");
            Check(!run.ClearNotificationSent, $"job {job}: boss confirmation does not require prior dungeon clear");
            for (int index = 0; index < bosses.Length; index++)
            {
                var request = new TutorialBossCheckRequest(index == 0 ? (ushort)1 : ushort.MaxValue, bosses[index].Key, 0);
                var result = run.CheckBossDeath(request);
                Check(result.Accepted && result.Depleted == (index == bosses.Length - 1)
                    && !run.CheckBossDeath(request).Accepted,
                    $"job {job}: client-reported first word does not gate owned UID, depletion follows actual pending bosses and replay fails");
            }
        }

        // Current tutorials generally have one boss. Exercise multiple live
        // boss UIDs with a clearly synthetic room derived from job0's PVF.
        var original = NativeTutorial.Load(archive, 0);
        int map = original.BossMaps[(original.BossX, original.BossY)].First();
        var bossTemplate = original.Monsters[map].First(monster => monster.Team == 100 && monster.Kind == 3);
        var twoBosses = original with
        {
            StartX = original.BossX, StartY = original.BossY, StartMaps = [map],
            Monsters = new Dictionary<int, TutorialMonster[]> { [map] = [bossTemplate, bossTemplate] }
        };
        var multiple = new TutorialRun(twoBosses, 2000, monsterDrops: NativeTutorialMonsterDropGenerator.For(archive));
        Check(!multiple.CheckBossDeath(new(1, 2000, 0)).Accepted, "boss checks wait for the current room to load");
        multiple.FinishLoading();
        Check(multiple.TryKill(new(2000, 0, 0, 0, 0, 0, 0, 0), out _), "synthetic multi-boss fixture records its first actual death");
        var initial = multiple.CheckBossDeath(new(ushort.MaxValue, 2000, 0));
        Check(initial.Accepted && !initial.Depleted && !multiple.CheckBossDeath(new(1, 2000, 0)).Accepted
            && multiple.BossResolutionDue == null, "the first of two bosses does not arm cleanup");
        Check(multiple.CheckBossDeath(new(1, 2001, 0)) == new TutorialBossCheckResult(true, true)
            && multiple.BossResolutionDue.HasValue && multiple.Current.Monsters.ContainsKey(2001),
            "a matching confirmation before CMD39 arms cleanup without immediately removing the boss");
        Check(multiple.TryKill(new(2001, 0, 0, 0, 0, 0, 0, 0), out _) && multiple.TryComplete()
            && multiple.BossResolutionDue == null, "a clear during the grace period cancels the old room timer");
        Console.WriteLine("PASS native CMD117 reported-word/UID ownership, pre-clear boss confirmation and replay across all 12 jobs; multi-boss depletion and 0xffff audit semantics");
    }

    private sealed class ManualDungeonTime : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        internal void Advance(int milliseconds) => _timestamp += milliseconds * TimeSpan.TicksPerMillisecond;
    }

    internal static void VerifyClearStore(NativePvfArchive archive,string directory,CharacterTemplate template)
    {
        var dungeon=NativeDungeonCatalog.For(archive).Get(1);
        var scene=NativeDungeonSceneLoader.Load(archive,template.Job,dungeon,dungeon.Mazes.Single(),(0,0),(0,2))
            with {OrdinaryDungeon=true};
        var time=new ManualDungeonTime();
        var run=new TutorialRun(scene,1000,time,NativeTutorialMonsterDropGenerator.For(archive));
        Clear(run);time.Advance(1000);
        for(byte y=1;y<=2;y++)
        {
            Check(run.Move(new(0,y,0))==0,"Lorien card store fixture route");
            Clear(run);time.Advance(1000);
        }
        Check(run.TryComplete(),"Lorien card store fixture clear");
        NativeDungeonClearStoreSelfTest.Run(archive,run,directory,template);
    }

    private static void Clear(TutorialRun run)
    {
        run.FinishLoading();
        foreach (ushort uid in run.Current.Monsters.Where(pair => pair.Value.Team == 100).Select(pair => pair.Key).ToArray())
        {
            int previous = run.Kills.TotalKills;
            var request = new TutorialDieMonsterRequest(uid, 0, 0, 0, 0, 0, 0, 0);
            Check(run.TryKill(request, out _) && !run.TryKill(request, out _) && run.Kills.TotalKills == previous + 1,
                "accept each actual room enemy once; a repeated death cannot add EXP/gold counters");
        }
    }
    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native dungeon selftest failed: " + operation);
    }
}
