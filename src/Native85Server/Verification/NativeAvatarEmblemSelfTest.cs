using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeAvatarEmblemSelfTest
{
    internal static async Task Disassemble(NativePvfArchive source,string directory)
    {
        const string rules="etc/disjoint.etc";
        const int skin=604580010, chosen=2559000;
        var item=NativeItemCatalog.For(source).Get(skin);
        var changes=new Dictionary<string,byte[]> {
            [rules]=NativePvfFixture.ChangeAfter(source,rules,"[avatar disjoint for parts info]",item.EquipmentSlot+1,chosen)
        };
        var booster=NativeItemCatalog.For(source).Get(chosen);
        var t=source.Tokens(booster.Resource);
        int first=NativePvfSections.FindUnique(t,booster.Resource,"[stackable]")+2;
        var data=source.Read(booster.Resource);
        int emblem=t[first].ScanInt(booster.Resource);
        for(int i=first;t[i].Type!=5;i+=3)
        {
            NativePvfFixture.ChangeToken(source,booster.Resource,t[i],(uint)emblem,data);
            NativePvfFixture.ChangeToken(source,booster.Resource,t[i+2],4,data);
        }
        changes[booster.Resource]=data;
        string pvf=Path.Combine(directory,"avatar-disjoint.pvf");
        NativePvfFixture.Write(source,pvf,changes);
        using var archive=new NativePvfArchive(pvf);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);var account=store.Login("skin-disjoint",20,1);
        var template=CharacterTemplates.Load(archive)[2];
        Check(store.Create(account,"SkinSplit"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var original=Load();
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open();using var sql=db.CreateCommand();sql.Parameters.AddWithValue("$role",role.Id);
        sql.CommandText="INSERT INTO avatar_item_ids(character_id) VALUES($role) RETURNING ui_id";
        int key=Convert.ToInt32(sql.ExecuteScalar());
        sql.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$role";
        var suit=new WorldItem("avatar",2,skin,1,0){AdditionalInfo=key,Avatar=new(0,new byte[30],0,false)};
        sql.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(original with {Items=[..original.Items,suit]}));sql.ExecuteNonQuery();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        await using var peer=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await peer.Login(account.Login);await peer.Select();
        using var w=new PacketWriter();w.U16(2);w.I32(skin);var frame=peer.Encode(202,w.ToArray());
        sql.CommandText="CREATE TRIGGER fail_split BEFORE DELETE ON avatar_item_ids BEGIN SELECT RAISE(ABORT,'fixture'); END";
        sql.ExecuteNonQuery();await peer.Write(frame);
        Check((await peer.ReadUntil(1,202)).Body[0]==0 && Load().Items.Any(i=>i.AdditionalInfo==key && i.Location=="avatar"));
        sql.CommandText="DROP TRIGGER fail_split";sql.ExecuteNonQuery();await peer.Write(frame);
        var r=new PacketReader((await peer.ReadUntil(1,202)).Body);Check(r.Byte()==1 && r.U16()==2);
        int rows=r.U16(),total=0;
        for(int i=0;i<rows;i++){r.U16(); Check(r.I32()==emblem);total+=r.I32();}
        var saved=Load();Check(total>=4 && saved.Items.All(i=>i.Location!="avatar" || i.AdditionalInfo!=key) &&
            saved.Items.Where(i=>i.ItemId==emblem).Sum(i=>i.Count)-original.Items.Where(i=>i.ItemId==emblem).Sum(i=>i.Count)==total);
        await peer.Write(frame);Check((await peer.ReadUntil(1,202)).Body[0]==0);
        Console.WriteLine($"PASS avatar disassembly: pinned PVF part pool, instance deletion rollback, {total} emblems granted once");
    }

    internal static async Task Combine(NativePvfArchive source,string directory)
    {
        const string parameters="etc/serverparameter.etc";
        const int material=2050;
        var input=NativeItemCatalog.For(source).Get(material);
        var tokens=source.Tokens(parameters);
        int at=NativePvfSections.FindUnique(tokens,parameters,"[emblem compound info]")+1;
        while(tokens[at].ScanInt(parameters)!=input.Grade) at+=7;
        int booster=tokens[at+2].ScanInt(parameters);
        string pool=NativeItemCatalog.For(source).Get(booster).Resource;
        var contents=source.Tokens(pool);
        int first=NativePvfSections.FindUnique(contents,pool,"[stackable]")+2;
        byte[] prizes=source.Read(pool);
        for(int i=first;contents[i].Type!=5;i+=3)
            NativePvfFixture.ChangeToken(source,pool,contents[i+1],i==first ? 10000u : 0u,prizes);
        NativePvfFixture.ChangeToken(source,pool,contents[first+2],3,prizes);
        int output=contents[first].ScanInt(pool);
        string pvf=Path.Combine(directory,"emblem-compound.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> {
            [parameters]=NativePvfFixture.ChangeToken(source,parameters,tokens[at+1],89),[pool]=prizes
        });
        using var archive=new NativePvfArchive(pvf);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("combine-emblem",20,1);
        var template=CharacterTemplates.Load(archive)[3];
        Check(store.Create(account,"Jeweler"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        WorldState Reload()=>store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var seed=LocalStore.InsertNativeItems(Reload(),[(material,3)],NativeItemCatalog.For(archive));
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open(); using var sql=db.CreateCommand();
        sql.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        sql.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(seed.State with { Money=89 }));
        sql.Parameters.AddWithValue("$id",role.Id); sql.ExecuteNonQuery();
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host=new ServerHost(archive,directory,TextWriter.Null);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11),limit.Token);
        await client.Login(account.Login); await client.Select();
        using var w=new PacketWriter();
        for(int i=0;i<2;i++) { w.I32(material); w.U16((ushort)seed.Changed.Single().Slot); }
        var frame=client.Encode(256,w.ToArray());
        sql.CommandText="CREATE TRIGGER fail_emblem BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'fixture'); END";
        sql.ExecuteNonQuery(); await client.Write(frame);
        Check((await client.ReadUntil(1,256)).Body[0]==0 && Reload().Money==89);
        sql.CommandText="DROP TRIGGER fail_emblem"; sql.ExecuteNonQuery(); await client.Write(frame);
        var r=new PacketReader((await client.ReadUntil(1,256)).Body);
        Check(r.Byte()==1 && r.Byte()==1 && r.I32()==output && r.I32()==3);
        await client.Write(frame); Check((await client.ReadUntil(1,256)).Body[0]==0);
        await client.Send(256,w.ToArray()); Check((await client.ReadUntil(1,256)).Body[1]==17);
        var saved=Reload();
        Check(saved.Money==0 && saved.Items.Single(i=>i.ItemId==material).Count==1 && saved.Items.Single(i=>i.ItemId==output).Count==3);
        Console.WriteLine("PASS compound emblem: same-stack two materials, PVF cost 89, configured booster output x3, rollback and replay");
    }

    internal static async Task Run(NativePvfArchive source, string directory)
    {
        const int avatarId=101500533, emblemId=2050;
        const ushort initialSockets=1; // The fixture PVF changed this valid slot from C to A.
        string path=Path.Combine(directory,"emblem.pvf");
        var file=NativeItemCatalog.For(source).Get(avatarId).Resource;
        var tokens=source.Tokens(file);
        int selector=NativePvfSections.FindUnique(tokens,file,"[avatar type select]");
        var socket=tokens.Skip(selector+1).TakeWhile(t=>t.Type!=5).First(t=>t.Text=="[C socket]");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]>{
            [file]=NativePvfFixture.ChangeToken(source,file,socket,NativePvfFixture.StringIndex(source,"[A socket]"))
        });
        using var archive=new NativePvfArchive(path);
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("emblem-owner",20,1);var template=CharacterTemplates.Load(archive)[0];
        Check(store.Create(account,"EmblemHero"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        WorldState Reload()=>store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var seeded=LocalStore.InsertNativeItems(Reload(),[(emblemId,2)],NativeItemCatalog.For(archive));
        int materialSlot=seeded.Changed.Single().Slot;
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString()))
        {
            db.Open();using var id=db.CreateCommand();id.CommandText="INSERT INTO avatar_item_ids(ui_id,character_id) VALUES(1234,$role)";
            id.Parameters.AddWithValue("$role",role.Id);id.ExecuteNonQuery();
            using var state=db.CreateCommand();state.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$role";
            var avatar=new WorldItem("avatar",0,avatarId,1,0){AdditionalInfo=1234,Avatar=new(0,NativeItemCatalog.For(archive).Get(avatarId).Avatar!.MachineSockets()!,0,false)};
            var world=seeded.State with {Items=[..seeded.State.Items,avatar]};
            state.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(world));state.Parameters.AddWithValue("$role",role.Id);
            Check(state.ExecuteNonQuery()==1);
        }
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        byte[] Request(byte socketIndex)
        {
            using var writer=new PacketWriter();writer.U16(0);writer.I32(avatarId);writer.Byte(1);
            writer.U16((ushort)materialSlot);writer.I32(emblemId);writer.Byte(socketIndex);return writer.ToArray();
        }
        byte[] frame=client.Encode(201,Request(0));
        await client.Write(frame);
        var result=new PacketReader((await client.ReadUntil(1,201)).Body);
        Check(result.Byte()==1&&result.Byte()==1&&result.U16()==materialSlot&&result.I32()==1);
        var stored=Reload();
        var jewel=stored.Items.Single(i=>i.ItemId==avatarId);
        var sockets=jewel.Avatar!.Sockets;
        Check(BinaryPrimitives.ReadUInt16LittleEndian(sockets)==initialSockets&&BinaryPrimitives.ReadInt32LittleEndian(sockets.AsSpan(2))==emblemId);
        Check(stored.Items.Single(i=>i.ItemId==emblemId).Count==1);
        var update=client.Seen.Last(p=>p.Class==0&&p.Id==14&&p.Body[0]==1);
        Check(update.Body.AsSpan().StartsWith(WorldPackets.AvatarList(stored,0)));
        await client.Write(frame);
        var replay=new PacketReader((await client.ReadUntil(1,201)).Body);
        Check(replay.Byte()==0&&replay.Byte()==17);
        using var duplicate=new PacketWriter();
        duplicate.U16(0);duplicate.I32(avatarId);duplicate.Byte(2);
        duplicate.U16((ushort)materialSlot);duplicate.I32(emblemId);duplicate.Byte(0);
        duplicate.U16((ushort)materialSlot);duplicate.I32(emblemId);duplicate.Byte(0);
        await client.Send(201,duplicate.ToArray());
        Check((await client.ReadUntil(1,201)).Body.AsSpan().StartsWith(new byte[]{0,17}));
        Console.WriteLine("PASS emblem socket type mask, PVF replacement, inventory reply, replay and duplicate-target rejection");
        var stone=NativeItemCatalog.For(archive).Get(2675899);
        var grant=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(stone,10,0));
        Check(grant.Error==0);
        var recharge=client.Encode(660,[..BitConverter.GetBytes(grant.DestinationSlot),0,0]);
        int mark=client.Seen.Count;
        await client.Write(recharge); await client.Send(439,[]); await client.ReadUntil(1,439);
        var ack=client.Seen.Skip(mark).SingleOrDefault(p=>p.Class==1 && p.Id==660);
        Check(ack!=null && ack.Body[0]==1 && BitConverter.ToInt32(ack.Body,1)==30 && BitConverter.ToInt32(ack.Body,5)==30);
        await client.Write(recharge); await client.Send(439,[]); await client.ReadUntil(1,439);
        var charged=Reload();
        var chargedAvatar=charged.Items.Single(i=>i.ItemId==avatarId);
        var delta=client.Seen.Skip(mark).Single(p=>p.Class==0 && p.Id==14 && p.Body[0]==1).Body;
        Check(chargedAvatar.Durability==jewel.Durability && chargedAvatar.Enchantment==(30<<16) &&
            BitConverter.ToUInt16(delta,14)==jewel.Durability && BitConverter.ToUInt16(delta,19)==30 &&
            charged.Items.Single(i=>i.ItemId==stone.Id).Count==9);
        int maximum=Enumerable.Range(0,5).TakeWhile(n=>BitConverter.ToUInt16(sockets,n*6)!=0).Count()*50;
        for (int current=30;current<maximum;current+=30)
        {
            await client.Send(660,[..BitConverter.GetBytes(grant.DestinationSlot),0,0]);
            var reply=new PacketReader((await client.ReadUntil(1,660)).Body);
            Check(reply.Byte()==1 && reply.I32()==Math.Min(maximum,current+30) && reply.I32()==Math.Min(30,maximum-current));
        }
        await client.Send(660,[..BitConverter.GetBytes(grant.DestinationSlot),0,0]);
        Check((await client.ReadUntil(1,660)).Body[1]==216 && Reload().Items.Single(i=>i.ItemId==stone.Id).Count==10-(maximum+29)/30);
        Console.WriteLine("PASS avatar recharge 2675899, debit, persisted charge and replay");
        const int freed=2675850;
        var red=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(freed),1,0));
        Check(red.Error==0);
        using (var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString()))
        {
            db.Open(); using var reset=db.CreateCommand();
            var state=Reload();
            reset.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            reset.Parameters.AddWithValue("$id",role.Id);
            reset.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(state with {
                Items=state.Items.Select(i=>i.ItemId==avatarId ? i with {Enchantment=123} : i).ToArray()}));
            Check(reset.ExecuteNonQuery()==1);
        }
        using var overclock=new PacketWriter();
        overclock.U16(0); overclock.I32(avatarId); overclock.Byte(1);
        overclock.U16((ushort)red.DestinationSlot); overclock.I32(freed); overclock.Byte(0);
        var inlayFrame=client.Encode(201,overclock.ToArray());
        await client.Write(inlayFrame);
        Check((await client.ReadUntil(1,201)).Body[0]==1 && Reload().Items.Single(i=>i.ItemId==avatarId).Enchantment==((50<<16)|123));
        await client.Write(inlayFrame);
        Check((await client.ReadUntil(1,201)).Body[0]==0 && Reload().Items.Single(i=>i.ItemId==avatarId).Enchantment==((50<<16)|123));
        await client.Send(7,[]);await client.ReadUntil(1,7);
        int reselect=client.Seen.Count;
        await client.Select();
        var restored=client.Seen.Skip(reselect).Single(p=>p.Class==0 && p.Id==13 && p.Body[0]==1).Body;
        Check(BitConverter.ToUInt16(restored,14)==jewel.Durability && BitConverter.ToInt32(restored,17)==((50<<16)|123));
        Console.WriteLine("PASS grade-six emblem 2675850 inlay adds 50 once and preserves socket ownership");
    }
    private static void Check(bool ok,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string? expr=null)
    {if(!ok)throw new InvalidDataException("Emblem test failed: "+expr);}
}
