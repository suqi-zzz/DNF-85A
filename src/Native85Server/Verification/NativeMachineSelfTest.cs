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
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [profession]=bytes });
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
            if (job==0) state=state with { ExpertJobType=3, ExpertJobExperience=1000,
                DisjointEndurance=180, Money=100000 };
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
        await using var host=new ServerHost(archive,directory,log);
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
        await owner.Send(242,[]);await buyer.ReadUntil(0,217);
        Console.WriteLine("PASS disjoint machine repair, upgrade, updated fee ceiling, paid service, material, wear and replay");
    }
}
