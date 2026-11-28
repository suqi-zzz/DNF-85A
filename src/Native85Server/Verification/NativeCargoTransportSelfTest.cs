using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeCargoTransportSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        const string file = "etc/cargotransportstone.etc";
        const int equipmentId = 10020, stoneId = 10000705;
        var tokens = archive.Tokens(file);
        var original = new NativeCargoTransportRules(archive);
        Check(original.Required(0, NativeItemCatalog.For(archive).Get(equipmentId)) == 1);
        Check(tokens[1].Integer == 0 && tokens[2].Text == "[cargo transport stone grade]" && tokens[7].Integer == 21);
        string path = Path.Combine(directory, "transport.pvf");
        NativePvfFixture.Write(archive, path, new Dictionary<string, byte[]>
        {
            [file] = NativePvfFixture.ChangeToken(archive, file, tokens[8], 3)
        });
        using var changed = new NativePvfArchive(path);
        var templates = CharacterTemplates.Load(changed);
        var channel = ChannelCatalog.Enabled(changed).Single(c => c.ChannelId == 11);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("cargo-transport", 20, 1);
        Check(store.Create(account, "CargoFrom"u8.ToArray(), templates[0]) == 0);
        Check(store.Create(account, "CargoTo"u8.ToArray(), templates[11]) == 0);
        var roles = store.Characters(account.Id).OrderBy(c => c.Slot).ToArray();
        WorldState Load(int index) => store.LoadCharacter(account.Id, roles[index].Id, templates[roles[index].Job], changed).State;
        var inserted = LocalStore.InsertNativeItems(Load(0), [(stoneId, 2), (equipmentId, 1)], NativeItemCatalog.For(changed));
        var stone = inserted.Changed.Single(i => i.ItemId == stoneId);
        var equipment = inserted.State.Items.Single(i => i.ItemId == equipmentId) with
        {
            SealState = 0, Attributes = 6, Enchantment = 1234, Identity = new(1, 1700000000, 17)
        };
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open();
        void Seed(WorldState state, int count)
        {
            var items = state.Items.Select(i => i.ItemId == equipmentId ? equipment : i.ItemId == stoneId ? i with { Count = count } : i);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id", roles[0].Id);
            cmd.Parameters.AddWithValue("$doc", JsonSerializer.Serialize(state with { Items = items.ToArray() }));
            Check(cmd.ExecuteNonQuery() == 1);
        }
        Seed(inserted.State, 2);
        using var sql = db.CreateCommand();
        sql.CommandText = "INSERT INTO account_cargo(m_id,capacity,money) VALUES($id,8,0)";
        sql.Parameters.AddWithValue("$id", account.Id);
        sql.ExecuteNonQuery();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(changed, directory, log);
        await using (var first = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token))
        {
            await first.Login(account.Login);
            await first.Select();
            using var request = new PacketWriter();
            request.U16((ushort)stone.Slot);
            request.U16((ushort)equipment.Slot);
            var frame = first.Encode(551, request.ToArray());
            await first.Write(frame);
            Check((await first.ReadUntil(1, 551)).Body.AsSpan().StartsWith(new byte[] { 0, 22 }));
            void CheckSource(int count)
            {
                var items = Load(0).Items;
                Check(items.Single(i => i.ItemId == equipmentId) == equipment);
                Check(items.Single(i => i.ItemId == stoneId).Count == count);
                Check(store.AccountCargo(account.Id)!.Items.Count == 0);
            }
            CheckSource(2);
            Seed(Load(0), 4);
            sql.CommandText = "CREATE TRIGGER reject_transport BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'transport fixture'); END";
            sql.ExecuteNonQuery();
            await first.Write(frame);
            Check((await first.ReadUntil(1, 551)).Body.AsSpan().StartsWith(new byte[] { 0, 7 }));
            Check(log.ToString().Contains("transport fixture"));
            CheckSource(4);
            sql.CommandText = "DROP TRIGGER reject_transport";
            sql.ExecuteNonQuery();
            await first.Write(frame);
            var result = new PacketReader((await first.ReadUntil(1, 551)).Body);
            Check(result.Byte() == 1 && result.U16() == stone.Slot && result.U16() == equipment.Slot);
            Check(result.U16() == 1 && result.U16() == 0);
            await first.Write(frame);
            Check((await first.ReadUntil(1, 551)).Body.AsSpan().StartsWith(new byte[] { 0, 19 }));
            Check(Load(0).Items.All(i => i.ItemId != equipmentId));
            Check(Load(0).Items.Single(i => i.ItemId == stoneId).Count == 1);
            Check(store.AccountCargo(account.Id)!.Items.Single() == (equipment with { Location = "account-cargo", Slot = 0 }));
        }
        await using var second = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await second.Login(account.Login);
        await second.Select((byte)roles[1].Slot);
        using var move = new PacketWriter();
        move.Byte(12); move.U16(0); move.U32(equipmentId); move.I32(1);
        move.Byte(0); move.U16(ushort.MaxValue); move.I32(0); move.I32(0); move.Byte(0); move.Byte(0);
        await second.Send(19, move.ToArray());
        Check((await second.ReadUntil(1, 19)).Body[0] == 1);
        var received = Load(1).Items.Single(i => i.ItemId == equipmentId);
        Check(received == (equipment with { Location = "main", Slot = received.Slot }));
        Check(store.AccountCargo(account.Id)!.Items.Count == 0);
        Console.WriteLine("PASS cargo transport cost 1 -> 3, rollback, retry, replay and sibling withdrawal with instance identity");
    }

    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expression = null)
    {
        if (!ok) throw new InvalidDataException("Cargo transport test failed: " + expression);
    }
}
