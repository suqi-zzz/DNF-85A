using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeItemDictionarySelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("item-dictionary", 20, 1);
        var template = CharacterTemplates.Load(archive)[0];
        if (store.Create(account, "Collector"u8.ToArray(), template) != 0)
            throw new InvalidDataException("物品词典测试角色创建失败。");
        var role = store.Characters(account.Id).Single();
        store.LoadCharacter(account.Id, role.Id, template, archive);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open();
        using var seed = db.CreateCommand();
        seed.Parameters.AddWithValue("$id", role.Id);
        seed.CommandText = "UPDATE character_world_state SET document=json_remove(document,'$.ItemDictionaryFlags') WHERE character_id=$id";
        seed.ExecuteNonQuery();

        async Task ReadBook(byte[] expected)
        {
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
            await client.Login(account.Login);
            await client.Send(437, []);
            if (!(await client.ReadUntil(1, 437)).Body.AsSpan().StartsWith(new byte[] { 0, 1 }))
                throw new InvalidDataException("未选角时词典应答异常。");
            await client.Select();
            var packet = new PacketReader((await client.ReadUntil(0, 394)).Body);
            int length = packet.I32();
            if (length != expected.Length || !packet.Bytes(length).SequenceEqual(expected))
                throw new InvalidDataException("选角下发的物品词典位图与存档不符。");
            await client.Send(437, []);
            if ((await client.ReadUntil(1, 437)).Body[0] != 1)
                throw new InvalidDataException("选角后无法打开物品词典。");
        }

        await ReadBook([]);
        var flags = new byte[5000];
        flags[0] = 0x81;
        flags[1016] = 0x04;
        seed.CommandText = "UPDATE character_world_state SET document=json_set(document,'$.ItemDictionaryFlags',$flags) WHERE character_id=$id";
        seed.Parameters.AddWithValue("$flags", Convert.ToBase64String(flags));
        seed.ExecuteNonQuery();
        await ReadBook(flags[..1017]);
        Console.WriteLine("PASS dictionary selection guard, legacy save, persisted sparse flags, trimmed packet and reopen");
    }
}
