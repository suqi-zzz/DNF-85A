using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Client = Native85Server.Verification.NativeNetworkRecoverySelfTest.Client;

namespace Native85Server.Verification;

internal static class NativePlayerTradeSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        string path = Path.Combine(directory, "native85.db");
        var store = new LocalStore(path);
        var templates = CharacterTemplates.Load(archive);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        var a = store.Login("trade-a", 20, 1); var b = store.Login("trade-b", 20, 0);
        Check(store.Create(a, "TradeA"u8.ToArray(), templates[0]) == 0 && store.Create(b, "TradeB"u8.ToArray(), templates[11]) == 0);
        var alice = store.Characters(a.Id).Single(); var bob = store.Characters(b.Id).Single();
        LoadedCharacter Reload(LocalCharacter role) => store.LoadCharacter(role.AccountId, role.Id, templates[role.Job], archive);
        _ = Reload(alice); _ = Reload(bob);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE character_world_state SET document=json_set(document,'$.Money',100)";
        Check(cmd.ExecuteNonQuery() == 2);
        var supplied = store.PickupMonsterStackable(a.Id, alice.Id, templates[alice.Job], archive,
            new WorldItem("ground", 0, 3299, 4, 0, true, NativeItemCatalog.For(archive).Get(3299).StackLimit));
        int sourceSlot = supplied.Loaded.State.Items.Single(i => i.ItemId == 3299).Slot;
        using var log = new StringWriter(); using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host = new ServerHost(archive, directory, log);
        await using var ca = await Client.Connect(host, channel, deadline.Token);
        await using var cb = await Client.Connect(host, channel, deadline.Token);
        await ca.Login(a.Login); await ca.Select(); await cb.Login(b.Login); await cb.Select();
        ushort Uid(Client client) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(
            client.Seen.First(p => p.Class == 0 && p.Id == 2 && p.Body[0] == 1).Body.AsSpan(3));
        using var options = new PacketWriter(); options.I32(NativeGameOptionPackets.PayloadBytes);
        for (int i = 0; i < NativeGameOptionPackets.Count; i++) options.U16(0);
        await cb.Send(197, options.ToArray());
        await cb.Send(13, []); await cb.ReadUntil(1, 13);
        async Task Start()
        {
            using var req = new PacketWriter(); req.U16(Uid(cb)); req.Byte(1); req.I32(7);
            await ca.Send(10, req.ToArray()); await cb.ReadUntil(0, 7);
            using var res = new PacketWriter(); res.U16(Uid(ca)); res.Byte(1); res.I32(7);
            await cb.Send(11, res.ToArray()); Check((await cb.ReadUntil(1, 11)).Body[0] == 1);
            await ca.ReadUntil(0, 8);
        }
        async Task Offer(Client from, Client to, int source, int id, int count)
        {
            using var w = new PacketWriter(); w.Byte(0); w.U16((ushort)source); w.I32(id); w.I32(count);
            w.Byte(4); w.U16(ushort.MaxValue); w.I32(0); w.I32(0); w.Byte(0); w.Byte(0);
            await from.Send(19,w.ToArray()); Check((await from.ReadUntil(1,19)).Body[0] == 1);
            await to.ReadUntil(0,15);
        }
        await Start(); await Offer(ca, cb, sourceSlot, 3299, 3); await Offer(cb, ca, 0, 0, 14);
        await ca.Send(24,[1]); await cb.ReadUntil(0,17); await cb.Send(24,[1]); await ca.ReadUntil(0,17);
        await ca.Send(24,[3]); await ca.Send(13,[]); await ca.ReadUntil(1,13);
        cmd.CommandText = $"CREATE TRIGGER deny_trade BEFORE UPDATE ON character_world_state WHEN NEW.character_id={bob.Id} BEGIN SELECT RAISE(ABORT,'trade fault'); END";
        cmd.ExecuteNonQuery();
        var confirm = cb.Encode(24,[3]); await cb.Write(confirm); Check((await cb.ReadUntil(1,24)).Body[0] == 0);
        Check(Reload(alice).State.Money == 100 && Reload(alice).State.Items.Single(i => i.ItemId == 3299).Count == 4
            && Reload(bob).State.Money == 100 && Reload(bob).State.Items.All(i => i.ItemId != 3299));
        cmd.CommandText = "DROP TRIGGER deny_trade"; cmd.ExecuteNonQuery();
        await cb.Write(confirm);
        await ca.ReadUntil(0,18); await cb.ReadUntil(0,18);
        Check(Reload(alice).State.Money == 114 && Reload(alice).State.Items.Single(i => i.ItemId == 3299).Count == 1
            && Reload(bob).State.Money == 86 && Reload(bob).State.Items.Single(i => i.ItemId == 3299).Count == 3);
        await Start(); await Offer(ca,cb,sourceSlot,3299,1); await ca.DisposeAsync(); await cb.ReadUntil(0,16);
        Check(Reload(alice).State.Items.Single(i => i.ItemId == 3299).Count == 1 && Reload(bob).State.Money == 86);
        Console.WriteLine("PASS two-account player trade, material for gold, confirmation rollback and retry, disconnect cancellation");
    }

    private static void Check(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidDataException("Player trade test failed: " + expression);
    }
}
