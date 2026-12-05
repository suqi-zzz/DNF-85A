using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Client = Native85Server.Verification.NativeNetworkRecoverySelfTest.Client;

namespace Native85Server.Verification;

internal static class NativeComboSkillSelfTest
{
    internal static async Task Fair(NativePvfArchive source,string directory)
    {
        const string points="etc/pvpskillpoint.etc", channels="etc/channel_info.etc";
        var table=source.Tokens(points);
        int first=NativePvfSections.FindUnique(table,points,"[skill point]")+1;
        var channelTokens=source.Tokens(channels);
        int group=0,environment=-1;
        for(int i=0;i<channelTokens.Count;i++)
        {
            if(channelTokens[i].Text=="[server]") { group=channelTokens[++i].ScanInt(channels); continue; }
            if(group==3 && i+3<channelTokens.Count && channelTokens[i].Type==2 && channelTokens[i].Integer==11 &&
                channelTokens[i+1].Type==9) { environment=i+3;break; }
        }
        Check(environment>=0);
        string path=Path.Combine(directory,"fair.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> {
            [points]=NativePvfFixture.ChangeToken(source,points,table[first+11*55],7654),
            [channels]=NativePvfFixture.ChangeToken(source,channels,channelTokens[environment],15)
        });
        using var fixtureArchive = new NativePvfArchive(path);
        var fixtureChannels = ChannelCatalog.Enabled(fixtureArchive);
        using var settings = new NativePvfResources(path, 1, fixtureChannels);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("fair-dedicated",20,1);
        var template=settings.Templates[0];
        Check(store.Create(account,"FairSkills"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        var original=store.LoadCharacter(account.Id,role.Id,template,settings.Archive).State;
        using var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open(); using var cmd=db.CreateCommand();
        cmd.CommandText="UPDATE characters SET level=60 WHERE id=$id; INSERT INTO character_pvp_result(character_id,result) VALUES($id,$rec)";
        cmd.Parameters.AddWithValue("$id",role.Id);
        byte[] record=new byte[132];record[20]=11;cmd.Parameters.AddWithValue("$rec",record);cmd.ExecuteNonQuery();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log=File.CreateText(Path.Combine(directory,"fair-skill-session.log"));log.AutoFlush=true;
        await using var host=new ServerHost(settings.Archive,directory,log, channelsForTest: fixtureChannels);
        var channel=settings.Channels.First(c=>c.ChannelId==11);
        Check(channel.IsPvpSkillTreeChannel);
        async Task<Client> Login()
        {
            var client=await Client.Connect(host,channel,deadline.Token);
            await client.Login(account.Login);await client.Select();return client;
        }
        await using(var client=await Login())
        {
            await client.Send(489,[0]);var r=new PacketReader((await client.ReadUntil(1,489)).Body);
            Check(r.Byte()==1 && r.Byte()==0); await client.ReadUntil(0,19);
        }
        FairSkillData Saved()
        {
            cmd.CommandText="SELECT document FROM native_fair_pvp_skill WHERE character_id=$id";
            return System.Text.Json.JsonSerializer.Deserialize<FairSkillData>((string)cmd.ExecuteScalar()!)!;
        }
        Check(Saved().First.Sp==7654 && Saved().First.Skills.Length>0);
        var normal=store.LoadCharacter(account.Id,role.Id,template,settings.Archive).State;
        Check(original.Sp==normal.Sp && original.Skills.SequenceEqual(normal.Skills));
        record[20]=9;cmd.Parameters["$rec"].Value=record;
        cmd.CommandText="UPDATE character_pvp_result SET result=$rec WHERE character_id=$id";cmd.ExecuteNonQuery();
        await using var again=await Login();
        await again.Send(489,[0]);Check((await again.ReadUntil(1,489)).Body[1]==12 && Saved().First.Sp==7654);
        Console.WriteLine("PASS fair skill storage: real channel selection, grade 11 reset to PVF 7654 SP, dungeon skills preserved, grade 9 refusal on relog");
    }

    internal static async Task Reset(NativePvfArchive archive,string directory)
    {
        using var settings=new NativePvfResources(archive.Path,1);
        string path=Path.Combine(directory,"native85.db");
        var store=new LocalStore(path);
        foreach(var template in settings.Templates.Values)
        {
            var account=store.Login("skillreset"+template.Job,20,0);
            Check(store.Create(account,System.Text.Encoding.ASCII.GetBytes("Reset"+(char)('A'+template.Job)),template)==0);
            var role=store.Characters(account.Id).Single();
            var owner=store.LoadCharacter(account.Id,role.Id,template,archive);
            byte tree=(byte)(template.Job%2);
            var old=owner.State with { SkillTreeIndex=(sbyte)tree,Sp=0,Skills=[owner.State.Skills[0]],
                InactiveSkillTree=new(owner.State.Skills,7,3) };
            using var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=path}.ToString());
            db.Open(); using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=55 WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id); cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(old));
            cmd.ExecuteNonQuery();
            int sp=Enumerable.Range(1,55).Sum(l=>NativeCharacterInitialData.SpAtLevelUp(archive,l));
            if(template.Job==9)
            {
                using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await using var host=new ServerHost(archive,directory,TextWriter.Null);
                await using var client=await Client.Connect(host,settings.Channels.First(c=>c.ChannelId==11),limit.Token);
                await client.Login(account.Login); await client.Select();
                await client.Send(489,[0]); Check((await client.ReadUntil(1,489)).Body[1]==19);
                await client.Send(489,[1]); Check((await client.ReadUntil(1,489)).Body.AsSpan().StartsWith(new byte[]{1,1}));
                await client.ReadUntil(0,19);
            }
            else Check(store.ResetSkills(role,settings,tree).Error==0);
            var saved=store.LoadCharacter(account.Id,role.Id,template,archive).State;
            Check(saved.Sp==sp && saved.Sfp==6 && saved.Skills.Length>0 && saved.InactiveSkillTree?.Sp==7 &&
                saved.InactiveSkillTree.Sfp==3 && saved.SkillTreeIndex==tree);
        }
        Console.WriteLine("PASS dungeon skill reset: all job templates, alternating active trees, SP and TP for level 55, inactive tree preserved");
    }

    internal static async Task Run(NativePvfArchive archive,string directory)
    {
        var catalog=NativeSkillCatalog.For(archive);
        var template=CharacterTemplates.Load(archive)[NativeComboSkills.Job];
        var containers=template.Skills.Take(6).Select(s=>(ushort)s.Id).Order().ToArray();
        var database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("combo-skills",20,1);
        Check(store.Create(account,"BlackKnight"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        var saved=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var learned=saved.Skills.Where(skill=>!containers.Contains(skill.Id) &&
            catalog.Get(template.Job,skill.Id) is {Active:true,Group:>=0 and <=3}).Take(3).ToArray();
        Check(learned.Length==3);
        var available=learned.Select(skill=>(ushort)skill.Id).ToArray();
        var extra=learned[2];
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log=new StringWriter(); await using var host=new ServerHost(archive,directory,log);
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        async Task<Client> Connect()
        {
            var client=await Client.Connect(host,channel,timeout.Token);
            await client.Login(account.Login); await client.Select();
            return client;
        }
        byte[] Edit(byte tree,ushort[] chain)
        {
            using var w=new PacketWriter(); w.Byte(tree); w.Byte(1); w.U16(containers[0]); w.Byte((byte)chain.Length);
            foreach(ushort skill in chain) w.U16(skill);
            return w.ToArray();
        }
        async Task<ushort[][]> Snapshot(Client client)
        {
            var found=client.Seen.LastOrDefault(p=>p.Class==0 && p.Id==445) ?? await client.ReadUntil(0,445);
            var r=new PacketReader(found.Body); r.Byte(); Check(r.Byte()==2);
            var result=new ushort[2][];
            for(int tree=0;tree<2;tree++)
            {
                Check(r.Byte()==tree && r.Byte()==6);
                foreach(ushort key in containers)
                {
                    Check(r.U16()==key && r.Byte()==6);
                    var chain=Enumerable.Range(0,6).Select(_=>r.U16()).ToArray();
                    if(key==containers[0]) result[tree]=chain;
                }
            }
            return result;
        }
        await using(var client=await Connect())
        {
            Check((await Snapshot(client)).All(row=>row.All(s=>s==0)));
            await client.Send(506,Edit(0,[available[0],containers[1],available[1]]));
            Check((await client.ReadUntil(1,506)).Body[0]==1);
            await client.Send(506,Edit(1,[available[1]])); Check((await client.ReadUntil(1,506)).Body[0]==1);
            await client.Send(506,Edit(2,[])); Check((await client.ReadUntil(1,506)).Body[1]==19);
        }
        await using var relog=await Connect();
        var snapshot=await Snapshot(relog);
        Check(snapshot[0].SequenceEqual(new ushort[]{available[0],available[1],0,0,0,0}) && snapshot[1][0]==available[1]);
        await relog.Send((ushort)CommandType.ENUM_CMDPACKET_CHANGE_SKILLSLOT,[0,extra.Slot,198]);
        Check((await relog.ReadUntil(1,(ushort)CommandType.ENUM_CMDPACKET_CHANGE_SKILLSLOT)).Body[0]==1);
        Check(store.LoadCharacter(account.Id,role.Id,template,archive).State.Skills.Any(s=>s.Slot==198 && s.Id==extra.Id));
        await relog.Send(508,[0]); Check((await relog.ReadUntil(1,508)).Body[0]==1);
        var final=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        Check(final.Skills.Any(s=>s.Id==extra.Id && s.Slot is >=6 and <=197 && s.Level==extra.Level) && final.Skills.All(s=>s.Slot!=198));
        Console.WriteLine("PASS Black Knight combo bars: PVF containers, independent trees, recursive command removed, reconnect and extension reset preserving learned skill");
    }
    private static void Check(bool result,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? expression=null)
    { if(!result) throw new InvalidDataException("Combo skills: "+expression); }
}
