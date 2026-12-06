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
        cmd.CommandText="UPDATE native_fair_pvp_skill SET document=json_set(document,'$.First.Sp',321,'$.First.Sfp',7) WHERE character_id=$id";
        Check(cmd.ExecuteNonQuery()==1);
        cmd.CommandText="INSERT INTO native_account_contracts(account_id,realm,type,start_utc,end_utc,restrict_code) VALUES($account,0,33,$start,$end,0)";
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        cmd.Parameters.AddWithValue("$account",account.Id);cmd.Parameters.AddWithValue("$start",now-1);cmd.Parameters.AddWithValue("$end",now+600);
        cmd.ExecuteNonQuery();
        await using(var lethe=await Login())
        {
            var before=Saved();
            int start=lethe.Seen.Count;
            await lethe.Send(210,[1]);
            var reset=await lethe.ReadUntil(1,210);
            if(reset.Body[0]!=1) throw new InvalidDataException($"公平频道有效遗忘契约 CMD210 返回 {Convert.ToHexString(reset.Body)}");
            var after=Saved();
            Check(before.First.Sp==321 && after.First.Sp==7654 && after.First.Sfp==7 && after.First.Skills.SequenceEqual(before.First.Skills)
                && after.LetheBackup is {Sp:321,Sfp:7} backup && backup.Skills.SequenceEqual(before.First.Skills)
                && after.Second.Sp==before.Second.Sp && after.Second.Sfp==before.Second.Sfp && after.Second.Skills.SequenceEqual(before.Second.Skills)
                && lethe.Seen.Skip(start).Any(packet=>packet.Class==0 && packet.Id==19));
            var dungeon=store.LoadCharacter(account.Id,role.Id,template,settings.Archive).State;
            Check(dungeon.OneDayLetheBackup==null && dungeon.Sp==normal.Sp && dungeon.Skills.SequenceEqual(normal.Skills));
            Console.WriteLine("PASS fair CMD210 uses the configured 7654 SP budget and preserves both dungeon trees");
        }
        // A character can still have a confirmed flag when another character renews the account entitlement.
        cmd.CommandText="UPDATE native_fair_pvp_skill SET document=json_set(document,'$.LetheState',2) WHERE character_id=$id";
        Check(cmd.ExecuteNonQuery()==1);
        await using(var renewed=await Login())
        {
            var resumed=Saved();
            if(resumed.LetheState!=1 || resumed.LetheBackup is not {Sp:7654,Sfp:7})
                throw new InvalidDataException("有效契约重登仍保留已确认标志或前一次试用备份");
            var treeNotice=renewed.Seen.Where(p=>p.Class==0 && p.Id==180).ToArray();
            Check(treeNotice.Length==1 && treeNotice[0].Body.AsSpan().StartsWith(new byte[]{2,1}));
        }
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
        // Older saves may place the same skill in its group, an unrelated group, and the extended bar.
        var group=catalog.Get(template.Job,extra.Id).Group;
        byte ordinary=final.Skills.Single(s=>s.Id==extra.Id).Slot;
        byte misplaced=checked((byte)Enumerable.Range(6,192).First(slot=>NativeSkillCatalog.SlotGroup(slot)!=(int)group &&
            NativeSkillCatalog.SlotGroup(slot)!=4 && final.Skills.All(s=>s.Slot!=slot)));
        var legacy=final with {Skills=[extra with {Slot=misplaced,Level=1},..final.Skills.Where(s=>s.Id!=extra.Id),
            extra with {Slot=ordinary,Level=2},extra with {Slot=198,Level=3}]};
        void SaveLegacy(WorldState state)
        {
            using var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=database}.ToString());
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(state));cmd.Parameters.AddWithValue("$id",role.Id);
            Check(cmd.ExecuteNonQuery()==1);
        }
        SaveLegacy(legacy);
        var move=relog.Encode(28,[0,ordinary,198]);
        await relog.Write(move);
        Check((await relog.ReadUntil(1,28)).Body.AsSpan().StartsWith(new byte[]{1,unchecked((byte)legacy.SkillTreeIndex),ordinary,198}));
        var swapped=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        Check(swapped.Skills.Contains(extra with {Slot=ordinary,Level=3}) && swapped.Skills.Contains(extra with {Slot=198,Level=2}) &&
            swapped.Skills.Contains(extra with {Slot=misplaced,Level=1}) && swapped.Sp==legacy.Sp && swapped.Sfp==legacy.Sfp);
        await relog.Write(move);
        await relog.Send(439,[]);await relog.ReadUntil(1,439);
        Check(store.LoadCharacter(account.Id,role.Id,template,archive).State.Skills.SequenceEqual(swapped.Skills));
        SaveLegacy(legacy);
        await relog.Send(508,[0]);Check((await relog.ReadUntil(1,508)).Body[0]==1);
        var merged=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        Check(merged.Skills.Contains(extra with {Slot=ordinary,Level=3}) && merged.Skills.Contains(extra with {Slot=misplaced,Level=1})
            && merged.Skills.All(s=>s.Slot!=198) && merged.GetSkillTree(1).Skills.SequenceEqual(legacy.GetSkillTree(1).Skills));
        // At level one selection can legitimately trim a synthetic rank. Use real level progression before checking relog.
        using(var resources=new NativePvfResources(archive.Path,1))
            store.GmSetLevel(role,55,resources);
        await relog.DisposeAsync();
        await using var nextLogin=await Connect();
        var stored=store.LoadCharacter(account.Id,role.Id,template,archive);
        Check(stored.State.Skills.Contains(extra with {Slot=ordinary,Level=3}) && stored.State.Skills.Contains(extra with {Slot=misplaced,Level=1}) &&
            stored.State.Skills.All(s=>s.Slot!=198) && nextLogin.Seen.Last(p=>p.Class==0 && p.Id==19).Body.AsSpan().StartsWith(WorldPackets.Skills(stored,catalog)));
        Console.WriteLine($"PASS legacy CMD28/CMD508: duplicate move replay rejected; group slot {ordinary} rank 3, unrelated slot {misplaced} rank 1 on relog");
        Console.WriteLine("PASS Black Knight combo bars: PVF containers, independent trees, recursive command removed, reconnect and extension reset preserving learned skill");
    }
    private static void Check(bool result,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? expression=null)
    { if(!result) throw new InvalidDataException("Combo skills: "+expression); }
}
