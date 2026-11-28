using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Microsoft.Data.Sqlite;
using Client=Native85Server.Verification.NativeNetworkRecoverySelfTest.Client;

namespace Native85Server.Verification;

internal static class NativeMarbleSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory,bool finish=false)
    {
        const string file="event/bluemarble/bluemarble.blu";
        byte[] data=NativePvfFixture.ChangeAfter(source,file,"[player max]",1,2);
        NativePvfFixture.ChangeAfter(source,file,"[enter level]",1,1,data);
        NativePvfFixture.ChangeAfter(source,file,"[enter count]",1,1,data);
        NativePvfFixture.ChangeAfter(source,file,"[dice value]",2,1,data);
        string pvf=Path.Combine(directory,"marble.pvf");
        var replacements=new Dictionary<string,byte[]> { [file]=data };
        if(finish)
        {
            var tags=source.Tokens(file);
            int pos=NativePvfSections.FindUnique(tags,file,"[boss dungeon list]")+1;
            while(tags[pos].Type!=5)
            {
                NativePvfFixture.ChangeToken(source,file,tags[pos],1,data);
                NativePvfFixture.ChangeToken(source,file,tags[pos+2],3001,data);pos+=3;
            }
            foreach(var name in NativeCharacterInitialData.Index(source,"event/bluemarble/bluemarblemap.lst").Values)
            {
                string mapFile="event/bluemarble/"+name;
                var cells=source.Tokens(mapFile);int tileStart=NativePvfSections.FindUnique(cells,mapFile,"[tile]")+1;
                var raw=source.Read(mapFile);
                var end=cells.First(v=>v.Type==5 && v.Text=="[/tile]");
                // Keep the start and final tile as a two-cell board for the terminal-room test.
                replacements[mapFile]=[..raw[..cells[tileStart+2].SourceOffset],..raw[(end.SourceOffset-10)..]];
            }
        }
        NativePvfFixture.Write(source,pvf,replacements);
        using var resources=new NativePvfResources(pvf,1);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(50));
        using var log=File.CreateText(Path.Combine(directory,"marble-session.log"));log.AutoFlush=true;
        await using var host=new ServerHost(resources.Archive,directory,log);
        var channel=resources.Channels.First(c=>c.ChannelId==11);
        async Task<Client> Enter(string name,byte job)
        {
            var account=store.Login(name,20,1);
            if(store.Create(account,System.Text.Encoding.ASCII.GetBytes(name),resources.Templates[job])!=0) throw new InvalidDataException("marble fixture");
            if(finish)
            {
                using var setup=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
                setup.Open();using var cmd=setup.CreateCommand();
                cmd.CommandText="UPDATE characters SET level=41 WHERE account_id=$id";cmd.Parameters.AddWithValue("$id",account.Id);cmd.ExecuteNonQuery();
            }
            var c=await Client.Connect(host,channel,deadline.Token);
            await c.Login(account.Login);await c.Select();return c;
        }
        await using var a=await Enter("BoardOne",1);await using var b=await Enter("BoardTwo",7);
        await a.Send(98,[2]);
        if(!(await a.ReadUntil(1,98)).Body.AsSpan().StartsWith(new byte[]{0,8})) throw new InvalidDataException("inactive marble");
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());db.Open();
        using var c=db.CreateCommand();
        c.CommandText="INSERT INTO dnf_event_log(event_type,server_id,start_time,end_time,parameter1,parameter2) VALUES(95,0,0,0,0,0)";
        c.ExecuteNonQuery();
        await a.Send(98,[2]); var first=new PacketReader((await a.ReadUntil(0,430)).Body);
        int room=first.U16(); if(first.Byte()!=1 || first.Byte()!=0) throw new InvalidDataException("first board seat");
        await b.Send(98,[2]); await b.ReadUntil(0,430);
        var full=new PacketReader((await a.ReadUntil(0,430)).Body);
        if(full.U16()!=room || full.Byte()!=2) throw new InvalidDataException("marble matching");
        await a.Send(493,[0]); await a.ReadUntil(0,432);
        if((await b.ReadUntil(0,436)).Body[0]!=1) throw new InvalidDataException("marble entry charge");
        int map=(await b.ReadUntil(0,432)).Body[0];
        if(!resources.MarbleBoard.Maps.ContainsKey(map)) throw new InvalidDataException("marble map");
        await b.Send(493,[1]);
        var dice=(await a.ReadUntil(0,431)).Body;
        if(dice[0]!=1 || dice[1]!=1) throw new InvalidDataException("marble dice");
        var assigned=new PacketReader((await b.ReadUntil(0,434)).Body);
        if(finish)
        {
            int dungeon=assigned.U16();
            if(dungeon!=3001) throw new InvalidDataException("terminal tile dungeon "+dungeon);
            await b.Send(493,[2]); await b.ReadUntil(1,493);
            await b.Send(15,[]); await b.ReadUntil(0,27);
            using var selector=new PacketWriter();selector.U16((ushort)dungeon);selector.Byte(resources.MarbleBoard.Difficulty(dungeon));selector.U16(0);
            await b.Send(16,selector.ToArray()); var mapPacket=await b.ReadUntil(0,29);
            await b.Send(37,new byte[8]); await b.ReadUntil(0,30);
            for(int i=0;i<mapPacket.Body[16];i++)
            {
                int offset=17+16*i;
                ushort uid=BitConverter.ToUInt16(mapPacket.Body,offset+6);
                await b.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(uid,false,true));
                await b.ReadUntil(0,38);
            }
            await b.ReadUntil(0,31);
            await b.Send(493,[4]); await b.ReadUntil(1,493);
            if((await a.ReadUntil(0,433)).Body[0]!=1) throw new InvalidDataException("marble winner");
            await b.Send(493,[4]);await b.ReadUntil(1,493);
            foreach(var (name,job,rank) in new[]{("BoardOne",1,1),("BoardTwo",7,0)})
            {
                var account=store.Login(name,20,1);var role=store.Characters(account.Id).Single();
                var reward=resources.MarbleBoard.Rewards[rank];
                var state=store.LoadCharacter(account.Id,role.Id,resources.Templates[(byte)job],resources.Archive).State;
                if(state.Items.Where(i=>i.ItemId==reward.Item).Sum(i=>i.Count)!=reward.Count)
                    throw new InvalidDataException("marble reward ranks");
            }
            await b.Send(493,[5]); await b.ReadUntil(0,430);
            Console.WriteLine("PASS Blue Marble terminal tile: assigned dungeon entry, room clear, two ranked rewards exactly once, return to board");
        }
        await a.Send(493,[6]);await a.ReadUntil(1,493);
        await a.Send(98,[2]);
        if(!(await a.ReadUntil(1,98)).Body.AsSpan().StartsWith(new byte[]{0,23})) throw new InvalidDataException("marble limit");
        Console.WriteLine("PASS Blue Marble: event activation, two town roles, full room, daily admission, board roll, leave and exhausted entry");
    }
}
