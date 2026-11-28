using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeGrowthEquipmentSelfTest
{
    internal static async Task Ticket(NativePvfArchive source,string directory)
    {
        const int sword=101000042, next=101000043, ticket=10012056, material=10000224;
        var sourceItems=NativeItemCatalog.For(source);
        string resource=sourceItems.Get(ticket).Resource;
        var tokens=source.Tokens(resource);
        int at=NativePvfSections.FindUnique(tokens,resource,"[group]")+3;
        var stage=sourceItems.Get(sword).GrowthStage!.Value;
        var changed=NativePvfFixture.ChangeToken(source,resource,tokens[at],stage.Stage);
        string path=Path.Combine(directory,"ticket.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [resource]=changed });
        using var archive=new NativePvfArchive(path);
        var catalog=NativeItemCatalog.For(archive);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("chronicle",20,1);
        var template=CharacterTemplates.Load(archive)[0];
        Check(store.Create(account,"Chronicle"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        foreach(var id in new[]{ticket,material})
            Check(store.PickupMonsterStackable(account.Id,role.Id,template,archive,
                new WorldItem("ground",0,id,1,0,true,catalog.Get(id).StackLimit)).Error==0);
        var state=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var equipment=NativeItemFactory.Standalone.CreateDefault(catalog.Get(sword),1,9)
            with { Enchantment=3600,Attributes=5,AmplifyType=1,AmplifyValue=9,UnlockAtUtc=0 };
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open();
        using var cmd=db.CreateCommand();
        void Seed(WorldItem item)
        {
            cmd.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            cmd.Parameters.Clear(); cmd.Parameters.AddWithValue("$id",role.Id);
            cmd.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(state with { Items=[..state.Items,item] }));
            Check(cmd.ExecuteNonQuery()==1);
        }
        Seed(equipment);
        using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,limit.Token);
        await client.Login(account.Login); await client.Select();
        using var w=new PacketWriter(); w.U16((ushort)state.Items.Single(i=>i.ItemId==ticket).Slot);
        w.I32(ticket); w.U16(9); w.I32(sword); w.Byte(4);
        var frame=client.Encode(270,w.ToArray()); await client.Write(frame);
        Check((await client.ReadUntil(1,270)).Body.AsSpan().StartsWith(new byte[]{0,213}));
        Seed(equipment with { UnlockAtUtc=null });
        await client.Write(frame);
        var result=(await client.ReadUntil(1,270)).Body;
        Check(result.AsSpan().StartsWith(new byte[]{1,2}));
        await client.Write(frame); await client.Send(13,[]); await client.ReadUntil(1,13);
        var final=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var after=final.Items.Single(i=>i.ItemId==next);
        Check(after.Slot==9 && after.Attributes==5 && after.AmplifyType==1 && after.AmplifyValue==9 &&
            after.Enchantment==3600 && after.Identity!=equipment.Identity && !final.Items.Any(i=>i.ItemId==ticket || i.ItemId==material));
        Console.WriteLine("PASS chronicle ticket: PVF allowed stage change, lock refusal, upper-ticket attributes, new identity, same slot and replay");
    }

    internal static async Task Run(NativePvfArchive original,string directory)
    {
        const int sword = 101000042, nextSword = 101000043, material = 10000224;
        const string rules = "etc/equipment_grow.etc";
        var t = original.Tokens(rules);
        int at = t.ToList().FindIndex(v=>v.Text=="[exp base]");
        string fixture = Path.Combine(directory,"growth.pvf");
        NativePvfFixture.Write(original,fixture,new Dictionary<string,byte[]> {
            [rules] = NativePvfFixture.ChangeToken(original,rules,t[at+2],9)
        });
        using var resources = new NativePvfResources(fixture,1);
        var archive = resources.Archive;
        string database = Path.Combine(directory,"native85.db");
        var store = new LocalStore(database);
        var account = store.Login("growth-owner",20,1);
        var template = resources.Templates[0];
        Check(store.Create(account,"GrowthOwner"u8.ToArray(),template)==0);
        var role = store.Characters(account.Id).Single();
        LoadedCharacter Reload() => store.LoadCharacter(account.Id,role.Id,template,archive);
        var initial = Reload();
        var catalog = NativeItemCatalog.For(archive);
        var identity = new NativeItemIdentity(1,1010,42);
        var gear = initial.State.Items.Single(i=>i.Location=="equipment" && i.Slot==11);
        var replacement = gear with { ItemId=sword, AdditionalInfo=1, Identity=identity, Enchantment=3600, Durability=catalog.Get(sword).Durability };
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id; UPDATE character_items SET item_id=$item WHERE character_id=$id AND location='equipment' AND slot=11";
        cmd.Parameters.AddWithValue("$id",role.Id); cmd.Parameters.AddWithValue("$item",sword);
        cmd.Parameters.AddWithValue("$state",JsonSerializer.Serialize(initial.State with { Items=initial.State.Items.Select(i=>i==gear ? replacement : i).ToArray() }));
        cmd.ExecuteNonQuery();
        var scene = NativeSoloDungeon.Load(resources,Reload(),resources.Dungeons.Get(1),0);
        var mob = scene.Monsters.Values.SelectMany(v=>v).First(m=>m.Team==100 && m.Kind==0);
        var first = store.AwardSoloMonsterKill(account.Id,role.Id,resources,scene,mob,true).Owner;
        Check(first.State.Items.Single(i=>i.Identity==identity).GrowthProgress==5);
        var second = store.AwardSoloMonsterKill(account.Id,role.Id,resources,scene,mob,true).Owner;
        Check(second.State.Items.Single(i=>i.Identity==identity) is { GrowthProgress:9, GrowthFatigue:2 });
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,resources.Channels.Single(c=>c.ChannelId==11),timeout.Token);
        await client.Login(account.Login); await client.Select();
        using var move = new PacketWriter(); move.Byte(3); move.U16(11); move.I32(sword); move.I32(1);
        move.Byte(0); move.U16(9); move.I32(0); move.I32(0); move.Byte(0); move.Byte(0);
        await client.Send(19,move.ToArray()); Check((await client.ReadUntil(1,19)).Body[0]==1);
        using var open=new PacketWriter(); open.Byte(1); open.I32(sword); open.Byte(0);
        await client.Send(169,open.ToArray()); Check((await client.ReadUntil(1,169)).Body.AsSpan().StartsWith(new byte[]{1,1,0}));
        using var execute=new PacketWriter(); execute.Byte(0); execute.I32(sword); execute.Byte(1); execute.Byte(0); execute.U16(9);
        var frame=client.Encode(169,execute.ToArray()); await client.Write(frame);
        Check((await client.ReadUntil(1,169)).Body[1]==17);
        var granted=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            new WorldItem("ground",0,material,2,0,true,catalog.Get(material).StackLimit));
        Check(granted.Error==0);
        await client.Write(frame);
        Check((await client.ReadUntil(1,169)).Body.AsSpan().StartsWith(new byte[]{1,0,1}));
        var change=new PacketReader((await client.ReadUntil(0,478)).Body);
        Check(change.Byte()==1 && change.Byte()==1 && change.Byte()==0 && change.U16()==9 && change.I32()==nextSword && change.U16()==0 && change.Byte()==0);
        await client.Write(frame); await client.Send(13,[]); await client.ReadUntil(1,13);
        var saved=Reload().State;
        Check(saved.Items.Single(i=>i.Identity==identity) is {ItemId:nextSword, Enchantment:3600,GrowthProgress:0,GrowthFatigue:0} &&
            saved.Items.Single(i=>i.ItemId==material).Count==1);
        Console.WriteLine("PASS growth weapon kill credit, PVF cap, CMD169 UI and advancement, missing materials, same-slot GUID and replay");
    }

    private static void Check(bool condition,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? expression=null)
    { if (!condition) throw new InvalidDataException("Growth equipment: "+expression); }
}
