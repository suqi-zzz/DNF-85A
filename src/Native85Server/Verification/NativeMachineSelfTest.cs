using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Microsoft.Data.Sqlite;

namespace Native85Server.Verification;

internal static class NativeMachineSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string profession = "character/expertjob/disjointer.exj";
        string path = Path.Combine(directory,"machine.pvf");
        var bytes = NativePvfFixture.ChangeAfter(source,profession,"[limit disjoint gold]",1,13);
        bytes = NativePvfFixture.ChangeAfter(source,profession,"[upgrade cost]",4,20,bytes);
        var tokens=source.Tokens(profession);
        foreach(string table in new[]{"[additional result]","[big win result]"})
        {
            int first=NativePvfSections.FindUnique(tokens,profession,table)+1;
            int row=Enumerable.Range(first,tokens.Count-first).TakeWhile(i=>tokens[i].Type!=5)
                .First(i=>(i-first)%6==0 && tokens[i].Integer==3);
            NativePvfFixture.ChangeToken(source,profession,tokens[row+4],10001,bytes);
            NativePvfFixture.ChangeToken(source,profession,tokens[row+5],BitConverter.SingleToUInt32Bits(4f),bytes);
        }
        NativePvfFixture.ChangeAfter(source,profession,"[disjoint self service]",1,101,bytes);
        NativePvfFixture.ChangeAfter(source,profession,"[disjoint self service]",3,11,bytes);
        NativePvfFixture.ChangeAfter(source,profession,"[gain exp]",1,2,bytes);
        NativePvfFixture.ChangeAfter(source,profession,"[gain exp]",2,2,bytes);
        var replacements=new Dictionary<string,byte[]> { [profession]=bytes };
        NativePvfFixture.Write(source,path,replacements);
        using var resources = new NativePvfResources(path,1);
        var archive=resources.Archive;
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        (LocalAccount Account,LocalCharacter Role) Create(string login,string name,byte job)
        {
            var account=store.Login(login,20,1); var template=resources.Templates[job];
            if (store.Create(account,System.Text.Encoding.ASCII.GetBytes(name),template)!=0) throw new InvalidDataException("fixture");
            var role=store.Characters(account.Id).Single();
            var loaded=store.LoadCharacter(account.Id,role.Id,template,archive);
            var state=loaded.State;
            var town = resources.Towns.Towns[1];
            var cleared = (byte[])state.ClearedQuests.Clone();
            foreach (int quest in (town.JobPermissions.GetValueOrDefault(job) ?? town.Permission).CompletedQuests)
                cleared[quest] = 1;
            state = state with { Village = town.Id, Area = town.GateArea, ClearedQuests = cleared };
            if (job==0)
            {
                var support=NativeItemCatalog.For(source).Get(440353);
                var worn=NativeItemFactory.Standalone.CreateDefault(support,1,support.EquipmentSlot) with {Location="equipment"};
                state=state with { ExpertJobType=3, ExpertJobExperience=1000,
                    DisjointEndurance=180, Money=100000,Items=[..state.Items,worn] };
            }
            else state=state with { Money=50 };
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=75 WHERE id=$id; UPDATE character_world_state SET document=$s WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);cmd.Parameters.AddWithValue("$s",System.Text.Json.JsonSerializer.Serialize(state));cmd.ExecuteNonQuery();
            store.SetTutorialFlag(account.Id,role.Id,31);
            return (account,role);
        }
        var merchant=Create("machine-owner","Machine",0); var customer=Create("machine-user","Guest",11);
        var candidate=store.LoadCharacter(customer.Account.Id,customer.Role.Id,resources.Templates[11],archive).State.Items
            .First(i=>i.Location=="equipment" && i.Slot==15);
        var channel=resources.Channels.Single(c=>c.ChannelId==11);
        using var log=new StringWriter();using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        string live=Path.Combine(directory,"live.pvf");File.Copy(path,live);
        using var startup=new NativePvfArchive(live);
        await using var host=new ServerHost(startup,directory,log);
        startup.Dispose();
        async Task<NativeNetworkRecoverySelfTest.Client> Connect(string login)
        {
            var c=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await c.Login(login);await c.Select();await c.Send(36,NativeTownDirectionWireSelfTest.Area(0,5));
            await c.Send(439,[]);await c.ReadUntil(1,439);return c;
        }
        await using var owner=await Connect(merchant.Account.Login);await using var buyer=await Connect(customer.Account.Login);
        var world=store.LoadCharacter(merchant.Account.Id,merchant.Role.Id,resources.Templates[0],archive).State;
        var map=resources.TownTravel.Areas[(world.Village,world.Area)].ServerMap;
        var positions=from a in map.VirtualAreas select a.Rectangle;
        var point=(from a in positions from x in Enumerable.Range(a.X,a.Width+1)
            let y=a.Y+a.Height/2 where map.NpcPositions.All(n=>Math.Abs(n.X-x)>=80 || Math.Abs(n.Y-y)>=150)
            select (x,y)).First();
        byte[] Offer(int fee)
        {
            using var w=new PacketWriter();w.Dstr("Cubes"u8.ToArray());w.I32(fee);w.U16((ushort)point.x);w.U16((ushort)point.y);
            return w.ToArray();
        }
        await owner.Send(236,[]); var repair=new PacketReader((await owner.ReadUntil(1,236)).Body);
        if(repair.Byte()!=1 || repair.I32()!=96000 || repair.I32()!=300) throw new InvalidDataException("repair price");
        await owner.Send(240,[]); var upgraded=new PacketReader((await owner.ReadUntil(1,240)).Body);
        if(upgraded.Byte()!=1 || upgraded.I32()!=95980 || upgraded.I32()!=2 || upgraded.I32()!=300) throw new InvalidDataException("upgrade price");
        await owner.Send(234,Offer(14));if((await owner.ReadUntil(1,234)).Body[1]!=10) throw new InvalidDataException("price ceiling");
        await owner.Send(234,Offer(13));var created=(await owner.ReadUntil(1,234)).Body;
        if(created[0]!=1)throw new InvalidDataException("open machine "+Convert.ToHexString(created)+log);
        ushort uid=new PacketReader((await buyer.ReadUntil(0,206)).Body).U16();
        await buyer.Send(241,[(byte)uid,(byte)(uid>>8)]);var info=new PacketReader((await buyer.ReadUntil(1,241)).Body);
        if(info.Byte()!=1 || info.Byte()!=2 || info.I32()!=13 || info.I32()!=300)throw new InvalidDataException("machine details");
        using var order=new PacketWriter();order.U16(uid);order.U16((ushort)candidate.Slot);order.Byte(3);
        var frame=buyer.Encode(235,order.ToArray());await buyer.Write(frame);
        var answer=(await buyer.ReadUntil(1,235)).Body;
        if(answer[0]!=1)throw new InvalidDataException("machine use "+Convert.ToHexString(answer)+log);
        await owner.ReadUntil(0,203);await buyer.Write(frame);await buyer.Send(439,[]);await buyer.ReadUntil(1,439);
        var sold=store.LoadCharacter(merchant.Account.Id,merchant.Role.Id,resources.Templates[0],archive).State;
        var paid=store.LoadCharacter(customer.Account.Id,customer.Role.Id,resources.Templates[11],archive).State;
        if(sold.Money!=95993 || paid.Money!=37 || sold.DisjointEndurance>=300 || paid.Items.Contains(candidate) ||
            !paid.Items.Any(i=>i.Location=="main" && i.ItemId==3037))throw new InvalidDataException("disassembly settlement");
        var catalog=NativeItemCatalog.For(archive);
        var sword=catalog.Get(27111);
        async Task<Dictionary<int,int>> Disassemble(bool self,bool failSave=false)
        {
            var user=self ? merchant : customer;
            var connection=self ? owner : buyer;
            WorldState Load()=>store.LoadCharacter(user.Account.Id,user.Role.Id,resources.Templates[user.Role.Job],archive).State;
            WorldState Machine()=>store.LoadCharacter(merchant.Account.Id,merchant.Role.Id,resources.Templates[0],archive).State;
            var sourceItem=NativeItemFactory.Standalone.CreateDefault(sword,1,0);
            var stock=store.PickupMonsterEquipment(user.Account.Id,user.Role.Id,resources.Templates[user.Role.Job],archive,sourceItem);
            if(stock.Error!=0) throw new InvalidDataException($"machine stock {stock.Error}");
            var before=Load();var machineBefore=Machine();
            using var use=new PacketWriter();use.U16(uid);use.U16((ushort)stock.DestinationSlot);use.Byte(0);
            var attempt=connection.Encode(235,use.ToArray());
            if(failSave)
            {
                using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
                db.Open();using var cmd=db.CreateCommand();
                cmd.CommandText="""
                    CREATE TRIGGER stop_machine_output BEFORE UPDATE ON character_world_state
                    WHEN json_extract(NEW.document,'$.DisjointEndurance') < json_extract(OLD.document,'$.DisjointEndurance')
                    BEGIN SELECT RAISE(ABORT,'machine fixture'); END
                    """;
                cmd.ExecuteNonQuery();
                try
                {
                    await connection.Write(attempt);
                    var refused=(await connection.ReadUntil(1,235)).Body;
                    var unchanged=Load();
                    if(refused[0]!=0 || refused[1]!=17 || unchanged.DisjointEndurance!=before.DisjointEndurance ||
                        unchanged.ExpertJobExperience!=before.ExpertJobExperience || unchanged.Money!=before.Money ||
                        !unchanged.Items.SequenceEqual(before.Items)) throw new InvalidDataException("machine output rollback");
                }
                finally { cmd.CommandText="DROP TRIGGER stop_machine_output";cmd.ExecuteNonQuery(); }
            }
            await connection.Write(attempt);
            var reply=new PacketReader((await connection.ReadUntil(1,235)).Body);
            if(reply.Byte()!=1 || reply.U16()!=stock.DestinationSlot || reply.Byte()!=0) throw new InvalidDataException("machine receipt");
            var delta=new Dictionary<int,int>();
            int count=reply.Byte();
            for(int i=0;i<count;i++){_=reply.U16();int id=reply.I32();delta[id]=checked(delta.GetValueOrDefault(id)+reply.I32());}
            var saved=Load();var machine=Machine();
            if(reply.I32()!=saved.Money || reply.I32()!=machine.DisjointEndurance ||
                before.Money-saved.Money!=(self?0:13) || machine.DisjointEndurance>=machineBefore.DisjointEndurance ||
                saved.Items.Any(i=>i.Identity==sourceItem.Identity)) throw new InvalidDataException("machine settlement and wear");
            foreach(var (id,gain) in delta)
                if(saved.Items.Where(i=>i.ItemId==id).Sum(i=>i.Count)-before.Items.Where(i=>i.ItemId==id).Sum(i=>i.Count)!=gain)
                    throw new InvalidDataException($"machine stored reward {id}");
            return delta;
        }
        var baseline=await Disassemble(true);
        if(baseline.Count!=3 || baseline[3167]!=15 || baseline[2610045]!=11)
            throw new InvalidDataException("base disassembly rows");
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.ExpertJobExperience',2051) WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",merchant.Role.Id);
            if(cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("machine owner level fixture");
        }
        void CheckOutput(Dictionary<int,int> result,int percent,bool self)
        {
            foreach(var (id,count) in baseline)
            {
                if(!self && id==2610045) continue;
                int expected=count+count*percent/100;
                if(result.GetValueOrDefault(id)!=expected)
                    throw new InvalidDataException($"machine modifier {percent}% item {id}: expected {expected}, got {result.GetValueOrDefault(id)}");
            }
            if(result.Count!=(self?3:2)) throw new InvalidDataException("unexpected machine reward");
        }
        CheckOutput(await Disassemble(true),10,true);
        int paidStart=owner.Seen.Count;
        CheckOutput(await Disassemble(false),10,false);
        await owner.ReadUntil(0,203);
        var promoted=store.LoadCharacter(merchant.Account.Id,merchant.Role.Id,resources.Templates[0],archive);
        if(promoted.State.ExpertJobExperience!=2055 || Enumerable.Range(0,2).Any(i=>
            !promoted.State.GetSkillTree(i).Skills.Any(s=>s.Id==194 && s.Level==10)) ||
            !owner.Seen.Skip(paidStart).Where(p=>p.Class==0 && p.Id is 2 or 19 or 21).Select(p=>p.Id).SequenceEqual(new ushort[]{2,19,21}))
            throw new InvalidDataException("paid disassembly did not promote the machine owner");
        string equipment=catalog.Get(440353).Resource;
        replacements[equipment]=NativePvfFixture.ChangeAfter(source,equipment,"[prof disjoint result variation]",1,25);
        string next=Path.Combine(directory,"machine-next.pvf");
        NativePvfFixture.Write(source,next,replacements);File.Move(next,live,true);
        var revised=await Disassemble(true,failSave:true);
        CheckOutput(revised,25,true);
        await owner.Send(242,[]);await buyer.ReadUntil(0,217);
        await owner.Send(234,Offer(13));
        if((await owner.ReadUntil(1,234)).Body[0]!=1) throw new InvalidDataException("reopen machine");
        await buyer.ReadUntil(0,206);
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.DisjointEndurance',0) WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",merchant.Role.Id);
            if(cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("stage exhausted machine");
        }
        var refusedItem=NativeItemFactory.Standalone.CreateDefault(sword,1,0);
        var offered=store.PickupMonsterEquipment(merchant.Account.Id,merchant.Role.Id,resources.Templates[0],archive,refusedItem);
        if(offered.Error!=0) throw new InvalidDataException("stage machine refusal item");
        using var refusedOrder=new PacketWriter();refusedOrder.U16(uid);refusedOrder.U16((ushort)offered.DestinationSlot);refusedOrder.Byte(0);
        foreach(var requester in new[]{buyer,owner})
        {
            int received=requester.Seen.Count;
            await requester.Send(235,refusedOrder.ToArray());
            var refused=(await requester.ReadUntil(1,235)).Body;
            if(refused[0]!=0 || refused[1]!=189) throw new InvalidDataException("exhausted machine request");
            var notice=requester==owner ? owner.Seen.Skip(received).Single(p=>p.Class==0 && p.Id==203)
                : await owner.ReadUntil(0,203);
            if(!notice.Body.AsSpan().StartsWith(new byte[]{0,189})) throw new InvalidDataException("owner endurance notice");
        }
        await buyer.Send(241,BitConverter.GetBytes(uid));
        var exhausted=new PacketReader((await buyer.ReadUntil(1,241)).Body);
        if(exhausted.Byte()!=1 || exhausted.Byte()!=2 || exhausted.I32()!=13 || exhausted.I32()!=0)
            throw new InvalidDataException("exhausted request unexpectedly closed the machine");
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.Money',$money) WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",merchant.Role.Id);
            cmd.Parameters.AddWithValue("$money",resources.QuestRewards.MoneyLimit(75));
            if(cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("stage owner wallet limit");
        }
        var capped=store.LoadCharacter(merchant.Account.Id,merchant.Role.Id,resources.Templates[0],archive).State;
        int start=owner.Seen.Count;
        await owner.Send(235,refusedOrder.ToArray());
        var denied=(await owner.ReadUntil(1,235)).Body;
        int replyAt=owner.Seen.Count-1;
        await owner.Send(439,[]);await owner.ReadUntil(1,439);
        var notices=owner.Seen.Skip(start).Where(p=>p.Class==0 && p.Id is 203 or 217).ToArray();
        if(denied[0]!=0 || denied[1]!=10 || notices.Length!=2 || notices[0].Id!=203 ||
            !notices[0].Body.AsSpan().StartsWith(new byte[]{0,10}) || notices[1].Id!=217 || BitConverter.ToUInt16(notices[1].Body)!=uid ||
            owner.Seen.IndexOf(notices[1])>=replyAt)
            throw new InvalidDataException($"machine fee cap: reply {Convert.ToHexString(denied)}, notices {string.Join(',',notices.Select(p=>p.Id))}");
        await buyer.Send(241,BitConverter.GetBytes(uid));
        var closed=(await buyer.ReadUntil(1,241)).Body;
        var intact=store.LoadCharacter(merchant.Account.Id,merchant.Role.Id,resources.Templates[0],archive).State;
        if(closed[0]!=0 || closed[1]!=19 || intact.DisjointEndurance!=capped.DisjointEndurance ||
            intact.Money!=capped.Money || !intact.Items.SequenceEqual(capped.Items))
            throw new InvalidDataException("closed machine still available or changed inventory after refusal");
        Console.WriteLine("PASS machine 189 owner notification, fee-cap 10 before endurance, area closure and refused inventory intact");
        await owner.DisposeAsync();
        await using var relog=await Connect(merchant.Account.Login);
        var final=store.LoadCharacter(merchant.Account.Id,merchant.Role.Id,resources.Templates[0],archive).State;
        if(!relog.Seen.Single(p=>p.Class==0 && p.Id==13 && p.Body[0]==0).Body.AsSpan().StartsWith(WorldPackets.Inventory(final)))
            throw new InvalidDataException("reselected machine owner inventory");
        using var published=new NativePvfArchive(live);
        Console.WriteLine($"PASS disjointer support 440353: self/paid, PVF reload, rollback/retry and relog; 25% output {revised[3037]}/{revised[3167]}/{revised[2610045]}; PVF {published.ContentHash}");
        Console.WriteLine("PASS disjoint machine repair, upgrade, updated fee ceiling, paid service, material, wear and replay");
    }
}
