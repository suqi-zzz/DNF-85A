using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeRentalSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string file="event/dimensionactivationevent.evt";
        var t=source.Tokens(file);
        int at=NativePvfSections.FindUnique(t,file,"[section]");
        byte[] raw=NativePvfFixture.ChangeToken(source,file,t[at+2],0);
        int first=Enumerable.Range(at,t.Count-at).First(i=>t[i].Text=="[package selection]")+1;
        NativePvfFixture.ChangeToken(source,file,t[first+1],7,raw);
        string path=Path.Combine(directory,"rental.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [file]=raw });
        using var resources=new NativePvfResources(path,1);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("dimension-rent",20,1);
        var template=resources.Templates[0];
        if(store.Create(account,"Renter"u8.ToArray(),template)!=0) throw new InvalidDataException("rental fixture");
        var role=store.Characters(account.Id).Single();
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open(); using var sql=db.CreateCommand();
        sql.CommandText="UPDATE characters SET level=65,grow_type=1 WHERE id=$id";
        sql.Parameters.AddWithValue("$id",role.Id); sql.ExecuteNonQuery();
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(50));
        using var log=File.CreateText(Path.Combine(directory,"rental-session.log"));log.AutoFlush=true;
        await using var host=new ServerHost(resources.Archive,directory,log);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,resources.Channels.First(c=>c.ChannelId==11),limit.Token);
        await client.Login(account.Login);await client.Select();
        var missions=store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.PvpMissions!;
        if(!missions.Active.Keys.Any(k=>k is 31 or 32)) throw new InvalidDataException("missing combo fixture");
        if(client.Seen.Any(p=>p.Class==0 && p.Id==320))
            throw new InvalidDataException("combo missions sent before the local town actor exists");
        await client.Send(35,[220,0,0,1,5,100,0]);await client.Send(35,[221,0,0,1,5,100,0]);
        await client.Send(439,[]);await client.ReadUntil(1,439);
        if(!client.Seen.Single(p=>p.Class==0 && p.Id==320).Body.AsSpan().StartsWith(resources.PvpMissions.Packet(missions)))
            throw new InvalidDataException("missing full combo list after town movement");
        async Task<PacketReader> Rent(byte kind,byte choice)
        {
            await client.Send(491,[kind,1,0,choice]);
            return new((await client.ReadUntil(1,491)).Body);
        }
        var denied=await Rent(2,0);
        if(denied.Byte()!=0 || denied.Byte()!=8) throw new InvalidDataException("rental event inactive");
        var noPc=await Rent(1,0);
        if(noPc.Byte()!=0 || noPc.Byte()!=8) throw new InvalidDataException("rental without PC room");
        store.GmSetPvpGrade(role,resources,20);
        var pc=store.GmPcRoomDay(role,resources);
        var frame=client.Encode(491,[1,1,0,0]);
        await client.Write(frame);
        var pcReply=(await client.ReadUntil(1,491)).Body;
        WorldItem PcGear()=>store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Single(i=>i.RentalType==1);
        var pcFields=new PacketReader(pcReply);
        if(pcFields.Byte()!=1 || pcFields.Byte()!=0 || PcGear().ItemId!=27164 || PcGear().Attributes%32!=7)
            throw new InvalidDataException($"PC room rental with active contract: {Convert.ToHexString(pcReply)}");
        pcFields.EndWithCipherTail();
        await client.Write(frame);
        var bad=await Rent(1,255);
        if(bad.Byte()!=0 || bad.Byte()!=1 || PcGear().ItemId!=27164) throw new InvalidDataException("PC rental replay or invalid choice");
        var held=PcGear();
        var wearing=store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items
            .SingleOrDefault(i=>i.Location=="equipment" && i.Slot==11);
        var equip=store.MoveInventory(account.Id,role.Id,template,resources.Archive,
            new(0,(short)held.Slot,(uint)held.ItemId,0,3,11,(uint)(wearing?.ItemId??0),0,0,0));
        if(equip.Error!=0 || store.SwitchEquipmentSet(role,resources,0,0,0).Error!=0 || PcGear().Location!="reserve_equipment")
            throw new InvalidDataException($"PC rental equipment switch {equip.Error}");
        var reserveSwap=await Rent(1,1);
        if(store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Any(i=>i.RentalType==1 && i.Location=="reserve_equipment"))
            throw new InvalidDataException("PC replacement left a rental weapon in the alternate set");
        var reserve=(await client.ReadUntil(0,339)).Body;
        var expectedReserve=equip.Loaded.State.Items.Where(i=>i.Location=="equipment" && i.Slot is >=11 and <=22 and not 12 && i.RentalType!=1).ToArray();
        var savedReserve=store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Where(i=>i.Location=="reserve_equipment").ToArray();
        if(reserveSwap.Byte()!=1 || reserveSwap.Byte()!=0 || reserve[2]!=0 || reserve[3]!=expectedReserve.Length ||
            !savedReserve.OrderBy(i=>i.Slot).SequenceEqual(expectedReserve.OrderBy(i=>i.Slot).Select(i=>i with {Location="reserve_equipment"})) ||
            PcGear().ItemId!=27361)
            throw new InvalidDataException($"PC replacement must retain {expectedReserve.Length} unrelated pieces, received {reserve[3]}, set {reserve[2]}");
        var swap=await Rent(1,1);
        if(swap.Byte()!=1 || swap.Byte()!=1 || PcGear().ItemId!=27361) throw new InvalidDataException("PC rental replacement");
        store.GmSetPvpGrade(role,resources,0);
        var below=await Rent(1,0);
        if(below.Byte()!=0 || below.Byte()!=1 || PcGear().ItemId!=27361) throw new InvalidDataException("PC rental below first section");
        sql.CommandText="INSERT INTO dnf_event_log(event_type,server_id,start_time,end_time,parameter1,parameter2) VALUES(94,0,0,0,0,0)";
        sql.ExecuteNonQuery();
        var rented=await Rent(2,0);
        if(rented.Byte()!=1 || rented.Byte()!=0) throw new InvalidDataException("rental acquisition");
        WorldItem[] Gear()=>store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Where(i=>i.RentalType==2).ToArray();
        var before=Gear();
        if(before.Length<=1 || before.Single(i=>i.ItemId==t[first].ScanInt(file)).Attributes%32!=7)
            throw new InvalidDataException("rental PVF upgrade and class package");
        var invalid=await Rent(2,255);
        if(invalid.Byte()!=0 || Gear().Length!=before.Length) throw new InvalidDataException("invalid replacement");
        var replaced=await Rent(2,1);
        if(replaced.Byte()!=1 || replaced.Byte()!=before.Length || Gear().Length!=before.Length ||
            Gear().Any(i=>i.ItemId==t[first].ScanInt(file))) throw new InvalidDataException("rental replacement");
        if(PcGear().ItemId!=27361) throw new InvalidDataException("dimension rental removed PC gear");
        var later=new LocalStore(database,new NativeNetworkRecoverySelfTest.ManualTime(pc.Character.PcRoomUntil*1000));
        var expired=later.RefreshContractSkills(role,resources);
        if(expired.State.Items.Any(i=>i.RentalType==1) || Gear().Length!=before.Length ||
            later.LoadCharacter(account.Id,role.Id,template,resources.Archive).State.Items.Any(i=>i.RentalType==1))
            throw new InvalidDataException("PC rental expiry");
        Console.WriteLine($"PASS dimension rental: event gating, active PVF weapon +7 and {before.Length-1} class items, invalid choice and replacement");
        Console.WriteLine("PASS PC room rental: contract, grade, replay, swap, expiry and dimension isolation");
    }
}
