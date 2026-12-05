using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeNetworkRecoverySelfTest
{
    internal sealed class ManualTime(long milliseconds) : TimeProvider
    {
        private long _milliseconds = milliseconds;
        private readonly object _gate = new();
        private readonly List<ManualTimer> _timers = [];
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Interlocked.Read(ref _milliseconds));
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _milliseconds) * TimeSpan.TicksPerMillisecond;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            lock (_gate) _timers.Add(timer);
            return timer;
        }
        internal void Advance(long value)
        {
            Interlocked.Add(ref _milliseconds, value);
            ManualTimer[] due;
            lock (_gate) due = _timers.Where(timer => timer.TakeIfDue(Interlocked.Read(ref _milliseconds))).ToArray();
            foreach (var timer in due) timer.Fire();
        }
        private sealed class ManualTimer(ManualTime owner, TimerCallback callback, object? state) : ITimer
        {
            private readonly object _timerGate = new();
            private long? _due;
            private long _period;
            private bool _disposed;
            internal bool TakeIfDue(long now)
            {
                lock (_timerGate)
                {
                    if (_disposed || _due is not long due || due > now) return false;
                    _due = _period == 0 ? null : checked(now + _period);
                    return true;
                }
            }
            internal void Fire() => callback(state);
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_timerGate)
                {
                    if (_disposed) return false;
                    _period = period == Timeout.InfiniteTimeSpan ? 0 : Math.Max(1, (long)period.TotalMilliseconds);
                    _due = dueTime == Timeout.InfiniteTimeSpan ? null
                        : checked(Interlocked.Read(ref owner._milliseconds) + Math.Max(0, (long)dueTime.TotalMilliseconds));
                    return true;
                }
            }
            public void Dispose() { lock (_timerGate) { _disposed = true; _due = null; } }
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        await VerifyReadFailureCleanup();
        // Actual TCP/cipher/ServerHost and real SQLite recovery, with explicitly
        // ISOLATED SYNTHETIC accounts, balances, prepared rewards and clock.
        Directory.CreateDirectory(directory); string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database); var template = templates[0]; var factory = new NativeItemFactory(17, 1);
        var boot = factory.CreateDefault(NativeItemCatalog.For(archive).Get(100260012), 1, 9);
        var potion = factory.CreateDefault(NativeItemCatalog.For(archive).Get(8474), 2, 3);
        long start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); var clock = new ManualTime(start);
        (LocalAccount Account, LoadedCharacter Owner) Create(string login, string name, int money)
        {
            var account = store.Login(login, 20, 1); Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), template) == 0, "create isolated network owner");
            var role = store.Characters(account.Id).Single(); var owner = store.LoadCharacter(account.Id, role.Id, template, archive);
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()); db.Open();
            using var command = db.CreateCommand(); command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$character";
            command.Parameters.AddWithValue("$character", role.Id); command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(owner.State with { Money = money }));
            command.ExecuteNonQuery(); return (account, store.LoadCharacter(account.Id, role.Id, template, archive));
        }
        var first = Create("wire-recover-a", "NetRecoverA", 1000); var second = Create("wire-recover-b", "NetRecoverB", 700);
        var voucher = factory.CreateDefault(NativeItemCatalog.For(archive).Get(690000301), 2, 3);
        var stocked = store.PickupMonsterStackable(first.Account.Id, first.Owner.Character.Id, template, archive, voucher);
        Check(stocked.Error == 0, "deliver the actual status-25 voucher to the isolated account");
        Check(store.Create(first.Account, "NetCoinSibling"u8.ToArray(), templates[11]) == 0,
            "create a second character of another job on the funded account");
        var run = CompletedLorien(archive); var result = Result(run, archive);
        NativeDungeonMemberPreparation Member(LocalAccount account, LoadedCharacter owner, NativeCardReward reward) =>
            new(account.Id, owner.Character.Id, new(0, 0, 0, new uint[21]), reward, null, new(0, null), 0, 100, 1, new(false, false), false);
        store.PrepareDungeonClear(run, result, archive, templates,
            [Member(first.Account, first.Owner, new(26, boot)), Member(second.Account, second.Owner, new(51, potion)), null, null], start);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log, clock,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        await using var a = await Client.Connect(host, channel, timeout.Token);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open(); using var coins = db.CreateCommand();
            coins.CommandText = "INSERT INTO member_avatar_coin(m_id,avatar_coin) VALUES ($account,301)";
            coins.Parameters.AddWithValue("$account", first.Account.Id);
            coins.ExecuteNonQuery();
        }
        await a.Login("wire-recover-a"); await a.Select();
        await using var b = await Client.Connect(host, channel, timeout.Token);
        await VerifyRainbowPointHistory(a, store, database, first.Account.Id, second.Account.Id);
        Check(a.Seen.Single(p => p.Class == 1 && p.Id == 658).Body.AsSpan().StartsWith(LobbyPackets.AvatarCoinResult(301)),
            "selection publishes the actual account's avatar coins");
        await a.Send(658, []);
        Check((await a.ReadUntil(1, 658)).Body.AsSpan().StartsWith(LobbyPackets.AvatarCoinResult(301)),
            "an explicit avatar coin refresh reads the same persisted account balance");
        using (var faultDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            faultDb.Open(); using var fault = faultDb.CreateCommand();
            fault.CommandText = "CREATE TRIGGER refuse_avatar_credit BEFORE UPDATE ON member_avatar_coin BEGIN SELECT RAISE(ABORT,'credit'); END";
            fault.ExecuteNonQuery();
            byte[] position = [(byte)stocked.DestinationSlot, (byte)(stocked.DestinationSlot >> 8)];
            byte[] use = a.Encode(30, position);
            try
            {
                await a.Write(use);
                Check((await a.ReadUntil(1, 30)).Body.AsSpan().StartsWith(new byte[] { 0, 17 })
                    && store.AvatarCoins(first.Account.Id) == 301
                    && store.LoadCharacter(first.Account.Id, first.Owner.Character.Id, template, archive).State.Items.Single(i => i.ItemId == voucher.ItemId).Count == 2,
                    "a failed coin credit rolls back inventory consumption and leaves the request retryable");
            }
            finally { fault.CommandText = "DROP TRIGGER refuse_avatar_credit"; fault.ExecuteNonQuery(); }
            await a.Write(use);
            Check((await a.ReadUntil(1, 658)).Body.AsSpan().StartsWith(LobbyPackets.AvatarCoinResult(302))
                && (await a.ReadUntil(1, 30)).Body.AsSpan().StartsWith(new byte[] {1, position[0], position[1], 25, 1, 0, 0, 0, 0, 0, 0, 0}),
                "the native voucher grants one coin and acknowledges its original slot and status");
            await a.Write(use); await a.Send(658, []);
            Check((await a.ReadUntil(1, 658)).Body.AsSpan().StartsWith(LobbyPackets.AvatarCoinResult(302))
                && store.LoadCharacter(first.Account.Id, first.Owner.Character.Id, template, archive).State.Items.Single(i => i.ItemId == voucher.ItemId).Count == 1,
                "a repeated successful frame cannot consume the second voucher");
        }
        await b.Login("wire-recover-b"); await b.Select();
        Check(b.Seen.Single(p => p.Class == 1 && p.Id == 658).Body.AsSpan().StartsWith(LobbyPackets.AvatarCoinResult(0)),
            "a different account starts with its own zero balance");
        ushort peerUid = BinaryPrimitives.ReadUInt16LittleEndian(b.Seen.Single(p => p.Class == 1 && p.Id == 4).Body.AsSpan(9));
        var arrival = await a.ReadUntil(0, 2);
        Check(arrival.Body[0] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(arrival.Body.AsSpan(3)) == peerUid,
            "the first selected character receives the later arrival's world identity before inspecting them");
        foreach (byte mode in new byte[] { 0, 1 })
        {
            using var request = new PacketWriter();
            request.U16(peerUid); request.Byte(mode);
            await a.Send(8, request.ToArray());
            var refreshed = await a.ReadUntil(0, 2);
            var original = b.Seen.Single(p => p.Class == 0 && p.Id == 2 && p.Body[0] == mode &&
                BinaryPrimitives.ReadUInt16LittleEndian(p.Body.AsSpan(3)) == peerUid);
            Check(refreshed.Body.SequenceEqual(original.Body),
                "same-channel inspection serializes the requested online character on the target session");
        }
        Check(a.InitialMoney == 1000 && b.InitialMoney == 700, "unexpired pending records do not change initial world balances");

        await using var duplicate = await Client.Connect(host, channel, timeout.Token);
        await duplicate.Login("wire-recover-a"); await duplicate.Send(4, [0]);
        Check((await duplicate.ReadUntil(1, 4)).Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 19 }),
            "a second connection cannot acquire the same selected account authority");

        byte[] partial = a.Encode(439, []); await a.Write(partial.AsMemory(0, 6));
        clock.Advance(64001);
        var notifications = await Task.WhenAll(a.ReadUntil(0, 14), b.ReadUntil(0, 14));
        Check(Money(notifications[0]) == 1026 && Money(notifications[1]) == 751,
            "one actual party payout is routed to both real selected sessions while a partial TCP header remains in flight");
        Check(store.LoadCharacter(first.Account.Id, first.Owner.Character.Id, template, archive).State.Money == 1026
            && store.LoadCharacter(second.Account.Id, second.Owner.Character.Id, template, archive).State.Money == 751
            && store.PendingDungeonRounds().Count == 0, "network timer recovery commits each real party member once");
        await a.Write(partial.AsMemory(6));
        Check((await a.ReadUntil(1, 439)).Body[0] == 1, "the retained partial frame completes with the original sequence and cipher state after timer publication");
        await b.Send(439, []); Check((await b.ReadUntil(1, 439)).Body[0] == 1, "the other recipient session remains ordered after its queued recovery");
        await a.DisposeAsync();
        await duplicate.Select();
        Check(duplicate.InitialMoney == 1026, "disconnect releases only its selected authority and reconnection loads the actual committed inventory");

        var third = Create("wire-recover-c", "NetRecoverC", 1000); var thirdRun = CompletedLorien(archive);
        store.PrepareDungeonClear(thirdRun, Result(thirdRun, archive), archive, templates,
            [Member(third.Account, third.Owner, new(26, factory.CreateDefault(NativeItemCatalog.For(archive).Get(100260012), 1, 9))), null, null, null], start);
        await using var c = await Client.Connect(host, channel, timeout.Token); await c.Login("wire-recover-c"); await c.Select();
        Check(c.InitialMoney == 1026 && c.Seen.All(packet => packet.Class != 0 || packet.Id != 35),
            "already-expired rewards are recovered before the successful character/world inventory load without replaying quest additions or a result-screen packet");
        await c.Send(439, []); await c.ReadUntil(1, 439);
        Check(store.LoadCharacter(third.Account.Id, third.Owner.Character.Id, template, archive).State.Money == 1026,
            "the queued absolute reconciliation cannot double the recovered balance after initial world synchronization");
        await duplicate.DisposeAsync();
        var siblingRole = store.Characters(first.Account.Id).Single(c => c.Slot == 1);
        var experienceBook = factory.CreateDefault(NativeItemCatalog.For(archive).Get(10000616), 2, 0);
        var books = store.PickupMonsterStackable(first.Account.Id, siblingRole.Id, templates[11], archive, experienceBook);
        Check(books.Error == 0, "deliver PVF experience books to the second character before selection");
        await using var sibling = await Client.Connect(host, channel, timeout.Token);
        await sibling.Login(first.Account.Login); await sibling.Select(1);
        Check(sibling.Seen.Single(p => p.Class == 1 && p.Id == 658).Body.AsSpan().StartsWith(LobbyPackets.AvatarCoinResult(302)),
            "selecting another job on the same account sees the balance resulting from the voucher transaction");
        var beforeBook = store.LoadCharacter(first.Account.Id, siblingRole.Id, templates[11], archive);
        byte[] bookSlot = [(byte)books.DestinationSlot, (byte)(books.DestinationSlot >> 8)];
        byte[] bookFrame = sibling.Encode(30, bookSlot);
        await sibling.Write(bookFrame);
        var acknowledged = (await sibling.ReadUntil(1, 30)).Body;
        var newOwner = store.LoadCharacter(first.Account.Id, siblingRole.Id, templates[11], archive);
        Check(acknowledged.AsSpan().StartsWith(new byte[] {1, bookSlot[0], bookSlot[1], 1})
            && BinaryPrimitives.ReadInt32LittleEndian(acknowledged.AsSpan(4)) == 15000
            && BinaryPrimitives.ReadUInt16LittleEndian(acknowledged.AsSpan(8)) == newOwner.State.Sp - beforeBook.State.Sp
            && newOwner.State.Experience - beforeBook.State.Experience == 15000 && newOwner.Character.Level > beforeBook.Character.Level,
            "the experience item publishes the actual awarded value and earned SP in the client's status-item reply");
        await sibling.Write(bookFrame); await sibling.Send(658, []); await sibling.ReadUntil(1, 658);
        Check(store.LoadCharacter(first.Account.Id, siblingRole.Id, templates[11], archive).State.Items
            .Single(i => i.ItemId == experienceBook.ItemId).Count == 1, "replaying the experience item cannot debit another copy");
        Console.WriteLine("PASS 真实加密TCP选角/空闲到期恢复、半包保留、多成员通知路由、选角唯一归属与重连真实库存；未接普通奖励生成入口");
    }

    internal static async Task RunStaminaTimer(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database); var template = templates[0];
        var account = store.Login("wire-stamina-focused", 20, 1);
        Check(store.Create(account, "WireStamina"u8.ToArray(), template) == 0, "create focused timer fixture");
        var character = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, character.Id, template, archive);
        const string parameters = "etc/serverparameter.etc";
        string live = Path.Combine(directory, "timer.pvf");
        string replacement = Path.Combine(directory, "replacement.pvf");
        var shop = NativeNpcShopCatalog.For(archive).Shops.Values.First(value => !value.OneADay && value.Items.Length >= 2);
        string shopPath = "itemshop/" + NativeCharacterInitialData.Index(archive, "itemshop/itemshop.lst")[shop.Id];
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var localNow = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(now), TimeZoneInfo.Local);
        int nextHour = (localNow.Hour + 1) % 24;
        var rotationStart = new DateTimeOffset(localNow.Year, localNow.Month, localNow.Day,
            nextHour, 0, 0, localNow.Offset).AddDays(nextHour == 0 ? 0 : -1);
        var awakeningSkill = NativeSkillCatalog.For(archive).Get(11, 19);
        var slash = NativeSkillCatalog.For(archive).Get(11, 1);
        void WriteRules(string path, uint increment, uint period, DateTimeOffset start, uint skillInterval)
        {
            var script = NativePvfFixture.AppendCopiedSection(archive, parameters, "[point per play time]",
                [new(2, increment, null), new(2, period, null)], archive.Read(parameters));
            var dated = NativePvfFixture.AppendCopiedSection(archive, shopPath, "[one a day start time]",
                [new(2, (uint)start.Year, null), new(2, (uint)start.Month, null),
                 new(2, (uint)start.Day, null), new(2, (uint)start.Hour, null)], archive.Read(shopPath));
            foreach (int item in shop.Items.Take(2))
                dated = NativePvfFixture.AppendCopiedSection(archive, shopPath, "[one a day item]", [new(2, (uint)item, null)], dated);
            var files = new Dictionary<string, byte[]> { [parameters] = script, [shopPath] = dated,
                [awakeningSkill.Resource] = NativePvfFixture.ChangeAfter(archive, awakeningSkill.Resource, "[interval level]", 1, skillInterval) };
            if (path == replacement)
            {
                // Lower this class's cap to 9. Each excess rank costs 15 at
                // 50% fitness, so the native per-rank refund is 7 SP.
                var capped = NativePvfFixture.ChangeAfter(archive, slash.Resource, "[growtype maximum level]", 4, 9);
                files[slash.Resource] = NativePvfFixture.AppendIntegerSection(capped,
                    NativePvfFixture.EnsureString(archive, files, "[growtype fitness]"), 0, 0, 0, 50, 0, 0);
            }
            NativePvfFixture.Write(archive, path, files);
        }
        WriteRules(live, 10, 3, rotationStart, 5);
        WriteRules(replacement, 23, 1, rotationStart.AddDays(1), 1);
        var awakenedAccount = store.Login("wire-awakening", 20, 1);
        Check(store.Create(awakenedAccount, "AwakeWire"u8.ToArray(), templates[11]) == 0, "create isolated awakened character");
        var awakened = store.Characters(awakenedAccount.Id).Single();
        var awakeWorld = store.LoadCharacter(awakenedAccount.Id, awakened.Id, templates[11], archive);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open(); using var update = db.CreateCommand();
            update.CommandText = """
                UPDATE characters SET level=55, grow_type=19 WHERE id=$character;
                UPDATE character_world_state SET document=$document WHERE character_id=$character;
                """;
            update.Parameters.AddWithValue("$character", awakened.Id);
            update.Parameters.AddWithValue("$document", JsonSerializer.Serialize(awakeWorld.State with
                { Experience = NativeCharacterInitialData.LevelExperience(archive, 55),
                  Skills = [..awakeWorld.State.Skills.Where(s => s.Id is not (1 or 19 or 210)), new(199, 19, 7),
                      new(17, 1, 12), new(154, 210, 2)],
                  InactiveSkillTree = new([..awakeWorld.State.Skills.Where(s => s.Id is not (1 or 210)),
                      new(18, 1, 10), new(155, 210, 1)], 15, 4) }));
            update.ExecuteNonQuery();
        }
        int PublishedShopDay(Client observer)
        {
            var packet = observer.Seen.Last(item => item.Class == 0 && item.Id == 341);
            var data = new PacketReader(packet.Body);
            int count = data.Byte();
            for (int i = 0; i < count; i++)
            {
                int id = data.I32(), index = data.I32();
                if (id == shop.Id) return index;
            }
            throw new InvalidDataException($"Daily shop {shop.Id} missing from the encrypted selection notification.");
        }
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open(); using var update = db.CreateCommand();
            update.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$character";
            update.Parameters.AddWithValue("$character", character.Id);
            update.Parameters.AddWithValue("$document", JsonSerializer.Serialize(initial.State with
                { Stamina = 82, LuckPoint = 0, LuckPointUpdateCount = 2 }));
            Check(update.ExecuteNonQuery() == 1, "seed focused timer state");
            update.Parameters.Clear();
            update.CommandText = "INSERT INTO dnf_event_log(event_type,server_id,start_time,end_time,parameter1,parameter2) VALUES(109,0,0,0,0,0)";
            update.ExecuteNonQuery();
        }
        var clock = new ManualTime(now);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        using var log = new StringWriter();
        ServerHost host;
        using (var startup = new NativePvfArchive(live))
            host = new ServerHost(startup, directory, log, clock, snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        await using var ownedHost = host;
        await using var awakenedClient = await Client.Connect(host, channel, timeout.Token);
        await awakenedClient.Login(awakenedAccount.Login); await awakenedClient.Select();
        async Task CheckAwakeningLevel(int level)
        {
            await awakenedClient.Send(439, []); await awakenedClient.ReadUntil(1, 439);
            using var published = new NativePvfArchive(live);
            var saved = store.LoadCharacter(awakenedAccount.Id, awakened.Id, templates[11], published);
            var packet = awakenedClient.Seen.Last(p => p.Class == 0 && p.Id == 19);
            Check(saved.State.Skills.Single(s => s.Id == 19) == new WorldSkill(199, 19, (byte)level)
                && saved.State.Sp == awakeWorld.State.Sp + (level == 6 ? 21 : 0)
                && saved.State.Sfp == awakeWorld.State.Sfp + (level == 6 ? 2 : 0)
                && packet.Body.AsSpan().StartsWith(WorldPackets.Skills(saved, NativeSkillCatalog.For(published))),
                "the encrypted skill list and durable awakening rank reflect the current policy on both published trees");
        }
        await CheckAwakeningLevel(2);
        await using var client = await Client.Connect(host, channel, timeout.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(439, []); await client.ReadUntil(1, 439);
        Check(PublishedShopDay(client) == 0, "selection sends the current event shop row on the actual connection");
        clock.Advance(Math.Max(60000, rotationStart.AddDays(1).ToUnixTimeMilliseconds() + 1000 - now));
        var updatePacket = await client.ReadUntil(0, 4);
        Check(PublishedShopDay(client) == 1, "online daily shop switches at the first minute tick after the configured rotation hour");
        var first = store.LoadCharacter(account.Id, character.Id, template, archive).State;
        Check(updatePacket.Body is [91, ..] && first is { Stamina: 91, LuckPoint: 10, LuckPointUpdateCount: 0 },
            "town tick applies the initial PVF and publishes restored stamina");

        await client.Send(15, []);
        await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
        using (var choice = new PacketWriter())
        {
            choice.U16(checked((ushort)NativeTutorial.DungeonIdFor(character.Job)));
            choice.Byte(0); choice.Byte(0); choice.Byte(0);
            await client.Send(16, choice.ToArray());
        }
        await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP);
        File.Move(replacement, live, true);
        int beforeRefresh = awakenedClient.Seen.Count;
        await CheckAwakeningLevel(6); await CheckAwakeningLevel(6);
        var refundPackets = awakenedClient.Seen.Skip(beforeRefresh).Where(p => p.Class == 0 && p.Id == 122).ToArray();
        Check(refundPackets.Length == 2, "each tree publishes its refund exactly once");
        for (int tree = 0; tree < 2; tree++)
        {
            int ranks = tree == 0 ? 3 : 1, special = tree == 0 ? 2 : 1;
            var detail = new PacketReader(refundPackets[tree].Body);
            Check(detail.Byte() == tree && detail.I32() == special && detail.I32() == 7 * ranks && detail.U16() == 2
                && detail.U16() == 1 && detail.U16() == ranks && detail.I32() == 7 * ranks && detail.I32() == 0
                && detail.U16() == 210 && detail.U16() == special && detail.I32() == 0 && detail.I32() == special,
                "the native refund notification specifies the tree, both pools and each removed skill rank");
        }
        using (var published = new NativePvfArchive(live))
        {
            var saved = store.LoadCharacter(awakenedAccount.Id, awakened.Id, templates[11], published).State;
            Check(saved.GetSkillTree(0).Skills.Single(s => s.Id == 1) == new WorldSkill(17, 1, 9)
                && saved.GetSkillTree(1).Skills.Single(s => s.Id == 1) == new WorldSkill(18, 1, 9)
                && saved.GetSkillTree(1) is { Sp: 22, Sfp: 5 }
                && !saved.GetSkillTree(0).Skills.Concat(saved.GetSkillTree(1).Skills).Any(s => s.Id == 210),
                "lowered PVF cap and dependent enhancement preserve slots and credit the correct point pools");
        }
        Check(awakenedClient.Seen.Skip(beforeRefresh).Count(p => p.Class == 0 && p.Id == 19) == 1,
            "live replacement updates the existing slot once, with no additional level-up or reselection");
        int beforeDungeonTick = client.Seen.Count;
        clock.Advance(60000);
        await client.Send(439, []); await client.ReadUntil(1, 439);
        var inDungeon = store.LoadCharacter(account.Id, character.Id, template, archive).State;
        Check(inDungeon.Stamina == 91 && inDungeon.LuckPointUpdateCount == 1 && inDungeon.LuckPoint == first.LuckPoint
            && !client.Seen.Skip(beforeDungeonTick).Any(packet => packet.Class == 0 && packet.Id == 4),
            "the dungeon tick counts play time without recovering stamina or publishing a stamina notification");
        await client.Send(42, []);
        await client.ReadUntil(0, 24);
        await client.Send(439, []); await client.ReadUntil(1, 439);
        clock.Advance(60000);
        await client.Send(439, []);
        var fullPacket = await client.ReadUntil(0, 4);
        await client.ReadUntil(1, 439);
        Check(PublishedShopDay(client) == 0, "returning from the pinned dungeon uses the replacement PVF shop calendar");
        var second = store.LoadCharacter(account.Id, character.Id, template, archive).State;
        Check(fullPacket.Body is [100, ..] && second is { Stamina: 100, LuckPointUpdateCount: 0 }
            && second.LuckPoint == inDungeon.LuckPoint + 23,
            "return to town publishes full stamina and credits the new PVF increment and interval");
        int beforeFullTick = client.Seen.Count;
        clock.Advance(60000); await client.Send(439, []); await client.ReadUntil(1, 439);
        var third = store.LoadCharacter(account.Id, character.Id, template, archive).State;
        Check(third.Stamina == 100 && third.LuckPoint == second.LuckPoint + 23 &&
            !client.Seen.Skip(beforeFullTick).Any(packet => packet.Class == 0 && packet.Id == 4),
            "full stamina suppresses its notification while online luck accrues");
        await client.Send(7, []);
        Check((await client.ReadUntil(1, 7)).Body[0] == 1, "return to selection releases the active stamina timer");
        clock.Advance(180000); await client.Send(439, []); await client.ReadUntil(1, 439);
        Check(store.LoadCharacter(account.Id, character.Id, template, archive).State.LuckPoint == third.LuckPoint,
            "time spent on the character roster grants no play-time points");
        await client.Select(); await client.Send(439, []); await client.ReadUntil(1, 439);
        clock.Advance(59999); await client.Send(439, []); await client.ReadUntil(1, 439);
        Check(store.LoadCharacter(account.Id, character.Id, template, archive).State.LuckPoint == third.LuckPoint,
            "reselection starts a fresh full minute");
        clock.Advance(1); await client.Send(439, []); await client.ReadUntil(1, 439);
        var reselected = store.LoadCharacter(account.Id, character.Id, template, archive).State;
        Check(reselected.Stamina == 100 && reselected.LuckPoint == third.LuckPoint + 23,
            "reselection credits exactly one new-config tick at the deadline");
        Console.WriteLine("PASS focused native 60-second recovery timer, dungeon suspension, town return, PVF play-time luck award and reselection");
        async Task EnterForLoadTimeout()
        {
            await client.Send(15, []); await client.ReadUntil(0, 27);
            using var choice = new PacketWriter();
            choice.U16(checked((ushort)NativeTutorial.DungeonIdFor(character.Job)));
            choice.Byte(0); choice.Byte(0); choice.Byte(0);
            await client.Send(16, choice.ToArray()); await client.ReadUntil(0, 29);
            await client.Send(439, []); await client.ReadUntil(1, 439);
        }
        await EnterForLoadTimeout();
        int waiting = client.Seen.Count;
        clock.Advance(119999);
        await client.Send(439, []); await client.ReadUntil(1, 439);
        Check(!client.Seen.Skip(waiting).Any(p => p.Class == 0 && p.Id == 24), "unfinished map remains active just before its deadline");
        clock.Advance(1);
        await client.ReadUntil(0, 24);
        await client.Send(37, new byte[8]); await client.Send(439, []); await client.ReadUntil(1, 439);
        Check(!client.Seen.Skip(waiting).Any(p => p.Class == 0 && p.Id is 30 or 33 || p.Class == 1 && p.Id == 37),
            "single-member load timeout returns to town without a weakness or a late loading notification");
        await EnterForLoadTimeout();
        clock.Advance(119999);
        await client.Send(37, new byte[8]); await client.ReadUntil(0, 30);
        int completed = client.Seen.Count;
        clock.Advance(120001);
        await client.Send(439, []); await client.ReadUntil(1, 439);
        Check(!client.Seen.Skip(completed).Any(p => p.Class == 0 && p.Id == 24), "completed load cancels the room deadline");
        await client.Send(42, []); await client.ReadUntil(0, 24);
        Console.WriteLine("PASS encrypted single-member map loading deadline, late completion, re-entry and cancellation");
    }

    internal static async Task RunNpcCashPurchase(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        var catalog = NativeItemCatalog.For(archive);
        var product = catalog.Get(1056);
        string path = Path.Combine(directory, "cash-npc-shop.pvf");
        NativePvfFixture.Write(archive, path, new Dictionary<string, byte[]>
        {
            [product.Resource] = NativePvfFixture.SetIntegerTags(archive, product.Resource,
                new Dictionary<string, int> { ["[cash]"] = 23 })
        });
        using var changed = new NativePvfArchive(path);
        string database = Path.Combine(directory, "native85.db");
        var accountStore = new LocalStore(database);
        var template = templates[0];
        var account = accountStore.Login("wire-npc-cash", 20, 1);
        Check(accountStore.Create(account, "WireNpcCash"u8.ToArray(), template) == 0,
            "create the isolated account for encrypted NPC CERA purchase");
        var character = accountStore.Characters(account.Id).Single();
        var credited = new NativeCeraWallet(70, 11, 15);
        accountStore.CreditCeraWallet(account.Id, credited, "wire-npc-cash", "test-credit");
        var starting = accountStore.LoadCharacter(account.Id, character.Id, template, changed).State
            with { Money = 100_000, WinPoints = 100_000 };
        using (var db = new SqliteConnection($"Data Source={database}"))
        {
            db.Open(); using var update = db.CreateCommand();
            update.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$character";
            update.Parameters.AddWithValue("$document", JsonSerializer.Serialize(starting));
            update.Parameters.AddWithValue("$character", character.Id);
            Check(update.ExecuteNonQuery() == 1, "seed the isolated online buyer's gold balance");
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log = new StringWriter();
        await using var host = new ServerHost(changed, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        await using var client = await Client.Connect(host, channel, timeout.Token);
        await client.Login(account.Login);
        await client.Select();
        using var request = new PacketWriter();
        request.U32(checked((uint)product.Id)); request.U32(2); request.U32(7);
        byte[] frame = client.Encode(21, request.ToArray());
        await client.Write(frame);
        var result = await client.ReadUntil(1, 21);
        var inventory = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST);
        var updatedWallet = accountStore.GetCeraWallet(account.Id);
        var updatedState = accountStore.LoadCharacter(account.Id, character.Id, template, changed).State;
        Check(result.Body[0] == 1 && BinaryPrimitives.ReadInt32LittleEndian(result.Body.AsSpan(13)) == 24
            && updatedWallet == (credited with { Cera = 24 })
            && updatedState.Items.Where(item => item.ItemId == product.Id).Sum(item => item.Count) == 2
            && inventory.Body.Length > 0,
            "encrypted CMD21 debits the PVF account-CERA price, returns its remaining balance and publishes the committed item list");
        await client.Write(frame);
        var replay = await client.ReadUntil(1, 21);
        Check(replay.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 17 })
            && accountStore.GetCeraWallet(account.Id) == updatedWallet
            && accountStore.LoadCharacter(account.Id, character.Id, template, changed).State.Items
                .Where(item => item.ItemId == product.Id).Sum(item => item.Count) == 2,
            "replaying the committed NPC purchase preserves wallet and inventory");
        using var auditDb = new SqliteConnection($"Data Source={database}");
        auditDb.Open(); using var audit = auditDb.CreateCommand();
        audit.CommandText = "SELECT cera_delta FROM native_cera_ledger WHERE account_id=$account AND reason='npc-shop-buy'";
        audit.Parameters.AddWithValue("$account", account.Id);
        using var entries = audit.ExecuteReader();
        Check(entries.Read() && entries.GetInt32(0) == -46 && !entries.Read(),
            "the original purchase and replay leave one corresponding account-wallet ledger debit");
        Console.WriteLine("PASS encrypted NPC cash shop purchase, CERA ledger, CMD21 balance, inventory and replay");
    }

    internal static async Task RunLimitedNpcPurchase(NativePvfArchive archive, string directory,
        CharacterTemplate template, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        var shops = NativeNpcShopCatalog.For(archive);
        int product = shops.CraneProduct;
        var shop = shops.Shops.Values.Single(row => row.Items.Contains(product));
        string shopFile = "itemshop/" + NativeCharacterInitialData.Index(archive, "itemshop/itemshop.lst")[shop.Id]
            .Replace('\\', '/');
        var tag = NativePvfFixture.AppendTableString(archive, "[sell limit item]");
        string pvf = Path.Combine(directory, "limited-shop.pvf");
        NativePvfFixture.Write(archive, pvf, new Dictionary<string, byte[]>
        {
            ["stringtable.bin"] = tag.Table,
            [shopFile] = NativePvfFixture.AppendIntegerSection(archive.Read(shopFile), tag.Index, product)
        });
        using var resources = new NativePvfArchive(pvf);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("limited-wire", 20, 1);
        Check(store.Create(account, "LimitedBuyer"u8.ToArray(), template) == 0, "create limited-shop TCP buyer");
        var buyer = store.Characters(account.Id).Single();
        var state = store.LoadCharacter(account.Id, buyer.Id, template, resources).State;
        var shopRules = NativeNpcShopCatalog.For(resources);
        var materials = Enumerable.Range(0, 50).Select(seed => shopRules.CranePrice(seed))
            .GroupBy(price => price.Id).Select(group => (group.Key, group.Max(price => price.Count))).ToArray();
        state = LocalStore.InsertNativeItems(state, materials, NativeItemCatalog.For(resources)).State;
        using (var db = new SqliteConnection($"Data Source={database}"))
        {
            db.Open();
            using var setup = db.CreateCommand();
            setup.CommandText = """
                INSERT INTO limit_npc_item VALUES($product,1,0);
                UPDATE character_world_state SET document=$state WHERE character_id=$buyer;
                """;
            setup.Parameters.AddWithValue("$product", product);
            setup.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state));
            setup.Parameters.AddWithValue("$buyer", buyer.Id);
            setup.ExecuteNonQuery();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log = new StringWriter();
        await using var host = new ServerHost(resources, directory, log);
        await using var client = await Client.Connect(host, channel, timeout.Token);
        await client.Login(account.Login);
        await client.Select();
        var initial = new PacketReader((await client.ReadUntil(0, 403)).Body);
        Check(initial.I32() == 1 && initial.I32() == product && initial.U32() == 1,
            "selection publishes the one available limited item");
        var price = shopRules.CranePrice((await client.ReadUntil(0, 423)).Body[0]);
        using var fields = new PacketWriter();
        fields.I32(product);
        fields.I32(shop.Id);
        byte[] frame = client.Encode(462, fields.ToArray());
        await client.Write(frame);
        byte[] result = (await client.ReadUntil(1, 462)).Body;
        Check(result[0] == 1 && result[1] == 0 && BinaryPrimitives.ReadInt32LittleEndian(result.AsSpan(4)) == product,
            "the native limited purchase reply identifies the delivered item and bag destination");
        var update = new PacketReader((await client.ReadUntil(0, 401)).Body);
        Check(update.I32() == product && update.U32() == 0, "the buyer receives the depleted realm stock");
        await client.Write(frame);
        var replay = await client.ReadUntil(1, 462);
        var committed = store.LoadCharacter(account.Id, buyer.Id, template, resources).State;
        int Quantity(WorldState world, int item) => world.Items.Where(value => value.ItemId == item).Sum(value => value.Count);
        Check(replay.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 17 })
            && Quantity(committed, product) == Quantity(state, product) + 1
            && Quantity(committed, price.Id) == Quantity(state, price.Id) - price.Count,
            "replayed CMD462 preserves committed stock, delivery and exactly one material debit");
        Console.WriteLine("PASS encrypted CMD462 purchase and replay, selection NOTI403/423, matching PVF price and NOTI401 sold out");
    }

    private static async Task VerifyReadFailureCleanup()
    {
        var failure = new InvalidDataException("Isolated inbox stream read failed.");
        using var stream = new FailingReadStream(failure);
        await using var inbox = new NativeGameInbox(stream, CancellationToken.None);
        bool reported = false;
        try { _ = await inbox.Next(null).WaitAsync(TimeSpan.FromSeconds(5)); }
        catch (InvalidDataException error) when (ReferenceEquals(error, failure)) { reported = true; }
        Check(reported, "the inbox reports the original stream read failure");
        await inbox.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Check(stream.ReadCalls == 1, "disposing the inbox succeeds without replaying or retrying the failed read");
        Console.WriteLine("PASS inbox disposal completes after reporting a stream read failure once");
    }

    private sealed class FailingReadStream(InvalidDataException failure) : MemoryStream
    {
        internal int ReadCalls { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadCalls++;
            return ValueTask.FromException<int>(failure);
        }
    }

    private static int Money(NativePacket packet)
    {
        Check(packet.Body.Length >= 35 && packet.Body[0] == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(packet.Body.AsSpan(3)) == 0, "recovery update starts with actual currency slot0");
        return BinaryPrimitives.ReadInt32LittleEndian(packet.Body.AsSpan(9));
    }
    private static NativeDungeonResult Result(TutorialRun run, NativePvfArchive archive) =>
        NativeDungeonResult.FromCompletedRun(run, NativeDungeonRankRules.Load(archive), new(0, 0, [(0, 0, 95)], 95, 1, 0, new int[5], 0));
    internal static TutorialRun CompletedLorien(NativePvfArchive archive, TimeProvider? time = null)
    {
        var dungeon = NativeDungeonCatalog.For(archive).Get(1); var maze = dungeon.Mazes.Single();
        var run = new TutorialRun(NativeDungeonSceneLoader.Load(archive, 0, dungeon, maze, (0, 0), (0, 2)),
            1000, time, monsterDrops: NativeTutorialMonsterDropGenerator.For(archive));
        void Clear()
        {
            run.FinishLoading();
            foreach (ushort uid in run.Current.Monsters.Where(pair => pair.Value.Team == 100).Select(pair => pair.Key).ToArray())
                Check(run.TryKill(new(uid, 0, 0, 0, 0, 0, 0, 0), out _), "complete actual native fixture enemy");
        }
        Clear(); for (byte y = 1; y <= 2; y++) { Check(run.Move(new(0, y, 0)) == 0, "walk actual fixture maze"); Clear(); }
        Check(run.TryComplete(), "network recovery binds real completed-run proof"); return run;
    }

    private static async Task VerifyRainbowPointHistory(Client client, LocalStore store, string database, int accountId, int otherAccountId)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open(); using var seed = db.CreateCommand();
        seed.CommandText = "INSERT INTO event_ingame_history VALUES ($id,15,3,198)";
        seed.Parameters.AddWithValue("$id", accountId); seed.ExecuteNonQuery();
        async Task CheckGauge(byte expected)
        {
            await client.Send(580, []);
            Check((await client.ReadUntil(1, 580)).Body.AsSpan().StartsWith(new byte[] { 1, 3, expected, 0 }),
                "the empty town query reads the account's current rainbow stage and points");
        }
        await CheckGauge(198);
        byte[] frame = client.Encode(579, [30, 0]);
        seed.CommandText = "CREATE TRIGGER refuse_rainbow BEFORE UPDATE ON event_ingame_history BEGIN SELECT RAISE(ABORT,'points'); END";
        seed.ExecuteNonQuery();
        try
        {
            await client.Write(frame);
            Check((await client.ReadUntil(1, 579)).Body.AsSpan().StartsWith(new byte[] { 0, 1 }), "rainbow point storage failure is retryable");
        }
        finally { seed.CommandText = "DROP TRIGGER refuse_rainbow"; seed.ExecuteNonQuery(); }
        await CheckGauge(198);
        await client.Write(frame);
        Check((await client.ReadUntil(1, 579)).Body[0] == 1, "the same frame succeeds after the storage fault is removed");
        await CheckGauge(200);
        await client.Send(579, [255, 255]); Check((await client.ReadUntil(1, 579)).Body[0] == 1, "rainbow points accept a signed decrement");
        await client.Write(frame); Check((await client.ReadUntil(1, 579)).Body[0] == 0, "replaying the credited frame leaves the gauge intact");
        await client.Send(579, [2, 0]); Check((await client.ReadUntil(1, 579)).Body[0] == 0, "invalid rainbow deltas are rejected");
        await CheckGauge(199);
        Check(new LocalStore(database).GetRainbowPoints(accountId) == (3, 199) && store.GetRainbowPoints(otherAccountId) == (0, 0),
            "rainbow progress persists across reconnects and is scoped to the account");
        seed.CommandText = "UPDATE event_ingame_history SET history_1=7,history_2=200 WHERE m_id=$id AND type=15";
        seed.ExecuteNonQuery();
        frame = client.Encode(581, []);
        seed.CommandText = "CREATE TRIGGER refuse_rainbow_prize BEFORE UPDATE ON event_ingame_history BEGIN SELECT RAISE(ABORT,'claim'); END";
        seed.ExecuteNonQuery();
        try
        {
            await client.Write(frame);
            Check((await client.ReadUntil(1, 581)).Body.AsSpan().StartsWith(new byte[] { 0, 1 })
                && store.GetRainbowPoints(accountId) == (7, 200), "a rejected terminal award preserves a full gauge");
        }
        finally { seed.CommandText = "DROP TRIGGER refuse_rainbow_prize"; seed.ExecuteNonQuery(); }
        seed.CommandText = "SELECT COUNT(*) FROM creature_item_ids";
        Check((long)seed.ExecuteScalar()! == 0, "a failed rainbow award rolls back the pet identity and inventory");
        int before = client.Seen.Count;
        await client.Write(frame);
        Check((await client.ReadUntil(1, 581)).Body[0] == 1 && store.GetRainbowPoints(accountId) == (8, 0),
            "the terminal event claim consumes the full gauge and grants the rainbow creature");
        var updates = client.Seen.Skip(before).Where(p => p.Class == 0).ToArray();
        var details = updates.Single(p => p.Id == 105).Body;
        var inventory = updates.Single(p => p.Id == 14).Body;
        int petUid = BinaryPrimitives.ReadInt32LittleEndian(details.AsSpan(1));
        Check(details[0] == 1 && petUid > 0 && details[5] == 0 && details[6] == 0
            && BinaryPrimitives.ReadInt32LittleEndian(details.AsSpan(7)) == 100
            && inventory[0] == 7 && BinaryPrimitives.ReadUInt16LittleEndian(inventory.AsSpan(3)) == 0
            && BinaryPrimitives.ReadInt32LittleEndian(inventory.AsSpan(5)) == 63243
            && BinaryPrimitives.ReadInt32LittleEndian(inventory.AsSpan(9)) == petUid,
            "the native pet detail and inventory records identify the same awarded creature");
        await client.Write(frame);
        Check((await client.ReadUntil(1, 581)).Body[0] == 0 && (long)seed.ExecuteScalar()! == 1,
            "replaying the terminal award cannot issue a second pet");
        Console.WriteLine("PASS encrypted rainbow event query, signed points, terminal pet, rollback and receipt replay");
    }

    internal sealed class Client(TcpClient connection, TcpClient peer, Task serving, CancellationToken token, int directoryPort) : IAsyncDisposable
    {
        private readonly GameWire _crypto = new(); private ushort _sequence; private bool _disposed;
        internal List<NativePacket> Seen { get; } = [];
        internal Task Serving => serving;
        internal int InitialMoney { get; private set; }
        internal static async Task<Client> Connect(ServerHost host, ChannelDefinition channel, CancellationToken token)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
            var connection = new TcpClient { NoDelay = true };
            try
            {
                await connection.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, token);
                var peer = await listener.AcceptTcpClientAsync(token); peer.NoDelay = true;
                var result = new Client(connection, peer, host.ServeGame(peer, channel, Guid.NewGuid(), token), token, host.ChannelPort);
                await result.ReadUntil(0, 1); return result;
            }
            catch { connection.Dispose(); throw; }
            finally { listener.Stop(); }
        }
        internal byte[] Encode(ushort command, byte[] fields)
        {
            byte[] encrypted = _crypto.Transform(command, fields, false), plain = new byte[encrypted.Length]; fields.CopyTo(plain, 0);
            byte[] checkedBytes = new byte[2 + plain.Length]; BinaryPrimitives.WriteUInt16LittleEndian(checkedBytes, _sequence); plain.CopyTo(checkedBytes, 2);
            byte[] frame = new byte[ClientPacketHeader.Size + encrypted.Length]; frame[0] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1), command); BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(3), (uint)frame.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(7), GameWire.Crc(checkedBytes)); BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(11), _sequence++);
            encrypted.CopyTo(frame, ClientPacketHeader.Size); return frame;
        }
        internal Task Write(ReadOnlyMemory<byte> frame) => connection.GetStream().WriteAsync(frame, token).AsTask();
        internal Task Send(ushort command, byte[] fields) => Write(Encode(command, fields));
        internal async Task Login(string login)
        {
            var reply = await LoginWithScriptVersion(login, 20080418);
            Check(reply.Body[0] == 1, "actual local login for recovery client");
        }
        internal async Task<NativePacket> LoginWithScriptVersion(string login, uint scriptVersion)
        {
            using var body = new PacketWriter(); body.U32(0);
            body.Ascii($"1?127.0.0.1?{directoryPort}?{login}?0?1?0?0?20?1?0?0?0?0?0?47316030");
            body.Ascii(""); body.Ascii(""); body.Byte(0); body.U32(8); body.Zeros(8); body.U32(scriptVersion); body.U32(0); body.Byte(1); body.U32(0); body.Byte(0);
            await Send(1, body.ToArray());
            return await ReadUntil(1, 1);
        }
        internal async Task Select(byte slot = 0)
        {
            int first = Seen.Count; await Send(4, [slot]); var ack = await ReadUntil(1, 4); Check(ack.Body[0] == 1, "actual recovery character selection");
            await ReadUntil(0, 124);
            var inventory = Seen.Skip(first).Single(packet => packet.Class == 0 && packet.Id == 13 && packet.Body[0] == 0);
            InitialMoney = BinaryPrimitives.ReadInt32LittleEndian(inventory.Body.AsSpan(11));
        }
        internal async Task<NativePacket> ReadUntil(byte cls, ushort id)
        {
            for (int count = 0; count < 100; count++)
            {
                byte[] header = new byte[15]; await connection.GetStream().ReadExactlyAsync(header, token);
                int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(3)));
                Check(length is >= 15 and < 1_000_000, "actual recovery server frame length");
                byte[] encrypted = new byte[length - 15]; await connection.GetStream().ReadExactlyAsync(encrypted, token);
                Check(GameWire.Crc(encrypted) == BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(7)), "actual recovery server frame CRC");
                byte packetClass = header[0]; ushort code = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(1));
                byte[] body = packetClass == 0 && code == 1 ? encrypted : _crypto.Transform(code, encrypted, true);
                if (code is 2 or 9 or 87)
                {
                    using var input = new MemoryStream(body); using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                    using var output = new MemoryStream(); zlib.CopyTo(output); body = output.ToArray();
                }
                var packet = new NativePacket(packetClass, code, body); Seen.Add(packet);
                if (packetClass == cls && code == id) return packet;
            }
            throw new InvalidDataException("expected actual recovery server response not received");
        }
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return; _disposed = true; connection.Dispose(); peer.Dispose();
            try { await serving.WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (Exception error) when (error is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { }
            _crypto.Dispose();
        }
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native network recovery selftest failed: " + operation); }
}
