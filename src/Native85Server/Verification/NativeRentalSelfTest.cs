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
        async Task<PacketReader> Rent(byte kind,byte choice)
        {
            await client.Send(491,[kind,1,0,choice]);
            return new((await client.ReadUntil(1,491)).Body);
        }
        var denied=await Rent(2,0);
        if(denied.Byte()!=0 || denied.Byte()!=8) throw new InvalidDataException("rental event inactive");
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
        Console.WriteLine($"PASS dimension rental: event gating, active PVF weapon +7 and {before.Length-1} class items, invalid choice and replacement");
    }
}
