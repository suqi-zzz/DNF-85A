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
            cmd.CommandText="INSERT INTO gm_manifest(m_id,level) VALUES($account,1)";
            cmd.Parameters.AddWithValue("$account",account.Id); cmd.ExecuteNonQuery();
        }
        var layout = settings.Dungeons.Get(1);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        var channel = settings.Channels.Single(c=>c.ChannelId==11);
        await VerifyDelilah(settings,store,host,database,channel,timeout.Token);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(36,NativeTownDirectionWireSelfTest.Area(2,5)); await client.Send(439,[]); await client.ReadUntil(1,439);
        await client.Send(15,[]); await client.ReadUntil(0,27); await client.Send(16,[1,0,0,0,0]);
        if (new PacketReader((await client.ReadUntil(0,276)).Body).I32()!=1003) throw new InvalidDataException("商人未随 PVF 变化。");
        byte[] desc=(await client.ReadUntil(0,28)).Body, room=(await client.ReadUntil(0,29)).Body;
        var route=NativeRecruitmentSelfTest.RouteToBoss(layout.Mazes.Single(m=>m.Index==desc[3]),(desc[4],desc[5]));
        while(true)
        {
            await client.Send(37,new byte[8]); await client.ReadUntil(0,30);
            if (room[0]==desc[4] && room[1]==desc[5])
            {
                using var enable=new PacketWriter(); enable.Ascii("//"+settings.GameMasterCommands.StartMode);
                await client.Send(176,enable.ToArray());
                foreach(var (npc,expected,offers) in new[]{(1004,"当前副本没有可售商品",0),(1000,"已关闭秘密商人",-1)})
                {
                    using var change=new PacketWriter();change.Ascii($"//shopnpc {npc}");
                    int start=client.Seen.Count;
                    await client.Send(176,change.ToArray());await client.Send(439,[]);await client.ReadUntil(1,439);
                    var sent=client.Seen.Skip(start).Where(p=>p.Class==0).ToArray();
                    var lists=sent.Where(p=>p.Id==277).ToArray();
                    if(!sent.Any(p=>p.Id==12 && p.Body.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(expected))>=0) ||
                        BitConverter.ToInt32(sent.Single(p=>p.Id==276).Body)!=npc ||
                        (offers<0 ? lists.Length!=0 : lists.Length!=1 || BitConverter.ToInt32(lists[0].Body)!=offers))
                        throw new InvalidDataException($"shopnpc {npc} 应提示{expected}，商品列表数 {lists.Length}");
                }
                using var summon=new PacketWriter(); summon.Ascii("//shopnpc 1003");
                int before=client.Seen.Count;
                await client.Send(176,summon.ToArray()); await client.Send(439,[]); await client.ReadUntil(1,439);
                var notices=client.Seen.Skip(before).Where(p=>p.Class==0 && p.Id is 276 or 277).ToArray();
                if(!client.Seen.Skip(before).Any(p=>p.Class==0 && p.Id==12 &&
                    p.Body.AsSpan().IndexOf("通关商人已切换为 1003"u8)>=0))
                    throw new InvalidDataException("missing VM secret shop confirmation");
                if (notices.Length!=2 || notices[0].Id!=276 || BitConverter.ToInt32(notices[0].Body)!=1003 ||
                    notices[1].Id!=277 || BitConverter.ToInt32(notices[1].Body)!=1)
                    throw new InvalidDataException("GM merchant must publish both NPC and stock before boss death");
            }
            for (int i=0; i<room[16]; i++)
            {
                ushort uid=BinaryPrimitives.ReadUInt16LittleEndian(room.AsSpan(23+i*16));
                await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:true)); await client.ReadUntil(0,38);
            }
            if((room[0],room[1])==(desc[4],desc[5])) break;
            var cell=route[(room[0],room[1])];
            room=await Move(client,cell.X,cell.Y);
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

    private static async Task VerifyDelilah(NativePvfResources settings,LocalStore store,ServerHost host,
        string database,ChannelDefinition channel,CancellationToken token)
    {
        const int doll=2600154,goods=1055;
        var archive=settings.Archive;
        var template=settings.Templates[0];
        var account=store.Login("delilah-room",20,1);
        if(store.Create(account,"DelilahRoom"u8.ToArray(),template)!=0) throw new InvalidDataException("create Delilah fixture");
        var role=store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var state=Load();
        var town=settings.Towns.Towns[1];
        var flags=state.ClearedQuests.ToArray();
        foreach(int id in (town.JobPermissions.GetValueOrDefault(0) ?? town.Permission).CompletedQuests) flags[id]=1;
        var catalog=NativeItemCatalog.For(archive);
        var stocked=LocalStore.InsertNativeItems(state,[(doll,1),(goods,3)],catalog).State;
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open();using var seed=db.CreateCommand();
        seed.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
        seed.Parameters.AddWithValue("$id",role.Id);seed.Parameters.AddWithValue("$level",catalog.Get(doll).MinimumLevel);
        seed.Parameters.AddWithValue("$state",JsonSerializer.Serialize(stocked with {Village=1,Area=town.GateArea,ClearedQuests=flags,Money=100}));
        if(seed.ExecuteNonQuery()!=2) throw new InvalidDataException("stage Delilah inventory");
        var sellItem=stocked.Items.Single(i=>i.ItemId==goods);
        int price=NativeTownEconomyRules.For(archive).SellPrice(sellItem,catalog.Get(goods),1);
        using var sell=new PacketWriter();sell.Byte(0);sell.U16((ushort)sellItem.Slot);sell.U16(1);sell.U32((uint)(sellItem.Slot+1));
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await client.Login(account.Login);await client.Select();
        async Task<(byte[] Info,byte[] Room)> Enter()
        {
            await client.Send(36,NativeTownDirectionWireSelfTest.Area(2,5));
            await client.Send(439,[]);await client.ReadUntil(1,439);
            await client.Send(15,[]);await client.ReadUntil(0,27);await client.Send(16,[1,0,0,0,0]);
            return ((await client.ReadUntil(0,28)).Body,(await client.ReadUntil(0,29)).Body);
        }
        async Task Loaded(){await client.Send(37,new byte[8]);await client.ReadUntil(0,30);}
        async Task Clear(byte[] room)
        {
            for(int i=0;i<room[16];i++)
            {
                ushort uid=BinaryPrimitives.ReadUInt16LittleEndian(room.AsSpan(23+i*16));
                await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,suppressDrops:true));await client.ReadUntil(0,38);
            }
        }
        async Task Sell(bool allowed)
        {
            var before=Load();
            var frame=client.Encode(22,sell.ToArray());await client.Write(frame);
            var receipt=(await client.ReadUntil(1,22)).Body;var after=Load();
            if(!allowed)
            {
                if(!receipt.AsSpan().StartsWith(new byte[]{0,19}) || before.Money!=after.Money ||
                    !before.Items.SequenceEqual(after.Items) || !before.RedeemItems.SequenceEqual(after.RedeemItems))
                    throw new InvalidDataException("sale outside Delilah's room");
                return;
            }
            if(receipt[0]!=1 || price<=0 || BitConverter.ToInt32(receipt,1)!=before.Money+price || after.Money!=before.Money+price ||
                after.Items.Single(i=>i.ItemId==goods).Count!=before.Items.Single(i=>i.ItemId==goods).Count-1 ||
                after.RedeemItems.Length!=before.RedeemItems.Length+1 || after.RedeemItems[^1].Item.ItemId!=goods)
                throw new InvalidDataException($"Delilah room sale did not commit, reply {Convert.ToHexString(receipt)}");
            await client.Write(frame);
            if(!(await client.ReadUntil(1,22)).Body.AsSpan().StartsWith(new byte[]{0,17}) || Load().Money!=after.Money)
                throw new InvalidDataException("replayed room sale");
        }
        var (info,room)=await Enter();await Loaded();await Sell(false);
        using var use=new PacketWriter();use.U16((ushort)stocked.Items.Single(i=>i.ItemId==doll).Slot);use.Byte(0);use.I32(1);use.I32(doll);use.I32(0);
        var useFrame=client.Encode(44,use.ToArray());
        seed.CommandText="CREATE TRIGGER reject_delilah BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'doll fixture'); END";
        seed.ExecuteNonQuery();
        try
        {
            await client.Write(useFrame);
            if(!(await client.ReadUntil(1,44)).Body.AsSpan().StartsWith(new byte[]{0,1}) || Load().Items.Single(i=>i.ItemId==doll).Count!=1)
                throw new InvalidDataException("rolled back Delilah use");
            await Sell(false);
        }
        finally {seed.CommandText="DROP TRIGGER reject_delilah";seed.ExecuteNonQuery();}
        await client.Write(useFrame);
        if((await client.ReadUntil(1,44)).Body[0]!=1 || Load().Items.Any(i=>i.ItemId==doll)) throw new InvalidDataException("consume Delilah doll");
        await Sell(true);await Clear(room);
        var maze=settings.Dungeons.Get(1).Mazes.Single(m=>m.Index==info[3]);
        var next=NativeRecruitmentSelfTest.RouteToBoss(maze,(info[4],info[5]))[(room[0],room[1])];
        var adjacent=await Move(client,next.X,next.Y);await Loaded();await Sell(false);await Clear(adjacent);
        var fatigueBeforeReturn=Load();
        var revisit=await Move(client,room[0],room[1]);
        byte[] cachedMap = [..room.AsSpan(0,13),0,0,255];
        if(!revisit.AsSpan().StartsWith(GameWire.FinalizePacket(0,29,cachedMap).AsSpan(15)))
            throw new InvalidDataException("ordinary room revisit must reuse the client map and its objects");
        await Loaded();await Sell(true);
        if(Load().UsedFatigue!=fatigueBeforeReturn.UsedFatigue || Load().Fatigue!=fatigueBeforeReturn.Fatigue)
            throw new InvalidDataException("ordinary room revisit charged fatigue");
        await client.Send(42,[]);await client.ReadUntil(0,24);
        await Enter();await Loaded();await Sell(false);
        if(Load().RedeemItems.Count(r=>r.Item.ItemId==goods)!=2) throw new InvalidDataException("room buyback persistence");
        Console.WriteLine($"PASS Delilah doll: CMD44 rollback and retry, two CMD22 sales at {price} gold, replay, adjacent room, revisit and fresh run; PVF {archive.ContentHash}");
    }
    private static async Task<byte[]> Move(NativeNetworkRecoverySelfTest.Client client,int x,int y)
    {
        int start=client.Seen.Count;
        await client.Send(45,NativeNetworkGlobalTutorialSelfTest.Move(x,y));
        await client.Send(439,[]);await client.ReadUntil(1,439);
        var packets=client.Seen.Skip(start);
        if(packets.SingleOrDefault(p=>p.Class==0 && p.Id==29) is { } room) return room.Body;
        var reply=packets.Single(p=>p.Class==1 && p.Id==45);
        throw new InvalidDataException($"Move to ({x},{y}) failed: {Convert.ToHexString(reply.Body)}");
    }
}
