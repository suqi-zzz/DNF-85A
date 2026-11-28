using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeLimitCubeSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        const int cube = 7942, equipment = 26396, catalyst = 3174;
        string script = NativeItemCatalog.For(source).Get(cube).Resource;
        var raw = source.Read(script);
        var tokens = source.Tokens(script);
        int results = NativePvfSections.FindUnique(tokens,script,"[result item]") + 1;
        int expected = tokens[results].ScanInt(script);
        for (int i = results; i < tokens.Count && tokens[i].Type != 5; i += 3)
            NativePvfFixture.ChangeToken(source,script,tokens[i+2],0,raw);
        NativePvfFixture.ChangeAfter(source,script,"[B condition item]",2,2,raw);
        string pvf = Path.Combine(directory,"cube.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> { [script] = raw });
        using var archive = new NativePvfArchive(pvf);
        var catalog = NativeItemCatalog.For(archive);
        string database = Path.Combine(directory,"native85.db");
        var store = new LocalStore(database);
        var template = CharacterTemplates.Load(archive)[0];
        var account = store.Login("cube-owner",20,1);
        Check(store.Create(account,"CubeOwner"u8.ToArray(),template)==0);
        var role = store.Characters(account.Id).Single();
        WorldState Reload() => store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var inventory = LocalStore.InsertNativeItems(Reload(),[(equipment,1),(cube,2),(catalyst,1)],catalog);
        var input = inventory.State.Items.Single(i=>i.ItemId==equipment) with {
            Attributes = 0x45, Enchantment = 3600, AdditionalInfo = 4321, SealState = 1, UnlockAtUtc = 0
        };
        var state = inventory.State with { Items = inventory.State.Items.Select(i=>i.ItemId==equipment ? input : i).ToArray() };
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open();
        using var command = db.CreateCommand();
        using (var tx = db.BeginTransaction())
        {
            command.Transaction = tx;
            command.Parameters.AddWithValue("$owner",role.Id);
            command.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(state));
            command.CommandText = "UPDATE character_world_state SET document=$doc WHERE character_id=$owner";
            Check(command.ExecuteNonQuery()==1);
            foreach (var item in inventory.Changed)
            {
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$owner",role.Id); command.Parameters.AddWithValue("$slot",item.Slot);
                command.Parameters.AddWithValue("$item",item.ItemId); command.Parameters.AddWithValue("$count",item.Count);
                command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($owner,'main',$slot,$item,$count)";
                Check(command.ExecuteNonQuery()==1);
            }
            tx.Commit();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,
            ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11),timeout.Token);
        await client.Login(account.Login); await client.Select();
        using var w = new PacketWriter();
        w.U16((ushort)input.Slot); w.I32(equipment); w.U16((ushort)inventory.Changed.Single(i=>i.ItemId==cube).Slot);
        byte[] frame = client.Encode(335,w.ToArray());
        async Task<byte[]> Submit()
        {
            await client.Write(frame);
            return (await client.ReadUntil(1,335)).Body;
        }
        Check((await Submit())[1]==1);
        var unlocking = store.ChangeItemLock(account.Id,role.Id,template,archive,0,(ushort)input.Slot,
            CommandType.ENUM_CMDPACKET_REQUEST_ITEM_UNLOCK,1);
        Check(unlocking.Error==0);
        store.ReleaseDueItemLocks(account.Id,unlocking.Loaded,template,archive,long.MaxValue);
        Check((await Submit())[1]==17 && Reload().Items.Any(i=>i.ItemId==equipment));
        var added=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            new WorldItem("ground",0,catalyst,1,0,true,catalog.Get(catalyst).StackLimit));
        Check(added.Error==0);
        command.Transaction=null; command.Parameters.Clear();
        command.CommandText="CREATE TRIGGER cube_fault BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'cube rollback'); END";
        command.ExecuteNonQuery();
        Check((await Submit())[1]==17 && Reload().Items.Single(i=>i.ItemId==cube).Count==2);
        command.CommandText="DROP TRIGGER cube_fault"; command.ExecuteNonQuery();
        var response=new PacketReader(await Submit());
        Check(response.Byte()==1 && response.I32()==expected && response.U16()==1);
        await client.Write(frame); await client.Send(13,[]); await client.ReadUntil(1,13);
        var saved=Reload();
        Check(saved.Items.All(i=>i.ItemId!=equipment && i.ItemId!=catalyst) && saved.Items.Single(i=>i.ItemId==cube).Count==1);
        Check(saved.Items.Single(i=>i.ItemId==expected) is {AdditionalInfo:4321,Enchantment:3600,Attributes:0x40,SealState:1});
        Console.WriteLine("PASS limit cube: locked equipment, changed catalyst count, zero-weight first result, rollback, retry and preserved attributes");
    }

    private static void Check(bool value,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? expression=null)
    { if (!value) throw new InvalidDataException("Limit cube: "+expression); }
}
