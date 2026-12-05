using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeScrollCraftSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        Directory.CreateDirectory(directory);
        var catalog=NativeItemCatalog.For(source);
        var support=catalog.Get(440352);
        const string profession="character/expertjob/alchemist.exj";
        var rows=source.Tokens(profession);
        int first=NativePvfSections.FindUnique(rows,profession,"[compound rate]")+1;
        var rates=source.Read(profession);
        for(int i=first;i<rows.Count && rows[i].Type!=5;i+=4)
            NativePvfFixture.ChangeToken(source,profession,rows[i+1],101,rates);
        var changes=new Dictionary<string,byte[]>{[profession]=rates,
            [support.Resource]=NativePvfFixture.ChangeAfter(source,support.Resource,"[prof result variation]",1,101)};
        string pvf=Path.Combine(directory,"craft.pvf");
        NativePvfFixture.Write(source,pvf,changes);
        using var startup=new NativePvfArchive(pvf);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);var account=store.Login("scroll-craft",20,1);
        var template=CharacterTemplates.Load(source)[11];
        Check(store.Create(account,"ScrollMaker"u8.ToArray(),template)==0,"create alchemist");
        var role=store.Characters(account.Id).Single();
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,source).State;
        var state=NativeCharacterSkillGrants.For(source).SetProfession(role,Load(),2);
        var gear=NativeItemFactory.Standalone.CreateDefault(support,1,support.EquipmentSlot) with {Location="equipment"};
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open();
        using(var tx=db.BeginTransaction())
        {
            using var cmd=db.CreateCommand();cmd.Transaction=tx;
            cmd.CommandText="UPDATE characters SET level=85 WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);
            cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(state with {
                ExpertJobExperience=1800,Money=200000,Items=[..state.Items,gear]}));
            Check(cmd.ExecuteNonQuery()==2,"stage level-nine alchemist and equipped support");tx.Commit();
        }
        int Give(int item,int count)
        {
            var result=store.PickupMonsterStackable(account.Id,role.Id,template,source,
                NativeItemFactory.Standalone.CreateDefault(catalog.Get(item),count,0));
            Check(result.Error==0,$"grant {item}");return result.DestinationSlot;
        }
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log=new StringWriter();await using var host=new ServerHost(startup,directory,log);
        startup.Dispose();
        var channel=ChannelCatalog.Enabled(source).Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        var lorien=NativeNetworkRecoverySelfTest.CompletedLorien(source);
        int CollectWorldBook(int book,byte monsterLevel,uint seed)
        {
            var monster=new TutorialMonster(1,monsterLevel,0,100,0,0,0);
            var generator=NativeTutorialMonsterDropGenerator.CreateForTest(source,seed,new NativeItemFactory(17,seed));
            var drops=generator.Generate(lorien.Scene,lorien.Current.MapId,monster,0,role.Level);
            var item=drops.Single(i=>i.ItemId==book);
            var ground=lorien.PrepareGroundItems([item],1).Single();
            Check(lorien.CommitGroundItems([ground]),"register world book drop");
            var pickup=store.PickupMonsterStackable(account.Id,role.Id,template,source,ground.Item);
            Check(pickup.Error==0 && lorien.RemoveGroundItemAfterCommit(ground.UniqueId,ground),$"collect world book {book}");
            return pickup.DestinationSlot;
        }
        async Task<byte[]> Learn(int slot)
        {
            using var use=new PacketWriter();use.U16((ushort)slot);use.Byte(0);use.I32(0);use.I32(0);use.I32(0);
            await client.Send(44,use.ToArray());return (await client.ReadUntil(1,44)).Body;
        }
        foreach(int book in new[]{2600489,2600490,2600491})
        {
            if(book!=2600491)
            {
                int money=Load().Money;
                using var buy=new PacketWriter();buy.U32((uint)book);buy.U32(1);buy.U32(6);
                await client.Send(21,buy.ToArray());var receipt=(await client.ReadUntil(1,21)).Body;
                Check(receipt[0]==1 && Load().Money==money-catalog.Get(book).Price,$"NPC shop 6 book {book}: {Convert.ToHexString(receipt)}");
            }
            else CollectWorldBook(book,61,105829);
            var recipe=NativeRecipe.Read(source,catalog.Get(book));
            var product=recipe.Products.Single();
            int bookSlot=Load().Items.Single(i=>i.ItemId==book).Slot;
            Check((await Learn(bookSlot))[0]==1 && Load().LearnedRecipeSlots.Contains(NativeExpertJobCatalog.For(source).Recipe(2,book)!.Index),
                $"learn scroll recipe {book}");
            foreach(var (item,count) in recipe.Materials) Give(item,count*2);
            var before=Load();
            using var craft=new PacketWriter();craft.I32(book);craft.U16(2);
            var frame=client.Encode(238,craft.ToArray());
            if(book==2600489)
            {
                var proto=catalog.Get(product.Id);
                var filled=before.Items.ToList();
                var free=proto.StorageSlots(before.InventoryCapacity).Where(s=>!filled.Any(i=>i.Location=="main" && i.Slot==s)).ToArray();
                filled.Add(NativeItemFactory.Standalone.CreateDefault(proto,proto.StackLimit-2*product.Count,free[0]));
                foreach(int slot in free.Skip(1)) filled.Add(NativeItemFactory.Standalone.CreateDefault(catalog.Get(8474),1,slot));
                void Fixture(WorldState value)
                {
                    using var cmd=db.CreateCommand();
                    cmd.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
                    cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(value));cmd.Parameters.AddWithValue("$id",role.Id);
                    Check(cmd.ExecuteNonQuery()==1,"stage inventory capacity");
                }
                var full=before with {Items=filled.ToArray()};Fixture(full);
                await client.Write(frame);var refusal=(await client.ReadUntil(1,238)).Body;
                Check(refusal[0]==0 && refusal[1]==100 && Load().Items.SequenceEqual(full.Items),"capacity preflight for maximum output");
                Fixture(before);
                using var fault=db.CreateCommand();
                fault.CommandText="CREATE TRIGGER reject_scroll_craft BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'craft fixture'); END";
                fault.ExecuteNonQuery();
                try
                {
                    await client.Write(frame);var failed=(await client.ReadUntil(1,238)).Body;
                    Check(failed[0]==0 && failed[1]==17 && Load().Items.SequenceEqual(before.Items) &&
                        Load().ExpertJobExperience==before.ExpertJobExperience,"rollback material, product and proficiency changes");
                }
                finally { fault.CommandText="DROP TRIGGER reject_scroll_craft";fault.ExecuteNonQuery(); }
            }
            if(book!=2600489)
            {
                string update=Path.Combine(directory,"new.pvf");
                changes[support.Resource]=book==2600490
                    ? NativePvfFixture.ChangeAfter(source,support.Resource,"[prof result variation]",2,150,changes[support.Resource])
                    : NativePvfFixture.ChangeAfter(source,support.Resource,"[prof result variation]",1,0);
                NativePvfFixture.Write(source,update,changes);File.Move(update,pvf,true);
            }
            await client.Write(frame);var body=(await client.ReadUntil(1,238)).Body;
            var r=new PacketReader(body);
            Check(r.Byte()==1 && r.Byte()==1 && r.I32()==product.Id && r.I32()==product.Count &&
                r.I32()==2 && r.I32()==0,$"CMD238 scroll recipe {book}: {Convert.ToHexString(body)}");
            int extra=r.Byte();
            var made=Load();
            int expectedExtra=book==2600491 ? 0 : 2;
            int expectedCount=book switch {2600489=>20,2600490=>14,_=>10};
            Check(extra==expectedExtra && made.Items.Single(i=>i.ItemId==product.Id).Count==expectedCount,
                $"book {book}, expected {expectedExtra} extra successes and {expectedCount} scrolls, got {extra} and {made.Items.Single(i=>i.ItemId==product.Id).Count}");
            foreach(var (item,count) in recipe.Materials)
                Check(before.Items.Where(i=>i.ItemId==item).Sum(i=>i.Count)-made.Items.Where(i=>i.ItemId==item).Sum(i=>i.Count)==count*2,"exact material debit");
            var weapon=NativeItemFactory.Standalone.CreateRandomOptionEquipment(catalog.Get(book switch {
                2600489=>2200106,2600490=>2200110,_=>2200114}),0,null);
            var stock=store.PickupMonsterEquipment(account.Id,role.Id,template,source,weapon);
            Check(stock.Error==0,"grant unopened weapon");
            using var open=new PacketWriter();open.U16((ushort)stock.DestinationSlot);open.U16((ushort)made.Items.Single(i=>i.ItemId==product.Id).Slot);
            await client.Send(398,open.ToArray());
            Check((await client.ReadUntil(1,398)).Body[0]==1 && Load().Items.Single(i=>i.ItemId==product.Id).Count==expectedCount-1 &&
                Load().Items.Single(i=>i.Identity==weapon.Identity).RandomOptions is {First.Index:>0},"use crafted scroll");
        }
        int fourth=CollectWorldBook(2600575,71,73184);
        var denied=await Learn(fourth);
        Check(denied[0]==0 && denied[1]==13 && Load().Items.Any(i=>i.ItemId==2600575),"unregistered recipe retained");
        await client.DisposeAsync();
        await using var relog=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await relog.Login(account.Login);await relog.Select();
        var reloaded=Load();
        Check(reloaded.LearnedRecipeSlots.SequenceEqual(new[]{59,60,61}) && reloaded.Money==60000 &&
            relog.Seen.Single(p=>p.Class==0 && p.Id==13 && p.Body[0]==0).Body.AsSpan().StartsWith(WorldPackets.Inventory(reloaded)),
            "learned slots, purchase prices and crafted inventory after reselection");
        using var published=new NativePvfArchive(pvf);
        Console.WriteLine($"PASS scroll recipes: NPC shop 6, level 61/71 world drops, learned slots 59-61, capacity, rollback, 20/14/10 output, CMD398 and relog, unregistered fourth tier; PVF {published.ContentHash}");
    }

    private static void Check(bool ok,string message)
    {
        if(!ok) throw new InvalidDataException("Scroll craft: "+message);
    }
}
