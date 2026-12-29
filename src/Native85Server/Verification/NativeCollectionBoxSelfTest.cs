using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeCollectionBoxSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string boxPath="localization/collectbox/collectboxinfo.etc";
        const string extensionPath="stackable/arad/cash/2013_sao/10088964.stk";
        uint now=(uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var bytes=NativePvfFixture.ChangeAfter(source,boxPath,"[base expiration date]",1,now+86400);
        NativePvfFixture.ChangeAfter(source,boxPath,"[max expiration date]",1,now+7*86400,bytes);
        string pvf=Path.Combine(directory,"collect.pvf");
        var replacements=new Dictionary<string,byte[]> { [boxPath]=bytes };
        NativePvfFixture.AppendIntegerSetting(source,replacements,extensionPath,"[expiration date]",checked((int)now+7*86400));
        NativePvfFixture.Write(source,pvf,replacements);
        const int bead=10090334, extension=10088964;
        using(var actual=new NativePvfResources(source.Path,1))
        {
            var original=new LocalStore(Path.Combine(directory,"actual.db"));
            var owner=original.Login("original",20,1);
            var job=actual.Templates[0];
            if(original.Create(owner,"OriginalBox"u8.ToArray(),job)!=0) throw new InvalidDataException("原包收集箱建角失败。");
            var collector=original.Characters(owner.Id).Single();
            var ticket=NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(source).Get(extension),1,0);
            var added=original.PickupMonsterStackable(owner.Id,collector.Id,job,source,ticket with {Location="ground"});
            if(added.Error!=0) throw new InvalidDataException($"原包延长券入包失败 {added.Error}");
            var request=new CollectionBoxRequest(1,0,(ushort)added.DestinationSlot,extension);
            var result=original.ChangeCollectionBox(collector,actual,CommandType.ENUM_CMDPACKET_EXTEND_COLLECTBOX_EXPIRY_DATE,request,now);
            var reload=original.LoadCharacter(owner.Id,collector.Id,job,source).State;
            if(result.Error!=0 || reload.CollectionBoxes[1].Expiry!=actual.CollectionBox.BaseExpiry+86400 ||
                reload.Items.Any(i=>i.ItemId==extension)) throw new InvalidDataException($"原包收集箱延长错误 {result.Error}");
            Console.WriteLine("PASS current PVF extension +86400 and debit on reload");
            var second=original.PickupMonsterStackable(owner.Id,collector.Id,job,source,ticket with {Location="ground",Count=2});
            if(second.Error!=0) throw new InvalidDataException($"到期测试发券失败 {second.Error}");
            var renew=request with {Slot=(ushort)second.DestinationSlot};
            var cutoff=actual.CollectionBox.MaximumExpiry;
            var refused=original.ChangeCollectionBox(collector,actual,CommandType.ENUM_CMDPACKET_EXTEND_COLLECTBOX_EXPIRY_DATE,renew,cutoff);
            var unchanged=original.LoadCharacter(owner.Id,collector.Id,job,source).State;
            if(refused.Error!=18 || unchanged.CollectionBoxes[1].Expiry!=reload.CollectionBoxes[1].Expiry ||
                unchanged.Items.Single(i=>i.ItemId==extension).Count!=2)
                throw new InvalidDataException($"收集箱到达最晚可用日不应扣有限期券，实际错误码 {refused.Error}");
            long late=reload.CollectionBoxes[1].Expiry+2*86400;
            var resumed=original.ChangeCollectionBox(collector,actual,CommandType.ENUM_CMDPACKET_EXTEND_COLLECTBOX_EXPIRY_DATE,renew,late);
            var reopened=original.LoadCharacter(owner.Id,collector.Id,job,source).State;
            long remaining=reopened.CollectionBoxes[1].Expiry-late;
            if(resumed.Error!=0 || remaining!=86400 || reopened.Items.Single(i=>i.ItemId==extension).Count!=1 ||
                BitConverter.ToInt32(actual.CollectionBox.Packet(reopened.CollectionBoxes[1],late),2)!=86400)
                throw new InvalidDataException($"收集箱过期两天后应扣一券恢复 86400 秒，实际 {remaining} 秒，错误码 {resumed.Error}");
            var liveDir=Directory.CreateDirectory(Path.Combine(directory,"original-wire")).FullName;
            string dbPath=Path.Combine(liveDir,"native85.db");
            var clock=new NativeNetworkRecoverySelfTest.ManualTime(now*1000L);
            var live=new LocalStore(dbPath,clock);
            var player=live.Login("box-wire",20,1);
            if(live.Create(player,"BoxWire"u8.ToArray(),job)!=0) throw new InvalidDataException("原包续期网络夹具建角失败");
            var hero=live.Characters(player.Id).Single();
            var coupons=live.PickupMonsterStackable(player.Id,hero.Id,job,source,ticket with {Location="ground",Count=4});
            if(coupons.Error!=0) throw new InvalidDataException($"原包叠放延长券失败 {coupons.Error}");
            var fields=Request(checked((ushort)coupons.DestinationSlot),extension);
            WorldState Load()=>live.LoadCharacter(player.Id,hero.Id,job,source).State;
            using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(1));
            using var trace=new StringWriter();
            await using var server=new ServerHost(source,liveDir,trace,clock);
            async Task CheckTime(NativeNetworkRecoverySelfTest.Client peer,long expected)
            {
                var data=new PacketReader((await peer.ReadUntil(0,674)).Body);
                if(data.Byte()!=1 || data.Byte()!=1 || data.I32()!=expected-now || data.Byte()!=0 || data.Byte()!=0)
                    throw new InvalidDataException($"原包 NOTI674 应显示到期时间 {expected}");
                data.EndWithCipherTail();
            }
            long expiry=actual.CollectionBox.BaseExpiry;
            for(int i=0;i<2;i++)
            {
                await using var peer=await NativeNetworkRecoverySelfTest.Client.Connect(server,actual.Channels.Single(c=>c.ChannelId==11),limit.Token);
                await peer.Login(player.Login);await peer.Select();await CheckTime(peer,expiry);
                var frame=peer.Encode(693,fields);
                await peer.Write(frame);
                var answer=(await peer.ReadUntil(1,693)).Body;
                if(answer[0]!=1 || answer[1]!=1 || BitConverter.ToInt32(answer,2)!=extension)
                    throw new InvalidDataException($"原包续期失败 {Convert.ToHexString(answer)}");
                expiry+=86400;
                await CheckTime(peer,expiry);
                await peer.Write(frame);
                if((await peer.ReadUntil(1,693)).Body[0]!=0) throw new InvalidDataException("重放延长券请求未拒绝");
                var snapshot=Load();
                if(snapshot.CollectionBoxes[1].Expiry!=expiry || snapshot.Items.Single(i=>i.ItemId==extension).Count!=3-i)
                    throw new InvalidDataException("原包续期时间或扣券数不一致");
            }
            using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=dbPath}.ToString()))
            {
                db.Open();using var seed=db.CreateCommand();
                seed.CommandText="UPDATE character_world_state SET document=json_set(document,'$.CollectionBoxes.1.Expiry',$expiry) WHERE character_id=$id";
                seed.Parameters.AddWithValue("$expiry",actual.CollectionBox.MaximumExpiry-1);
                seed.Parameters.AddWithValue("$id",hero.Id);seed.ExecuteNonQuery();
            }
            var extend=CommandType.ENUM_CMDPACKET_EXTEND_COLLECTBOX_EXPIRY_DATE;
            var last=new CollectionBoxRequest(1,0,(ushort)coupons.DestinationSlot,extension);
            if(live.ChangeCollectionBox(hero,actual,extend,last,now).Error!=0 ||
                live.ChangeCollectionBox(hero,actual,extend,last,now).Error!=18 ||
                Load().CollectionBoxes[1].Expiry!=actual.CollectionBox.MaximumExpiry ||
                Load().Items.Single(i=>i.ItemId==extension).Count!=1)
                throw new InvalidDataException("续期超过最大期限或满期后仍然扣券");
            Console.WriteLine("PASS original 693/674: two extensions, reconnect, duplicate refusal and maximum expiry");
            using var oldDb=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=dbPath}.ToString());
            oldDb.Open();
            using var old=oldDb.CreateCommand();
            old.CommandText="UPDATE character_world_state SET document=json_set(document,'$.CollectionBoxes.1.Expiry',$expiry) WHERE character_id=$id";
            old.Parameters.AddWithValue("$id",hero.Id);
            var date=old.Parameters.Add("$expiry",Microsoft.Data.Sqlite.SqliteType.Integer);
            foreach(long stale in new[]{actual.CollectionBox.BaseExpiry-1,actual.CollectionBox.MaximumExpiry+1})
            {
                date.Value=stale;
                if(old.ExecuteNonQuery()!=1) throw new InvalidDataException("收集箱跨版本夹具未写入");
                if(live.ChangeCollectionBox(hero,actual,extend,last,now).Error!=1 ||
                    Load().CollectionBoxes[1].Expiry!=stale || Load().Items.Single(i=>i.ItemId==extension).Count!=1)
                    throw new InvalidDataException($"收集箱旧期限 {stale} 超出当前 PVF 窗口，错误接受续期或改写库存");
                await using var peer=await NativeNetworkRecoverySelfTest.Client.Connect(server,actual.Channels.Single(c=>c.ChannelId==11),limit.Token);
                await peer.Login(player.Login);await peer.Select();
                await peer.Send(693,fields);await peer.Send(439,[]);await peer.ReadUntil(1,439);
                if(peer.Seen.Any(p=>p.Class==0 && p.Id==674) ||
                    !peer.Seen.Single(p=>p.Class==1 && p.Id==693).Body.AsSpan().StartsWith(new byte[]{0,1}))
                    throw new InvalidDataException("收集箱跨版本选角发送了虚假期限或未拒绝续期");
            }
            date.Value=actual.CollectionBox.BaseExpiry;
            old.ExecuteNonQuery();
            if(live.ChangeCollectionBox(hero,actual,extend,last,now).Error!=0 ||
                Load().CollectionBoxes[1].Expiry!=actual.CollectionBox.BaseExpiry+86400 || Load().Items.Any(i=>i.ItemId==extension))
                throw new InvalidDataException("恢复有效收集箱期限后续期失败");
            Console.WriteLine("PASS collect box: reject out-of-window saves without debit or fabricated date, resume on valid expiry");
        }
        using var archive=new NativePvfArchive(pvf);
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("box",20,1);
        var template=CharacterTemplates.Load(archive)[0];
        if(store.Create(account,"Collector"u8.ToArray(),template)!=0) throw new InvalidDataException("收集箱夹具失败。");
        var role=store.Characters(account.Id).Single();var catalog=NativeItemCatalog.For(archive);
        ushort Grant(int id,int count)
        {
            var item=NativeItemFactory.Standalone.CreateDefault(catalog.Get(id),count,0) with { Location="ground" };
            var pickup=store.PickupMonsterStackable(account.Id,role.Id,template,archive,item);
            if(pickup.Error!=0)throw new InvalidDataException($"收集箱物品未入包 {id}/{pickup.Error}。");
            return (ushort)pickup.DestinationSlot;
        }
        ushort beadSlot=Grant(bead,2), extensionSlot=Grant(extension,1);
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        static byte[] Request(ushort slot,int item)
        {
            using var w=new PacketWriter();w.Byte(1);w.Byte(0);w.U16(slot);w.I32(item);return w.ToArray();
        }
        await using(var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            await client.Login(account.Login);await client.Select();await client.ReadUntil(0,674);
            await client.Send(690,[1]);await client.ReadUntil(1,690);await client.ReadUntil(0,674);
            await client.Send(691,Request(beadSlot,bead));
            if((await client.ReadUntil(1,691)).Body[0]!=1) throw new InvalidDataException("宝珠登记失败。");
            var state=new PacketReader((await client.ReadUntil(0,674)).Body);
            if(state.Byte()!=1 || state.Byte()!=1 || state.I32()<86300 || state.Byte()!=0 || state.Byte()!=1 || state.I32()!=bead)
                throw new InvalidDataException("收集箱入库回执错误。");
            await client.Send(691,Request(beadSlot,bead));
            if(!(await client.ReadUntil(1,691)).Body.AsSpan().StartsWith(new byte[] {0,18})) throw new InvalidDataException("重复珠未被拒绝。");
            await client.Send(693,Request(extensionSlot,extension));
            var receipt=new PacketReader((await client.ReadUntil(1,693)).Body);
            if(receipt.Byte()!=1 || receipt.Byte()!=1 || receipt.I32()!=extension) throw new InvalidDataException("延长宝箱期限失败。");
            receipt.EndWithCipherTail();
            var refresh=new PacketReader((await client.ReadUntil(0,674)).Body);
            if(refresh.Byte()!=1 || refresh.Byte()!=1 || refresh.I32() is <172700 or >172800 || refresh.Byte()!=0 ||
                refresh.Byte()!=1 || refresh.I32()!=bead) throw new InvalidDataException("续期后即时通知不符。");
        }
        await using var again=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await again.Login(account.Login);await again.Select();var reconnect=new PacketReader((await again.ReadUntil(0,674)).Body);
        reconnect.Byte();reconnect.Byte();if(reconnect.I32()<172700 || reconnect.Byte()!=0 || reconnect.Byte()!=1 || reconnect.I32()!=bead)
            throw new InvalidDataException("重登未恢复收集箱。");
        using var take=new PacketWriter();take.Byte(1);take.I32(bead);
        await again.Send(692,take.ToArray());
        if((await again.ReadUntil(1,692)).Body[0]!=1)throw new InvalidDataException("收集箱取回失败。");
        await again.Send(692,take.ToArray());
        if(!(await again.ReadUntil(1,692)).Body.AsSpan().StartsWith(new byte[]{0,21}))throw new InvalidDataException("重复取回。");
        var saved=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        if(saved.Items.Where(i=>i.ItemId==bead).Sum(i=>i.Count)!=2 || saved.Items.Any(i=>i.ItemId==extension) ||
            saved.CollectionBoxes[1].Beads.Length!=0) throw new InvalidDataException("收集箱库存不一致。");
        using var expiring=new NativePvfResources(pvf,1);
        var validUntil=now+7L*86400;
        var another=new CollectionBoxRequest(1,0,Grant(extension,1),extension);
        var cmd=CommandType.ENUM_CMDPACKET_EXTEND_COLLECTBOX_EXPIRY_DATE;
        if(store.ChangeCollectionBox(role,expiring,cmd,another,validUntil).Error!=21)
            throw new InvalidDataException("到期延长券未拒绝。");
        var beforeDeadline=store.ChangeCollectionBox(role,expiring,cmd,another,validUntil-1);
        if(beforeDeadline.Error!=0) throw new InvalidDataException($"到期前一秒误拒延长券 {beforeDeadline.Error}");
        var limited=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        if(limited.CollectionBoxes[1].Expiry!=validUntil || limited.Items.Any(i=>i.ItemId==extension) ||
            BitConverter.ToInt32(expiring.CollectionBox.Packet(limited.CollectionBoxes[1],validUntil-1),2)!=1)
            throw new InvalidDataException("收集箱过期后续期未按 PVF 最晚日期截断至剩余一秒");
        Console.WriteLine("PASS expired box: 86400 seconds restored, bounded at one remaining second");
        Console.WriteLine("PASS collection box select, add, duplicate, PVF extension window, relog and return to inventory");
    }
}
