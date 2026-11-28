using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDeathTowerWireSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory, bool settlement = false)
    {
        const int id = 11000;
        string dgn = NativeDungeonCatalog.For(source).Get(id).Resource;
        string archivePath = Path.Combine(directory, "tower.pvf");
        var changed = NativePvfFixture.ChangeAfter(source, dgn, "[minimum required level]", 1, 1);
        NativePvfFixture.ChangeAfter(source, dgn, "[required item]", 2, 2, changed);
        string mob = NativeMonsterDropScriptCatalog.For(source).Get(55001).Resource;
        var script = source.Tokens(mob);
        int at = script[NativePvfSections.FindUnique(script,mob,"[/death tower item]")].SourceOffset;
        var bytes = source.Read(mob);
        using var drop = new MemoryStream();
        using var rows = new BinaryWriter(drop);
        rows.Write(bytes,0,at);
        rows.Write((byte)2); rows.Write(6500);
        rows.Write((byte)2); rows.Write(10001);
        rows.Write(bytes,at,bytes.Length-at);
        var files = new Dictionary<string, byte[]> { [dgn] = changed, [mob] = drop.ToArray() };
        if (settlement)
        {
            // Keep only the original first map, making this fixture's third monster the final kill.
            var tokens = source.Tokens(dgn);
            int start = NativePvfSections.FindUnique(tokens,dgn,"[death tower map indexes]");
            int end = NativePvfSections.FindUnique(tokens,dgn,"[/death tower map indexes]");
            NativePvfFixture.ChangeToken(source,dgn,tokens[start+1],1,changed);
            files[dgn] = [..changed[..tokens[start+4].SourceOffset], ..changed[tokens[end].SourceOffset..]];
            const string rules = "etc/deathtower.etc";
            files[rules] = NativePvfFixture.ChangeAfter(source,rules,"[reward item prob]",1,1001);
        }
        NativePvfFixture.Write(source, archivePath, files);
        using var settings = new NativePvfResources(archivePath, 1);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("tower-wire", 20, 1);
        var template = settings.Templates[11];
        Check(store.Create(account, "TowerWire"u8.ToArray(), template) == 0);
        var role = store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id, role.Id, 31);
        var gate = (from t in settings.Towns.Towns.Values
                    from a in t.Areas.Values
                    where settings.WorldMaps.AtArea(settings.Towns,t.Id,a.Id)?.HasDungeon(id) == true
                    select (Town:t, Area:a)).First();
        WorldState Reload() => store.LoadCharacter(account.Id, role.Id, template, settings.Archive).State;
        var state = Reload();
        var quests = state.ClearedQuests.ToArray();
        foreach (int quest in (gate.Town.JobPermissions.GetValueOrDefault(role.Job) ?? gate.Town.Permission).CompletedQuests)
            quests[quest] = 1;
        int ticket = settings.Dungeons.Get(id).RequiredItem!.Value.Id;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open();
        using (var level = db.CreateCommand())
        {
            level.CommandText = "UPDATE characters SET level=70 WHERE id=$id";
            level.Parameters.AddWithValue("$id", role.Id);
            Check(level.ExecuteNonQuery() == 1);
        }
        void Seed(WorldState next)
        {
            using var sql = db.CreateCommand();
            sql.CommandText = "UPDATE character_world_state SET document=$s WHERE character_id=$id";
            sql.Parameters.AddWithValue("$s", JsonSerializer.Serialize(next));
            sql.Parameters.AddWithValue("$id", role.Id);
            Check(sql.ExecuteNonQuery() == 1);
        }
        Seed(state with { Village=gate.Town.Id, Area=gate.Area.Id, ClearedQuests=quests,
            Items=state.Items.Where(i => i.ItemId != ticket).ToArray() });
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var log = new StringWriter();
        await using var host = new ServerHost(settings.Archive, directory, log);
        var channel = settings.Channels.Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await client.Login(account.Login);
        await client.Select();
        byte[] move = NativeTownDirectionWireSelfTest.Area((byte)gate.Area.Id, 5);
        move[0] = checked((byte)gate.Town.Id);
        await client.Send(36, move);
        await client.Send(439, []); await client.ReadUntil(1, 439);
        await client.Send(15, []); await client.ReadUntil(0, 27);
        byte[] select = [(byte)(id & 255), (byte)(id >> 8), 0, 0, 0];
        await client.Send(16, select);
        var failure = await client.ReadUntil(1, 16);
        if (!failure.Body.AsSpan().StartsWith(new byte[] {0,17,0}))
            throw new InvalidDataException("塔门票不足应答 " + Convert.ToHexString(failure.Body) + " " + log);
        var inventory = LocalStore.InsertNativeItems(Reload(), [(ticket, 3)], NativeItemCatalog.For(settings.Archive));
        Seed(inventory.State);
        var enter = client.Encode(16, select);
        await client.Write(enter);
        var info = new PacketReader((await client.ReadUntil(0, 142)).Body);
        Check(info.I32() == id && info.U16() == (settlement ? 1 : 45) && info.Byte() == 0 && info.Byte() == 0);
        var floor = new PacketReader((await client.ReadUntil(0, 143)).Body);
        Check(floor.U16() == 1); floor.I32();
        Check(floor.U16() == 30001 && floor.Byte() == 3);
        var uids = new List<ushort>();
        for (int i = 0; i < 3; i++)
        {
            Check(floor.I32() == i);
            uids.Add(floor.U16());
            Check(floor.I32() == 55001);
            floor.I32(); // Four one-byte monster attributes.
        }
        await client.Write(enter);
        await client.Send(37, new byte[8]); await client.ReadUntil(1,37); await client.ReadUntil(0,30);
        Check(Reload().Items.Single(i => i.ItemId == ticket).Count == 1);
        int initialExperience = Reload().Experience;
        await client.Send(159,[1]);
        foreach (ushort uid in uids)
        {
            var kill = client.Encode(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:false));
            await client.Write(kill);
            var death = new PacketReader((await client.ReadUntil(0,38)).Body);
            Check(death.U16() == uid);
            Check(death.Byte() == 1);
            ushort dropUid = death.U16();
            Check(death.I32() == 6500);
            var pickup = new byte[16];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(pickup,dropUid);
            await client.Send(43,pickup);
            Check((await client.ReadUntil(1,43)).Body[0]==1);
            int experience = Reload().Experience;
            Check(experience > initialExperience);
            await client.Write(kill);
            Check((await client.ReadUntil(1,39)).Body.AsSpan().StartsWith(new byte[] {0,19}));
            Check(Reload().Experience == experience);
            initialExperience = experience;
        }
        if (settlement)
        {
            var pending = Reload().PendingDeathTower ?? throw new InvalidDataException("终层击杀未准备奖励。");
            var ranking = new PacketReader((await client.ReadUntil(0,144)).Body);
            ranking.I32(); Check(ranking.I32() == 1 && ranking.Byte() == 0 && ranking.I32() == 1 && ranking.Byte() == 1);
            var preview = new PacketReader((await client.ReadUntil(0,145)).Body);
            Check(preview.I32() == pending.Reward.Experience && preview.Byte() == 1 && preview.I32() == 0);
            int gold = preview.I32();
            Check(gold > 0 && preview.Byte() == 0 && preview.Byte() == 0 && preview.Byte() == 0);
            var before = Reload();
            await client.DisposeAsync();
            await using (var recovery = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token))
            {
                await recovery.Login(account.Login); await recovery.Select();
                var paid = Reload();
                Check(paid.Experience == before.Experience + pending.Reward.Experience && paid.Money == before.Money + gold);
                Check(paid.PendingDeathTower == null && !paid.InDeathTower);
            }
            await using var repeat = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await repeat.Login(account.Login); await repeat.Select();
            Check(Reload().Experience == before.Experience + pending.Reward.Experience && Reload().Money == before.Money + gold);
            Seed(LocalStore.InsertNativeItems(Reload(), [(ticket,2)], NativeItemCatalog.For(settings.Archive)).State);
            await repeat.Send(36,move);
            await repeat.Send(15,[]); await repeat.ReadUntil(0,27);
            await repeat.Send(16,select); await repeat.ReadUntil(0,143);
            await repeat.Send(37,new byte[8]); await repeat.ReadUntil(0,30);
            await repeat.Send(159,[1]);
            await repeat.Send(40,new byte[4]); await repeat.ReadUntil(0,32);
            var defeated = Reload();
            Check(defeated.PendingDeathTower != null);
            await repeat.ReadUntil(0,144);
            var defeatReward = new PacketReader((await repeat.ReadUntil(0,145)).Body);
            int defeatExp = defeatReward.I32();
            Check(defeatExp > 0 && defeatReward.Byte() == 1 && defeatReward.I32() == 0);
            int defeatGold = defeatReward.I32();
            await repeat.ReadUntil(0,146);
            Check(Reload().PendingDeathTower == null && Reload().Experience == defeated.Experience + defeatExp &&
                Reload().Money == defeated.Money + defeatGold);
            await repeat.Send(72,[1,2]); await repeat.ReadUntil(1,72); await repeat.ReadUntil(0,23);
            Check(!Reload().InDeathTower);
            Console.WriteLine("PASS terminal tower ranking and preview, disconnect, exactly-once reconnect payout, defeat rewards and EPLP town return");
            return;
        }
        byte[] finished = new byte[17]; finished[0] = 2; finished[1] = 1;
        await client.Send(159,finished);
        await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(0,0));
        var second = new PacketReader((await client.ReadUntil(0,143)).Body);
        Check(second.U16() == 2);
        second.I32();
        Check(second.U16() == settings.Dungeons.Get(id).DeathTowerMaps[1]);
        Check(Reload().Items.Where(i => i.ItemId == 6500).Sum(i => i.Count) == 3);
        await client.Send(42, []); await client.ReadUntil(0, 23);
        Check(!Reload().InDeathTower && !Reload().Items.Any(i => i.ItemId == 6500));
        Check(Reload().Fatigue == state.Fatigue);
        Console.WriteLine("PASS death tower ticket, three committed kills, replay rejection, second floor and town return");
    }

    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expr=null)
    {
        if (!ok) throw new InvalidDataException("Death tower failed: " + expr);
    }
}
