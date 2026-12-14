using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeTitleBookSelfTest
{
    internal static async Task Disguise(NativePvfArchive archive,string directory)
    {
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("town-disguise",20,1); var guest=store.Login("town-viewer",20,0);
        var template=CharacterTemplates.Load(archive)[5];
        if(store.Create(account,"Changer"u8.ToArray(),template)!=0 || store.Create(guest,"Watcher"u8.ToArray(),template)!=0)
            throw new InvalidDataException("disguise fixture");
        var role=store.Characters(account.Id).Single();
        var loaded=store.LoadCharacter(account.Id,role.Id,template,archive);
        var cos=NativeItemCatalog.For(archive).Get(7457);
        var ticket=store.PickupMonsterStackable(account.Id,role.Id,template,archive,NativeItemFactory.Standalone.CreateDefault(cos,2,0));
        if(ticket.Error!=0) throw new InvalidDataException("GCA costume fixture");
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        int offset=WorldPackets.Minimum(loaded,1,channel,account).Length-30;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var log=File.CreateText(Path.Combine(directory,"disguise-session.log"));log.AutoFlush=true;
        await using var host=new ServerHost(archive,directory,log);
        async Task<NativeNetworkRecoverySelfTest.Client> Connect(LocalAccount acc)
        {
            var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await client.Login(acc.Login); await client.Select(); return client;
        }
        async Task Read(NativeNetworkRecoverySelfTest.Client client,byte kind,ushort model)
        {
            byte[] b;
            do { b=(await client.ReadUntil(0,2)).Body; } while(b[0]!=0);
            if(b[offset]!=kind || BitConverter.ToUInt16(b,offset+1)!=model)
                throw new InvalidDataException("disguise appearance "+Convert.ToHexString(b.AsSpan(offset,3)));
        }
        await using var watcher=await Connect(guest);
        await using var actor=await Connect(account);
        await Read(watcher,0,0);
        using var use=new PacketWriter();
        use.U16((ushort)ticket.DestinationSlot);use.Byte(0);use.I32(1);use.I32(cos.Id);use.I32(0);
        var action=actor.Encode(44,use.ToArray());
        await actor.Write(action);
        if((await actor.ReadUntil(1,44)).Body[0]!=1) throw new InvalidDataException("GCA costume use");
        using var costume=new PacketWriter();costume.Byte(2);costume.U16(1);costume.I32(cos.Id);
        await actor.Send(211,costume.ToArray());await Read(actor,2,1);await Read(watcher,2,1);
        using var position=new PacketWriter();position.U16(220);position.U16(256);position.Byte(5);position.U16(100);
        await actor.Send(35,position.ToArray());await actor.Send(439,[]);await actor.ReadUntil(1,439);
        var moved=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        if(moved.X!=220 || moved.Y!=256 || moved.Direction!=5) throw new InvalidDataException("GCA costume movement");
        await actor.Write(action);
        if((await actor.ReadUntil(1,44)).Body[0]!=0 ||
            store.LoadCharacter(account.Id,role.Id,template,archive).State.Items.Single(i=>i.ItemId==cos.Id).Count!=1)
            throw new InvalidDataException("GCA costume replay consumed the next item");
        await actor.Send(212,[]);await Read(actor,0,0);await Read(watcher,0,0);
        using var w=new PacketWriter(); w.Byte(1); w.U16(311);
        await actor.Send(211,w.ToArray()); await Read(actor,1,311); await Read(watcher,1,311);
        await actor.Send(211,w.ToArray());
        if ((await actor.ReadUntil(1,211)).Body[1]!=18) throw new InvalidDataException("duplicate disguise");
        await actor.Send(212,[]); await Read(actor,0,0); await Read(watcher,0,0);
        using var extended=new PacketWriter(); extended.Byte(3); extended.U16(123); extended.I32(26710);
        await actor.Send(211,extended.ToArray()); await Read(actor,3,123); await Read(watcher,3,123);
        await actor.Send(212,[]); await Read(actor,0,0);
        await actor.Send(212,[]); if ((await actor.ReadUntil(1,212)).Body[1]!=3) throw new InvalidDataException("idle disguise cancel");
        Console.WriteLine("PASS town disguise: short and extended sender, same-channel appearance, repeated request, cancellation and stale cancel");
    }

    internal static async Task Clone(NativePvfArchive archive,string directory)
    {
        const int titleId = 26710;
        string path = Path.Combine(directory,"native85.db");
        var store = new LocalStore(path);
        var owner = store.Login("clone-owner",20,1);
        var peer = store.Login("clone-view",20,0);
        var template = CharacterTemplates.Load(archive)[2];
        if (store.Create(owner,"TitleOwner"u8.ToArray(),template)!=0 || store.Create(peer,"Viewer"u8.ToArray(),template)!=0)
            throw new InvalidDataException("clone title fixture");
        var role = store.Characters(owner.Id).Single();
        var initial = store.LoadCharacter(owner.Id,role.Id,template,archive).State;
        var title = NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(titleId),1,3);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=path }.ToString());
        db.Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(initial with { BookTitles=[new(4,3,title)] }));
        cmd.Parameters.AddWithValue("$id",role.Id); cmd.ExecuteNonQuery();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host = new ServerHost(archive,directory,TextWriter.Null);
        var channel = ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        async Task<NativeNetworkRecoverySelfTest.Client> Connect(LocalAccount acc)
        {
            var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await client.Login(acc.Login); await client.Select(); return client;
        }
        async Task Select(NativeNetworkRecoverySelfTest.Client client,int id,bool success)
        {
            using var w = new PacketWriter(); w.I32(id); await client.Send(562,w.ToArray());
            var r = new PacketReader((await client.ReadUntil(1,562)).Body);
            if (success ? r.Byte()!=1 || r.I32()!=id : r.Byte()!=0 || r.Byte()!=1)
                throw new InvalidDataException("clone title command response");
        }
        await using var viewer = await Connect(peer);
        await using (var client = await Connect(owner))
        {
            await Select(viewer,titleId,false);
            await Select(client,titleId,true);
            var own = (await client.ReadUntil(0,2)).Body;
            byte[] other;
            do { other=(await viewer.ReadUntil(0,2)).Body; } while(other[0]!=1);
            // Different connections can have different transport padding after the detail body.
            int offset = 16+initial.Stats.Length+34*initial.Items.Count(i=>i.Location=="equipment");
            if (BitConverter.ToInt32(own,offset)!=titleId || BitConverter.ToInt32(other,offset)!=titleId)
                throw new InvalidDataException("clone title appearance");
        }
        await using var again = await Connect(owner);
        var expanded = again.Seen.Single(p=>p.Class==0 && p.Id==339).Body;
        if (expanded[3]!=0 || new[]{4,10,16}.Any(offset=>BitConverter.ToInt32(expanded,offset)!=titleId))
            throw new InvalidDataException("reserve equipment lists reset the restored clone title");
        await Select(again,titleId,false);
        var saved = store.LoadCharacter(owner.Id,role.Id,template,archive).State;
        if (saved.VisibleCloneTitle(archive)!=titleId || (saved with { BookTitles=[] }).VisibleCloneTitle(archive)!=0)
            throw new InvalidDataException("clone title ownership");
        await Select(again,0,true);
        if (store.LoadCharacter(owner.Id,role.Id,template,archive).State.CloneTitle!=0)
            throw new InvalidDataException("clone title clear");
        Console.WriteLine("PASS clone title: owned book title, other character refused, full appearance on both clients, relog and clear");
    }

    internal static async Task Run(NativePvfArchive archive,string directory)
    {
        const int id = 26710;
        var catalog = NativeItemCatalog.For(archive);
        var title = NativeItemFactory.Standalone.CreateDefault(catalog.Get(id),1,9);
        var book = new NativeTitleBook(archive);
        var locked = book.Find(id) ?? throw new InvalidDataException("原版事件称号缺少页签。");
        var fit = (Category: locked.Category, Slot: Enumerable.Range(0,40).First(s =>
            book.At(locked.Category,s)?.Condition == -1 && !book.Locked(locked.Category,s)));
        var store = new LocalStore(Path.Combine(directory,"native85.db"));
        var account = store.Login("title-book",20,1);
        var template = CharacterTemplates.Load(archive)[11];
        if (store.Create(account,"Titles"u8.ToArray(),template) != 0) throw new InvalidDataException("title fixture");
        var role = store.Characters(account.Id).Single();
        var loaded = store.LoadCharacter(account.Id,role.Id,template,archive);
        var quest = NativeQuestCatalog.Load(archive).Find(9)!;
        var flags = loaded.State.ClearedQuests.ToArray();
        foreach (var group in quest.Prerequisites)
            foreach (int dependency in group) flags[dependency] = 1;
        loaded = loaded with { State = loaded.State with { ClearedQuests = flags } };
        if (!LocalStore.TryInsertPreparedItems(loaded.State,[title],catalog,out var inserted)) throw new InvalidDataException("title seed");
        int slot = inserted.Changed.Single().Slot;
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=Path.Combine(directory,"native85.db")}.ToString()))
        {
            db.Open(); using var tx = db.BeginTransaction(); using var sql = db.CreateCommand(); sql.Transaction=tx;
            sql.CommandText = """
                UPDATE characters SET level=70 WHERE id=$role;
                UPDATE character_world_state SET document=$json WHERE character_id=$role;
                INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($role,'main',$slot,$item,1)
                """;
            sql.Parameters.AddWithValue("$role",role.Id); sql.Parameters.AddWithValue("$json",System.Text.Json.JsonSerializer.Serialize(inserted.State));
            sql.Parameters.AddWithValue("$slot",slot); sql.Parameters.AddWithValue("$item",id); sql.ExecuteNonQuery(); tx.Commit();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter(); await using var host = new ServerHost(archive,directory,log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        byte[] Move(int space,int inventorySlot,int? bookSlot=null)
        {
            using var w = new PacketWriter(); w.I32(space); w.I32(inventorySlot); w.I32(id); w.I32(fit.Category); w.I32(bookSlot ?? fit.Slot);
            return w.ToArray();
        }
        await using (var first = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            await first.Login(account.Login); await first.Select();
            await first.Send(409,Move(0,slot,locked.Slot));
            if ((await first.ReadUntil(1,409)).Body[1] != 12) throw new InvalidDataException("锁定区域未拒绝。");
            await first.Send(409,Move(0,slot));
            var reply = (await first.ReadUntil(1,409)).Body;
            if (reply[0] != 1) throw new InvalidDataException("称号存入失败 "+Convert.ToHexString(reply));
            if (store.LoadCharacter(account.Id,role.Id,template,archive).State.BookTitles.Single().Item.Identity != title.Identity)
                throw new InvalidDataException("称号实例未持久化。");
            await first.Send(409,Move(0,slot));
            if ((await first.ReadUntil(1,409)).Body[0] != 0) throw new InvalidDataException("重复存入。");
        }
        await using var second = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await second.Login(account.Login); await second.Select();
        for (int tab = 0; tab <= fit.Category; tab++)
        {
            var r = new PacketReader((await second.ReadUntil(0,357)).Body);
            if (r.Byte()!=0 || r.U16()!=0 || r.I32()!=tab) throw new InvalidDataException("称号簿页头异常。");
            if (tab==fit.Category && (r.I32()!=1 || r.U16()!=fit.Slot || r.I32()!=id)) throw new InvalidDataException("重登称号丢失。");
        }
        await second.Send(410,Move(0,0));
        if ((await second.ReadUntil(1,410)).Body[0]!=1) throw new InvalidDataException("背包取回失败。");
        var state=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        if (state.BookTitles.Length!=0 || state.Items.Single(i=>i.ItemId==id).Identity!=title.Identity) throw new InvalidDataException("称号归属错误。");
        for (int i=0;i<quest.Conditions.Length;i+=2)
        {
            int material=quest.Conditions[i];
            var item=catalog.Get(material);
            if (store.PickupMonsterStackable(account.Id,role.Id,template,archive,
                new WorldItem("ground",0,material,quest.Conditions[i+1],0,true,item.StackLimit)).Error!=0)
                throw new InvalidDataException("称号任务材料写入失败。");
        }
        await second.Send(31,[31,0,9,0]); if ((await second.ReadUntil(1,31)).Body[0]!=1) throw new InvalidDataException("未接受称号任务。");
        await second.Send(33,[33,0,9,0,0]); await second.ReadUntil(1,33);
        await second.Send(34,[34,0,9,0,255,255,1,0]);
        if ((await second.ReadUntil(1,34)).Body[0]!=1) throw new InvalidDataException("称号任务交付失败。"+log);
        var award = store.LoadCharacter(account.Id,role.Id,template,archive).State.BookTitles.Single();
        if (award.Item.ItemId!=quest.RewardData[0] || book.Find(award.Item.ItemId)!=(award.Category,award.Slot))
            throw new InvalidDataException("任务称号未落入配置格。");
        Console.WriteLine("PASS title book native event slot, transfer, duplicate rejection, relog list and original item returned");
    }
}
