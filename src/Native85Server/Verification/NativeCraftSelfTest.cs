using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeCraftSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        var catalog = NativeItemCatalog.For(archive);
        var recipe = catalog.Get(5003);
        var original = NativeRecipe.Read(archive, recipe);
        Check(original.Materials.SequenceEqual(new[]{(3055,30),(3037,9)}) && original.Products.Single() == (1005,30));
        var data = NativePvfFixture.ChangeAfter(archive, recipe.Resource, "[int data]", 8, 7);
        var path = Path.Combine(directory, "recipes.pvf");
        NativePvfFixture.Write(archive, path, new Dictionary<string,byte[]> { [recipe.Resource] = data });
        using var changed = new NativePvfArchive(path);
        var template = CharacterTemplates.Load(changed)[3];
        var store = new LocalStore(Path.Combine(directory,"native85.db")); var account = store.Login("recipes",20,1);
        Check(store.Create(account,"RecipeTest"u8.ToArray(),template) == 0);
        var role = store.Characters(account.Id).Single();
        int Give(int id,int count) => store.PickupMonsterStackable(account.Id, role.Id, template, changed,
            new WorldItem("ground",0,id,count,0,true,catalog.Get(id).StackLimit)).DestinationSlot;
        int book = Give(5003,2); Give(3055,60); Give(3037,17);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter(); await using var host = new ServerHost(changed,directory,log);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, ChannelCatalog.Enabled(changed).Single(c=>c.ChannelId==11),deadline.Token);
        await client.Login(account.Login); await client.Select();
        using var request = new PacketWriter(); request.I32(book); request.Byte(0); request.U16(2); request.Byte(0); request.Byte(1);
        byte[] frame = client.Encode(25,request.ToArray()); await client.Write(frame);
        Check((await client.ReadUntil(1,25)).Body.AsSpan().StartsWith(new byte[]{0,21}));
        Give(3037,1);
        await client.Write(frame); var result = new PacketReader((await client.ReadUntil(1,25)).Body);
        Check(result.Byte()==1 && result.Byte()==3);
        for(int i=0;i<3;i++){ _=result.Byte(); _=result.U16(); _=result.I32(); }
        Check(result.Byte()==1 && result.Byte()==0); int slot=result.U16();
        Check(result.I32()==1005 && result.I32()==14);
        await client.Write(frame); await client.Send(13,[]); await client.ReadUntil(1,13);
        var saved=store.LoadCharacter(account.Id,role.Id,template,changed);
        Check(saved.State.Items.All(i=>i.ItemId is not (5003 or 3055 or 3037))
            && saved.State.Items.Single(i=>i.Location=="main" && i.Slot==slot).Count==14);
        Console.WriteLine("PASS ordinary book crafting from updated PVF, batch materials, missing material refusal, retry and committed output");
        using var order=new PacketWriter();order.I32(5057);order.Byte(1);order.U16(2);order.Byte(0);order.Byte(1);
        var production=client.Encode(25,order.ToArray());
        await client.Write(production);
        Check((await client.ReadUntil(1,25)).Body.AsSpan().StartsWith(new byte[]{0,21}));
        var cash=store.PickupMonsterGold(account.Id,role.Id,template,changed,200);
        Check(cash.Error==0);
        int cloth=Give(3030,2);
        var money=store.LoadCharacter(account.Id,role.Id,template,changed).State.Money;
        await client.Write(production);
        var output=new PacketReader((await client.ReadUntil(1,25)).Body);
        Check(output.Byte()==1 && output.Byte()==2 && output.Byte()==0 && output.U16()==cloth && output.I32()==2 &&
            output.Byte()==0 && output.U16()==0 && output.I32()==100 && output.Byte()==1 && output.Byte()==0);
        int productSlot=output.U16();Check(output.I32()==3134 && output.I32()==2);
        await client.Write(production);
        using var unlisted=new PacketWriter();unlisted.I32(5003);unlisted.Byte(1);unlisted.U16(1);unlisted.Byte(0);unlisted.Byte(1);
        await client.Send(25,unlisted.ToArray());
        Check((await client.ReadUntil(1,25)).Body.AsSpan().StartsWith(new byte[]{0,17}));
        var paid=store.LoadCharacter(account.Id,role.Id,template,changed).State;
        Check(paid.Money==money-100 && paid.Items.Single(i=>i.Location=="main" && i.Slot==productSlot) is {ItemId:3134,Count:2}
            && !paid.Items.Any(i=>i.ItemId is 5057 or 3030));
        Console.WriteLine("PASS Roger direct recipe: two products, 100 gold, no book, unlisted denied and replay safe");
        using var resources=new NativePvfResources(path,1);
        CheckProfessionCosts(resources,directory,2,2600149,[(2610001,2),(2610002,2)]);
        CheckProfessionCosts(resources,directory,4,2600083,[(2610042,1),(2610031,1)]);
        CheckProfessionCosts(resources,directory,1,2600222,[(3600,1),(3227,5),(3166,10),(3262,10),(2610041,3)]);
    }
    private static void CheckProfessionCosts(NativePvfResources resources,string directory,int job,int book,(int Id,int Count)[] costs)
    {
        var archive=resources.Archive;
        var catalog=NativeItemCatalog.For(archive);
        var template=resources.Templates[11];
        var database=Path.Combine(directory,$"craft-{job}.db");
        var store=new LocalStore(database);var account=store.Login("artisan",20,1);
        Check(store.Create(account,"Artisan"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var initial=NativeCharacterSkillGrants.For(archive).SetProfession(role with {Level=20},Load(),job);
        using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=20 WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(initial));
            Check(cmd.ExecuteNonQuery()==2);
        }
        int Give(int id,int count)
        {
            var pickup=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
                new WorldItem("ground",0,id,count,0,true,catalog.Get(id).StackLimit));
            Check(pickup.Error==0);return pickup.DestinationSlot;
        }
        var slot=(ushort)Give(book,1);
        var learn=store.UseStackable(account.Id,role.Id,template,archive,new(slot,0,0,0,0),3,4,true,DateTimeOffset.UtcNow);
        Check(learn.Error==0 && !Load().Items.Any(i=>i.ItemId==book) &&
            Load().LearnedRecipeSlots.SequenceEqual(new[]{resources.ExpertJobs.Recipe(job,book)!.Index}));
        foreach(var (id,count) in costs) Give(id,count*2-(id==costs[^1].Id ? 1 : 0));
        var before=Load();
        NativeCraftResult Order()=>store.Craft(account.Id,role.Id,template,resources,new(book,false,2),true);
        Check(Order().Error==21 && Load().Items.SequenceEqual(before.Items) && Load().ExpertJobExperience==before.ExpertJobExperience);
        Give(costs[^1].Id,1);
        var paid=Order();
        Check(paid.Error==0 && paid.SuccessfulAttempts+paid.FailedAttempts==2 && paid.Costs.Sum(i=>i.Count)==2*costs.Sum(c=>c.Count)
            && !Load().Items.Any(i=>costs.Any(c=>c.Id==i.ItemId)) && Order().Error==21);
        Console.WriteLine($"PASS profession {job} book {book}: learn without materials, short batch refused, full costs once");
    }
    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expression=null)
    {
        if(!ok) throw new InvalidDataException("Craft test failed: "+expression);
    }
}
