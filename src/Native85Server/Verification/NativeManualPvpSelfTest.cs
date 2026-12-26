using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Client = Native85Server.Verification.NativeNetworkRecoverySelfTest.Client;

namespace Native85Server.Verification;

internal static class NativeManualPvpSelfTest
{
    internal static async Task Buddies(NativePvfArchive archive,string directory)
    {
        var store = new LocalStore(Path.Combine(directory,"native85.db"));
        var a = store.Login("buddy-one",20,1);
        var b = store.Login("buddy-two",20,0);
        var templates = CharacterTemplates.Load(archive);
        Check(store.Create(a,"DuelOne"u8.ToArray(),templates[0])==0 && store.Create(b,"DuelTwo"u8.ToArray(),templates[11])==0);
        var firstRole = store.Characters(a.Id).Single();
        var secondRole = store.Characters(b.Id).Single();
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel = ChannelCatalog.Enabled(archive).First(c=>c.IntegratedPvp);
        async Task<Client> Connect(LocalAccount account)
        {
            var c=await Client.Connect(host,channel,limit.Token);
            await c.Login(account.Login); await c.Select(); return c;
        }
        byte[] Name(LocalCharacter role)
        {
            using var w=new PacketWriter();
            w.Byte((byte)channel.ServerGroup); w.Dstr(role.Name); return w.ToArray();
        }
        await using var first=await Connect(a);
        await first.ReadUntil(0,271);
        await using(var second=await Connect(b))
        {
            await second.ReadUntil(0,271);
            await second.Send(286,Name(firstRole));
            Check((await second.ReadUntil(1,286)).Body[1]==3);
            await first.Send(285,Name(secondRole));
            var request=new PacketReader((await second.ReadUntil(0,268)).Body);
            Check(request.Byte()==channel.ServerGroup && request.Dstr(29).SequenceEqual(firstRole.Name));
            await second.Send(286,Name(firstRole));
            Check((await second.ReadUntil(1,286)).Body[0]==1 && (await first.ReadUntil(1,285)).Body[0]==1);
            await first.Send(285,Name(secondRole)); Check((await first.ReadUntil(1,285)).Body[1]==18);
            await first.Send(288,[]);
            var list=new PacketReader((await first.ReadUntil(0,271)).Body);
            Check(list.I32()==1 && list.Byte()==channel.ServerGroup && list.Byte()==channel.ChannelId && list.Byte()==1 &&
                list.I32()==secondRole.Id && list.Bytes(30).AsSpan().StartsWith(secondRole.Name) &&
                list.Byte()==secondRole.Level && list.Byte()==secondRole.Job);
        }
        await first.ReadUntil(0,270);
        await first.Send(288,[]);
        var offline=new PacketReader((await first.ReadUntil(0,271)).Body);
        Check(offline.I32()==1 && offline.Byte()==channel.ServerGroup && offline.Byte()==255 && offline.Byte()==0);
        await using var again=await Connect(b);
        await first.ReadUntil(0,269);
        await again.Send(287,Name(firstRole));
        Check((await again.ReadUntil(1,287)).Body[0]==1);
        Check(store.PvpBuddies(firstRole.Id).Count==0 && store.PvpBuddies(secondRole.Id).Count==0);
        Console.WriteLine("PASS PvP buddies: mutual acceptance, duplicate and unsolicited response refusal, native online/offline list, reconnect and reciprocal deletion");
    }

