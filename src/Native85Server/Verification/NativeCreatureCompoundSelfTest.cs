using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeCreatureCompoundSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string file="etc/compoundcreaturejpn.etc";
        string path=Path.Combine(directory,"compound-creature.pvf");
        var bytes=NativePvfFixture.ChangeAfter(source,file,"[rare rate]",1,10000);
        var t=source.Tokens(file);int first=NativePvfSections.FindUnique(t,file,"[Rare Creature]")+1;
        NativePvfFixture.ChangeToken(source,file,t[first],63006,bytes);
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [file]=bytes });
        using var resources=new NativePvfResources(path,1);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);var buyer=store.Login("pet-mixer",20,1);
        var template=resources.Templates[7];if(store.Create(buyer,"PetMixer"u8.ToArray(),template)!=0) throw new InvalidDataException("pet fixture");
        var role=store.Characters(buyer.Id).Single();
        WorldState Reload()=>store.LoadCharacter(buyer.Id,role.Id,template,resources.Archive).State;
        var supplied=LocalStore.InsertNativeItems(Reload(),[(2675001,2)],NativeItemCatalog.For(resources.Archive));
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());db.Open();
        using var sql=db.CreateCommand(); sql.Parameters.AddWithValue("$role",role.Id);
        sql.CommandText="INSERT INTO creature_item_ids(charac_no) VALUES($role) RETURNING ui_id";
        WorldItem Egg(int slot,int id)=>new("creature",slot,id,1,0){AdditionalInfo=checked((int)(long)sql.ExecuteScalar()!),
            SealState=1,Creature=new(true,100,0,0)};
        var left=Egg(0,63006); var right=Egg(1,63017);
        sql.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$role";
        sql.Parameters.AddWithValue("$state",JsonSerializer.Serialize(supplied.State with {Items=[..supplied.State.Items,left,right]}));sql.ExecuteNonQuery();
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log=File.CreateText(Path.Combine(directory,"pet-compound-session.log"));log.AutoFlush=true;
        await using var host=new ServerHost(resources.Archive,directory,log);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,resources.Channels.First(c=>c.ChannelId==11),limit.Token);
        await client.Login(buyer.Login);await client.Select();
        using var order=new PacketWriter(); order.U16((ushort)supplied.Changed.Single().Slot);order.U16(0);order.U16(1);
        var frame=client.Encode(226,order.ToArray());
        sql.CommandText="CREATE TRIGGER fail_mix BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'fixture'); END";sql.ExecuteNonQuery();
        await client.Write(frame);if((await client.ReadUntil(1,226)).Body[0]!=0 || Reload().Items.Count(i=>i.Creature!=null)!=2)
            throw new InvalidDataException("pet compound rollback");
        sql.CommandText="DROP TRIGGER fail_mix";sql.ExecuteNonQuery();
        await client.Write(frame);var r=new PacketReader((await client.ReadUntil(1,226)).Body);
        if(r.Byte()!=1 || r.Byte()!=3) throw new InvalidDataException("pet compound reply");
        foreach(var (space,slot) in new[]{(0,supplied.Changed.Single().Slot),(7,0),(7,1)})
            if(r.Byte()!=space || r.U16()!=slot || r.I32()!=1) throw new InvalidDataException("pet compound consumption");
        if(r.U16()!=0) throw new InvalidDataException("pet output slot");
        int result=r.I32(); if(r.Byte()!=1 || result!=63006 && result!=t[first+2].Integer) throw new InvalidDataException("rare result");
        await client.Write(frame);if((await client.ReadUntil(1,226)).Body[0]!=0) throw new InvalidDataException("pet compound replay");
        var pet=Reload().Items.Single(i=>i.Creature!=null);
        sql.CommandText="SELECT count(*) FROM creature_item_ids WHERE charac_no=$role";
        if(pet.ItemId!=result || pet.Slot!=0 || pet.AdditionalInfo==left.AdditionalInfo || pet.AdditionalInfo==right.AdditionalInfo ||
            (long)sql.ExecuteScalar()! != 1 || Reload().Items.Single(i=>i.ItemId==2675001).Count!=1)
            throw new InvalidDataException("pet instance replacement");
        Console.WriteLine("PASS pet compound: two original UIDs, PVF rare gate, atomic rollback, consumption, replacement UID and replay");
    }
}
