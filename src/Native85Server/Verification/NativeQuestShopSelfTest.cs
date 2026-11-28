using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeQuestShopSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        const string script = "etc/questshop.etc";
        var tokens = source.Tokens(script);
        int price = tokens.ToList().FindIndex(t => t.Text == "[quest point]");
        var replacement = NativePvfFixture.ChangeToken(source, script, tokens[price + 1], 7);
        replacement = NativePvfFixture.ChangeAfter(source, script, "[initialization costs]", 1, 19, replacement);
        string path = Path.Combine(directory, "quest-shop.pvf");
        NativePvfFixture.Write(source, path, new Dictionary<string, byte[]> { [script] = replacement });
        using var archive = new NativePvfArchive(path);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var template = CharacterTemplates.Load(archive)[0];
        var account = store.Login("qp-shop", 20, 1);
        if (store.Create(account, "QuestPoints"u8.ToArray(), template) != 0) throw new InvalidDataException("QP fixture");
        var role = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, role.Id, template, archive);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open();
            using var seed = db.CreateCommand();
            seed.CommandText = "UPDATE characters SET level=15 WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
            seed.Parameters.AddWithValue("$id", role.Id);
            seed.Parameters.AddWithValue("$state", JsonSerializer.Serialize(initial.State with { QuestPoints = 20, Money = 50 }));
            seed.ExecuteNonQuery();
        }
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log);
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token))
        {
            await client.Login(account.Login); await client.Select();
            var frame = client.Encode(396, [0, 2]);
            await client.Write(frame);
            var purchased = new PacketReader((await client.ReadUntil(1, 396)).Body);
            if (purchased.Byte() != 1 || purchased.Byte() != 0 || purchased.U16() != 2)
                throw new InvalidDataException("QP purchase reply");
            await client.Write(frame);
            await client.Send(396, [0, 1]);
            var insufficient = new PacketReader((await client.ReadUntil(1, 396)).Body);
            if (insufficient.Byte() != 0 || insufficient.U16() != 22) throw new InvalidDataException("QP balance");
            await client.Send(396, [0, 2]);
            var capped = new PacketReader((await client.ReadUntil(1, 396)).Body);
            if (capped.Byte() != 0 || capped.U16() != 14) throw new InvalidDataException("QP level limit");
        }
        await using var again = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await again.Login(account.Login); await again.Select();
        var saved = store.LoadCharacter(account.Id, role.Id, template, archive).State;
        if (saved.QuestPoints != 6 || saved.QuestShopPurchases.Values.Single() != 2)
            throw new InvalidDataException("QP persisted purchase");
        var resetFrame = again.Encode(397, []);
        await again.Write(resetFrame);
        var reset = new PacketReader((await again.ReadUntil(1, 397)).Body);
        if (reset.Byte() != 1 || reset.I32() != 31) throw new InvalidDataException("QP reset cost");
        await again.Write(resetFrame); await again.Send(439, []); await again.ReadUntil(1, 439);
        var restored = store.LoadCharacter(account.Id, role.Id, template, archive).State;
        if (restored.QuestShopResets != 1 || restored.Money != 31 || restored.QuestShopPurchases.Count != 0)
            throw new InvalidDataException("QP reset replay");
        Console.WriteLine("PASS QP purchase and reset, modified prices, level limit, reconnect and replay");
    }
}
