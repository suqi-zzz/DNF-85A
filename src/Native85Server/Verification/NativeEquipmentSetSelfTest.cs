using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeEquipmentSetSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("equipment-set", 20, 1);
        var template = CharacterTemplates.Load(archive)[0];
        if (store.Create(account, "Wardrobe"u8.ToArray(), template) != 0) throw new InvalidDataException("换装角色夹具。");
        var role = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, role.Id, template, archive);
        var weapon = initial.State.Items.Single(i => i.Location == "equipment" && i.Slot == 11);
        var original = weapon with { UnlockAtUtc = 0 };
        var alternate = weapon with { Location = "reserve_equipment", Attributes = 1 };
        var state = initial.State with { Items = [..initial.State.Items.Where(i => i != weapon), original, alternate] };
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$role";
            cmd.Parameters.AddWithValue("$role", role.Id);
            cmd.Parameters.AddWithValue("$state", System.Text.Json.JsonSerializer.Serialize(state));
            cmd.ExecuteNonQuery();
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        await using (var first = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token))
        {
            await first.Login(account.Login); await first.Select();
            await first.Send(439, []);
            await first.ReadUntil(1, 439);
            var list = new PacketReader(first.Seen.Single(p => p.Class == 0 && p.Id == 339).Body);
            list.U16();
            if (list.Byte() != 1 || list.Byte() != 1 || list.Byte() != 11 || list.I32() != weapon.ItemId)
                throw new InvalidDataException("备用装备首次显示异常。");
            await first.Send(394,[0,0,0]);
            if ((await first.ReadUntil(1,394)).Body[0] != 1) throw new InvalidDataException("首轮换装失败。");
            await first.Send(394,[0,0,0]);
            if ((await first.ReadUntil(1,394)).Body[0] != 0) throw new InvalidDataException("旧状态重复生效。");
            var saved = store.LoadCharacter(account.Id,role.Id,template,archive).State;
            if (saved.ChannelEquipmentSet != 1 || saved.Items.Single(i=>i.Location=="equipment" && i.Slot==11).Attributes != 1 ||
                saved.Items.Single(i=>i.Location=="reserve_equipment" && i.Slot==11).UnlockAtUtc != 0)
                throw new InvalidDataException("换装后物品或锁状态不一致。");
        }
        await using var again = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await again.Login(account.Login); await again.Select();
        await again.Send(439, []);
        await again.ReadUntil(1, 439);
        var restored = new PacketReader(again.Seen.Single(p => p.Class == 0 && p.Id == 339).Body);
        restored.U16();
        if (restored.Byte()!=0 || restored.Byte()==0) throw new InvalidDataException("备用栏在重登后丢失。");
        await again.Send(394,[1,0,0]);
        if ((await again.ReadUntil(1,394)).Body[0]!=1) throw new InvalidDataException("还原装备失败。");
        var final = store.LoadCharacter(account.Id,role.Id,template,archive).State;
        if (final.ChannelEquipmentSet!=0 || final.Items.Single(i=>i.Location=="equipment" && i.Slot==11)!=original ||
            final.Items.Single(i=>i.Location=="reserve_equipment" && i.Slot==11)!=alternate)
            throw new InvalidDataException("还原后的两套武器归属错误。");
        Console.WriteLine("PASS equipment set, stale request, locked weapon, second set inventory and reconnect");
    }
}
