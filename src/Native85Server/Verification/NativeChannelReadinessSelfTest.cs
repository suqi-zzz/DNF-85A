using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeChannelReadinessSelfTest
{
    internal static async Task Zombie(NativePvfArchive archive,string directory)
    {
        using var resources=new NativePvfResources(archive.Path,1);
        var channel=resources.Channels.SingleOrDefault(c=>c.ChannelId==186)
            ?? throw new InvalidDataException("VM 启用的 186 生化禁区没有列入频道目录");
        Check(channel.ServerGroup==3 && channel.Environment==19 && channel.NameKey=="channel_info_cname_171" &&
            channel.DungeonGroup=="[zombie]" && channel.BonusDungeons.SetEquals(new[]{3100,3101}),"zombie channel VM directory row");
        var template=resources.Templates[0];
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("zombie-channel",20,1);
        Check(store.Create(account,"ZombieEntry"u8.ToArray(),template)==0,"create isolated zombie channel character");
        var role=store.Characters(account.Id).Single();
        WorldState Reload()=>store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var ordinary=Reload();
        var town=resources.Towns.Towns.Values.Single(t=>t.Resource.Equals("town/ZombiMode.twn",StringComparison.OrdinalIgnoreCase));
        var gate=town.Areas[town.GateArea];
        var exit=town.Areas.Values.Single(a=>a.Type=="[dungeon gate]");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await using var host=new ServerHost(archive,directory,TextWriter.Null);
        var listeners=new ConcurrentDictionary<int,TcpListener>();
        Task serving=host.Run(timeout.Token,port=>listeners[port]=new TcpListener(IPAddress.Loopback,0));
        try
        {
            while(!listeners.TryGetValue(host.ChannelPort,out var discovery) || Port(discovery)==0)
            {
                if(serving.IsCompleted) await serving;
                await Task.Delay(10,timeout.Token);
            }
            int directoryPort=Port(listeners[host.ChannelPort]);
            var advertised=await ReadPopulation(directoryPort,timeout.Token);
            Check(advertised[186]==(100,0) && !advertised.ContainsKey(187) && !advertised.ContainsKey(188) &&
                listeners.ContainsKey(30186),"186 listener, native capacity and initial population");
            string script=System.Text.Encoding.ASCII.GetString(await ReadDirectory(directoryPort,9,timeout.Token));
            int[] expected=[1,6,11,12,13,14,15,16,17,18,19,20,21,22,23,24,52,53,54,55,56,161,186];
            Check(advertised.Keys.SequenceEqual(expected) && listeners.ContainsKey(30161) &&
                script.Contains("161\t`<4::channel_info_cname_731>`\t16\t`[none]`"),"161 fair free missing from Siroco directory, listener or script");
            Check(script.Contains("186\t`<4::channel_info_cname_171>`\t19\t`[zombie]`") &&
                script.Contains("`[zombie]`\n`<4::channel_info_dname_18>`\n3100\n3101\n"),"directory serves both native zombie rows");
            await using(var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
            {
                await client.Login(account.Login);await client.Select();
                await client.Send(439,[]);await client.ReadUntil(1,439);
                Check((await ReadPopulation(directoryPort,timeout.Token))[186]==(100,1),"selected zombie channel counts player");
                Check(client.Seen.Any(p=>p.Class==0 && p.Id==19),"selected zombie channel sends character skills");
                var entry=client.Seen.Last(p=>p.Class==0 && p.Id==24).Body;
                Check(entry[0]==town.Id && entry[1]==gate.Id && BitConverter.ToUInt16(entry,6)==gate.Arguments[0] &&
                    BitConverter.ToUInt16(entry,8)==gate.Arguments[1],"zombie channel must spawn at its own PVF gate");
                await client.Send(36,[(byte)town.Id,(byte)exit.Id,220,0,0,1,5,0,0,0,0]);
                await client.Send(439,[]);await client.ReadUntil(1,439);
                Check(client.Seen.Last(p=>p.Class==0 && p.Id==24).Body.AsSpan().StartsWith(new byte[]{(byte)town.Id,(byte)exit.Id}),
                    "zombie gate to dungeon area");
                await client.Send(35,[221,0,1,1,5,0,0]);await client.Send(439,[]);await client.ReadUntil(1,439);
                await client.Send(36,[(byte)town.Id,254,220,0,0,1,5,0,0,0,0]);
                Check((await client.ReadUntil(1,36)).Body[0]==0,"invalid zombie town area");
                await client.Send(15,[]);await client.ReadUntil(0,27);
                var leaving=client.Seen.Last(p=>p.Class==0 && p.Id==23).Body;
                Check(leaving[2]==town.Id && leaving[3]==255 && BitConverter.ToUInt16(leaving,4)==221 &&
                    BitConverter.ToUInt16(leaving,6)==257,"zombie selector uses current area coordinates");
                await client.Send(132,[]);
                var returned=(await client.ReadUntil(0,24)).Body;
                Check(returned[0]==town.Id && returned[1]==exit.Id,"zombie selector returns to the same channel area");
            }
            Check((await ReadPopulation(directoryPort,timeout.Token))[186]==(100,0),"zombie channel releases population on logout");
            var hendon=resources.Towns.Towns[2];
            var entryGate=hendon.Areas[hendon.GateArea];
            foreach(int id in new[]{52,53,54,55,56})
            {
                var duel=resources.Channels.Single(c=>c.ChannelId==id);
                Check(advertised[id]==(100,0) && listeners.ContainsKey(duel.Port),"PvP channel directory and listener "+id);
                await using var player=await NativeNetworkRecoverySelfTest.Client.Connect(host,duel,timeout.Token);
                await player.Login(account.Login);await player.Select();
                var entry=player.Seen.Last(p=>p.Class==0 && p.Id==24).Body;
                Check(entry[0]==hendon.Id && entry[1]==entryGate.Id && BitConverter.ToUInt16(entry,6)==entryGate.Arguments[0] &&
                    BitConverter.ToUInt16(entry,8)==entryGate.Arguments[1],$"PvP {id} expected Hendon gate, got {entry[0]}/{entry[1]}");
                await player.Send(36,[2,1,220,0,0,1,5,0,0,0,0]);
                await player.Send(35,[221,0,1,1,5,0,0]);await player.Send(439,[]);await player.ReadUntil(1,439);
                Check(player.Seen.Last(p=>p.Class==0 && p.Id==24).Body.AsSpan().StartsWith(new byte[]{2,1}),"PvP area change "+id);
                var persisted=Reload();
                Check((persisted.Village,persisted.Area,persisted.X,persisted.Y,persisted.Direction)==
                    (ordinary.Village,ordinary.Area,ordinary.X,ordinary.Y,ordinary.Direction),"PvP position changed ordinary save "+id);
            }
            Console.WriteLine("PASS 52 free and 53-56 graded PvP: directory, login, Hendon gate, movement, ordinary position preserved");
            var fair=resources.Channels.Single(c=>c.ChannelId==161);
            Check(fair.Environment==16 && fair.IsPvp && fair.IsPvpSkillTreeChannel && fair.Port==30161 &&
                resources.PvpChannels.MaximumGrade(fair)==34 && advertised[161]==(100,0),"161 environment, capacity and rank 34");
            var fighter=store.Login("fair-161",20,1);
            Check(store.Create(fighter,"FairDuel"u8.ToArray(),template)==0,"fair channel fixture");
            var duelist=store.Characters(fighter.Id).Single();
            store.GmSetPvpGrade(duelist,resources,11);
            await using(var player=await NativeNetworkRecoverySelfTest.Client.Connect(host,fair,timeout.Token))
            {
                await player.Login(fighter.Login);await player.Select();await player.ReadUntil(0,353);
                Check(player.Seen.Last(p=>p.Class==0 && p.Id==24).Body[0]==10 &&
                    (await ReadPopulation(directoryPort,timeout.Token))[161]==(100,1),"161 enters fair town and counts one player");
                await player.Send(403,[2,0,0]);Check((await player.ReadUntil(1,403)).Body[0]==1,"161 grade 11 equipment");
                await player.Send(98,[0]);Check((await player.ReadUntil(1,98)).Body[0]==1,"161 grade 11 room entry");
            }
            Check((await ReadPopulation(directoryPort,timeout.Token))[161]==(100,0),"161 logout population");
            Console.WriteLine("PASS 161 fair free: directory, fair town, grade 11 equipment, room and population 0/1/0");
            var saved=Reload();
            Check((saved.Village,saved.Area,saved.X,saved.Y,saved.Direction)==
                (ordinary.Village,ordinary.Area,ordinary.X,ordinary.Y,ordinary.Direction),"zombie town must not move normal character");
            Console.WriteLine("PASS VM Siroco 186: directory and listener 30186, encrypted login/selection, population 0/1/0");
        }
        finally
        {
            timeout.Cancel();
            try { await serving; }
            catch(OperationCanceledException) when(timeout.IsCancellationRequested) { } // Run observes the test's shutdown token.
        }
    }

    internal static async Task Run(NativePvfArchive source, string directory)
    {
        Directory.CreateDirectory(directory);
        string live = Path.Combine(directory, "Script.pvf");
        string staged = Path.Combine(directory, "updated.pvf");
        File.Copy(source.Path, live);
        const string resource = "etc/channel_info.etc";
        var existing = LocalChannelTable.Channels;
        var rawChannels = ChannelCatalog.Enabled(source);
        var exported = System.Text.Encoding.UTF8.GetString(ChannelScript.Export(source, ChannelCatalog.ActiveServerGroup))
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var serverTags = exported.Where(line => line is "[server]" or "[/server]").ToArray();
        Check(serverTags.SequenceEqual(new[] {"[server]", "[/server]"}) &&
            exported[Array.IndexOf(exported, "[server]") + 1] == ChannelCatalog.ActiveServerGroup.ToString(),
            "realm filtering removes the complete excluded sections and retains a balanced Siroco section");
        int[] newIds = Enumerable.Range(1, 255).Except(rawChannels.Select(channel => channel.ChannelId)).Take(2).ToArray();
        var tokens = source.Tokens(resource);
        int firstRow = Enumerable.Range(0, tokens.Count - 1).Single(index => tokens[index].Text == "[server]"
            && tokens[index + 1].Integer == ChannelCatalog.ActiveServerGroup) + 2;
        byte[] settings = NativePvfFixture.ChangeToken(source, resource, tokens[firstRow], (uint)newIds[0]);
        int nextRow = firstRow;
        ChannelCatalog.ReadRow(tokens, ref nextRow, ChannelCatalog.ActiveServerGroup, out int? nameTable);
        NativePvfFixture.ChangeToken(source, resource, tokens[nextRow], (uint)newIds[1], settings);
        const string literalName = "測試頻道";
        var replacements = new Dictionary<string,byte[]>();
        int tail = firstRow + (nameTable.HasValue ? 3 : 2);
        // The first two war-room modes have no dungeon; mode 2 has a real destination.
        NativePvfFixture.ChangeTokenType(source, resource, tokens[tail + 5], 2, 1, settings);
        using var edited = new MemoryStream();
        using var rowWriter = new BinaryWriter(edited);
        edited.Write(settings.AsSpan(0, tokens[firstRow + 1].SourceOffset));
        rowWriter.Write((byte)7); rowWriter.Write(NativePvfFixture.EnsureString(source, replacements, literalName));
        edited.Write(settings.AsSpan(tokens[tail].SourceOffset, 13 * 5));
        rowWriter.Write((byte)7); rowWriter.Write(NativePvfFixture.EnsureString(source, replacements, ""));
        edited.Write(settings.AsSpan(tokens[nextRow].SourceOffset));
        replacements[resource] = edited.ToArray();
        const string serverParameter = "etc/serverparameter.etc";
        var parameters = source.Tokens(serverParameter);
        int lastVersion = Enumerable.Range(0, parameters.Count)
            .Last(i => parameters[i].Type == 5 && parameters[i].Text == "[script version]") + 1;
        uint originalVersion = parameters[lastVersion].Raw;
        uint updatedVersion = originalVersion ^ 1;
        replacements[serverParameter] = NativePvfFixture.ChangeToken(source, serverParameter, parameters[lastVersion], updatedVersion);
        NativePvfFixture.Write(source, staged, replacements);
        using (var updated = new NativePvfArchive(staged))
        {
            var rows = ChannelCatalog.Enabled(updated);
            var weights = rawChannels[0].Modifiers.ToArray();
            weights[2] = 1f;
            Check(rows.Count == rawChannels.Count && rows[0].NameKey == literalName && rows[0].Modifiers.SequenceEqual(weights) &&
                rows[1].NameKey == rawChannels[1].NameKey, "literal channel name, numeric grid and next row retain their fields");
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        using var log = new ShutdownLog();
        using var archive = new NativePvfArchive(live);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var account = store.Login("channel-population", 20, 1);
        Check(store.Create(account, "ChannelCount"u8.ToArray(), CharacterTemplates.Load(archive)[0]) == 0,
            "create the character used for channel population checks");
        var cfg = Directory.CreateDirectory(Path.Combine(directory, "cfg")).FullName;
        File.WriteAllText(Path.Combine(cfg, "channel.cfg"),
            "this_ip=127.0.0.1\nthis_tcp_port=7001\n[SERVER]\nthis_ip '127.0.0.2'\nthis_tcp_port '7101' // VM directory\n[bridge]\nthis_tcp_port=65536\n");
        Check(NativeChannelSchedule.Load(directory).DirectoryEndpoint.Equals(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 7101)),
            "the original local client can select its configured loopback alias and directory port");
        var populationChannel = existing.Single(c => c.ChannelId == 12);
        File.WriteAllText(Path.Combine(cfg, $"siroco{populationChannel.ChannelId}.cfg"), "max_user_num = 237");
        await using var stun = new NativeStunService(Enumerable.Repeat(new IPEndPoint(IPAddress.Loopback, 0), 3).ToArray());
        await VerifyStun(stun, deadline.Token);
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots")) { Stun = stun };
        archive.Dispose();
        var listeners = new ConcurrentDictionary<int, TcpListener>();
        TcpListener Bind(int port)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listeners[port] = listener;
            return listener;
        }
        try
        {
            await host.Run(deadline.Token, port => port == existing[1].Port
                ? throw new SocketException((int)SocketError.AddressAlreadyInUse) : Bind(port));
            throw new InvalidDataException("启动时应拒绝已占用的游戏端口。");
        }
        catch (SocketException error) when (error.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            Check(!listeners.ContainsKey(host.ChannelPort) && Port(listeners[existing[0].Port]) == 0,
                "failed startup releases earlier binds before advertising the directory");
        }
        Task serving = host.Run(deadline.Token, Bind);
        try
        {
            await WaitForLog("PVF_ACTIVE generation=1 ");
            Check(host.ChannelPort == 7101, "directory listener uses the server section of the native channel.cfg");
            int discoveryPort = Port(listeners[host.ChannelPort]);
            Check(await ReplyType(discoveryPort, 1) == 3, "baseline list is served after startup binds");
            await using (var counter = await NativeNetworkRecoverySelfTest.Client.Connect(host, populationChannel, deadline.Token))
            {
                await counter.Login(account.Login);
                Check(counter.Seen.Single(p => p.Class == 0 && p.Id == 416).Body[0] == 0,
                    "fresh account receives an empty notice list before selection");
                var before = await ReadPopulation(discoveryPort, deadline.Token);
                Check(before[11] == (1000, 0) && before[populationChannel.ChannelId] == (237, 0),
                    "directory uses the VM capacity and local per-channel override, and excludes unselected users");
                await counter.Select();
                var selection = counter.Seen.Single(p => p.Class == 1 && p.Id == 4);
                ushort ownUid = BinaryPrimitives.ReadUInt16LittleEndian(selection.Body.AsSpan(9));
                foreach (byte mode in new byte[] { 0, 1 })
                {
                    var original = counter.Seen.First(p => p.Class == 0 && p.Id == 2 && p.Body[0] == mode);
                    await counter.Send(8, [255, 255, mode]);
                    using var request = new PacketWriter();
                    request.U16(ownUid); request.Byte(mode);
                    await counter.Send(8, request.ToArray());
                    var refreshed = await counter.ReadUntil(0, 2);
                    Check(refreshed.Body.SequenceEqual(original.Body),
                        "self USERINFO refresh carries the same character as the entry notification");
                }
                Check(counter.Seen.Single(p => p.Class == 0 && p.Id == 440).Body[0] == 0,
                    "first selection loads an empty character notice list");
                using (var mark = new PacketWriter())
                {
                    mark.U32(64);
                    await counter.Send(501, mark.ToArray());
                    Check((await counter.ReadUntil(1,475)).Body[0] == 1,
                        "character notice uses the original shared acknowledgement");
                }
                foreach (uint index in new uint[] { 127, 0, 8, 127 })
                {
                    using var mark = new PacketWriter();
                    mark.U32(index);
                    await counter.Send(475, mark.ToArray());
                    Check((await counter.ReadUntil(1,475)).Body[0] == 1, "notice acknowledgement is replay safe");
                }
                Check((await ReadPopulation(discoveryPort, deadline.Token))[populationChannel.ChannelId] == (237, 1),
                    "directory includes the selected character in its own channel");
            }
            Check((await ReadPopulation(discoveryPort, deadline.Token))[populationChannel.ChannelId] == (237, 0),
                "disconnect removes the character from the published population");
            await using (var returning = await NativeNetworkRecoverySelfTest.Client.Connect(host, populationChannel, deadline.Token))
            {
                await returning.Login(account.Login);
                var loginSequence = returning.Seen.Select(p => (p.Class, p.Id)).ToList();
                var notice = returning.Seen.Single(p => p.Class == 0 && p.Id == 416);
                Check(notice.Body.AsSpan().StartsWith(new byte[] { 3, 0, 8, 127 }) &&
                    loginSequence.IndexOf((0,416)) > loginSequence.LastIndexOf((0,183)) &&
                    loginSequence.IndexOf((0,416)) < loginSequence.IndexOf((1,1)),
                    "reconnect restores ordered account notices between auction service status and login ACK");
                await returning.Select();
                Check(returning.Seen.Single(p => p.Class == 0 && p.Id == 440).Body.AsSpan().StartsWith(new byte[] { 1,64 }),
                    "reselection restores the character's own notice independently of account notices");
            }
            await using var signedIn = await NativeNetworkRecoverySelfTest.Client.Connect(host, populationChannel, deadline.Token);
            VerifyAdvertisedStun(signedIn.Seen.Single(packet => packet.Class == 0 && packet.Id == 1).Body, stun);
            Check((await signedIn.LoginWithScriptVersion("baseline-pvf", originalVersion)).Body[0] == 1,
                "baseline login accepts the original script version");
            var auctionStatus = signedIn.Seen.Where(p => p.Class == 0 && p.Id == 183).ToArray();
            Check(signedIn.Seen.Single(p => p.Class == 0 && p.Id == 416).Body[0] == 0,
                "another account cannot inherit seen notices");
            Check(auctionStatus.Length == 2 && auctionStatus[0].Body.AsSpan().StartsWith(new byte[] { 0,1 }) &&
                auctionStatus[1].Body.AsSpan().StartsWith(new byte[] { 1,0 }) && signedIn.Seen[^1].Class == 1 &&
                signedIn.Seen[^1].Id == 1, "gold and point auction availability precede the login acknowledgement");
            await using var pendingLogin = await NativeNetworkRecoverySelfTest.Client.Connect(host, populationChannel, deadline.Token);
            var originalScript = await ReadDirectory(discoveryPort, 9, deadline.Token);
            var originalList = await ReadDirectory(discoveryPort, 1, deadline.Token);
            var originalListeners = listeners.ToArray();
            int[] expectedIds = [1, 6, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 52, 53, 54, 55, 56, 161, 186];
            Check((await ReadPopulation(discoveryPort, deadline.Token)).Keys.SequenceEqual(expectedIds)
                && listeners.Keys.Order().SequenceEqual(expectedIds.Select(id => 30000 + id).Append(host.ChannelPort).Order()),
                "the directory binds and advertises the fixed Siroco channels including the VM event channel");
            File.Move(staged, live, true);
            await WaitForLog("PVF_ACTIVE generation=2 ");
            var updatedList = await ReadDirectory(discoveryPort, 1, deadline.Token);
            var updatedScript = await ReadDirectory(discoveryPort, 9, deadline.Token);
            Check(originalList.SequenceEqual(updatedList) && originalScript.SequenceEqual(updatedScript)
                && originalListeners.All(pair => listeners[pair.Key] == pair.Value),
                "editing PVF channel identities, name and weights keeps both directory replies and all listeners");
            var mismatch = await pendingLogin.LoginWithScriptVersion("outdated-pvf", originalVersion);
            Check(mismatch.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 23 }),
                "a greeting before PVF replacement and login after it returns the native version error");
            await pendingLogin.Serving.WaitAsync(deadline.Token);
            await signedIn.Send(439, []);
            Check((await signedIn.ReadUntil(1, 439)).Body[0] == 1,
                "an authenticated connection remains usable after the login script version changes");
            await using (var updatedLogin = await NativeNetworkRecoverySelfTest.Client.Connect(host, populationChannel, deadline.Token))
            {
                Check((await updatedLogin.LoginWithScriptVersion("updated-pvf", updatedVersion)).Body[0] == 1,
                    "login accepts the last script version in the published server parameters");
            }
            using var idle = new TcpClient();
            await idle.ConnectAsync(IPAddress.Loopback, discoveryPort, deadline.Token);
            using NetworkStream idleStream = idle.GetStream();
            await idleStream.WriteAsync(ChannelWire.Frame(11, new byte[32]), deadline.Token);
            byte[] greeting = new byte[11];
            await idleStream.ReadExactlyAsync(greeting, deadline.Token);
            Check(greeting[1] == 12 && BinaryPrimitives.ReadUInt32LittleEndian(greeting.AsSpan(2)) == 47,
                "idle connection has entered the server's read loop");
            var bootstrap = new byte[36];
            await idleStream.ReadExactlyAsync(bootstrap, deadline.Token);
            Check(BinaryPrimitives.ReadInt32LittleEndian(bootstrap)==0, "unknown channel key requests the current key");
            lock (log)
            {
                string connection = log.ToString().Split(Environment.NewLine)
                    .Last(line => line.Contains(" CONNECT session=", StringComparison.Ordinal));
                string session = connection.Split("session=", 2)[1].Split(' ', 2)[0];
                log.WaitForDisconnect(session, deadline.Token);
            }
            using (var aes = System.Security.Cryptography.Aes.Create())
            using (var second = new TcpClient())
            {
                aes.Key = bootstrap.AsSpan(4,16).ToArray();
                var plain = new byte[16]; "dnf_game"u8.CopyTo(plain);
                var encrypted = aes.EncryptEcb(plain,System.Security.Cryptography.PaddingMode.None);
                await second.ConnectAsync(IPAddress.Loopback,discoveryPort,deadline.Token);
                await using var checkStream = second.GetStream();
                await checkStream.WriteAsync(ChannelWire.Frame(11,encrypted),deadline.Token);
                var response = new byte[47];
                await checkStream.ReadExactlyAsync(response,deadline.Token);
                Check(response[1]==12 && BinaryPrimitives.ReadInt32LittleEndian(response.AsSpan(11))==1 &&
                    response.AsSpan(15).IndexOfAnyExcept((byte)0)<0, "known discovery key is accepted across connections");
                await checkStream.WriteAsync(ChannelWire.Frame(11,[]),deadline.Token);
                Check(await checkStream.ReadAsync(new byte[1],deadline.Token)==0,"truncated channel greeting is rejected");
            }


            Task disposal = host.DisposeAsync().AsTask();
            try
            {
                await log.DisconnectReached.Task.WaitAsync(deadline.Token);
                Check(!disposal.IsCompleted && !serving.IsCompleted,
                    "shutdown waits for an accepted connection to finish its cleanup");
            }
            finally { log.ReleaseDisconnect.TrySetResult(); }
            await disposal.WaitAsync(deadline.Token);
            Check(serving.IsCompleted && listeners.Values.All(listener => Port(listener) == 0),
                "disposal completes after the listener task and all owned sockets close");
            Check(await idleStream.ReadAsync(new byte[1], deadline.Token) == 0,
                "global shutdown closes the accepted socket without another request");
        }
        finally
        {
            deadline.Cancel();
            try { await serving; }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
        }
        Console.WriteLine("PASS fixed Siroco directory and listeners across PVF replacement; partial startup bind rollback");
        Console.WriteLine("PASS encrypted login uses the published PVF script version and rejects stale clients with error 23");
        Console.WriteLine("PASS loopback shutdown drains an accepted idle connection before disposing resources");

        async Task WaitForLog(string marker)
        {
            while (true)
            {
                lock (log)
                    if (log.ToString().Contains(marker, StringComparison.Ordinal)) return;
                if (serving.IsCompleted)
                {
                    await serving;
                    throw new InvalidDataException("Listener stopped before logging " + marker);
                }
                await Task.Delay(20, deadline.Token);
            }
        }

        async Task<byte?> ReplyType(int port, byte request)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, deadline.Token);
            using NetworkStream stream = client.GetStream();
            await stream.WriteAsync(ChannelWire.Frame(request, []), deadline.Token);
            byte[] header = new byte[2];
            if (await stream.ReadAsync(header.AsMemory(0, 1), deadline.Token) == 0) return null;
            await stream.ReadExactlyAsync(header.AsMemory(1), deadline.Token);
            return header[1];
        }
    }

    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    private static async Task<byte[]> ReadDirectory(int port, byte request, CancellationToken token)
    {
        using var socket = new TcpClient();
        await socket.ConnectAsync(IPAddress.Loopback, port, token);
        var stream = socket.GetStream();
        async Task<byte[]> Exchange(byte id, byte[] data)
        {
            await stream.WriteAsync(ChannelWire.Frame(id,data), token);
            var header = new byte[11];
            await stream.ReadExactlyAsync(header, token);
            int size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(2));
            Check(size is >= 11 and < 131072, "directory response length");
            var payload = new byte[size-11];
            await stream.ReadExactlyAsync(payload, token);
            return payload;
        }
        var greeting = await Exchange(11,new byte[32]);
        var encrypted = await Exchange(request,[]);
        using var compressed = new MemoryStream(encrypted);
        using var zlib = new System.IO.Compression.ZLibStream(compressed,System.IO.Compression.CompressionMode.Decompress);
        using var buffer = new MemoryStream();
        await zlib.CopyToAsync(buffer,token);
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = greeting.AsSpan(4,16).ToArray();
        return aes.DecryptEcb(buffer.ToArray(),System.Security.Cryptography.PaddingMode.None);
    }

    private static async Task<Dictionary<int,(int Capacity,int Online)>> ReadPopulation(int port, CancellationToken token)
    {
        var reader = new PacketReader(await ReadDirectory(port, 1, token));
        Check(reader.I32() == 1, "only one active realm");
        reader.Bytes(20);
        int count = reader.I32();
        var result = new Dictionary<int,(int,int)>();
        for (int i=0;i<count;i++)
        {
            string name = System.Text.Encoding.ASCII.GetString(reader.Bytes(20)).TrimEnd('\0');
            result.Add(int.Parse(name.AsSpan(4),System.Globalization.CultureInfo.InvariantCulture),(reader.I32(),reader.I32()));
            reader.Bytes(20);
        }
        return result;
    }

    private static async Task VerifyStun(NativeStunService stun, CancellationToken token)
    {
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int sourcePort = ((IPEndPoint)client.Client.LocalEndPoint!).Port;
        foreach (var (destination, message, reply) in new[] { (0,(byte)1,0), (1,(byte)1,1), (0,(byte)5,2) })
        {
            await client.SendAsync(new byte[] { message }, stun.Endpoints[destination], token);
            var result = await client.ReceiveAsync(token);
            Check(result.RemoteEndPoint.Equals(stun.Endpoints[reply]) && result.Buffer.Length == 7 &&
                result.Buffer.AsSpan(0,5).SequenceEqual(new byte[] {2,1,0,0,127}) &&
                BinaryPrimitives.ReadUInt16LittleEndian(result.Buffer.AsSpan(5)) == sourcePort,
                "UDP binding returns the observed endpoint from the requested socket");
        }
        await client.SendAsync(new byte[128], stun.Endpoints[2], token);
        Check((await client.ReceiveAsync(token)).Buffer.AsSpan().SequenceEqual(new byte[] {128,0}),
            "MTU check replies with the received length");
    }

    private static void VerifyAdvertisedStun(byte[] encoded, NativeStunService stun)
    {
        var decoded = encoded.Select(b => (byte)((byte)((b<<6)|(b>>2))^0xB5)).ToArray();
        var fields = new PacketReader(decoded);
        fields.Bytes(GameWire.KeyMaterial.Length); fields.Ascii(64); fields.Bytes(15);
        Check(fields.I32() == 3 && stun.Endpoints.All(ep => fields.Ascii(16) == ep.Address.ToString()) &&
            fields.I32() == stun.Endpoints[0].Port && fields.I32() == stun.Endpoints[1].Port &&
            fields.I32() == (int)CommandType.ENUM_CMDPACKET_END && fields.I32() == (int)NotificationType.ENUM_NOTIPACKET_END &&
            fields.Remaining == 0, "game greeting advertises only bound endpoints and the complete command ranges");
    }

    private sealed class ShutdownLog : StringWriter
    {
        private string? _marker;
        private CancellationToken _deadline;
        internal TaskCompletionSource DisconnectReached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource ReleaseDisconnect { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void WaitForDisconnect(string session, CancellationToken deadline)
        {
            _marker = " DISCONNECT session=" + session;
            _deadline = deadline;
        }

        public override void WriteLine(string? value)
        {
            base.WriteLine(value);
            if (_marker != null && value?.EndsWith(_marker, StringComparison.Ordinal) == true)
            {
                DisconnectReached.TrySetResult();
                ReleaseDisconnect.Task.Wait(_deadline);
            }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException("Channel readiness selftest failed: " + message);
    }
}
