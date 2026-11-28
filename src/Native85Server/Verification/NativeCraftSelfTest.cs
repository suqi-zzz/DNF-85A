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
    }
    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expression=null)
    {
        if(!ok) throw new InvalidDataException("Craft test failed: "+expression);
    }
}
