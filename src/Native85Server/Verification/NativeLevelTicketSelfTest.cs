using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeLevelTicketSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        Directory.CreateDirectory(directory);
        string path=Path.Combine(directory,"tickets.pvf"),dbPath=Path.Combine(directory,"native85.db");
        File.Copy(source.Path,path);
        using var resources=new NativePvfResources(path,1);
        var archive=resources.Archive;
        var store=new LocalStore(dbPath);
        var account=store.Login("tickets",20,1);
        var template=resources.Templates[0];
        if(store.Create(account,"Tickets"u8.ToArray(),template)!=0) throw new InvalidDataException("升级券建角失败");
        var role=store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        LoadedCharacter Load()=>store.LoadCharacter(account.Id,role.Id,template,source);
        ushort Give(int id,int count=1)
        {
            var grant=store.PickupMonsterStackable(account.Id,role.Id,template,source,
                NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(source).Get(id),count,0));
            if(grant.Error!=0) throw new InvalidDataException($"升级券 {id} 入包失败 {grant.Error}");
            return checked((ushort)grant.DestinationSlot);
        }
        using var trace=new StringWriter();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var host=new ServerHost(archive,directory,trace);
        var channel=resources.Channels.Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        byte[] Ticket(ushort slot)=>client.Encode(415,[(byte)slot,(byte)(slot>>8),0]);
        async Task CheckUse(byte[] frame,ushort command,ushort slot,int target,int error=0)
        {
            var before=Load();int mark=client.Seen.Count;
            await client.Write(frame);await client.Send(439,[]);await client.ReadUntil(1,439);
            var packet=client.Seen.Skip(mark).SingleOrDefault(p=>p.Class==1 && p.Id==command)
                ?? throw new InvalidDataException($"升级券 CMD{command} 无回执");
            var after=Load();var r=new PacketReader(packet.Body);
            if(error!=0)
            {
                if(r.Byte()!=0 || r.Byte()!=error || !before.State.Items.SequenceEqual(after.State.Items) ||
                    before.State.Experience!=after.State.Experience || before.Character.Level!=after.Character.Level)
                    throw new InvalidDataException($"升级券拒绝 {error} 或回滚错误 {Convert.ToHexString(packet.Body)}");
                return;
            }
            var exp=NativeCharacterInitialData.LevelExperience(source,target);
            if(r.Byte()!=1 || r.U16()!=slot || r.Byte()!=(command==415 ? 0 : 1) || r.I32()!=exp-before.State.Experience ||
                r.U16()!=after.State.Sp-before.State.Sp || r.U16()!=after.State.Sfp-before.State.Sfp ||
                after.Character.Level!=target || after.State.Experience!=exp)
                throw new InvalidDataException($"升级券 CMD{command} 预期 {target} 级，实际 {after.Character.Level}，回执 {Convert.ToHexString(packet.Body)}");
        }
        ushort fixedSlot=Give(690000372);
        await CheckUse(Ticket(fixedSlot),415,fixedSlot,15);
        ushort legacy=Give(8049,2);
        await CheckUse(client.Encode(30,BitConverter.GetBytes(legacy)),30,legacy,15,19);
        store.GmSetLevel(role,19,resources);
        byte[] old=client.Encode(30,BitConverter.GetBytes(legacy));
        await CheckUse(old,30,legacy,20);
        await client.Write(old);await client.Send(439,[]);await client.ReadUntil(1,439);
        if(Load().State.Items.Single(i=>i.ItemId==8049).Count!=1 || Load().Character.Level!=20)
            throw new InvalidDataException("升级券重放重复扣减");
        ushort ticket=Give(10014839,2);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dbPath}.ToString());
        db.Open();using var cmd=db.CreateCommand();
        cmd.CommandText="CREATE TRIGGER ticket_fault BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'ticket fault'); END";
        cmd.ExecuteNonQuery();
        var use=Ticket(ticket);
        await CheckUse(use,415,ticket,20,17);
        cmd.CommandText="DROP TRIGGER ticket_fault";cmd.ExecuteNonQuery();
        await CheckUse(use,415,ticket,21);
        await client.Write(use);await client.Send(439,[]);await client.ReadUntil(1,439);
        if(Load().State.Items.Single(i=>i.ItemId==10014839).Count!=1 || Load().Character.Level!=21)
            throw new InvalidDataException("CMD415 重放重复扣减");
        store.GmSetLevel(role,84,resources);
        await CheckUse(Ticket(ticket),415,ticket,85);
        ushort full=Give(10001556);
        await CheckUse(Ticket(full),415,full,85,3);
        Console.WriteLine("PASS level tickets: absolute 15, classic level 19, stacked use, rollback/retry, replay and level 85");
        await client.DisposeAsync();
        int[] books=[8049,8267,8268,8270,8271,690000097,690000432,690001053,690001071,690001540];
        int[] actions=[10000209,10000211,10000213,10000215,10000217,..Enumerable.Range(10000917,16),10001556,
            10012334,10012449,10012450,10012451,10012995,10014762,10014839,690000372,690000627];
        var catalog=NativeItemCatalog.For(source);
        foreach(int id in books.Concat(actions))
        {
            int level=Math.Max(1,catalog.Get(id).MinimumLevel);
            store.GmSetLevel(role,level,resources);
            int stock=Load().State.Items.Where(i=>i.ItemId==id).Sum(i=>i.Count);
            ushort slot=stock==0 ? Give(id) : (ushort)Load().State.Items.Single(i=>i.ItemId==id).Slot;
            bool action=actions.Contains(id);
            var result=store.UseStatusItem(account.Id,role.Id,resources,role.Job,(short)slot,false,action ? 4 : null);
            var saved=Load();
            int count=saved.State.Items.Where(i=>i.ItemId==id).Sum(i=>i.Count);
            int actual=saved.Character.Level;
            bool matches=id switch
            {
                690000372 or 690000627=>actual==15,
                10000209 or 10000211 or 10000213 or 10000215 or 10000217 or 10012995=>actual>level && actual<=level+10,
                _=>actual==level+1
            };
            if(result.Error!=0 || !matches || count!=Math.Max(1,stock)-1)
                throw new InvalidDataException($"升级券 {id} 实际 {level}→{actual}，库存 {count}，错误 {result.Error}");
        }
        Console.WriteLine("PASS ticket list: 10 legacy and 31 action tickets, including two standalone type 0 vouchers");
        foreach(int id in new[]{10000213,10000215})
        {
            int over=id==10000213 ? 46 : 56;
            store.GmSetLevel(role,over,resources);
            ushort position=Give(id);
            var result=store.UseStatusItem(account.Id,role.Id,resources,role.Job,(short)position,false,4);
            if(result.Error!=3 || Load().State.Items.Single(i=>i.ItemId==id).Count!=1 || Load().Character.Level!=over)
                throw new InvalidDataException($"单机升级券 {id} 不能超过等级上限");
        }
        store.GmSetLevel(role,49,resources);
        ushort random=Give(10012995);
        string file=catalog.Get(10012995).Resource;
        var data=source.Read(file);
        for(int n=0;n<10;n++)
            NativePvfFixture.ChangeAfter(source,file,"[booster info]",4+3*n,n==9 ? 1u : 0u,data);
        string replacement=Path.Combine(directory,"random.pvf");
        string restricted=catalog.Get(10000213).Resource;
        string dungeonOnly=catalog.Get(10000215).Resource;
        var place=NativePvfFixture.ChangeStringAfter(source,dungeonOnly,"[action usable place]",1,"[dungeon]");
        NativePvfFixture.ChangeStringAfter(source,dungeonOnly,"[action usable place]",2,"[dungeon]",place);
        NativePvfFixture.Write(source,replacement,new Dictionary<string,byte[]>{[file]=data,
            [dungeonOnly]=place,
            [restricted]=NativePvfFixture.ChangeAfter(source,restricted,"[usable game server type]",1,2)});
        resources.Dispose();File.Move(replacement,path,true);
        await using var again=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await again.Login(account.Login);await again.Select();
        await again.Send(415,[(byte)random,(byte)(random>>8),0]);
        var ack=new PacketReader((await again.ReadUntil(1,415)).Body);
        if(ack.Byte()!=1 || ack.U16()!=random || ack.Byte()!=0 ||
            ack.I32()!=NativeCharacterInitialData.LevelExperience(source,59)-NativeCharacterInitialData.LevelExperience(source,49) ||
            ack.U16()==0 || ack.U16()!=10 || Load().Character.Level!=59 || Load().State.Items.Any(i=>i.ItemId==10012995))
            throw new InvalidDataException("升级券权重切换后未按 49→59 结算经验和技能点");
        Console.WriteLine("PASS ticket weights hot reload, 49 to 59 and ten SFP");
        using var newRules=new NativePvfResources(path,2);
        store.GmSetLevel(role,20,newRules);
        var gated=Load().State.Items.Single(i=>i.ItemId==10000213);
        if(store.UseStatusItem(account.Id,role.Id,newRules,role.Job,(short)gated.Slot,false,4).Error!=99 ||
            Load().State.Items.Single(i=>i.ItemId==10000213).Count!=1 || Load().Character.Level!=20)
            throw new InvalidDataException("升级券更新为活动服类型后应返回 99 且保留");
        Console.WriteLine("PASS ticket level ceilings and reconfigured event-only restriction");
        ushort positionOnly=(ushort)Load().State.Items.Single(i=>i.ItemId==10000215).Slot;
        await again.Send(415,[(byte)positionOnly,(byte)(positionOnly>>8),0]);
        if(!(await again.ReadUntil(1,415)).Body.AsSpan().StartsWith(new byte[]{0,17}) ||
            Load().State.Items.Single(i=>i.ItemId==10000215).Count!=1 || Load().Character.Level!=20)
            throw new InvalidDataException("升级券热更为仅限副本后在城镇未拒绝或扣券");
        Console.WriteLine("PASS ticket place restriction after hot reload");
        ushort lastSlot=Give(690001540,2);
        using var itemUse=new PacketWriter();itemUse.U16(lastSlot);itemUse.Byte(0);itemUse.I32(0);itemUse.I32(690001540);itemUse.I32(0);
        byte[] generic=again.Encode(44,itemUse.ToArray());
        int mark=again.Seen.Count;
        await again.Write(generic);
        var receipt=(await again.ReadUntil(1,44)).Body;
        var current=Load();
        if(receipt[0]!=1 || BitConverter.ToUInt16(receipt,1)!=lastSlot || current.Character.Level!=21 ||
            !again.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==37 && p.Body.AsSpan().StartsWith(WorldPackets.Experience(current))))
            throw new InvalidDataException($"690001540 通用使用未同步升级，等级 {current.Character.Level} 回执 {Convert.ToHexString(receipt)}");
        await again.Write(generic);await again.Send(439,[]);await again.ReadUntil(1,439);
        if(Load().Character.Level!=21 || Load().State.Items.Single(i=>i.ItemId==690001540).Count!=1)
            throw new InvalidDataException("690001540 通用使用重发扣券");
        byte[] mismatch=itemUse.ToArray();BitConverter.GetBytes(8049).CopyTo(mismatch,7);
        await again.Send(44,mismatch);
        if((await again.ReadUntil(1,44)).Body[0]!=0 || Load().State.Items.Single(i=>i.ItemId==690001540).Count!=1)
            throw new InvalidDataException("690001540 格内道具不符时扣券");
        ushort wrongSlot=Give(8049);
        byte[] stale=itemUse.ToArray();BitConverter.GetBytes(wrongSlot).CopyTo(stale,0);
        await again.Send(44,stale);
        if((await again.ReadUntil(1,44)).Body[0]!=0 || Load().State.Items.Single(i=>i.ItemId==8049).Count!=1 ||
            Load().Character.Level!=21) throw new InvalidDataException("690001540 旧请求误用了同格其他券");
        Console.WriteLine("PASS 690001540 CMD44: item identity, EXP sync and replay");
    }
}
