using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeSecretShopSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        const string path = "etc/secretshop.etc";
        var tokens = source.Tokens(path);
        int levelNpcs = NativePvfSections.FindUnique(tokens, path, "[level npc]");
        byte[] variant = NativePvfFixture.ChangeAfter(source, path, "[price random]", 1, 0);
        // Force the merchant for the first level section, including the inclusive RNG endpoint.
        NativePvfFixture.ChangeToken(source, path, tokens[levelNpcs + 2], 1003, variant);
        NativePvfFixture.ChangeToken(source, path, tokens[levelNpcs + 3], 10001, variant);
        int firstSale = tokens.ToList().FindIndex(t => t.Text == "[npc]" && t.SourceOffset > tokens[levelNpcs].SourceOffset);
        while (tokens[firstSale+1].Integer != 1003) firstSale = tokens.ToList().FindIndex(firstSale+2,t => t.Text == "[npc]");
        // Use one offer in the fixture to make the expected price and limit deterministic.
        int saleAt = firstSale + 2;
        if (tokens[saleAt].Text != "[level]" || tokens[saleAt+1].Integer != 0) throw new InvalidDataException("商店夹具表结构。");
        NativePvfFixture.ChangeToken(source, path, tokens[saleAt + 2], 1, variant);
        for (int i = saleAt+3; i < tokens.Count && tokens[i].Type != 5; i+=6)
        {
            NativePvfFixture.ChangeToken(source,path,tokens[i+2],15,variant);
            NativePvfFixture.ChangeToken(source,path,tokens[i+4],3,variant);
        }
        string live = Path.Combine(directory, "merchant.pvf");
        NativePvfFixture.Write(source, live, new Dictionary<string,byte[]> { [path] = variant });
        using var settings = new NativePvfResources(live, 1);
        var archive = settings.Archive;
        var template = settings.Templates[0];
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("merchant",20,1);
        if (store.Create(account,"Shopper"u8.ToArray(),template)!=0) throw new InvalidDataException("加百利夹具建角失败。");
        var role = store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        var owner = store.LoadCharacter(account.Id,role.Id,template,archive);
        var town = settings.Towns.Towns[1];
        byte[] flags = owner.State.ClearedQuests.ToArray();
        foreach (int q in (town.JobPermissions.GetValueOrDefault(0) ?? town.Permission).CompletedQuests) flags[q]=1;
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString()))
        {
            db.Open(); using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=10 WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);
            cmd.Parameters.AddWithValue("$state",JsonSerializer.Serialize(owner.State with { Village=1, Area=town.GateArea, ClearedQuests=flags, Money=100 }));
            cmd.ExecuteNonQuery();
        }
        var layout = settings.Dungeons.Get(1);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        var channel = settings.Channels.Single(c=>c.ChannelId==11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(36,NativeTownDirectionWireSelfTest.Area(2,5)); await client.Send(439,[]); await client.ReadUntil(1,439);
        await client.Send(15,[]); await client.ReadUntil(0,27); await client.Send(16,[1,0,0,0,0]);
        if (new PacketReader((await client.ReadUntil(0,276)).Body).I32()!=1003) throw new InvalidDataException("商人未随 PVF 变化。");
        byte[] desc=(await client.ReadUntil(0,28)).Body, room=(await client.ReadUntil(0,29)).Body;
        var scene=NativeDungeonSceneLoader.Load(archive,0,layout,layout.Mazes.Single(m=>m.Index==desc[3]),(room[0],room[1]),(desc[4],desc[5]));
        foreach (var cell in NativeNetworkGlobalTutorialSelfTest.Route(scene))
        {
            if (room[0]!=cell.X || room[1]!=cell.Y)
            {
                await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(cell.X,cell.Y));
                room=(await client.ReadUntil(0,29)).Body;
            }
            await client.Send(37,new byte[8]); await client.ReadUntil(0,30);
            for (int i=0; i<room[16]; i++)
            {
                ushort uid=BinaryPrimitives.ReadUInt16LittleEndian(room.AsSpan(23+i*16));
                await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:true)); await client.ReadUntil(0,38);
            }
        }
        var stock = new PacketReader((await client.ReadUntil(0,277)).Body);
        if (stock.I32()!=1) throw new InvalidDataException("通关后的商品数量错误。");
        int item=stock.I32();
        if (stock.Byte()!=0 || stock.I32()!=15 || stock.I32()!=3) throw new InvalidDataException("商品价格或限购错误。");
        int oldBalance=store.LoadCharacter(account.Id,role.Id,template,archive).State.Money;
        await client.Send(294,[1]);
        using var buy=new PacketWriter(); buy.I32(item); buy.I32(2);
        var frame=client.Encode(293,buy.ToArray()); await client.Write(frame);
        var receipt=new PacketReader((await client.ReadUntil(1,293)).Body);
        if (receipt.Byte()!=1 || receipt.I32()!=oldBalance-30) throw new InvalidDataException("商店交易扣费错误。");
        ushort slot=receipt.U16();
        if (receipt.I32()!=item || receipt.I32()!=2) throw new InvalidDataException("购买道具应答错误。");
        await client.Write(frame);
        if (!(await client.ReadUntil(1,293)).Body.AsSpan().StartsWith(new byte[] {0,95})) throw new InvalidDataException("购买重放。");
        await client.Send(293,buy.ToArray());
        if (!(await client.ReadUntil(1,293)).Body.AsSpan().StartsWith(new byte[] {0,95})) throw new InvalidDataException("超出本局限购。");
        await client.Send(294,[0]);
        var saved=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        if (saved.Money!=oldBalance-30 || saved.Items.Single(i=>i.Location=="main" && i.Slot==slot).Count<2)
            throw new InvalidDataException("加百利商品到账错误。");
        Console.WriteLine("PASS secret shop entry lottery, clear inventory, price, per-run limit, replay and purchase");
    }
}
