using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeCharacterLinkSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        const string script = "etc/characlinksystem.etc";
        string live = Path.Combine(directory, "link.pvf");
        NativePvfFixture.Write(source, live, new Dictionary<string, byte[]>
            { [script] = NativePvfFixture.ChangeAfter(source, script, "[1st link character info]", 1, 58) });
        using var archive = new NativePvfArchive(live);
        var template = CharacterTemplates.Load(archive)[0];
        var database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("link-test", 20, 1);
        foreach (string name in new[] { "Senior", "Junior", "Another" })
            if (store.Create(account, System.Text.Encoding.UTF8.GetBytes(name), template) != 0)
                throw new InvalidDataException("角色连接夹具建角失败。");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open();
            using var sql = db.CreateCommand();
            sql.CommandText = "UPDATE characters SET level=CASE slot WHEN 0 THEN 58 ELSE 42 END WHERE account_id=$id";
            sql.Parameters.AddWithValue("$id", account.Id); sql.ExecuteNonQuery();
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log);
        archive.Dispose();
        async Task Expect(NativeNetworkRecoverySelfTest.Client client, ushort command, byte[] body, byte success)
        {
            await client.Send(command, body);
            if ((await client.ReadUntil(1, command)).Body[0] != success) throw new InvalidDataException($"角色连接 {command}/{success}。{log}");
        }
        await using (var first = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token))
        {
            await first.Login(account.Login);
            await Expect(first, 309, [0,1,0,1], 0);
            await Expect(first, 309, [0,1,0,0], 1);
            await Expect(first, 309, [0,2,0,0], 0);
        }
        await using var again = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await again.Login(account.Login);
        var roles = store.Characters(account.Id);
        if (roles[0].LinkedCharacter != roles[1].Id || roles[1].LinkedCharacter != roles[0].Id)
            throw new InvalidDataException("重登后角色连接不完整。");
        await Expect(again, 310, [0,2], 0);
        await Expect(again, 310, [1,0], 1);
        string next = Path.Combine(directory, "next.pvf");
        NativePvfFixture.Write(source, next, new Dictionary<string, byte[]> { [script] = source.Read(script) });
        File.Move(next, live, true);
        await Expect(again, 309, [0,1,0,0], 0);
        if (store.Characters(account.Id).Any(c => c.LinkedCharacter != 0)) throw new InvalidDataException("解除连接仍留单向关系。");
        Console.WriteLine("PASS character link roster, growth validation, exclusive pair, reconnect, disconnect and live PVF thresholds");
    }
}
