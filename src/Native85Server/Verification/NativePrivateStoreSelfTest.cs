using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativePrivateStoreSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        using var settings = new NativePvfResources(source.Path, 1);
        var template = settings.Templates[0];
        var dbPath = Path.Combine(directory, "native85.db");
        var store = new LocalStore(dbPath);
        var seller = store.Login("stall-seller", 20, 1);
        if (store.Create(seller, "Market"u8.ToArray(), template) != 0) throw new InvalidDataException("stall fixture");
        var role = store.Characters(seller.Id).Single();
        store.LoadCharacter(seller.Id, role.Id, template, settings.Archive);
        store.SetTutorialFlag(seller.Id, role.Id, 31);
        var definition = NativeItemCatalog.For(settings.Archive).Get(2600471);
        var grant = store.PickupMonsterStackable(seller.Id, role.Id, template, settings.Archive,
            new WorldItem("ground", 0, definition.Id, 1, 0, true, definition.StackLimit));
        var doll = grant.Loaded.State.Items.Single(i => i.ItemId == definition.Id);
        var materials = store.PickupMonsterStackable(seller.Id, role.Id, template, settings.Archive,
            new WorldItem("ground", 0, 3055, 5, 0, true, NativeItemCatalog.For(settings.Archive).Get(3055).StackLimit));
        var buyer = store.Login("stall-buyer",20,1);
        if (store.Create(buyer,"Buyer"u8.ToArray(), template) != 0) throw new InvalidDataException("buyer fixture");
        var customer = store.Characters(buyer.Id).Single();
        store.LoadCharacter(buyer.Id, customer.Id, template, settings.Archive);
        store.SetTutorialFlag(buyer.Id, customer.Id, 31);
        int balance = store.PickupMonsterGold(buyer.Id, customer.Id, template, settings.Archive, 200).Loaded.State.Money;
        var channel = settings.Channels.First(c => c.ChannelId == 11);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log = new StringWriter();
        await using var host = new ServerHost(settings.Archive, directory, log);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
        await client.Login(seller.Login); await client.Select();
        async Task Create(byte area, int x, int y, int slot, int error)
        {
            using var w = new PacketWriter(); w.Byte(1); w.Byte(area);
            w.U16((ushort)x); w.U16((ushort)y); w.U16((ushort)slot);
            await client.Send(85, w.ToArray());
            var answer = (await client.ReadUntil(1,85)).Body;
            if (answer[0] != (error == 0 ? 1 : 0) || error != 0 && answer[1] != error)
                throw new InvalidDataException($"摆摊验收期望 {error}，实际 {Convert.ToHexString(answer)}。{log}");
        }
        await Create(1, 200, 150, doll.Slot, 62);
        await client.Send(36, NativeTownDirectionWireSelfTest.Area(0,5));
        await client.Send(439, []); await client.ReadUntil(1,439);
        var positions = settings.TownTravel.Areas[(1,0)].ServerMap.NpcPositions;
        var npc = positions.First();
        await Create(0, npc.X, npc.Y, doll.Slot, 82);
        int x = Enumerable.Range(0, 2000).First(value => positions.All(n => Math.Abs(n.X - value) >= 80));
        await Create(0, x, npc.Y, ushort.MaxValue, 63);
        await Create(0, x, npc.Y, 300, 22);
        await Create(0, x, npc.Y, doll.Slot, 0);
        var notice = new PacketReader((await client.ReadUntil(0,78)).Body);
        ushort uid = notice.U16();
        if (notice.Byte() != 1 || notice.Byte() != 0 || notice.U16() != x || notice.U16() != npc.Y || notice.Byte() != 1)
            throw new InvalidDataException("摆摊位置广播。");
        await client.Send(86, []);
        if ((await client.ReadUntil(1,86)).Body[0] != 1 || new PacketReader((await client.ReadUntil(0,79)).Body).U16() != uid)
            throw new InvalidDataException("收摊广播。");
        if (store.LoadCharacter(seller.Id, role.Id, template, settings.Archive).State.Items.Single(i => i.ItemId == doll.ItemId).Count != doll.Count)
            throw new InvalidDataException("准备摆摊时误扣人偶。");
        await Create(0, x, npc.Y, doll.Slot, 0); await client.ReadUntil(0,78);
        using var display = new PacketWriter();
        display.Dstr("Market"u8.ToArray()); display.Byte(1); display.U16(0); display.I32(25); display.Byte(0);
        display.U16((ushort)materials.DestinationSlot); display.I32(3); display.U16((ushort)doll.Slot);
        await client.Send(87, display.ToArray());
        var response = (await client.ReadUntil(1,87)).Body;
        if (!response.AsSpan().StartsWith(new byte[] {1,1})) throw new InvalidDataException($"上架失败 {Convert.ToHexString(response)} {log}");
        var saved = store.LoadCharacter(seller.Id, role.Id, template, settings.Archive);
        if (saved.State.Items.Any(i => i.ItemId == doll.ItemId) || saved.State.Items.Single(i => i.ItemId == 3055).Count != 2)
            throw new InvalidDataException("上架扣除不一致。");
        await using var visitor = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
        await visitor.Login(buyer.Login); await visitor.Select();
        await visitor.Send(36, NativeTownDirectionWireSelfTest.Area(0,5));
        var objects = new PacketReader((await visitor.ReadUntil(0,202)).Body);
        if (objects.Byte() != 1 || objects.Byte() != 1 || objects.U16() != uid ||
            !objects.Dstr(40).SequenceEqual("Market"u8) || objects.Byte() != 1) throw new InvalidDataException("后来入场的买家看不到摊位。");
        await visitor.Send(83, [(byte)uid, (byte)(uid >> 8)]);
        var list = new PacketReader((await visitor.ReadUntil(1,83)).Body);
        if (list.Byte() != 1 || list.U16() != uid || list.Byte() != 1 || list.U16() != 0 || list.I32() != 25
            || list.I32() != 3055 || list.I32() != 3) throw new InvalidDataException("实际货架数量或价格异常。");
        await visitor.Send(402,[0,0,2,0,0,0]);
        if ((await visitor.ReadUntil(1,402)).Body[0] != 1) throw new InvalidDataException("验价失败。");
        var frame = visitor.Encode(82,[0,0,2,0,0,0]);
        await visitor.Write(frame);
        var paid = new PacketReader((await visitor.ReadUntil(1,82)).Body);
        if (paid.Byte() != 1 || paid.I32() != balance - 50) throw new InvalidDataException("摊位支付失败。"+log);
        await visitor.Write(frame); await visitor.Send(439, []); await visitor.ReadUntil(1,439);
        if (store.StoreGoodsList(role.Id).Single().Item.Count != 1 ||
            store.LoadCharacter(buyer.Id,customer.Id,template,settings.Archive).State.Items.Single(i => i.ItemId == 3055).Count != 2)
            throw new InvalidDataException("买入后重放数量异常。");
        await client.Send(86, []); await client.ReadUntil(1,86);
        using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = dbPath }.ToString());
        db.Open(); using var query = db.CreateCommand();
        query.CommandText = "SELECT count(*) FROM native_mail WHERE receiver_id=$role AND json_extract(item,'$.ItemId')=3055 AND json_extract(item,'$.Count')=1";
        query.Parameters.AddWithValue("$role", role.Id);
        if ((long)query.ExecuteScalar()! != 1 || store.RecallStoreGoods(role.Id)) throw new InvalidDataException("收摊邮件与托管数量不一致。");
        query.CommandText = "SELECT count(*) FROM native_mail WHERE receiver_id=$role AND money=48 AND item IS NULL";
        if ((long)query.ExecuteScalar()! != 1) throw new InvalidDataException("卖家货款邮件异常。");
        Console.WriteLine("PASS durable listing, buyer preview and partial sale, commission, duplicate request and postal return");
        Console.WriteLine("PASS PVF stall doll, gate, NPC exclusion, create and remove broadcasts, retained doll");
        var travel=settings.TownTravel.Areas[(1,0)].ServerMap;
        var point = (from region in travel.VirtualAreas
                     from px in Enumerable.Range(region.Rectangle.X,region.Rectangle.Width)
                     let py = region.Rectangle.Y + region.Rectangle.Height/2
                     where px>=0 && py>=0 && travel.NpcPositions.All(n=>Math.Abs(px-n.X)>=80 || Math.Abs(py-n.Y)>=150)
                     select (X:(ushort)px,Y:(ushort)py)).First();
        using var position = new PacketWriter();
        position.U16(point.X); position.U16(point.Y); position.Byte(1); position.U16(0);
        await client.Send(35,position.ToArray());
        using var setupRoom = new PacketWriter(); setupRoom.U16(point.X); setupRoom.U16(point.Y);
        await client.Send(570,setupRoom.ToArray());
        var opened = (await client.ReadUntil(1,570)).Body;
        if (opened[0]!=1) throw new InvalidDataException("强化房建房失败 "+Convert.ToHexString(opened));
        var roomInfo = client.Seen.Last(p=>p.Class==0 && p.Id==508).Body;
        ushort roomId=BitConverter.ToUInt16(roomInfo), ownerUid=BitConverter.ToUInt16(roomInfo,3);
        using var joinRoom=new PacketWriter(); joinRoom.U16(roomId); joinRoom.U16(ownerUid);
        await visitor.Send(572,joinRoom.ToArray());
        if ((await visitor.ReadUntil(1,572)).Body[0]!=1) throw new InvalidDataException("加入强化房失败。");
        await client.ReadUntil(0,519);
        using var msg=new PacketWriter();msg.Dstr(System.Text.Encoding.Unicode.GetBytes("测试强化"));
        await client.Send(585,msg.ToArray());
        if (!(await visitor.ReadUntil(0,523)).Body.AsSpan().StartsWith(msg.ToArray())) throw new InvalidDataException("强化房留言不一致。");
        await visitor.Send(573,[]); await visitor.ReadUntil(1,573); await client.ReadUntil(0,520);
        await client.Send(571,[]);
        if ((await client.ReadUntil(1,571)).Body[0]!=1) throw new InvalidDataException("强化房未正常关闭。");
        Console.WriteLine("PASS town upgrade room: create at PVF coordinate, join, master message, leave and destroy");
        var now=DateTimeOffset.UtcNow;
        var permit=NativeCeraCatalog.For(source).Goods[31100];
        if(permit.Gold>0) store.PickupMonsterGold(seller.Id,role.Id,template,source,permit.Gold);
        var purchased=store.BuyCeraItems(seller.Id,role.Id,template,source,
            new(0,0,[],[new(0,0,permit.GoodsNo,[],[])]),"stall-permit",now);
        if(purchased.ActivatedContracts.SingleOrDefault()?.Type!=8)
            throw new InvalidDataException($"stall permit purchase {purchased.Lines.Single().Error}");
        await client.Send(7,[]);await client.ReadUntil(1,7);await client.Select();
        await client.Send(36,NativeTownDirectionWireSelfTest.Area(0,5));
        await client.Send(439,[]);await client.ReadUntil(1,439);
        await Create(0,x,npc.Y,ushort.MaxValue,0);
        if((await client.ReadUntil(0,78)).Body[8]!=0) throw new InvalidDataException("contract stall reported a doll");
        var stock=purchased.Loaded.State.Items.Single(i=>i.ItemId==3055);
        using var listing=new PacketWriter();
        listing.Dstr("Permit"u8.ToArray());listing.Byte(1);listing.U16(6);listing.I32(25);listing.Byte(0);
        listing.U16((ushort)stock.Slot);listing.I32(1);listing.U16(ushort.MaxValue);
        await client.Send(87,listing.ToArray());
        if(!(await client.ReadUntil(1,87)).Body.AsSpan().StartsWith(new byte[]{1,0}))
            throw new InvalidDataException("contract display expected success without doll");
        await client.Send(86,[]);await client.ReadUntil(1,86);
        if(store.LoadCharacter(seller.Id,role.Id,template,source).State.Items.Single(i=>i.ItemId==3055).Count!=stock.Count-1)
            throw new InvalidDataException("contract stall item debit");
        query.CommandText="UPDATE native_account_contracts SET start_utc=0,end_utc=1 WHERE account_id=$seller AND type=8";
        query.Parameters.AddWithValue("$seller",seller.Id);
        if(query.ExecuteNonQuery()!=1) throw new InvalidDataException("missing active permit");
        await Create(0,x,npc.Y,ushort.MaxValue,63);
        Console.WriteLine("PASS premium 8: purchase, reselection, personal stall, display, close, expiration");
    }
}
