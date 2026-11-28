using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDisassemblySelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var account = store.Login("disassembly", 20, 1);
        var template = CharacterTemplates.Load(archive)[11];
        Check(store.Create(account, "Disassemble"u8.ToArray(), template) == 0);
        var character = store.Characters(account.Id).Single();
        LoadedCharacter Reload() => store.LoadCharacter(account.Id, character.Id, template, archive);
        var catalog = NativeItemCatalog.For(archive);
        var loaded = Reload();
        const int tool = 2600468;
        var seed = LocalStore.InsertNativeItems(loaded.State, [(16400, 1), (12400, 1), (27672, 1), (tool, 1)], catalog);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(directory, "native85.db") }.ToString());
        db.Open();
        using (var tx = db.BeginTransaction())
        {
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id", character.Id); cmd.Parameters.AddWithValue("$state", JsonSerializer.Serialize(seed.State));
            Check(cmd.ExecuteNonQuery() == 1);
            foreach (var grant in seed.Changed)
            {
                cmd.Parameters.Clear(); cmd.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,$item,$count)";
                cmd.Parameters.AddWithValue("$id", character.Id); cmd.Parameters.AddWithValue("$slot", grant.Slot);
                cmd.Parameters.AddWithValue("$item", grant.ItemId); cmd.Parameters.AddWithValue("$count", grant.Count);
                Check(cmd.ExecuteNonQuery() == 1);
            }
            tx.Commit();
        }
        ushort Slot(int item) => checked((ushort)seed.Changed.Single(row => row.ItemId == item).Slot);
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel = ChannelCatalog.Enabled(archive).Single(ch => ch.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
        await client.Login(account.Login); await client.Select();
        async Task<byte[]> Act(int item, ushort toolSlot)
        {
            using var request = new PacketWriter();
            request.U16(Slot(item)); request.Byte(0); request.U16(toolSlot);
            await client.Send(26, request.ToArray());
            return (await client.ReadUntil(1, 26)).Body;
        }
        Check((await Act(27672, Slot(tool))).AsSpan().StartsWith(new byte[] {0, 13}));
        int cube = NativeEquipmentUpgradeRules.For(archive).MainCubeByElement[4];
        foreach (int gear in new[] {16400, 12400})
        {
            int previous = Reload().State.Items.Where(i => i.ItemId == cube).Sum(i => i.Count);
            var reply = new PacketReader(await Act(gear, gear == 16400 ? ushort.MaxValue : Slot(tool)));
            Check(reply.Byte() == 1 && reply.U16() == Slot(gear) && reply.Byte() == 0 && reply.Byte() == 1);
            int slot = reply.U16(); Check(reply.I32() == cube); int gained = reply.I32();
            var saved = Reload();
            Check(gained > 0 && saved.State.Items.Single(i => i.Location == "main" && i.Slot == slot).Count == previous + gained
                && saved.State.Items.All(i => i.Location != "main" || i.Slot != Slot(gear) || i.ItemId != gear));
        }
        Check(Reload().State.Items.All(i => i.ItemId != tool) && Reload().State.Items.Any(i => i.ItemId == 27672));
        Console.WriteLine("PASS ordinary and portable disassembly, native level rejection, material consumption and persisted cube results");
    }

    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expression = null)
    {
        if (!ok) throw new InvalidDataException("Disassembly test failed: " + expression);
    }
}
