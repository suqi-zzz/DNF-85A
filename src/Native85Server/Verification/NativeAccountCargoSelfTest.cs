using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeAccountCargoSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        const string resource = NativeAccountCargoRules.Resource;
        var original = new NativeAccountCargoRules(archive);
        Check(original.RequiredLevel == 60 && original.Next(0) is { Capacity: 8, Gold: 2000000 }
            && original.Next(8) is { Capacity: 16, MaterialCount: 50 });
        var bytes = NativePvfFixture.ChangeAfter(archive, resource, "[required level]", 1, 1);
        bytes = NativePvfFixture.ChangeAfter(archive, resource, "[upgrade info]", 2, 40, bytes);
        bytes = NativePvfFixture.ChangeAfter(archive, resource, "[upgrade info]", 4, 17, bytes);
        bytes = NativePvfFixture.ChangeAfter(archive, resource, "[upgrade info]", 8, 2, bytes);
        string path = Path.Combine(directory, "account-cargo.pvf");
        NativePvfFixture.Write(archive, path, new Dictionary<string, byte[]> { [resource] = bytes });
        using var changed = new NativePvfArchive(path);
        var rules = new NativeAccountCargoRules(changed);
        var templates = CharacterTemplates.Load(changed);
        var channel = ChannelCatalog.Enabled(changed).Single(row => row.ChannelId == 11);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("cargo-test", 20, 1);
        Check(store.Create(account, "CargoOne"u8.ToArray(), templates[0]) == 0);
        Check(store.Create(account, "CargoTwo"u8.ToArray(), templates[11]) == 0);
        var characters = store.Characters(account.Id).OrderBy(role => role.Slot).ToArray();
        var first = characters[0];
        var loaded = store.LoadCharacter(account.Id, first.Id, templates[first.Job], changed);
        var catalog = NativeItemCatalog.For(changed);
        var inserted = LocalStore.InsertNativeItems(loaded.State, [(rules.RequiredItem, 5)], catalog);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open();
        using var seed = db.CreateCommand();
        seed.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
        seed.Parameters.AddWithValue("$state", JsonSerializer.Serialize(inserted.State with { Money = 100 }));
        seed.Parameters.AddWithValue("$id", first.Id); Check(seed.ExecuteNonQuery() == 1);
        // The item table is the persisted inventory owner.
        using (var put = db.CreateCommand())
        {
            var item = inserted.State.Items.Single(i => i.ItemId == rules.RequiredItem);
            put.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($owner,$location,$slot,$item,$count)";
            put.Parameters.AddWithValue("$owner", first.Id); put.Parameters.AddWithValue("$location", item.Location);
            put.Parameters.AddWithValue("$slot", item.Slot); put.Parameters.AddWithValue("$item", item.ItemId);
            put.Parameters.AddWithValue("$count", item.Count);
            put.ExecuteNonQuery();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log = new StringWriter();
        await using var host = new ServerHost(changed, directory, log);
        byte[] Transfer(byte from, int slot, uint id, int count, byte to, int destination)
        {
            using var w = new PacketWriter(); w.Byte(from); w.U16((ushort)slot); w.U32(id); w.I32(count);
            w.Byte(to); w.U16(unchecked((ushort)destination)); w.I32(0); w.I32(0); w.Byte(0); w.Byte(0);
            return w.ToArray();
        }
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
        {
            await client.Login(account.Login); await client.Select();
            await client.Send(302, []); Check((await client.ReadUntil(1, 302)).Body[0] == 1);
            await client.Send(302, []); Check((await client.ReadUntil(1, 302)).Body.AsSpan().StartsWith(new byte[] {0,20}));
            await client.Send(304, BitConverter.GetBytes(41)); Check((await client.ReadUntil(1, 304)).Body.AsSpan().StartsWith(new byte[] {0,95}));
            var deposit = client.Encode(304, BitConverter.GetBytes(30));
            await client.Write(deposit); Check((await client.ReadUntil(1, 304)).Body.AsSpan().StartsWith(new byte[] {1,30,0,0,0}));
            await client.Write(deposit);
            var sendItem = client.Encode(19, Transfer(0, inserted.Changed.Single().Slot, (uint)rules.RequiredItem, 3, 12, 0));
            await client.Write(sendItem); Check((await client.ReadUntil(1, 19)).Body[0] == 1);
            await client.Write(sendItem);
            await client.Send(19, Transfer(12, 0, (uint)rules.RequiredItem, 3, 12, 7));
            Check((await client.ReadUntil(1, 19)).Body[0] == 1);
            await client.Send(303, []); Check((await client.ReadUntil(1, 303)).Body[0] == 1);
        }
        var saved = store.LoadCharacter(account.Id, first.Id, templates[first.Job], changed);
        Check(saved.State.Money == 53 && saved.State.Items.All(i => i.ItemId != rules.RequiredItem));
        var sibling = characters[1];
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
        {
            await client.Login(account.Login); await client.Select((byte)sibling.Slot);
            var cargo = client.Seen.Single(p => p.Class == 0 && p.Id == 13 && p.Body[0] == 12);
            Check(BinaryPrimitives.ReadUInt16LittleEndian(cargo.Body.AsSpan(1)) == 16
                && BinaryPrimitives.ReadInt32LittleEndian(cargo.Body.AsSpan(3)) == 30
                && BinaryPrimitives.ReadUInt16LittleEndian(cargo.Body.AsSpan(7)) == 1
                && BinaryPrimitives.ReadUInt16LittleEndian(cargo.Body.AsSpan(9)) == 7
                && BinaryPrimitives.ReadInt32LittleEndian(cargo.Body.AsSpan(11)) == rules.RequiredItem
                && BinaryPrimitives.ReadInt32LittleEndian(cargo.Body.AsSpan(15)) == 3);
            using var fault = db.CreateCommand();
            fault.CommandText = "CREATE TRIGGER reject_cargo BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'cargo failure'); END";
            fault.ExecuteNonQuery();
            var withdraw = client.Encode(19, Transfer(12, 7, (uint)rules.RequiredItem, 3, 0, -1));
            await client.Write(withdraw); Check((await client.ReadUntil(1, 19)).Body[0] == 0);
            Check(store.AccountCargo(account.Id)!.Items.Single().Count == 3);
            fault.CommandText = "DROP TRIGGER reject_cargo"; fault.ExecuteNonQuery();
            await client.Write(withdraw); Check((await client.ReadUntil(1, 19)).Body[0] == 1);
            Check(store.LoadCharacter(account.Id, sibling.Id, templates[sibling.Job], changed).State.Items.Single(i => i.ItemId == rules.RequiredItem).Count == 3);
            await client.Send(305, BitConverter.GetBytes(30)); Check((await client.ReadUntil(1, 305)).Body.AsSpan().StartsWith(new byte[] {1,0,0,0,0}));
            Check(store.LoadCharacter(account.Id, sibling.Id, templates[sibling.Job], changed).State.Money == client.InitialMoney + 30);
        }
        Check(new LocalStore(database).AccountCargo(account.Id) is { Capacity: 16, Money: 0, Items.Count: 0 });
        Console.WriteLine("PASS shared account cargo slots, stack transfer, sibling login, withdrawal rollback/retry, upgrade and gold");
    }

    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expression = null)
    {
        if (!ok) throw new InvalidDataException("Account cargo test failed: " + expression);
    }
}
