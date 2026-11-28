using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeOptionResetSelfTest
{
    internal static async Task FirstRoll(NativePvfArchive source,string directory)
    {
        const int weaponId=2200103,jarId=7106;
        const string rules="etc/randomoption/randomizedoptionoverall2.etc";
        var sourceCatalog=NativeItemCatalog.For(source);
        string pot=sourceCatalog.Get(jarId).Resource;
        var jarTokens=source.Tokens(pot);
        int index=NativePvfSections.FindUnique(jarTokens,pot,"[int data]");
        var jar=NativePvfFixture.ChangeToken(source,pot,jarTokens[index+3],weaponId);
        NativePvfFixture.ChangeToken(source,pot,jarTokens[index+4],100001,jar);
        NativePvfFixture.ChangeToken(source,pot,jarTokens[index+5],1,jar);
        var tokens=source.Tokens(rules);
        var original=sourceCatalog.Get(weaponId);
        int cost=NativePvfSections.FindUnique(tokens,rules,"[break seal cost]")+1;
        while(tokens[cost].Type!=5 && (tokens[cost].ScanInt(rules)!=original.Rarity ||
            tokens[cost+1].ScanInt(rules)!=original.MinimumLevel || tokens[cost+2].ScanInt(rules)!=original.OptionGrade)) cost+=4;
        if(tokens[cost].Type==5) throw new InvalidDataException("missing revolver price");
        string pvf=Path.Combine(directory,"give.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> {
            [pot]=jar,[rules]=NativePvfFixture.ChangeToken(source,rules,tokens[cost+3],37)
        });
        using var archive=new NativePvfArchive(pvf);
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("option-give",20,1);
        var template=CharacterTemplates.Load(archive)[2];
        if(store.Create(account,"FirstRoll"u8.ToArray(),template)!=0) throw new InvalidDataException("fixture");
        var role=store.Characters(account.Id).Single();
        var jarDef=NativeItemCatalog.For(archive).Get(jarId);
        var seed=store.PickupMonsterStackable(account.Id,role.Id,template,archive,new("ground",0,jarId,1,0,true,jarDef.StackLimit));
        var weapon=NativeItemFactory.Standalone.CreateRandomOptionEquipment(original,9,null);
        var before=seed.Loaded.State with {Money=36,Items=[..seed.Loaded.State.Items,weapon]};
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString());
        db.Open(); using var cmd=db.CreateCommand();
        cmd.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id",role.Id); cmd.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(before)); cmd.ExecuteNonQuery();
        using var log=File.CreateText(Path.Combine(directory,"option-give-session.log")); log.AutoFlush=true;
        await using var host=new ServerHost(archive,directory,log);
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await client.Login(account.Login); await client.Select();
        var frame=client.Encode(398,[9,0,255,255]);
        await client.Write(frame);
        if((await client.ReadUntil(1,398)).Body[1]!=10) throw new InvalidDataException("option cost");
        cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.Money',100) WHERE character_id=$id";
        cmd.ExecuteNonQuery();
        await client.Write(frame);
        if((await client.ReadUntil(1,398)).Body[0]!=1) throw new InvalidDataException("unseal");
        await client.Write(frame);
        if((await client.ReadUntil(1,398)).Body[1]!=19) throw new InvalidDataException("already unsealed");
        using var roll=new PacketWriter();
        roll.U16(checked((ushort)seed.DestinationSlot));
        await client.Send(27,roll.ToArray());
        var result=new PacketReader((await client.ReadUntil(1,27)).Body);
        if(result.Byte()!=1) throw new InvalidDataException("option jar "+result.Byte());
        var saved=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        if(saved.Money!=63 || saved.Items.Count(i=>i.ItemId==weaponId && i.RandomOptions?.First.Index>0)!=2 ||
            saved.Items.Any(i=>i.ItemId==jarId)) throw new InvalidDataException("option attributes or payment");
        Console.WriteLine("PASS magic sealed equipment: real PVF slot and option group, price change, unseal/replay, independently rolled jar result persisted");
    }

    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        const string rules = "etc/randomoption/randomizedoptionoverall2.etc";
        const string tag = "[postfix grade modification]";
        var changed = archive.Read(rules);
        var tokens = archive.Tokens(rules);
        int start = Enumerable.Range(0, tokens.Count).Single(i => tokens[i].Text == tag) + 1;
        for (int i = start; tokens[i].Type != 5; i += 5)
        {
            if (tokens[i].Integer != 2) continue;
            NativePvfFixture.ChangeToken(archive, rules, tokens[i + 2], 77, changed);
            NativePvfFixture.ChangeToken(archive, rules, tokens[i + 3], 78, changed);
        }
        string path = Path.Combine(directory, "options.pvf");
        NativePvfFixture.Write(archive, path, new Dictionary<string,byte[]> { [rules] = changed });
        using var fixture = new NativePvfArchive(path);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var template = CharacterTemplates.Load(archive)[0];
        var account = store.Login("reset-owner", 20, 1);
        Check(store.Create(account, "OptionOwner"u8.ToArray(), template) == 0);
        var role = store.Characters(account.Id).Single();
        WorldState Reload() => store.LoadCharacter(account.Id, role.Id, template, archive).State;
        var catalog = NativeItemCatalog.For(archive);
        var gear = catalog.Get(2200103);
        Check(gear.RandomOption && gear.Rarity == 2);
        var state = Reload();
        int slot = gear.StorageSlots(state.InventoryCapacity).First(s => state.Items.All(i => i.Location != "main" || i.Slot != s));
        var options = new NativeEquipmentOptions(new(1,5,8), new(41,4,2), default, 95, new(2,12,13), 0x48);
        var weapon = new WorldItem("main",slot,gear.Id,1,gear.Durability) { AdditionalInfo = 1,
            Identity = new(1,5500,1), RandomOptions = options };
        var seeded = store.PickupMonsterStackable(account.Id, role.Id, template, archive,
            new WorldItem("ground",0,15,2,0,true,catalog.Get(15).StackLimit));
        Check(seeded.Error == 0);
        int material = seeded.DestinationSlot;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        using (var tx = db.BeginTransaction())
        {
            command.Transaction = tx;
            command.Parameters.AddWithValue("$id", role.Id);
            command.Parameters.AddWithValue("$slot", slot); command.Parameters.AddWithValue("$item", gear.Id);
            command.Parameters.AddWithValue("$state", JsonSerializer.Serialize(seeded.Loaded.State with { Items = [..seeded.Loaded.State.Items, weapon] }));
            command.CommandText = """
                INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,$item,1);
                UPDATE character_world_state SET document=$state WHERE character_id=$id
                """;
            command.ExecuteNonQuery(); tx.Commit();
        }
        byte[] Request(int index)
        {
            using var w = new PacketWriter();
            w.U16((ushort)slot); w.U16((ushort)material); w.U16((ushort)index);
            return w.ToArray();
        }
        using var log = new StringWriter();
        await using var host = new ServerHost(fixture, directory, log);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(453, Request(1));
        Check((await client.ReadUntil(1,453)).Body[1] == 23);
        var frame = client.Encode(453, Request(0));
        await client.Write(frame);
        Check((await client.ReadUntil(1,453)).Body[0] == 1);
        byte[] expected = [2,1,77,77,41,4,2,95,0,0x48,2,77,77];
        Check(client.Seen.Any(p => p.Class == 0 && p.Id == 14 && p.Body.AsSpan().IndexOf(expected) >= 0));
        await client.Write(frame);
        await client.Send(13, []); await client.ReadUntil(1,13);
        var after = Reload();
        Check(after.Items.Single(i => i.ItemId == 15).Count == 1);
        var stored = after.Items.Single(i => i.Identity == weapon.Identity);
        Check(stored.RandomOptions == (options with { First = new(1,77,77), Changed = new(2,77,77) }));
        Check(WorldPackets.Inventory(after).AsSpan().IndexOf(expected) >= 0);
        Check(NativeTradePackets.Offer(1, stored, 1).AsSpan().IndexOf(expected) >= 0);
        Console.WriteLine("PASS option reset, PVF bands, gradeless denial, pending option overlay, inventory snapshot, material debit and replay");
    }

    private static void Check(bool value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? expression = null)
    {
        if (!value) throw new InvalidDataException("Option reset: " + expression);
    }
}
