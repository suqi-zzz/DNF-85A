using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeCreatureNameSelfTest
{
    internal static async Task VerifyEvolution(NativePvfArchive archive, string directory)
    {
        var catalog = NativeCreatureCatalog.For(archive);
        var quests = NativeQuestCatalog.Load(archive);
        var rules = NativeQuestRewardRules.Load(archive);
        var template = CharacterTemplates.Load(archive)[0];
        var path = Path.Combine(directory,"native85.db");
        var store = new LocalStore(path);
        var account = store.Login("pet-evolution",20,1);
        Check(store.Create(account,"EvoOwner"u8.ToArray(),template)==0);
        var role = store.Characters(account.Id).Single();
        var definition = quests.Find(9569)!;
        var pet = new WorldItem("equipment",23,catalog.SpeciesItem(definition.CreatureKind),1,0)
        {
            AdditionalInfo=1755, Creature=new(false,0,85,0) { Name="Tree" }
        };
        var material = NativeItemCatalog.For(archive).Get(definition.Conditions[0]);
        var picked = store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            new WorldItem("ground",0,material.Id,1,0,true,material.StackLimit));
        Check(picked.Error == 0);
        var state = store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var ready = state with { ActiveQuests = [new(0,9569,0)], Items=[..state.Items,pet] };
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=path }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id",role.Id);
        cmd.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(ready));
        cmd.ExecuteNonQuery();
        Check(catalog.OffersEvolutionQuest(ready));
        Check(catalog.Evolve(ready, definition.RewardData[0], 2) == null);
        Check(catalog.Evolve(ready, 155, 1) == null);
        QuestFinishResult Finish() => store.FinishQuest(account.Id,role.Id,template,archive,quests,rules,new(34,9569));
        var finished = Finish();
        Check(finished.Error == 0 && QuestPackets.FinishResult(9569,finished)[^1] == 10);
        var result = store.LoadCharacter(account.Id,role.Id,template,archive).State;
        Check(result.EquippedCreature == (pet with { ItemId = catalog.SpeciesItem(definition.RewardData[0]) }));
        Check(result.ActiveQuests.Length == 0 && result.ClearedQuests[9569] == 1 &&
            !result.Items.Any(i => i.ItemId == material.Id) && Finish().Error != 0);
        var branchPet = pet with { ItemId=catalog.SpeciesItem(152), Creature=pet.Creature! with { Experience=10000000 } };
        var branching = ready with { Items = [branchPet] };
        foreach (var target in catalog.Get(152).Alternatives)
            Check(catalog.Evolve(branching,target,15)?.EquippedCreature?.ItemId == catalog.SpeciesItem(target));
        cmd.Parameters["$doc"].Value=JsonSerializer.Serialize(ready);
        cmd.ExecuteNonQuery();
        cmd.CommandText="INSERT INTO gm_manifest(m_id,level) VALUES($account,1)";
        cmd.Parameters.AddWithValue("$account",account.Id); cmd.ExecuteNonQuery();
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host=new ServerHost(archive,directory,TextWriter.Null);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,
            ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11),deadline.Token);
        await client.Login(account.Login); await client.Select();
        using var enable=new PacketWriter(); enable.Ascii("//"+NativeGameMasterCommands.Load(archive).StartMode);
        await client.Send(176,enable.ToArray());
        ushort uid=BitConverter.ToUInt16(client.Seen.Single(p=>p.Class==1 && p.Id==4).Body,9);
        async Task Evolve(string command)
        {
            using var w=new PacketWriter(); w.Ascii(command);
            var frame=client.Encode(176,w.ToArray());
            int first=client.Seen.Count;
            await client.Write(frame); await client.Write(frame); await client.Send(439,[]); await client.ReadUntil(1,439);
            var messages=client.Seen.Skip(first).Where(p=>p.Class==0).ToList();
            var notices=messages.Where(p=>p.Id==106).ToList();
            if(notices.Count!=1 || notices[0].Body[0]!=definition.RewardData[0] || BitConverter.ToUInt16(notices[0].Body,1)!=uid ||
                !messages.Any(p=>p.Id==14 && p.Body[0]==3 && BitConverter.ToUInt16(p.Body,3)==23))
                throw new InvalidDataException($"missing creature evolution or equipped slot update for {command}");
            Check(store.LoadCharacter(account.Id,role.Id,template,archive).State.EquippedCreature==result.EquippedCreature);
        }
        await Evolve($"//creature evolution {definition.RewardData[0]} 1");
        cmd.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.ExecuteNonQuery();
        await Evolve("//creature evolution");
        Console.WriteLine($"PASS creature evolution quest 9569: {pet.ItemId}->{result.EquippedCreature!.ItemId}, identity, material, replay, level and four branch choices");
    }

    internal static async Task Run(NativePvfArchive source, string directory, bool feeding = false)
    {
        uint goods = feeding ? 20003u : 20010u;
        var original = NativeCeraCatalog.For(source).Goods[goods];
        var tokens = source.Tokens(original.Source);
        int at = Enumerable.Range(1,tokens.Count-3).Single(i => tokens[i].Type == 2 &&
            tokens[i].Integer == goods && tokens[i+1].Integer == original.ItemId && tokens[i+2].Integer == original.Count);
        string pvf = Path.Combine(directory,"pet-name.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> {
            [original.Source] = NativePvfFixture.ChangeToken(source,original.Source,tokens[at+2],2)
        });
        using var archive = new NativePvfArchive(pvf);
        var template = CharacterTemplates.Load(archive)[11];
        string database = Path.Combine(directory,"native85.db");
        var store = new LocalStore(database);
        var account = store.Login("pet-name",20,1);
        Check(store.Create(account,"PetName"u8.ToArray(),template) == 0);
        var role = store.Characters(account.Id).Single();
        WorldState Reload() => store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var state = Reload();
        var pet = new WorldItem("equipment",23,63229,1,0)
        {
            AdditionalInfo = 321, Creature = new(false,17,feeding ? (byte)0 : (byte)91,0)
        };
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString());
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = "UPDATE character_world_state SET document=$s WHERE character_id=$id";
        sql.Parameters.AddWithValue("$s",JsonSerializer.Serialize(state with { Money=100, Items=[..state.Items,pet] }));
        sql.Parameters.AddWithValue("$id",role.Id);
        Check(sql.ExecuteNonQuery()==1);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId==11);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        byte[] Name(ushort slot, byte[] name)
        {
            using var w = new PacketWriter(); w.U16(slot); w.Byte(7); w.Dstr(name);
            return w.ToArray();
        }
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token))
        {
            await client.Login(account.Login); await client.Select();
            using var order = new PacketWriter();
            order.U16(0); order.Byte(0); order.Byte(1); order.Byte(0); order.Byte(0); order.U32(goods); order.Byte(0); order.Byte(0);
            await client.Send(64,order.ToArray());
            Check((await client.ReadUntil(1,64)).Body[0] == 1);
            var card = Reload().Items.Single(i => i.Location=="creature" && i.ItemId==original.ItemId);
            ushort slot = checked((ushort)card.Slot);
            Check(card.Count==2);
            if (feeding)
            {
                using var request = new PacketWriter();
                request.U16(slot); request.Byte(7); request.I32(0); request.I32(0); request.I32(0);
                var use = client.Encode(44,request.ToArray());
                await client.Write(use);
                await client.ReadUntil(0,107);
                var notification = new PacketReader((await client.ReadUntil(0,103)).Body);
                Check(notification.I32() == pet.AdditionalInfo && notification.I32() == 30);
                Check((await client.ReadUntil(1,44)).Body[0] == 1);
                await client.Write(use);
                Check((await client.ReadUntil(1,44)).Body[0] == 0);
                Check(Reload().Items.Single(i=>i.ItemId==card.ItemId).Count == 1);
                await client.DisposeAsync();
                await using var relog = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
                await relog.Login(account.Login); await relog.Select();
                var petList = new PacketReader(relog.Seen.Single(p=>p.Class==0 && p.Id==105).Body);
                Check(petList.Byte()==1 && petList.I32()==pet.AdditionalInfo && petList.Byte()==30);
                Console.WriteLine("PASS food purchase, first feeding revives pet, correct stamina, replay and reconnect");
                return;
            }
            await client.Send(100,Name(slot,[0xff]));
            Check((await client.ReadUntil(1,100)).Body.AsSpan().StartsWith(new byte[]{0,159}));
            sql.CommandText = "CREATE TRIGGER reject_rename BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'pet rename rollback'); END";
            sql.ExecuteNonQuery();
            byte[] frame = client.Encode(100,Name(slot,"Mimi"u8.ToArray()));
            await client.Write(frame);
            Check((await client.ReadUntil(1,100)).Body.AsSpan().StartsWith(new byte[]{0,2}));
            Check(Reload().EquippedCreature!.Creature!.Name == "" && Reload().Items.Single(i=>i.ItemId==card.ItemId).Count==2);
            sql.CommandText="DROP TRIGGER reject_rename"; sql.ExecuteNonQuery();
            await client.Write(frame);
            var notice = new PacketReader((await client.ReadUntil(0,101)).Body);
            Check(notice.U16()!=0 && notice.Dstr(12).SequenceEqual("Mimi"u8));
            var reply = new PacketReader((await client.ReadUntil(1,100)).Body);
            Check(reply.Byte()==1 && reply.U16()==slot && reply.Byte()==7);
            await client.Write(frame);
            Check((await client.ReadUntil(1,100)).Body.AsSpan().StartsWith(new byte[]{0,4}));
            Check(Reload().Items.Single(i=>i.ItemId==card.ItemId).Count==1);
        }
        await using var again = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await again.Login(account.Login); await again.Select();
        var record = Reload().EquippedCreature!;
        Check(record.AdditionalInfo==321 && record.Creature is {Name:"Mimi", Stomach:91, Experience:17});
        var detail = new PacketReader(again.Seen.Single(p=>p.Class==0 && p.Id==105).Body);
        Check(detail.Byte()==1 && detail.I32()==321 && detail.Byte()==91 && detail.Byte()==0 && detail.I32()==17);
        detail.Byte();
        Check(detail.Dstr(12).SequenceEqual("Mimi"u8));
        Console.WriteLine("PASS cash-shop pet rename cards from modified PVF, invalid name, rollback, replay, rename broadcast and reconnect");
    }

    private static void Check(bool ok,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expr=null)
    {
        if (!ok) throw new InvalidDataException("Creature naming test failed: " + expr);
    }
}
