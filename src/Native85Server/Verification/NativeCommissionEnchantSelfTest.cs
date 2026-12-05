using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Client = Native85Server.Verification.NativeNetworkRecoverySelfTest.Client;

namespace Native85Server.Verification;

internal static class NativeCommissionEnchantSelfTest
{
    internal static async Task Run(NativePvfArchive original,string directory,bool modifiers = false)
    {
        const string path = "character/expertjob/enchanter.exj";
        string fixture = Path.Combine(directory,"enchant.pvf");
        // Required profession level two minus artisan level one selects difference +1.
        var changes = new Dictionary<string,byte[]> {
            [path] = NativePvfFixture.ChangeAfter(original,path,"[compound rate]",14,modifiers ? 70u : 100u)
        };
        if (modifiers)
        {
            var armor = CharacterTemplates.Load(original)[11].StartingItems.First(i => i.Location=="equipment" && i.Slot>=13);
            string worn = NativeItemCatalog.For(original).Get(armor.ItemId).Resource;
            var bytes = original.Read(worn);
            bytes = NativePvfFixture.AppendIntegerSection(bytes,NativePvfFixture.EnsureString(original,changes,"[prof material variation]"),-50);
            bytes = NativePvfFixture.AppendIntegerSection(bytes,NativePvfFixture.EnsureString(original,changes,"[prof compound rate]"),30);
            bytes = NativePvfFixture.AppendIntegerSection(bytes,NativePvfFixture.EnsureString(original,changes,"[prof additional gain exp]"),100,19);
            changes[worn] = bytes;
        }
        NativePvfFixture.Write(original,fixture,changes);
        using var archive = new NativePvfArchive(fixture);
        string database = Path.Combine(directory,"native85.db");
        var store = new LocalStore(database);
        var templates = CharacterTemplates.Load(archive);
        var caster = store.Login("enchant-artisan",20,1); var client = store.Login("enchant-client",20,0);
        Check(store.Create(caster,"Artisan"u8.ToArray(),templates[11])==0 && store.Create(client,"Customer"u8.ToArray(),templates[0])==0);
        var artisan = store.Characters(caster.Id).Single(); var customer = store.Characters(client.Id).Single();
        WorldState Reload(LocalCharacter role) => store.LoadCharacter(role.AccountId,role.Id,templates[role.Job],archive).State;
        var weapon = Reload(customer).Items.Single(i => i.Location=="equipment" && i.Slot==11);
        _ = Reload(artisan);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE character_world_state SET document=json_set(document,'$.ExpertJobType',1,'$.LearnedRecipeSlots',json('[19]')) WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id",artisan.Id); Check(cmd.ExecuteNonQuery()==1);
        if(!modifiers)
        {
            cmd.CommandText="UPDATE characters SET level=20 WHERE id=$id; UPDATE character_world_state SET document=json_set(document,'$.ExpertJobExperience',223) WHERE character_id=$id";
            Check(cmd.ExecuteNonQuery()==2);
        }
        var catalog = NativeItemCatalog.For(archive);
        int Give(LocalCharacter role,int id,int count)
        {
            var reward = new WorldItem("ground",0,id,count,0,true,catalog.Get(id).StackLimit);
            var added = store.PickupMonsterStackable(role.AccountId,role.Id,templates[role.Job],archive,reward);
            Check(added.Error==0); return added.DestinationSlot;
        }
        Give(artisan,3227,modifiers ? 3 : 5); Give(artisan,3166,modifiers ? 5 : 10); Give(artisan,3262,modifiers ? 5 : 10);
        int card = Give(customer,3600,1);
        int initialMoney = store.PickupMonsterGold(customer.AccountId,customer.Id,templates[0],archive,100).Loaded.State.Money;
        int artisanMoney = Reload(artisan).Money;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId==11);
        await using var a = await Client.Connect(host,channel,timeout.Token);
        await using var b = await Client.Connect(host,channel,timeout.Token);
        await a.Login(caster.Login); await a.Select(); await b.Login(client.Login); await b.Select();
        static ushort Uid(Client c) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(
            c.Seen.First(p => p.Class==0 && p.Id==2 && p.Body[0]==1).Body.AsSpan(3));
        async Task Start()
        {
            using var inv = new PacketWriter(); inv.U16(Uid(a)); inv.Byte(7); inv.I32(0);
            await b.Send(10,inv.ToArray()); await a.ReadUntil(0,7);
            using var yes = new PacketWriter(); yes.U16(Uid(b)); yes.Byte(7); yes.I32(0);
            await a.Send(11,yes.ToArray());
            Check((await a.ReadUntil(1,11)).Body[0]==1); await b.ReadUntil(0,8);
        }
        using var move = new PacketWriter(); move.Byte(3); move.U16(11); move.I32(weapon.ItemId); move.I32(1);
        move.Byte(0); move.U16(9); move.I32(0); move.I32(0); move.Byte(0); move.Byte(0);
        await b.Send(19,move.ToArray()); Check((await b.ReadUntil(1,19)).Body[0]==1);
        async Task Offer(byte type,int value)
        {
            using var w = new PacketWriter(); w.Byte(type); w.I32(value);
            await b.Send(170,w.ToArray()); await a.ReadUntil(0,157);
        }
        await Start(); await Offer(1,9<<8); await Offer(0,20);
        await b.Send(168,[2]); await a.ReadUntil(0,158);
        Check(Reload(customer).Money==initialMoney && Reload(customer).Items.Single(i=>i.Slot==9 && i.Location=="main").Enchantment==0);
        await Start(); await Offer(1,9<<8); await Offer(2,card<<8); await Offer(0,20);
        using var cast = new PacketWriter(); cast.Byte(1); cast.I32(2600222); cast.Byte(0); cast.Byte(0); cast.U16(0);
        await a.Send(169,cast.ToArray());
        var quote = new PacketReader((await b.ReadUntil(0,156)).Body);
        Check(quote.Byte()==1 && quote.U16()==100 && quote.Byte()==1 && quote.I32()==2600222);
        cmd.CommandText = $"CREATE TRIGGER deny_enchant BEFORE UPDATE ON character_world_state WHEN NEW.character_id={customer.Id} BEGIN SELECT RAISE(ABORT,'enchant fault'); END";
        cmd.ExecuteNonQuery();
        int failedStart=a.Seen.Count;
        var agree = b.Encode(168,[1]); await b.Write(agree); Check((await b.ReadUntil(1,168)).Body[0]==0);
        Check(Reload(artisan).Money==artisanMoney && Reload(customer).Items.Any(i=>i.ItemId==3600));
        Check(Reload(artisan).ExpertJobExperience==(modifiers?0:223) && !a.Seen.Skip(failedStart).Any(p=>p.Class==0 && p.Id==19));
        cmd.CommandText="DROP TRIGGER deny_enchant"; cmd.ExecuteNonQuery();
        int progressionStart=a.Seen.Count;
        await b.Write(agree);
        Check((await b.ReadUntil(1,168)).Body.AsSpan().StartsWith(new byte[]{1,1}));
        var receipt = new PacketReader((await a.ReadUntil(1,169)).Body);
        Check(receipt.Byte()==1 && receipt.Byte()==1 && receipt.Byte()==1 && receipt.I32()==Reload(artisan).ExpertJobExperience && receipt.I32()==artisanMoney+20);
        if(!modifiers)
        {
            var promoted=Reload(artisan);
            Check(promoted.ExpertJobExperience>224 && Enumerable.Range(0,2).All(i=>promoted.GetSkillTree(i).Skills.Any(s=>s.Id==191 && s.Level==2)));
            Check(a.Seen.Skip(progressionStart).Where(p=>p.Class==0 && p.Id is 2 or 19 or 21).Select(p=>p.Id).SequenceEqual(new ushort[]{2,19,21}));
        }
        await b.Write(agree); await b.Send(13,[]); await b.ReadUntil(1,13);
        Check(Reload(customer).Money==initialMoney-20 && Reload(customer).Items.All(i=>i.ItemId!=3600) &&
            Reload(customer).Items.Single(i=>i.Slot==9 && i.Location=="main").Enchantment==3600 &&
            Reload(artisan).Items.All(i=>i.ItemId is not (3227 or 3166 or 3262)) && Reload(artisan).Money==artisanMoney+20);
        if (modifiers) Check(Reload(artisan).ExpertJobExperience is >=24 and <=26);
        Console.WriteLine("PASS commissioned enchant: customer gear, card, fee, cancellation, PVF quote, atomic fault retry and replay");
    }

    private static void Check(bool ok,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expression=null)
    {
        if (!ok) throw new InvalidDataException("Commission enchant: "+expression);
    }
}