    internal static async Task QuickRooms(NativePvfArchive archive,string directory)
    {
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var templates=CharacterTemplates.Load(archive);
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.Environment==8);
        using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(50));
        async Task<Client> Login(string name,byte job)
        {
            var account=store.Login(name,20,1);
            Check(store.Create(account,System.Text.Encoding.ASCII.GetBytes(name),templates[job])==0);
            var c=await Client.Connect(host,channel,timeout.Token);
            await c.Login(account.Login); await c.Select(); return c;
        }
        await using var first=await Login("QuickHost",0);
        await using var second=await Login("QuickGuest",11);
        await using var lobby=await Login("Watcher",2);
        await first.Send(98,[1]); Check((await first.ReadUntil(1,98)).Body[1]==4);
        await first.Send(98,[0]); Check((await first.ReadUntil(1,98)).Body[0]==1);
        var created=new PacketReader((await lobby.ReadUntil(0,41)).Body);
        Check(created.U16()==1); ushort room=created.U16();
        async Task Seat(byte index,byte team)
        {
            var r=new PacketReader((await lobby.ReadUntil(0,43)).Body);
            Check(r.U16()==room && r.Byte()==2 && r.Byte()==1 && r.Byte()==index && r.Byte()==team);
        }
        await first.Send(52,[1,254]); await Seat(1,254);
        await second.Send(98,[0]); Check((await second.ReadUntil(1,98)).Body[0]==1);
        await Seat(2,2);
        await second.Send(52,[0,254]); Check((await second.ReadUntil(1,52)).Body[1]==8);
        await first.Send(52,[2,254]); await Seat(2,255);
        await second.ReadUntil(0,10);
        await second.Send(98,[0]); Check((await second.ReadUntil(1,98)).Body[0]==1);
        var own=new PacketReader((await lobby.ReadUntil(0,41)).Body); Check(own.U16()==1 && own.U16()!=room);
        await first.Send(52,[1,255]); await Seat(1,255);
        await first.Send(52,[0,254]); await Seat(0,255);
        var end=new PacketReader((await lobby.ReadUntil(0,42)).Body);
        Check(end.U16()==room && end.Byte()==0);
        Console.WriteLine("PASS quick PvP: fallback creation, open seat search, closed seat skipped, kick authority, exclusion after kick, lobby notices and last occupant exit");
    }

    internal static async Task ChangeSettings(NativePvfArchive source,string directory)
    {
        const string arenaPath="etc/pvpmapbasicdata.etc";
        var rows=source.Tokens(arenaPath);
        int row=Enumerable.Range(0,rows.Count).Where(i=>rows[i].Text=="[pvp map basic data]").Skip(1).First();
        string pvf=Path.Combine(directory,"room-settings.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> {
            [arenaPath]=NativePvfFixture.ChangeToken(source,arenaPath,rows[row+4],1)
        });
        using var archive=new NativePvfArchive(pvf);
        var maps=new NativePvpArenaMaps(archive);
        ushort normal=Enumerable.Range(2,17).Select(i=>(ushort)i).First(i=>!maps.Properties(i).Deathmatch);
        ushort deathmatch=Enumerable.Range(1,19).Select(i=>(ushort)i).First(i=>maps.Properties(i).Deathmatch);
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var templates=CharacterTemplates.Load(archive);
        using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.Environment==8);
        async Task<Client> Connect(string name,byte job)
        {
            var account=store.Login(name,20,1);
            Check(store.Create(account,System.Text.Encoding.ASCII.GetBytes(name),templates[job])==0);
            var c=await Client.Connect(host,channel,timeout.Token);
            await c.Login(account.Login); await c.Select(); await c.Send(98,[0]); await c.ReadUntil(1,98);
            return c;
        }
        await using var leader=await Connect("ModeOwner",1);
        await using var guest=await Connect("ModeGuest",7);
        await guest.Send(54,[1]); Check((await guest.ReadUntil(1,54)).Body[1]==8);
        async Task VerifyTeams(byte mode,byte first,byte second)
        {
            await leader.Send(54,[mode]);
            var r=new PacketReader((await guest.ReadUntil(0,43)).Body);
            r.U16();
            byte observed=r.Byte(),count=r.Byte();
            if(count==1)
            {
                r=new PacketReader((await guest.ReadUntil(0,43)).Body);
                r.U16(); observed=r.Byte(); count=r.Byte();
            }
            Check(observed==mode && count==2);
            Check(r.Byte()==0 && r.Byte()==first); r.U16(); r.Byte();
            Check(r.Byte()==1 && r.Byte()==second);
        }
        await VerifyTeams(1,0,0);
        await VerifyTeams(2,1,2);
        async Task SetMap(ushort map,byte expectedMode)
        {
            using var w=new PacketWriter(); w.U16(map); await leader.Send(59,w.ToArray());
            var r=new PacketReader((await guest.ReadUntil(0,42)).Body);
            r.U16(); Check(r.Byte()==1 && r.Byte()==0 && r.U16()==map && r.Byte()==expectedMode);
        }
        await SetMap(deathmatch,5);
        await SetMap(normal,2);
        await leader.Send(52,[0,254]);
        var mgr=new PacketReader((await guest.ReadUntil(0,42)).Body);
        mgr.U16(); Check(mgr.Byte()==1 && mgr.Byte()==1 && mgr.U16()==normal);
        await using var replacement=await Connect("NewPlayer",9);
        using (var map = new PacketWriter())
        {
            map.U16(deathmatch);
            await guest.Send(59,map.ToArray());
            await replacement.ReadUntil(0,42);
        }
        await replacement.Send(53,[1]); await guest.ReadUntil(0,44);
        await guest.Send(53,[1]);
        var start=new PacketReader((await replacement.ReadUntil(0,45)).Body);
        Check(start.Byte()==deathmatch && start.Byte()==5);
        ushort killer = BitConverter.ToUInt16(guest.Seen.First(p => p.Class == 0 && p.Id == 2 && p.Body[0] == 1).Body,3);
        async Task Die()
        {
            await replacement.Send(55,BitConverter.GetBytes(killer));
            await guest.ReadUntil(0,46);
            await replacement.ReadUntil(0,46);
        }
        await Die();
        await replacement.Send(55,BitConverter.GetBytes(killer));
        Check((await replacement.ReadUntil(1,55)).Body[1]==18);
        await replacement.ReadUntil(0,120); await guest.ReadUntil(0,120);
        await Die();
        await guest.ReadUntil(0,49); await replacement.ReadUntil(0,49);
        foreach(var player in new[]{guest,replacement}) await player.Send(58,new byte[66]);
        var result = (await guest.ReadUntil(0,47)).Body;
        await replacement.ReadUntil(0,47);
        Check(result[10]==2 && BitConverter.ToUInt16(result,11)==killer
            && BitConverter.ToInt32(result,30)==2 && BitConverter.ToInt32(result,34)==0
            && BitConverter.ToInt32(result,57)==0 && BitConverter.ToInt32(result,61)==2);
        Console.WriteLine("PASS team deathmatch: first death, three-second revival, second kill ends match and both players receive official kill/death counters");
        Console.WriteLine("PASS room settings: team permissions, individual/team layouts, PVF deathmatch map transition, manager replacement and actual battle map");
    }

    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        var rules=new NativePvpBattleRules(new(archive),new(archive),8,0);
        NativePvpRoomPackets.RankedPlayer winner=new(1,101,120,2,true,new(1,789,new(1,0,0,0,0),0,1,false));
        NativePvpRoomPackets.RankedPlayer loser=new(2,102,60,1,false,new(2,500,new(0,1,0,0,0),0,0,false));
        foreach(int environment in new[]{8,13,16,14})
        {
            byte[] packet=NativePvpRoomPackets.End(winner,[winner,loser],rules with {Environment=environment},101,2);
            bool fair=environment is 14 or 16;
            int tail=11+27*2+9;
            if(BitConverter.ToInt32(packet,1)!=(fair ? 0 : 789) || packet[10]!=2 ||
                packet.Length!=tail+(fair ? 6 : 2) || fair && BitConverter.ToUInt32(packet,tail)!=0 ||
                packet[^2]!=1 || packet[^1]!=2)
                throw new InvalidDataException($"NOTI47 channel type {environment}: balance={BitConverter.ToInt32(packet,1)}, size={packet.Length}");
        }
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var accounts = new[] {store.Login("arena-owner",20,0), store.Login("arena-member",20,1)};
        var templates = CharacterTemplates.Load(archive);
        Check(store.Create(accounts[0],"ArenaHost"u8.ToArray(),templates[0]) == 0);
        Check(store.Create(accounts[1],"ArenaGuest"u8.ToArray(),templates[11]) == 0);
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel = ChannelCatalog.Enabled(archive).First(c => c.Environment == 8);
        await using var first = await Client.Connect(host,channel,timeout.Token);
        await first.Login(accounts[0].Login); await first.Select();
        using var create = new PacketWriter(); create.Byte(0); create.Dstr("Lorien"u8.ToArray());
        create.U16(1); create.Byte(1); create.Dstr("gate"u8.ToArray()); create.Byte(0);
        await first.Send(50,create.ToArray());
        var created = new PacketReader((await first.ReadUntil(0,41)).Body);
        Check(created.U16() == 1);
        ushort room = created.U16();
        Check(created.Byte() == 0 && created.Dstr(29).SequenceEqual("Lorien"u8) && created.Byte() == 1 &&
            created.Byte() == 0 && created.U16() == 1 && created.Byte() == 2);
        for (int i = 0; i < 8; i++) { Check(created.Byte() == (i == 0 ? 1 : 255)); created.U16(); created.Byte(); }
        Check(created.Byte() == 1);
        await using var second = await Client.Connect(host,channel,timeout.Token);
        await second.Login(accounts[1].Login); await second.Select();
        async Task Join(byte[] password)
        {
            using var req = new PacketWriter(); req.U16(room); req.Byte(1); req.Dstr(password);
            await second.Send(51, req.ToArray());
        }
        await Join("wrong"u8.ToArray()); Check((await second.ReadUntil(1,51)).Body[1] == 6);
        await Join("gate"u8.ToArray()); Check((await second.ReadUntil(1,51)).Body.AsSpan().StartsWith(new byte[] {1,0,0,0,0,0,0,0,0}));
        var seat = new PacketReader((await first.ReadUntil(0,43)).Body);
        Check(seat.U16() == room && seat.Byte() == 2 && seat.Byte() == 1 && seat.Byte() == 1 && seat.Byte() == 2);
        await first.Send(53,[1]); Check((await first.ReadUntil(1,53)).Body[1] == 22);
        await second.Send(53,[1]); await first.ReadUntil(0,44);
        await first.Send(53,[1]);
        Check((await first.ReadUntil(0,45)).Body[0] == 1);
        Check((await second.ReadUntil(0,45)).Body[0] == 1);
        Console.WriteLine("PASS normal PvP manual room creation, named listing, password, shared seats, readiness and selected map start");
        await CheckRelayRound(store, host, channel, templates, timeout.Token);
    }

    private static async Task CheckRelayRound(LocalStore store, ServerHost host, ChannelDefinition channel,
        IReadOnlyDictionary<byte,CharacterTemplate> templates, CancellationToken token)
    {
        var clients = new List<Client>();
        try
        {
            foreach (byte job in new byte[]{2,3,5,7})
            {
                string name = "Relay" + (char)('A'+job);
                var account = store.Login(name,20,1);
                Check(store.Create(account,System.Text.Encoding.ASCII.GetBytes(name),templates[job])==0);
                var client = await Client.Connect(host,channel,token);
                clients.Add(client);
                await client.Login(account.Login); await client.Select();
                await client.Send(98,[0]); Check((await client.ReadUntil(1,98)).Body[0]==1);
            }
            var leader = clients[0];
            await leader.Send(54,[3]); await clients[3].ReadUntil(0,43);
            foreach (var client in clients.Skip(1)) { await client.Send(53,[1]); await leader.ReadUntil(0,44); }
            await leader.Send(53,[1]);
            foreach (var client in clients) Check((await client.ReadUntil(0,45)).Body[1]==3);
            await clients[3].Send(112,[]);
            foreach (var client in clients) Check((await client.ReadUntil(0,113)).Body[0]==3);
            foreach (var client in clients)
            {
                var turn = new PacketReader((await client.ReadUntil(0,112)).Body);
                Check(turn.Byte()==2 && turn.Byte()==3 && turn.Byte()==1 && turn.Byte()==3 && turn.U16()>0
                    && turn.Byte()==1 && turn.Byte()==0);
            }
            ushort killer = BitConverter.ToUInt16(clients[3].Seen.First(p=>p.Class==0 && p.Id==2 && p.Body[0]==1).Body,3);
            await clients[1].Send(55,BitConverter.GetBytes(killer));
            foreach (var client in clients)
                Check((await client.ReadUntil(0,112)).Body.AsSpan().StartsWith(new byte[]{2,255,0,2,0}));
            await clients[2].Send(55,BitConverter.GetBytes(killer));
            foreach (var client in clients) await client.ReadUntil(0,49);
            foreach (var client in clients) await client.Send(58,new byte[66]);
            foreach (var client in clients)
            {
                var result = (await client.ReadUntil(0,47)).Body;
                int end = 11+result[10]*27;
                Check(result[10]==4 && BitConverter.ToUInt16(result,end+2)==killer
                    && result[end+10]==(client==clients[3] ? 2 : 0));
            }
            Console.WriteLine("PASS relay 2v2: volunteer opens, surviving fighter stays, next opponent enters and sweep is credited");
        }
        finally { foreach (var client in clients) await client.DisposeAsync(); }
    }

    private static void Check(bool value, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? expression = null)
    {
        if (!value) throw new InvalidDataException("Manual PvP: " + expression);
    }
}
