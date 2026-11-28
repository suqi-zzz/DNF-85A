using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeShusiaSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        const string script = "etc/serverparameter.etc";
        string pvf = Path.Combine(directory,"shusia.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> {
            [script] = NativePvfFixture.ChangeAfter(source,script,"[stamina recovery cost]",1,333)
        });
        using var archive = new NativePvfArchive(pvf);
        string database = Path.Combine(directory,"native85.db");
        var store = new LocalStore(database);
        var template = CharacterTemplates.Load(archive)[0];
        var account = store.Login("shusia",20,0);
        if (store.Create(account,"Tavern"u8.ToArray(),template) != 0) throw new InvalidDataException("Shusia fixture");
        var role = store.Characters(account.Id).Single();
        WorldState Reload() => store.LoadCharacter(account.Id,role.Id,template,archive).State;
        _ = Reload();
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$role",role.Id);
        cmd.CommandText = "UPDATE character_world_state SET document=json_set(document,'$.Stamina',55,'$.Money',100) WHERE character_id=$role";
        cmd.ExecuteNonQuery();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(9,[]);
        if ((await client.ReadUntil(1,9)).Body[1] != 22 || Reload().Stamina != 55) throw new InvalidDataException("Insufficient gold");
        store.PickupMonsterGold(account.Id,role.Id,template,archive,200);
        var frame = client.Encode(9,[]);
        await client.Write(frame);
        var receipt = new PacketReader((await client.ReadUntil(1,9)).Body);
        if (receipt.Byte() != 1 || receipt.I32() != 134) throw new InvalidDataException("Shusia price");
        await client.Write(frame);
        await client.Send(9,[]);
        if ((await client.ReadUntil(1,9)).Body[1] != 18 || Reload() is not {Stamina:100,Money:134})
            throw new InvalidDataException("Full stamina or replay charge");
        Console.WriteLine("PASS Shusia normal town recovery, PVF level fee, fractional discount, insufficient gold and single charge");
    }
}
