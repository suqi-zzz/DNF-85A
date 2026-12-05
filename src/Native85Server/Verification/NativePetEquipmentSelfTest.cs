using System.Buffers.Binary;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativePetEquipmentSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        const string rewardPath = NativeRainbowRewards.Resource;
        var tokens = archive.Tokens(rewardPath);
        int end = Enumerable.Range(0, tokens.Count - 3).Single(i => tokens[i].Text == "[step]"
            && tokens[i + 1].ScanInt(rewardPath) == 8);
        string path = Path.Combine(directory, "pet.pvf");
        const string petScript = "creature/2013snake_red/red.cre";
        NativePvfFixture.Write(archive, path, new Dictionary<string, byte[]>
        {
            [petScript] = NativePvfFixture.ChangeAfter(archive, petScript, "[artifact slot]", 1, NativePvfFixture.StringIndex(archive, "blue")),
            [rewardPath] = NativePvfFixture.ChangeToken(archive, rewardPath, tokens[end + 3], 63006),
            ["equipment/creature/egg_faras.equ"] = NativePvfFixture.ChangeAfter(archive,"equipment/creature/egg_faras.equ","[output index]",1,63229)
        });
        using var resources = new NativePvfResources(path, 1);
        var template = resources.Templates[3];
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("pet-equipment", 20, 1);
        Check(store.Create(account, "PetOwner"u8.ToArray(), template) == 0);
        var role = store.Characters(account.Id).Single();
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open(); using var claim = db.CreateCommand();
            claim.CommandText = "INSERT INTO event_ingame_history VALUES($account,15,7,200)";
            claim.Parameters.AddWithValue("$account", account.Id); claim.ExecuteNonQuery();
        }
        var grant = store.ClaimRainbowReward(account.Id, role.Id, template, resources);
        var pet = grant.Owner.State.Items.Single(item => item.Creature != null);
        Check(grant.Error == 0 && pet.Creature!.Egg);
        var catalog = NativeItemCatalog.For(resources.Archive);
        var artifacts = new List<WorldItem>();
        foreach (string color in new[] { "[artifact red]", "[artifact blue]" })
        {
            var row = NativeItemDropCatalog.For(resources.Archive).Definitions.Values.First(x => x.Type == color);
            var item = NativeItemFactory.Standalone.CreateDefault(catalog.Get(row.Id), 1, 0);
            var pickup = store.PickupMonsterEquipment(account.Id, role.Id, template, resources.Archive, item);
            Check(pickup.Error == 0 && pickup.NotificationCategory == 7);
            artifacts.Add(item with { Slot = pickup.DestinationSlot });
        }
        static byte[] Move(byte from, int sourceSlot, int id, byte to, int destination)
        {
            using var w = new PacketWriter();
            w.Byte(from); w.U16((ushort)sourceSlot); w.I32(id); w.I32(1); w.Byte(to);
            w.U16((ushort)destination); w.I32(0); w.I32(0); w.Byte(0); w.Byte(0);
            return w.ToArray();
        }
        var channel = resources.Channels.First(c => c.ChannelId == 11);
        using var log = new StringWriter();
        await using var host = new ServerHost(resources.Archive, directory, log);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
        {
            await client.Login(account.Login); await client.Select();
            await client.Send(102,[7,(byte)pet.Slot,0]);
            Check((await client.ReadUntil(1,102)).Body[0]==1);
            var afterHatch = store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Single(i=>i.Creature != null);
            Check(afterHatch.ItemId==63229 && afterHatch.AdditionalInfo==pet.AdditionalInfo && afterHatch.Creature is {Egg:false,Stomach:100});
            await client.Send(102,[7,(byte)pet.Slot,0]); Check((await client.ReadUntil(1,102)).Body[1]==23);
            pet = afterHatch;
            await client.Send(19, Move(7, pet.Slot, pet.ItemId, 3, 11));
            Check((await client.ReadUntil(1, 19)).Body[0] == 0);
            await client.Send(19, Move(7, pet.Slot, pet.ItemId, 3, 23));
            Check((await client.ReadUntil(1, 19)).Body[0] == 1);
            await client.Send(19, Move(7, artifacts[0].Slot, artifacts[0].ItemId, 3, 24));
            Check((await client.ReadUntil(1, 19)).Body[0] == 0);
            await client.Send(19, Move(7, artifacts[1].Slot, artifacts[1].ItemId, 3, 25));
            Check((await client.ReadUntil(1, 19)).Body[0] == 1);
        }
        var saved = new LocalStore(database).LoadCharacter(account.Id, role.Id, template, resources.Archive);
        Check(saved.State.EquippedCreature == (pet with { Location = "equipment", Slot = 23 }));
        await using (var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token))
        {
            await client.Login(account.Login); await client.Select();
            var metadata = client.Seen.Single(p => p.Class == 0 && p.Id == 105).Body;
            Check(metadata[0] == 1 && BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(1)) == pet.AdditionalInfo);
            var bag = client.Seen.Single(p => p.Class == 0 && p.Id == 13 && p.Body[0] == 7);
            Check(BinaryPrimitives.ReadUInt16LittleEndian(bag.Body.AsSpan(1)) == 1);
            Check(saved.State.Items.Single(i => i.Location == "equipment" && i.Slot == 25).ItemId == artifacts[1].ItemId);
            await client.Send(19, Move(3, 25, artifacts[1].ItemId, 7, 150));
            Check((await client.ReadUntil(1, 19)).Body[0] == 1);
            await client.Send(19, Move(3, 23, pet.ItemId, 7, 9));
            Check((await client.ReadUntil(1, 19)).Body[0] == 1);
        }
        var after = store.LoadCharacter(account.Id, role.Id, template, resources.Archive);
        Check(after.State.EquippedCreature == null && after.State.Items.Single(i => i.Creature != null) == (pet with { Slot = 9 }));
        Check(after.State.Items.Single(i => i.Location == "creature" && i.Slot == 150) ==
            (artifacts[1] with { Location = "creature", Slot = 150, SealState = 0 }));
        Console.WriteLine("PASS CMD19 pet artifacts: modified PVF denies red, permits blue, reconnect and unequip preserve instance");
        Console.WriteLine("PASS owned pet equip, invalid equipment slot, reconnect metadata and unequip with original ID and growth state");
    }

    private static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expression = null)
    {
        if (!ok) throw new InvalidDataException("Pet equipment test failed: " + expression);
    }
}
