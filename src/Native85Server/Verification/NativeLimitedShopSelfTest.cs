using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeLimitedShopSelfTest
{
    internal static async Task OpenBox(NativePvfArchive archive,string directory, bool chooseAura=false)
    {
        const int package=10088922;
        var goods=NativeCeraCatalog.For(archive).Goods.Values.Single(g=>g.Group==7 && g.ItemId==package);
        var template=CharacterTemplates.Load(archive)[8];
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var buyer=store.Login("sao-box",20,1);
        if(store.Create(buyer,"SaoBuyer"u8.ToArray(),template)!=0) throw new InvalidDataException("原包购买夹具建角失败。");
        var role=store.Characters(buyer.Id).Single(); store.SetTutorialFlag(buyer.Id,role.Id,31);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open(); using var sql=db.CreateCommand(); sql.CommandText="UPDATE characters SET level=85 WHERE id=$id";
        sql.Parameters.AddWithValue("$id",role.Id); sql.ExecuteNonQuery();
        store.PickupMonsterGold(buyer.Id,role.Id,template,archive,goods.Gold);
        WorldState Load()=>store.LoadCharacter(buyer.Id,role.Id,template,archive).State;
        var initial=Load();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var log=new StringWriter(); await using var host=new ServerHost(archive,directory,log);
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(buyer.Login);await client.Select();
        using var order=new PacketWriter();order.U16(0);order.Byte(0);order.Byte(1);order.Byte(0);order.Byte(0);
        order.U32(goods.GoodsNo);order.Byte(0);order.Byte(0);await client.Send(64,order.ToArray());
        var receipt=(await client.ReadUntil(1,64)).Body;
        if(receipt[0]!=1) throw new InvalidDataException("购买 SAO 礼包失败 "+Convert.ToHexString(receipt));
        var purchased=Load(); var item=purchased.Items.Single(i=>i.ItemId==package);
        if(initial.Money-purchased.Money!=goods.Gold || purchased.Coins!=initial.Coins) throw new InvalidDataException("封装礼包扣款或提前发货。");
        using var open=new PacketWriter();open.U16((ushort)item.Slot);open.Byte(0);var frame=client.Encode(516,open.ToArray());
        sql.CommandText="CREATE TRIGGER stop_open BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'fixture'); END";
        sql.ExecuteNonQuery();await client.Write(frame);
        if((await client.ReadUntil(1,516)).Body[0]!=0 || Load().Coins!=initial.Coins || !Load().Items.Any(i=>i.ItemId==package))
            throw new InvalidDataException("开包失败后已有发货。");
        sql.CommandText="DROP TRIGGER stop_open";sql.ExecuteNonQuery();
        await client.Write(frame);var ok=new PacketReader((await client.ReadUntil(1,516)).Body);
        var after=Load();
        if(ok.Byte()!=1 || ok.U16()!=item.Slot || after.Items.Any(i=>i.ItemId==package) ||
            after.PaidCoins-initial.PaidCoins!=20 || after.Items.Where(i=>i.ItemId==900).Sum(i=>i.Count)-
            initial.Items.Where(i=>i.ItemId==900).Sum(i=>i.Count)!=25 || !after.Items.Any(i=>i.ItemId==10088940))
            throw new InvalidDataException("SAO 礼包实际组件不完整。");
        await client.Write(frame);
        if((await client.ReadUntil(1,516)).Body[0]!=0 || Load().PaidCoins!=after.PaidCoins) throw new InvalidDataException("重发重复开包。");
        if(chooseAura)
        {
            var auraBox=after.Items.Single(i=>i.ItemId==10088940);
            byte[] SelectAura(int id)
            {
                using var request=new PacketWriter();request.U16((ushort)auraBox.Slot);
                request.Byte(0);request.Byte(0);request.I32(id);request.Byte(0);return request.ToArray();
            }
            await client.Send(160,SelectAura(2785909));
            if ((await client.ReadUntil(1,160)).Body[0]!=0 || !Load().Items.Any(i=>i.ItemId==auraBox.ItemId))
                throw new InvalidDataException("其它分类的光环不应消耗礼盒。");
            await client.Send(160,SelectAura(2785023));
            var reply=new PacketReader((await client.ReadUntil(1,160)).Body);
            if(reply.Byte()!=1 || reply.U16()!=auraBox.Slot || reply.I32()!=0 || reply.U16()!=1 || reply.I32()!=2785023 ||
                Load().Items.SingleOrDefault(i=>i.ItemId==2785023 && i.Location=="avatar")?.Avatar==null)
                throw new InvalidDataException("原包光环未按所选项发放。");
            Console.WriteLine("PASS selection booster: boxed SAO purchase, wrong category retained, selected aura instance and receipt");
        }
        Console.WriteLine("PASS active SAO cash-shop purchase and later opening, real PVF gold price and contents, failed write and duplicate guard");
        if (!chooseAura)
            await VerifyBoxedContracts(archive, store, host, channel, db, timeout.Token);
    }

    private static async Task VerifyBoxedContracts(NativePvfArchive archive, LocalStore store, ServerHost host,
        ChannelDefinition channel, SqliteConnection db, CancellationToken token)
    {
        var templates = CharacterTemplates.Load(archive);
        var items = NativeItemCatalog.For(archive);
        var catalog = NativeCeraCatalog.For(archive);
        for (int variant = 0; variant < 22; variant++)
        {
            int box = 690000799 + variant;
            var template = templates[(byte)(variant / 2)];
            var buyer = store.Login("boxed-contract-" + variant,20,1);
            var name = System.Text.Encoding.ASCII.GetBytes("Boxed" + (char)('A' + variant));
            if (store.Create(buyer,name,template) != 0) throw new InvalidDataException("Contract parcel role");
            var role = store.Characters(buyer.Id).Single();
            var added = store.PickupMonsterStackable(buyer.Id,role.Id,template,archive,
                NativeItemFactory.Standalone.CreateDefault(items.Get(box),1,0));
            if (added.Error != 0) throw new InvalidDataException("Contract parcel stock");
            var parts = NativeCeraPackage.Select(archive,items.Get(box),new(0,0,0,[],[]))!;
            var expected = parts.Where(part => catalog.Contracts.ContainsKey(part.Item))
                .ToDictionary(part => catalog.Contracts[part.Item].Type,
                    part => catalog.Contracts[part.Item].Days * part.Count * 86400);
            var before = added.Loaded.State;
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
            await client.Login(buyer.Login);
            await client.Select();
            using var request = new PacketWriter();
            request.U16(checked((ushort)added.DestinationSlot)); request.Byte(0);
            var frame = client.Encode(516,request.ToArray());
            var start = client.Seen.Count;
            if (variant == 0)
            {
                using var fault = db.CreateCommand();
                fault.CommandText = "CREATE TRIGGER reject_contract_parcel BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'parcel fixture'); END";
                fault.ExecuteNonQuery();
                try
                {
                    await client.Write(frame);
                    if ((await client.ReadUntil(1,516)).Body[0] != 0 ||
                        client.Seen.Skip(start).Any(p=>p.Class==0 && p.Id==66) ||
                        store.ActiveContracts(buyer.Id,DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Count != 0 ||
                        !store.LoadCharacter(buyer.Id,role.Id,template,archive).State.Items.Any(i=>i.ItemId==box))
                        throw new InvalidDataException("Contract parcel rollback");
                }
                finally { fault.CommandText = "DROP TRIGGER reject_contract_parcel"; fault.ExecuteNonQuery(); }
            }
            await client.Write(frame);
            if ((await client.ReadUntil(1,516)).Body[0] != 1) throw new InvalidDataException($"Contract parcel {box} failed");
            var notices = client.Seen.Skip(start).Where(p=>p.Class==0 && p.Id==66).ToArray();
            if (notices.Length != 2 || expected.Count != 2) throw new InvalidDataException("Missing contract notice");
            foreach (var packet in notices)
            {
                var reader = new PacketReader(packet.Body);
                if (reader.U16()!=2 || !expected.Remove(reader.Byte(),out int seconds) || reader.I32()!=seconds)
                    throw new InvalidDataException("Contract term differs from PVF");
            }
            var after = store.LoadCharacter(buyer.Id,role.Id,template,archive);
            if (after.State.Items.Any(i=>i.ItemId==box) || after.Character.ContractSkillLevels==0 ||
                after.Character.ContractEquipmentLevels is not { Count: > 0 } || after.State.PaidCoins != before.PaidCoins+10)
                throw new InvalidDataException("Contract parcel contents or entitlement");
            foreach (var part in parts.Where(p=>p.Item!=1 && !catalog.Contracts.ContainsKey(p.Item)))
                if (after.State.Items.Where(i=>i.ItemId==part.Item).Sum(i=>i.Count) !=
                    before.Items.Where(i=>i.ItemId==part.Item).Sum(i=>i.Count) + part.Count)
                    throw new InvalidDataException($"Missing component {part.Item} of parcel {box}");
            long asOf = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var saved = store.ActiveContracts(buyer.Id,asOf);
            await client.Write(frame);
            if ((await client.ReadUntil(1,516)).Body[0]!=0 || !store.ActiveContracts(buyer.Id,asOf).SequenceEqual(saved))
                throw new InvalidDataException("Replayed contract parcel");
        }
        Console.WriteLine("PASS all 22 native inventory contract parcels: two entitlements, complete contents, timed notices, rollback and replay");
    }

    internal static void Packages(NativePvfArchive source,string directory)
    {
        const int packageId=10000147, booster=10000079;
        var liveCatalog=NativeCeraCatalog.For(source);
        var listing=liveCatalog.Goods.Values.First(g=>g.Group==7 && g.Sticker!=99 && !g.GiftOnly &&
            g.Featured==0 && !liveCatalog.BuyLimits.ContainsKey(g.GoodsNo));
        uint good=listing.GoodsNo;
        var package=NativeItemCatalog.For(source).Get(packageId);
        var changes=new Dictionary<string,byte[]>();
        var entries=source.Tokens(listing.Source);
        int listingRow=Enumerable.Range(0,entries.Count-1).First(i=>entries[i].Type==2 && entries[i].Integer==good &&
            entries[i+1].Type==2 && entries[i+1].Integer==listing.ItemId);
        changes[listing.Source]=NativePvfFixture.ChangeToken(source,listing.Source,entries[listingRow+1],packageId);
        NativePvfFixture.ChangeToken(source,listing.Source,entries[listingRow+2],0,changes[listing.Source]);
        NativePvfFixture.ChangeToken(source,listing.Source,entries[listingRow+3],0,changes[listing.Source]);
        NativePvfFixture.ChangeToken(source,listing.Source,entries[listingRow+4],37,changes[listing.Source]);
        byte[] script=NativePvfFixture.ChangeAfter(source,package.Resource,"[package data]",6,5);
        script=NativePvfFixture.AppendIntegerSection(script,NativePvfFixture.EnsureString(source,changes,"[package data selection]"),3055,3,3055,7);
        changes[package.Resource]=NativePvfFixture.AppendIntegerSection(script,NativePvfFixture.EnsureString(source,changes,"[/package data selection]"));
        string fixture=Path.Combine(directory,"package.pvf");
        NativePvfFixture.Write(source,fixture,changes);
        using var archive=new NativePvfArchive(fixture);
        var catalog=NativeCeraCatalog.For(archive);
        var price=catalog.Goods[good].Cera;
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var template=CharacterTemplates.Load(archive)[6];
        var buyer=store.Login("package-buyer",20,1);
        if(store.Create(buyer,"PackageBuyer"u8.ToArray(),template)!=0) throw new InvalidDataException("礼包夹具建角失败。");
        var role=store.Characters(buyer.Id).Single();
        store.CreditCeraWallet(buyer.Id,new(price),"package-credit","fixture");
        NativeCeraBuyRequest Order(ushort choice)=>new(0,0,[],[new(0,0,good,[],[new(packageId,0,choice)])]);
        var bad=store.BuyCeraItems(buyer.Id,role.Id,template,archive,Order(2),"package-bad");
        if (bad.Lines[0].Error==0 || bad.Wallet.Cera!=price) throw new InvalidDataException("礼包选择越界。");
        var bought=store.BuyCeraItems(buyer.Id,role.Id,template,archive,Order(1),"package-good");
        var line=bought.Lines.Single();
        if(line.Error!=0 || line.Group!=7 || !line.Outputs.Select(o=>o.ItemId).SequenceEqual(new[]{107500116,107510114,booster,3055}) ||
            line.Outputs[2].Count!=5 || line.Outputs[3].Count!=7 || bought.Wallet.Cera!=0)
            throw new InvalidDataException($"礼包应答或扣款异常：{line.Error}");
        var replay=store.BuyCeraItems(buyer.Id,role.Id,template,archive,Order(1),"package-good");
        var state=replay.Loaded.State;
        if(!replay.Replayed || !line.Outputs.SequenceEqual(replay.Lines.Single().Outputs) ||
            state.Items.Count(i=>i.Location=="avatar")!=2 || state.Items.Where(i=>i.ItemId==booster).Sum(i=>i.Count)!=5 ||
            !state.Items.Any(i=>i.ItemId==3055 && i.Count>=7) || state.Items.Any(i=>i.ItemId==packageId))
            throw new InvalidDataException("礼包发货或幂等回执错误。");
        Console.WriteLine("PASS package cart: original avatar bundle, modified fixed and selectable stacks, invalid choice and durable replay");
    }

    internal static async Task Avatars(NativePvfArchive source,string directory)
    {
        const int item=604580010;
        string script=NativeItemCatalog.For(source).Get(item).Resource;
        string fixture=Path.Combine(directory,"limited-avatar.pvf");
        NativePvfFixture.Write(source,fixture,new Dictionary<string,byte[]> {
            [script]=NativePvfFixture.ChangeAfter(source,script,"[avatar type select]",11,2)
        });
        using var archive=new NativePvfArchive(fixture);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var template=CharacterTemplates.Load(archive)[2];
        var buyer=store.Login("limited-avatar",20,1);
        if(store.Create(buyer,"LimitedSuit"u8.ToArray(),template)!=0) throw new InvalidDataException("时装测试建角失败。");
        var role=store.Characters(buyer.Id).Single();
        WorldState Load()=>store.LoadCharacter(buyer.Id,role.Id,template,archive).State;
        store.CreditCeraWallet(buyer.Id,new(27),"limited-avatar-credit","fixture");
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open(); using var sql=db.CreateCommand();
        sql.CommandText="""
            INSERT INTO limited_shop_manager(server_id,ipg_no,item_no,item_cnt,cera_price,avatar_period_type,total_cnt,start_time,end_time)
            VALUES(3,1234580,$item,2,27,3,1,$start,$end)
            """;
        sql.Parameters.AddWithValue("$item",item); sql.Parameters.AddWithValue("$start",now-60);
        sql.Parameters.AddWithValue("$end",now+600); sql.ExecuteNonQuery();
        var state=Load(); var inventory=state.Items.ToList();
        sql.Parameters.AddWithValue("$role",role.Id);
        sql.CommandText="INSERT INTO avatar_item_ids(character_id) VALUES($role) RETURNING ui_id";
        for(int slot=0;slot<104;slot++)
        {
            int key=Convert.ToInt32(sql.ExecuteScalar());
            inventory.Add(new WorldItem("avatar",slot,item,1,0) {AdditionalInfo=key,Avatar=new(0,new byte[30],0,false)});
        }
        sql.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$role";
        sql.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(state with {Items=inventory.ToArray()}));
        sql.ExecuteNonQuery();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        await using var peer=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await peer.Login(buyer.Login); await peer.Select();
        using var w=new PacketWriter();w.U32(1234580);w.Byte(2);w.Byte(0);w.Byte(0);
        var order=peer.Encode(252,w.ToArray());
        sql.CommandText="CREATE TRIGGER fail_limited_avatar BEFORE UPDATE ON limited_shop_manager BEGIN SELECT RAISE(ABORT,'fixture'); END"; sql.ExecuteNonQuery();
        await peer.Write(order);
        if((await peer.ReadUntil(1,252)).Body[0]!=0 || Load().Items.Count(i=>i.Location=="avatar")!=104 ||
            store.MailPage(buyer.Id,role.Id,now,new(),false).Rows.Count!=0) throw new InvalidDataException("限量时装未回滚。");
        sql.CommandText="DROP TRIGGER fail_limited_avatar";sql.ExecuteNonQuery();
        await peer.Write(order);
        if((await peer.ReadUntil(1,64)).Body[0]!=1) throw new InvalidDataException("限量时装购买失败。");
        var worn=Load().Items.Single(i=>i.Location=="avatar" && i.Slot==104);
        var mailed=store.MailPage(buyer.Id,role.Id,now+30,new(),false).Rows.Single().Item;
        if(worn.Avatar==null || mailed?.Avatar==null || mailed.Location!="avatar" || worn.ItemId!=item || mailed.ItemId!=item ||
            worn.AdditionalInfo==mailed.AdditionalInfo || worn.Avatar.ExpiresUtc<now+2*86400 ||
            worn.Avatar.ExpiresUtc>now+2*86400+60 || mailed.Avatar.ExpiresUtc!=worn.Avatar.ExpiresUtc ||
            store.GetCeraWallet(buyer.Id).Cera!=0) throw new InvalidDataException("限量时装档期、实例或邮寄错误。");
        Console.WriteLine("PASS limited avatar: database price, changed PVF expiry, two unique instances, last slot and overflow mail with rollback");
    }

    internal static async Task Run(NativePvfArchive archive,string directory)
    {
        string path=Path.Combine(directory,"native85.db");
        var store=new LocalStore(path);
        var template=CharacterTemplates.Load(archive)[6];
        var buyer=store.Login("limited-first",20,0); var other=store.Login("limited-second",20,1);
        if(store.Create(buyer,"FirstBuyer"u8.ToArray(),template)!=0 || store.Create(other,"LastBuyer"u8.ToArray(),template)!=0)
            throw new InvalidDataException("limited shop fixture");
        var role=store.Characters(buyer.Id).Single();
        store.CreditCeraWallet(buyer.Id,new(23),"edition-credit","fixture");
        store.PickupMonsterGold(buyer.Id,role.Id,template,archive,13);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=path }.ToString());
        db.Open(); using var sql=db.CreateCommand();
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        sql.CommandText="""
            INSERT INTO limited_shop_manager(server_id,ipg_no,item_no,item_cnt,cera_price,gold_price,total_cnt,start_time,end_time)
            VALUES(3,1234567,3055,4,23,13,1,$start,$end)
            """;
        sql.Parameters.AddWithValue("$start",now-20); sql.Parameters.AddWithValue("$end",now+600); sql.ExecuteNonQuery();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log=File.CreateText(Path.Combine(directory,"limited-shop-session.log")); log.AutoFlush=true;
        await using var host=new ServerHost(archive,directory,log);
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(buyer.Login); await client.Select();
        var notice=client.Seen.LastOrDefault(p=>p.Class==0 && p.Id==225) ?? await client.ReadUntil(0,225);
        var r=new PacketReader(notice.Body);
        if(r.Byte()!=0 || r.Byte()!=1 || r.U32()!=1234567 || r.I32()!=3055 || r.I32()!=4 || r.Byte()!=0 ||
            r.I32()!=23 || r.I32()!=13 || r.I32()!=0 || r.I32()!=1) throw new InvalidDataException("limited offer fields");
        using var w=new PacketWriter();w.U32(1234567);w.Zeros(3);
        var order=client.Encode(252,w.ToArray());
        sql.CommandText="CREATE TRIGGER stop_stock BEFORE UPDATE ON limited_shop_manager BEGIN SELECT RAISE(ABORT,'fixture'); END"; sql.ExecuteNonQuery();
        await client.Write(order);
        if((await client.ReadUntil(1,252)).Body[0]!=0 || store.GetCeraWallet(buyer.Id).Cera!=23) throw new InvalidDataException("stock rollback");
        sql.CommandText="DROP TRIGGER stop_stock";sql.ExecuteNonQuery();
        await client.Write(order);
        var bought=new PacketReader((await client.ReadUntil(1,64)).Body);
        if(bought.Byte()!=1 || bought.Byte()!=0 || bought.I32()!=-1 || bought.U32()!=1234567) throw new InvalidDataException("limited purchase receipt");
        await using var peer=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await peer.Login(other.Login);await peer.Select();
        await peer.Send(252,w.ToArray());
        if(!(await peer.ReadUntil(1,252)).Body.AsSpan().StartsWith(new byte[]{0,95})) throw new InvalidDataException("sold out");
        var state=store.LoadCharacter(buyer.Id,role.Id,template,archive).State;
        if(store.GetCeraWallet(buyer.Id).Cera!=0 || !state.Items.Any(i=>i.ItemId==3055 && i.Count>=4))
            throw new InvalidDataException("limited purchase balances");
        Console.WriteLine("PASS limited edition: original DB rows, selection listing, transactional stock rollback, same-frame retry, buyer receipt and second-account sellout");
    }
}
