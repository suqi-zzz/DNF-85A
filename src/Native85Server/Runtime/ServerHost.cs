using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed class ServerHost : IAsyncDisposable
{
    internal const int ChannelPort = 7001;
    private const int NativeStaminaTimerSeconds = 60;
    private readonly IReadOnlyList<ChannelDefinition> _channels;
    private readonly NativePvfRuntime _pvf;
    private readonly string _startupInfo;
    private readonly LocalStore _store;
    private readonly string? _dprotoDirectory;
    private readonly NativeDungeonRecovery _clearRecovery;
    private readonly TimeProvider _time;
    private readonly int _checkoutResetHour;
    private readonly NativeChannelSchedule _channelSchedule;
    private readonly NativeChannelCapacity _channelCapacity;
    internal NativeStunService? Stun { private get; init; }
    private readonly NativeAuctionLetters _auctionLetters;
    private readonly NativeWorldSessions _worldSessions;
    private readonly object _clearFlowGate = new();
    private readonly WorldUidAllocator _worldUids = new();
    // Reconciliation publishes a new set after all binds. Readers never mutate it.
    private HashSet<int> _readyChannelPorts = [];
    private readonly object _lifecycle = new();
    private readonly CancellationTokenSource _stop = new();
    private Task? _runTask;
    private Task? _disposeTask;
    private readonly TextWriter _log;
    private readonly ChannelWire _channelWire;
    private readonly Func<NativePvfArchive, NativeTutorialMonsterDropGenerator> _tutorialDropGenerator;
    private readonly Func<NativePvfArchive, byte, TutorialScene>? _tutorialSceneFactoryForTest;
    private readonly int? _tutorialStartMapForTest;

    internal ServerHost(NativePvfArchive archive, string dataDirectory, TextWriter log, TimeProvider? time = null,
        Func<NativePvfArchive, NativeTutorialMonsterDropGenerator>? tutorialDropGenerator = null,
        Func<NativePvfArchive, byte, TutorialScene>? tutorialSceneFactoryForTest = null,
        int? tutorialStartMapForTest = null, int? checkoutResetHour = null, string? snapshotTempRootForTest = null)
    {
        _log = log;
        _time = time ?? TimeProvider.System;
        _channelWire = new(_time);
        if (checkoutResetHour is < 0 or > 23)
            throw new ArgumentOutOfRangeException(nameof(checkoutResetHour));
        _channelSchedule = NativeChannelSchedule.Load(dataDirectory);
        _channelCapacity = new NativeChannelCapacity(dataDirectory);
        _auctionLetters = new(dataDirectory);
        _checkoutResetHour = checkoutResetHour ?? _channelSchedule.ResetHour;
        _tutorialDropGenerator = tutorialDropGenerator ?? NativeTutorialMonsterDropGenerator.For;
        _tutorialSceneFactoryForTest = tutorialSceneFactoryForTest;
        _tutorialStartMapForTest = tutorialStartMapForTest;
        _pvf = new(archive.Path, snapshotTempRootForTest: snapshotTempRootForTest);
        try
        {
        using var settingsLease = _pvf.Acquire();
        var settings = settingsLease.Resources;
        // This standalone database belongs to Siroco. Only publish and listen
        // to that actual PVF group; another group must never share its roster.
        _channels = settings.Channels;
        foreach (var channel in _channels) _ = ChannelCatalog.GroupName(channel.ServerGroup);
        _startupInfo = $"jobs={settings.Templates.Count} tutorial-says={settings.TutorialInfo.Says.Count} tutorial-monster-scripts={settings.Tutorial.MonsterResources.Count} tutorial-object-scripts={settings.Tutorial.PassiveObjectResources.Count} pvf-generation={settings.Generation}";
        _store = new LocalStore(Path.Combine(dataDirectory, "native85.db"));
        _store.BindLegacyGoldAuctionTerms(settings, Log);
        _worldSessions = new(_time, _store, Log);
        string sdkDirectory = Path.GetFullPath(Path.Combine(dataDirectory, "dproto85"));
        if (Directory.Exists(sdkDirectory)) _dprotoDirectory = sdkDirectory;
        _clearRecovery = new(_store, _time);
        }
        catch { _pvf.Dispose(); throw; }
    }
    internal Task Run(CancellationToken cancellationToken, Func<int, TcpListener>? listenerForTest = null)
    {
        // Register the task before it can bind sockets or call the injected factory.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task run;
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposeTask != null, this);
            if (_runTask is { IsCompleted: false }) throw new InvalidOperationException("服务已在运行。");
            _runTask = run = RunListeners(start.Task, cancellationToken, listenerForTest);
        }
        start.SetResult();
        return run;
    }

    private async Task RunListeners(Task start, CancellationToken cancellationToken, Func<int, TcpListener>? listenerForTest)
    {
        await start.ConfigureAwait(false);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var workers = new List<Task>();
        var sessions = new ConcurrentDictionary<TcpClient, Task>();
        var active = new Dictionary<int, (TcpListener Listener, CancellationTokenSource Stop)>();
        void Add(int port, ChannelDefinition? channel)
        {
            linked.Token.ThrowIfCancellationRequested();
            var listener = listenerForTest?.Invoke(port) ?? new TcpListener(IPAddress.Loopback, port);
            if (linked.IsCancellationRequested)
            {
                listener.Stop();
                linked.Token.ThrowIfCancellationRequested();
            }
            listener.Start();
            var stop = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
            active.Add(port, (listener, stop));
            workers.Add(Accept(listener, channel, stop.Token, linked.Token, sessions));
        }
        void Remove(int port)
        {
            var removed = active[port]; removed.Stop.Cancel(); removed.Listener.Stop(); removed.Stop.Dispose();
            active.Remove(port);
        }
        void Reconcile(IReadOnlyList<ChannelDefinition> channels)
        {
            var wanted = channels.Select(channel => channel.Port).ToHashSet();
            var added = new List<int>();
            try
            {
                foreach (var channel in channels)
                {
                    if (active.ContainsKey(channel.Port)) continue;
                    Add(channel.Port, channel);
                    added.Add(channel.Port);
                }
                linked.Token.ThrowIfCancellationRequested();
            }
            catch
            {
                foreach (int port in added) Remove(port);
                throw;
            }
            Volatile.Write(ref _readyChannelPorts, wanted);
            foreach (int port in active.Keys.Where(port => port != ChannelPort && !wanted.Contains(port)).ToArray())
                Remove(port);
        }
        try
        {
            Reconcile(_channels);
            Add(ChannelPort, null);
            Log($"READY native85-only groups={_channels.Select(c => c.ServerGroup).Distinct().Count()} channels={_channels.Count} {_startupInfo} channel-port={ChannelPort} sdk-configured={_dprotoDirectory != null}");
            foreach (var group in _channels.GroupBy(c => c.ServerGroup))
                Log($"CHANNELS group={group.Key} name={ChannelCatalog.GroupName(group.Key)} count={group.Count()} types={string.Join(',', group.Select(c => c.Environment).Distinct().Order())}");
            long generation = 0;
            DateOnly? publishedAuctionDate = null;
            while (!linked.IsCancellationRequested)
            {
                _channelWire.RotateIfDue();
                try
                {
                    using var lease = _pvf.Acquire(); var settings = lease.Resources;
                    if (generation != settings.Generation)
                    {
                        Reconcile(settings.Channels);
                        generation = settings.Generation;
                        Log($"PVF_ACTIVE generation={generation} channels={settings.Channels.Count} tutorial-maps={settings.Tutorial.Monsters.Count}");
                    }
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or SocketException)
                { Log($"PVF_UPDATE rejected reason={e.Message}"); }
                workers.RemoveAll(static worker => worker.IsCompletedSuccessfully);
                try { RecoverClears(); }
                catch (Exception e) when (e is IOException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
                { Log($"CLEAR_RECOVERY deferred reason={e.Message}"); }
                try
                {
                    long now = _time.GetUtcNow().ToUnixTimeSeconds();
                    var local = DateTimeOffset.FromUnixTimeSeconds(now).ToOffset(TimeSpan.FromHours(8));
                    var date = DateOnly.FromDateTime(local.DateTime);
                    if (local.Hour == 6 && publishedAuctionDate != date)
                    {
                        _store.PublishGoldAuctionPrices();
                        publishedAuctionDate = date;
                    }
                    foreach (var key in _store.DueUnbidGoldAuctions(now))
                    {
                        try
                        {
                            if (_store.ReturnExpiredGoldAuction(key, now) is { } delivery)
                                _worldSessions.PublishMail(delivery.Account, delivery.Character);
                        }
                        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or Microsoft.Data.Sqlite.SqliteException)
                        { Log($"AUCTION_EXPIRY deferred listing={Convert.ToHexString(key)} reason={e.Message}"); }
                    }
                    var soldKeys = _store.DueGoldAuctions(now,true);
                    if (soldKeys.Count != 0)
                    {
                        using var lease = _pvf.Acquire();
                        foreach (var key in soldKeys)
                        {
                            try
                            {
                                foreach (var delivery in _store.SettleExpiredGoldBid(key,now,lease.Resources,_auctionLetters))
                                    _worldSessions.PublishMail(delivery.Account,delivery.Character);
                            }
                            catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException or OverflowException)
                            { Log($"AUCTION_EXPIRY deferred listing={Convert.ToHexString(key)} reason={e.Message}"); }
                        }
                    }
                }
                catch (Microsoft.Data.Sqlite.SqliteException e)
                { Log($"AUCTION_EXPIRY scan deferred code={e.SqliteErrorCode}"); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
                { Log($"AUCTION_EXPIRY deferred reason={e.Message}"); }
                await Task.Delay(1000, linked.Token);
            }
        }
        finally
        {
            Volatile.Write(ref _readyChannelPorts, []);
            try { await linked.CancelAsync(); }
            finally
            {
                foreach (int port in active.Keys.ToArray()) Remove(port);
                try { await Task.WhenAll(workers); }
                catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
                finally
                {
                    // All accept loops have ended. Only completed sessions can now disappear.
                    await Task.WhenAll(sessions.Values).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }
            }
        }
    }
    private async Task Accept(TcpListener listener, ChannelDefinition? channel, CancellationToken acceptToken,
        CancellationToken sessionToken, ConcurrentDictionary<TcpClient, Task> sessions)
    {
        try
        {
            while (!acceptToken.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(acceptToken);
                Task session = Serve(client, channel, sessionToken);
                sessions[client] = session;
                _ = session.ContinueWith(completed =>
                {
                    _ = completed.Exception;
                    sessions.TryRemove(client, out _);
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        catch (Exception e) when (acceptToken.IsCancellationRequested && e is OperationCanceledException or SocketException or ObjectDisposedException) { }
    }
    private async Task Serve(TcpClient client, ChannelDefinition? channel, CancellationToken token)
    {
        Guid id = Guid.NewGuid();
        using (client)
        {
            try
            {
                client.NoDelay = true;
                Log($"CONNECT session={id} endpoint={(channel == null ? "channel" : $"{channel.ServerGroup}/{channel.ChannelId}")}");
                if (channel == null) await ServeChannel(client.GetStream(), ((IPEndPoint)client.Client.LocalEndPoint!).Address, token);
                else await ServeGame(client, channel, id, token);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or SocketException or OperationCanceledException or ArgumentException)
            { Log($"END session={id} reason={e.Message}"); }
            catch (Exception e) { Log($"ERROR session={id} {e.GetType().Name}: {e.Message}"); }
            finally { Log($"DISCONNECT session={id}"); }
        }
    }
    private async Task ServeChannel(NetworkStream stream, IPAddress localAddress, CancellationToken token)
    {
        var wire = _channelWire;
        while (!token.IsCancellationRequested)
        {
            byte[] header = new byte[11]; await stream.ReadExactlyAsync(header, token);
            int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(2)));
            if (length is < 11 or > 65536) throw new InvalidDataException("频道帧长度无效。");
            byte[] body = new byte[length - 11]; await stream.ReadExactlyAsync(body, token);
            using var settingsLease = _pvf.Acquire();
            var settings = settingsLease.Resources;
            if (header[1] is 1 or 9)
            {
                var ready = Volatile.Read(ref _readyChannelPorts);
                if (settings.Channels.Any(channel => !ready.Contains(channel.Port)))
                    throw new IOException("当前 PVF 的频道监听尚未全部就绪。");
            }
            byte[] response;
            switch (header[1])
            {
                case 11: response = wire.ConnectReply(body); break;
                case 9: response = wire.Reply(10, settings.ChannelScript, true); break;
                case 1:
                    using (var list = new PacketWriter())
                    {
                        var groups = settings.Channels.GroupBy(c => c.ServerGroup).ToArray();
                        list.I32(groups.Length);
                        foreach (var group in groups)
                        {
                            list.FixedAscii(ChannelCatalog.GroupName(group.Key), 20); list.I32(group.Count());
                            foreach (var channel in group)
                            {
                                list.FixedAscii($"#ch.{channel.ChannelId}", 20);
                                list.I32(_channelCapacity.For(channel.ChannelId));
                                list.I32(_worldSessions.ChannelPopulation(channel));
                                list.FixedAscii(localAddress.ToString(), 16); list.I32(channel.Port);
                            }
                        }
                        response = wire.Reply(3, list.ToArray(), true);
                    }
                    break;
                default: throw new InvalidDataException($"未实现频道请求 {header[1]}。");
            }
            Log($"CHANNEL request={header[1]} reply={response[1]} bytes={response.Length}");
            await stream.WriteAsync(response, token);
        }
    }
    // Isolated protocol tests can model future PVF channel types without editing the pinned archive.
    internal async Task ServeGame(TcpClient client, ChannelDefinition channel, Guid id, CancellationToken token,
        int? channelEnvironmentOverrideForTest = null)
    {
        if (channel.ServerGroup != ChannelCatalog.ActiveServerGroup)
            throw new InvalidDataException("本地角色库归属希罗克，拒绝其他大区连接。");
        using var wire = new GameWire(); var stream = client.GetStream();
        async Task SendSdkNotification(NotificationType type, byte[] payload) =>
            await stream.WriteAsync(wire.EncodeSdkNotification(type, payload), token);
        await using var sdk = _dprotoDirectory == null ? null :
            new NativeDprotoSession(_dprotoDirectory, SendSdkNotification, token);
        await using var inbox = new NativeGameInbox(stream, token, _time);
        using var helloLease = _pvf.Acquire();
        using var sessionResources = new NativePvfSession(_pvf);
        NativePvfResources settings = helloLease.Resources;
        channel = settings.Channels.SingleOrDefault(value => value.ServerGroup == channel.ServerGroup && value.ChannelId == channel.ChannelId)
            ?? throw new InvalidDataException("该频道已从当前原生 PVF 中移除。");
        if (channelEnvironmentOverrideForTest is int testEnvironment)
            channel = channel with { Environment = testEnvironment };
        using var worldUidLease = _worldUids.Allocate();
        ushort worldUid = worldUidLease.Id;
        using var selectedAuthority = _worldSessions.ForConnection(id, channel.ServerGroup, channel.ChannelId, channel.IsPvp, inbox.Publications, worldUid);
        Log($"WORLD_UID session={id} uid={worldUid}");
        LocalAccount? account = null;
        NativeUdpReport peerNetwork = default;
        short[] gameEtcOptions = NativeGameOptionPackets.Defaults();
        byte[] quickChatOptions = new byte[NativeGameOptionPackets.QuickChatBytes * 2];
        var sessionOnlyCoolTimes = new Dictionary<int, long>();
        byte quickChatDirtySegments = 0;
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible;
        IReadOnlyList<LocalCharacter> roster = [];
        long? lastRosterMove = null;
        long? lastPurchaseSequence = null, lastSaleSequence = null, lastRedeemSequence = null,
            lastUpgradeSequence = null, lastLockSequence = null;
        WorldRedeemItem[] displayedRedeemItems = [];
        byte[]? publishedDailyShops = null;
        byte? publishedCraneIndex = null;
        LoadedCharacter? activeCharacter = null;
        bool gameMasterMode = false;
        var mailCursor = new NativeMailCursor();
        bool mailboxLoaded = false;
        long? highestRequestSequence = null;
        (byte Type, byte[] Text)? clientHotkey = null;
        bool dungeonSelectionOpen = false;
        bool tutorialDungeonStarted = false;
        var questRewardThrottle = new NativeQuestRewardThrottle(_time);
        TutorialRun? tutorialRun = null;
        int? initialSelectionDungeon = null;
        bool globalTutorialSelected = false;
        bool IsGateArea(int village, int area) => settings.Towns.Towns.TryGetValue(village, out var town)
            && town.Areas.TryGetValue(area, out var townArea) && townArea.Type == "[gate]";
        bool IsSeriaRoom(int village, int area)
        {
            bool legacy = (village == 1 && area == 1) || (village == 2 && area == 5)
                || (village == 3 && area == 2) || (village == 4 && area == 1)
                || (village == 5 && area == 1) || (village == 6 && area == 4)
                || (village == 9 && area == 2) || (village == 11 && area == 3);
            if (legacy || village < 12) return legacy;
            return settings.Towns.Towns.TryGetValue(village, out var town)
                && NativeTownCatalog.IsSeriaRoom(town, area);
        }
        CharacterStatistics? characterStatistics = null;
        PlayResultReport? playResult = null;
        long? nextClearRecovery = null;
        long? returnTownDeadline = null;
        long? nextStaminaTimer = null;
        var cardPublications = new Dictionary<Guid, long>();
        void PlanRecovery(NativeDungeonRecoveryResult recovered)
        {
            var deadlines = recovered.Rounds.Where(round => !round.Settled && round.NextDeadlineMilliseconds != null)
                .Select(round => round.NextDeadlineMilliseconds!.Value).ToArray();
            nextClearRecovery = deadlines.Length == 0 ? null : deadlines.Min();
            if (recovered.Failures.Count != 0)
            {
                long retry = checked(_time.GetUtcNow().ToUnixTimeMilliseconds() + 5000);
                nextClearRecovery = nextClearRecovery == null ? retry : Math.Min(nextClearRecovery.Value, retry);
            }
        }
        void PlanPendingClears()
        {
            var pending = _store.PendingDungeonRounds(account!.Id, activeCharacter!.Character.Id);
            nextClearRecovery = pending.Count == 0 ? null : pending.Select(round => round.NextDeadlineMilliseconds
                ?? _time.GetUtcNow().ToUnixTimeMilliseconds()).Min();
        }
        async Task Send(byte cls, ushort code, byte[] body)
        {
            byte[]? wrapped = sdk == null ? null : await sdk.Wrap(cls, code, body);
            byte[] frame = wrapped == null ? wire.Encode(cls, code, body) :
                wire.EncodeSdkNotification(NotificationType.ENUM_NOTIPACKET_DPROTO, wrapped);
            await stream.WriteAsync(frame, token);
            string head = cls == 0 && code is (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE
                or (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_INFO
                or (ushort)NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE
                or (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP
                or (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_EVENT_STORY_PAUSE
                ? $" head={Convert.ToHexString(body.AsSpan(0, Math.Min(body.Length, 32)))}"
                : string.Empty;
            Log($"SEND session={id} class={cls} id={code} body={body.Length} wire={frame.Length}{head}");
            if (cls == 0 && code == (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO
                && body.Length >= 5)
            {
                byte mode = body[0];
                if (mode is 0 or 1)
                {
                    ushort count = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(1));
                    ushort firstUid = count != 0
                        ? BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(3))
                        : (ushort)0;
                    Log($"USERINFO_NOTIFY session={id} mode={mode} count={count} firstUid={firstUid}");
                }
                else if (mode == 2 && body.Length >= 10)
                {
                    // The roster has two capacity bytes before its flags;
                    // those are not a u16 world-member count or world UID.
                    ushort count = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(8));
                    Log($"ROSTER_NOTIFY session={id} count={count} slotLimit={body[1]}");
                }
            }
            if (cls == 0 && code == (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE
                && body.Length >= 4)
            {
                ushort stateUid = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(1));
                Log($"USER_STATE_NOTIFY session={id} count={body[0]} firstUid={stateUid} firstState={body[3]}");
            }
        }
        Task Reply(CommandType code, byte[] body) => Send(1, (ushort)code, body);
        async Task RefreshChatEmoticons()
        {
            if (activeCharacter == null) return;
            byte[] updated;
            try { updated = _store.UpdateChatEmoticons(account!.Id, settings.ChatEmoticons); }
            catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
            { Log($"CHAT_EMOTICON_SAVE unavailable account={account!.Id} reason={e.Message}"); return; }
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_EMOTICON_CONF_INFO,
                NativeChatEmoticonPackets.Notification(updated));
        }
        bool TryReadTutorialRequest<T>(CommandType type, byte[] requestBody,
            Func<byte[], T> read, out T request)
        {
            try { request = read(requestBody); return true; }
            catch (InvalidDataException e)
            {
                // Native read()/dispatch_sig rejects a malformed command;
                // it does not make cipher padding part of the business data
                // or terminate the entire verified TCP session.
                request = default!;
                Log($"TUTORIAL_REQUEST malformed session={id} command={(ushort)type} bytes={requestBody.Length} error={e.Message}");
                return false;
            }
        }
        CharacterManageInfo CurrentManage() => _store.CharacterManage(account!.Id, settings.CharacterManage);
        CharacterDisplayRules CharacterDisplay() => settings.PvpChannels.CharacterDisplay(channel);
        async Task SendCharacterVisibility()
        {
            bool growVisible = (visibleValues & NativeGameOptionPackets.GrowAvatarVisibleFlag) != 0;
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CHARAC_QUEST_PIECE,
                NativeGameOptionPackets.GrowAvatarNotification(growVisible));
            var body = NativeGameOptionPackets.VisibleValuesNotification(worldUid, visibleValues);
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CHARAC_INVISIBLE_FALGS, body);
            _worldSessions.PublishVisibleValues(account!.Id, activeCharacter!.Character.Id, body);
        }
        byte[] SelectedUserInfo(byte mode, NativePvfResources resources, ChannelDefinition currentChannel)
        {
            var display = resources.PvpChannels.CharacterDisplay(currentChannel);
            return mode == 0
                ? WorldPackets.Minimum(activeCharacter!, worldUid, currentChannel, account!, visibleValues, display)
                : WorldPackets.Detail(activeCharacter!, worldUid, visibleValues,
                    _store.CharacterManage(account!.Id, resources.CharacterManage).Level, display);
        }
        async Task SendInventorySource(WorldState state, byte space, short slot)
        {
            if (space == 7)
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.CreatureFeedList(state));
            else
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                    InventoryPackets.UpdatedSlot(state, new(0, slot, 0)));
        }

        async Task Roster()
        {
            (account, roster) = _store.LobbyRoster(account!);
            var manage = settings.CharacterManage.Calculate(roster.Select(character => character.Level));
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, LobbyPackets.Roster(account, roster, settings.CharacterNames, manage, CharacterDisplay().SuppressUpgrades));
        }
        async Task ReturnToTown(string reason)
        {
            if (activeCharacter == null) throw new InvalidDataException("缺少返回城镇的已选角色。");
            bool restoreGlobalSkills = globalTutorialSelected;
            returnTownDeadline = null;
            var packets = WorldPackets.ReturnFromTutorial(activeCharacter, worldUid, channel,
                account!, settings.Towns.Towns[activeCharacter.State.Village], visibleValues, CharacterDisplay());
            selectedAuthority.UpdateLocation(activeCharacter.State.Village, activeCharacter.State.Area, false,
                IsGateArea(activeCharacter.State.Village, activeCharacter.State.Area));
            tutorialDungeonStarted = false; dungeonSelectionOpen = false; tutorialRun = null; initialSelectionDungeon = null;
            globalTutorialSelected = false;
            characterStatistics = null; playResult = null;
            foreach (var packet in packets) await Send(packet.Class, packet.Id, packet.Body);
            if (restoreGlobalSkills)
            {
                // The client restores GlobalTutorial's skill levels but its
                // shortcut vectors still contain the preview's slot mapping.
                // Resynchronize the real persisted layout only after the
                // original town transition has released that local preview.
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO,
                    WorldPackets.Skills(activeCharacter, settings.Skills));
            }
            sessionResources.LeaveDungeon();
            Log($"TUTORIAL_RETURN town account={account!.Id} worldUid={worldUid} character={activeCharacter.Character.Id} reason={reason}");
        }
        // The native purchase path uses the seed saved when the connection was accepted.
        DateTimeOffset helloTime = _time.GetUtcNow();
        uint equipmentSeed = LobbyPackets.EquipmentSeed(helloTime);
        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CHANNELINFO,
            LobbyPackets.Hello(channel, helloTime, equipmentSeed, Stun?.Endpoints));
        helloLease.Dispose();
        while (!token.IsCancellationRequested)
        {
            long? nextTimer = nextClearRecovery == null ? returnTownDeadline
                : returnTownDeadline == null ? nextClearRecovery
                : Math.Min(nextClearRecovery.Value, returnTownDeadline.Value);
            if (activeCharacter != null) selectedAuthority.UpdateWorldView(activeCharacter, visibleValues);
            TimeSpan? tick = nextTimer == null ? null : TimeSpan.FromMilliseconds(
                Math.Clamp(nextTimer.Value - _time.GetUtcNow().ToUnixTimeMilliseconds(), 0, 500));
            if (nextStaminaTimer is long staminaDeadline)
            {
                var untilStamina = TimeSpan.FromMilliseconds(Math.Max(0, staminaDeadline - _time.GetUtcNow().ToUnixTimeMilliseconds()));
                if (tick == null || untilStamina < tick) tick = untilStamina;
            }
            if (activeCharacter?.State.FatigueDayStartUtc is long lastReset)
            {
                var now = _time.GetUtcNow();
                long today = _channelSchedule.DayStart(now);
                var untilReset = lastReset < today ? TimeSpan.Zero : DateTimeOffset.FromUnixTimeSeconds(today + 86400) - now;
                if (tick == null || untilReset < tick) tick = untilReset;
            }
            var incoming = await inbox.Next(tick);
            if (account != null && activeCharacter?.State.FatigueDayStartUtc is long previousDay)
            {
                long day = _channelSchedule.DayStart(_time.GetUtcNow());
                if (previousDay < day)
                {
                    using var currentLease = sessionResources.Acquire();
                    var current = currentLease.Resources;
                    activeCharacter = _store.RefreshDailyFatigue(account.Id, activeCharacter.Character.Id,
                        current.Templates[activeCharacter.Character.Job], current.Archive, day,
                        current.Fatigue.Maximum(_store.MaximumFatigueFactor, _store.WeekendFatigueEvent));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE, WorldPackets.Fatigue(activeCharacter.State));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                        QuestPackets.AcceptableList(activeCharacter, current.Quests));
                }
            }
            if (account != null && activeCharacter != null && nextStaminaTimer is long staminaDue
                && staminaDue <= _time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                using var timerLease = sessionResources.Acquire();
                var timerResources = timerLease.Resources;
                var timerResult = _store.RecoverStaminaOnTimer(account.Id, activeCharacter.Character.Id,
                    timerResources.Templates[activeCharacter.Character.Job], timerResources.Archive,
                    timerResources.Luck, recoverStamina: !tutorialDungeonStarted);
                activeCharacter = timerResult.Loaded;
                var unlocked = _store.ReleaseDueItemLocks(account.Id, activeCharacter,
                    timerResources.Templates[activeCharacter.Character.Job], timerResources.Archive, _time.GetUtcNow().ToUnixTimeSeconds());
                activeCharacter = unlocked.Loaded;
                foreach (var item in unlocked.Released)
                {
                    using var notice = new PacketWriter();
                    notice.Byte(item.ItemSpace); notice.U16(checked((ushort)item.Slot));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_UNLOCK, notice.ToArray());
                }
                nextStaminaTimer = checked(_time.GetUtcNow().ToUnixTimeMilliseconds()
                    + NativeStaminaTimerSeconds * 1000L);
                byte[]? currentDailyShops = _store.DailyNpcShopSelection(timerResources.Archive,
                    _time.GetUtcNow().ToUnixTimeSeconds());
                if (currentDailyShops != null && !currentDailyShops.AsSpan().SequenceEqual(publishedDailyShops))
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_RESET_ONE_A_DAY_ITEM_SHOP, currentDailyShops);
                publishedDailyShops = currentDailyShops;
                byte craneIndex = NativeNpcShopCatalog.For(timerResources.Archive)
                    .CraneIndex(_store.CraneSeed(_time.GetUtcNow().ToUnixTimeSeconds()));
                if (publishedCraneIndex != craneIndex)
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_RESET_CRANE_NEED_MATERIAL, [craneIndex]);
                publishedCraneIndex = craneIndex;
                if (timerResult.StaminaChanged)
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_STAMINA, [activeCharacter.State.Stamina]);
                Log($"STAMINA_TIMER account={account.Id} character={activeCharacter.Character.Id} stamina={activeCharacter.State.Stamina} luck={activeCharacter.State.LuckPoint} updateCount={activeCharacter.State.LuckPointUpdateCount}");
            }
            if (incoming.Publication is NativeDungeonCardPublication cardPublication)
            {
                var committed = cardPublication.Commit;
                bool isMember = account != null && activeCharacter != null && committed.Stored.Document.Members.Any(member =>
                    member?.AccountId == account.Id && member.CharacterId == activeCharacter.Character.Id);
                if (isMember)
                {
                    using var currentLease = sessionResources.Acquire(); var current = currentLease.Resources;
                    activeCharacter = _store.LoadCharacter(account!.Id, activeCharacter!.Character.Id,
                        current.Templates[activeCharacter.Character.Job], current.Archive);
                    if (committed.Change.ChargedGold != 0 && committed.Change.ChargedOwner is { } charged
                        && charged.Character.AccountId == account.Id && charged.Character.Id == activeCharacter.Character.Id)
                    {
                        // An event queued on another member's connection can
                        // be consumed after a later inventory action. Send its
                        // current balance, never an old debit snapshot.
                        foreach (var packet in DungeonRewardNotifications.CardCost(committed with
                            { Change = committed.Change with { ChargedOwner = activeCharacter } }))
                            await Send(packet.Class, packet.Id, packet.Body);
                    }
                    if (tutorialDungeonStarted && tutorialRun?.InstanceId == committed.Stored.Document.RunId
                        && (!cardPublications.TryGetValue(tutorialRun.InstanceId, out long revision) || revision < committed.Stored.Revision))
                    {
                        foreach (var packet in DungeonRewardNotifications.Cards(committed))
                            await Send(packet.Class, packet.Id, packet.Body);
                        cardPublications[tutorialRun.InstanceId] = committed.Stored.Revision;
                    }
                    PlanPendingClears();
                }
                continue;
            }
            if (incoming.Publication is NativeWorldVisibilityPublication visibilityPublication)
            {
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CHARAC_INVISIBLE_FALGS,
                    visibilityPublication.Body);
                continue;
            }
            if (incoming.Publication is NativePvpReturn returned)
            {
                if (activeCharacter != null && selectedAuthority.IsCurrent(returned.Selection))
                {
                    using var lease = sessionResources.Acquire();
                    var town = lease.Resources.Towns.Towns[activeCharacter.State.Village];
                    foreach (var packet in WorldPackets.TownAreaEntry(activeCharacter, worldUid, town, visibleValues))
                        await Send(packet.Class, packet.Id, packet.Body);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE, [1, (byte)worldUid, (byte)(worldUid >> 8), 0]);
                    if (returned.SearchAgain) await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_REGISTER_MATCH, []);
                }
                continue;
            }
            if (incoming.Publication is NativePvpWalletPublication pvpWallet)
            {
                if (activeCharacter != null && activeCharacter.Character.Id == pvpWallet.Wallet.Character &&
                    selectedAuthority.IsCurrent(pvpWallet.Selection))
                {
                    using var current = sessionResources.Acquire();
                    activeCharacter = _store.LoadCharacter(account!.Id, activeCharacter.Character.Id,
                        current.Resources.Templates[activeCharacter.Character.Job], current.Resources.Archive);
                    if (pvpWallet.Wallet.PaysWinPoints && selectedAuthority.Matching.InRoom(pvpWallet.Selection, pvpWallet.Token))
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_PVP_RECORD, pvpWallet.Wallet.Record.Packet(pvpWallet.Grades));
                }
                continue;
            }
            if (incoming.Publication is NativePvpRoomPublication roomUpdate)
            {
                if (selectedAuthority.IsCurrent(roomUpdate.Selection) && selectedAuthority.Matching.InRoom(roomUpdate.Selection, roomUpdate.Token))
                    await Send(roomUpdate.Packet.Class, roomUpdate.Packet.Id, roomUpdate.Packet.Body);
                continue;
            }
            if (incoming.Publication is NativeMatchingPublication matchingUpdate)
            {
                if (selectedAuthority.IsCurrent(matchingUpdate.Selection))
                    await Send(0, (ushort)matchingUpdate.Type, matchingUpdate.Body);
                continue;
            }
            if (incoming.Publication is NativeTownPositionPublication positionUpdate)
            {
                if (selectedAuthority.CanReceive(positionUpdate))
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_POSITION, positionUpdate.Body);
                continue;
            }
            if (incoming.Publication is NativeUserInfoRequest info)
            {
                if (selectedAuthority.IsCurrent(info.TargetSelection))
                {
                    using var lease = sessionResources.Acquire();
                    var currentChannel = lease.Resources.Channels.FirstOrDefault(c => c.Port == channel.Port);
                    if (currentChannel != null)
                        info.Reply(SelectedUserInfo(info.Mode, lease.Resources, currentChannel));
                }
                continue;
            }
            if (incoming.Publication is NativeUserInfoResponse infoResponse)
            {
                if (selectedAuthority.IsCurrent(infoResponse.RecipientSelection))
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, infoResponse.Body);
                continue;
            }
            if (incoming.Publication is NativeLimitedStockChange stock)
            {
                if (selectedAuthority.IsCurrent(stock.Selection))
                {
                    byte[] remaining = _store.LimitedNpcStock(stock.Product);
                    if (remaining.Length != 0)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_LIMIT_NPC_BUY_ITEM_CHANGE_INFO, remaining);
                }
                continue;
            }
            if (incoming.Publication is NativeMailPublication mailPublication)
            {
                if (account != null && activeCharacter?.Character.Id == mailPublication.CharacterId)
                {
                    byte[] alarm;
                    try
                    {
                        alarm = NativeMailPackets.Count(_store.MailPending(account.Id, mailPublication.CharacterId,
                            _time.GetUtcNow().ToUnixTimeSeconds(), mailCursor));
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException or OverflowException)
                    {
                        Log($"MAIL_ALARM unavailable account={account.Id} character={mailPublication.CharacterId} reason={e.Message}");
                        continue;
                    }
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_MAILBOX_ALARM, alarm);
                }
                continue;
            }
            if (incoming.Publication is NativeDungeonPayoutPublication { Payout: var recoveredPayout })
            {
                if (account != null && activeCharacter != null && recoveredPayout.Receipts.Any(receipt =>
                    receipt.AccountId == account.Id && receipt.CharacterId == activeCharacter.Character.Id))
                {
                    using var currentLease = sessionResources.Acquire(); var current = currentLease.Resources;
                    activeCharacter = _store.LoadCharacter(account.Id, activeCharacter.Character.Id,
                        current.Templates[activeCharacter.Character.Job], current.Archive);
                    foreach (var packet in DungeonRewardNotifications.ReconcileRecoveredPayout(recoveredPayout, activeCharacter))
                        await Send(packet.Class, packet.Id, packet.Body);
                    PlanPendingClears();
                    Log($"CLEAR_RECOVERY_NOTIFY session={id} account={account.Id} character={activeCharacter.Character.Id} run={recoveredPayout.Stored.Document.RunId}");
                }
                continue;
            }
            if (incoming.Frame == null)
            {
                if (returnTownDeadline is { } townDue && townDue <= _time.GetUtcNow().ToUnixTimeMilliseconds())
                    await ReturnToTown("eplp-command");
                if (account != null && activeCharacter != null && nextClearRecovery <= _time.GetUtcNow().ToUnixTimeMilliseconds())
                    PlanRecovery(RecoverClears(account.Id, activeCharacter.Character.Id));
                continue;
            }
            var header = incoming.Frame.Header; byte[] encrypted = incoming.Frame.Encrypted;
            byte[] body = header.Type == (ushort)CommandType.ENUM_CMDPACKET_DPROTO ? encrypted : wire.Decode(header, encrypted);
            Log($"RECV session={id} class={header.PacketClass} id={header.Type} body={body.Length} seq={header.Sequence}");
            if (account != null && sdk != null && header.PacketClass == 1 &&
                (CommandType)header.Type is CommandType.ENUM_CMDPACKET_DPROTO or
                    CommandType.ENUM_CMDPACKET_DPROTO_CALLBACK or CommandType.ENUM_CMDPACKET_ANTIBOT)
            {
                byte[]? inner = await sdk.Receive((CommandType)header.Type, body);
                if (inner == null) continue;
                header = ClientPacketHeader.Read(inner);
                if (header.Length != inner.Length || header.PacketClass != 1 ||
                    (CommandType)header.Type is CommandType.ENUM_CMDPACKET_DPROTO or CommandType.ENUM_CMDPACKET_LOGIN ||
                    (inner.Length > ClientPacketHeader.Size && (byte)GameWire.Crc(inner.AsSpan(11)) != (byte)header.Checksum))
                    throw new InvalidDataException("SDK 返回的内部命令包头或校验无效。");
                body = inner[ClientPacketHeader.Size..];
                Log($"DPROTO command={header.Type} seq={header.Sequence} body={body.Length}");
            }
            if (header.Type is 15 or 16 or 143)
                Log($"WORLD_REQUEST session={id} id={header.Type} body={Convert.ToHexString(body)}");
            if (header.PacketClass != 1) continue;
            // Extend the wire counter across wraparound while giving a repeated
            // sequence in the current window the same transaction reference.
            // The SDK's inner command has its own sequence (often zero).
            // Receipts share the sequence space of the outer TCP frames.
            ushort transportSequence = incoming.Frame.Header.Sequence;
            long requestSequence = highestRequestSequence is long previous
                ? previous + unchecked((short)(transportSequence - (ushort)previous))
                : transportSequence;
            highestRequestSequence = Math.Max(highestRequestSequence ?? requestSequence, requestSequence);
            using var settingsLease = sessionResources.Acquire();
            settings = settingsLease.Resources;
            channel = settings.Channels.SingleOrDefault(value => value.ServerGroup == channel.ServerGroup && value.ChannelId == channel.ChannelId)
                ?? throw new InvalidDataException("该频道已从更新后的原生 PVF 中移除。");
            if (channelEnvironmentOverrideForTest is int activeTestEnvironment)
                channel = channel with { Environment = activeTestEnvironment };
            selectedAuthority.UpdateChannelType(channel.IsPvp);
            var command = (CommandType)header.Type;
            if (command == CommandType.ENUM_CMDPACKET_LOGIN)
            {
                if (account != null) throw new InvalidDataException("重复登录。");
                var ticket = LocalLoginTicket.Read(body, ((IPEndPoint)client.Client.RemoteEndPoint!).Address);
                if (ticket.ScriptVersion != settings.LoginScriptVersion)
                {
                    await Reply(command, [0, 23]);
                    Log($"LOGIN rejected reason=script-version client={ticket.ScriptVersion} pvf={settings.LoginScriptVersion}");
                    return;
                }
                account = _store.Login(ticket.Login, ticket.Age, ticket.Sex);
                if (sdk != null) await sdk.Login(channel.ChannelId, account.Id, ticket.ClientVersion);
                try { gameEtcOptions = _store.LoadGameEtcOptions(account.Id); }
                catch (InvalidDataException e)
                { Log($"GAME_OPTION_LOAD unavailable account={account.Id} reason={e.Message}"); }
                try { quickChatOptions = _store.LoadQuickChatOptions(account.Id); }
                catch (InvalidDataException e)
                { Log($"QUICK_CHAT_LOAD unavailable account={account.Id} reason={e.Message}"); }
                // Bind the authenticated account's real character records
                // before selection. A reconnecting client can retain its
                // roster and select without another GET_USERINFO(mode=2).
                roster = _store.Characters(account.Id);
                // Login dispatcher advertises each payment service before the login ACK.
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_AUCTION_NOTIFY_AUCTION_SERVICE, [0, 1]);
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_AUCTION_NOTIFY_AUCTION_SERVICE, [1, 0]);
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_INFORM_NOTICE, _store.NoticeList(account.Id));
                await Reply(command, LobbyPackets.Login(account, channel, _store.GameMasterLevel(account.Id).HasValue,
                    settings.PvpChannels.UpgradeRevision(channel)));
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_GAME_OPTION,
                    NativeGameOptionPackets.LoginNotification(gameEtcOptions, quickChatOptions));
                Log($"LOGIN uid={account.Id} slots={account.SlotLimit} group={channel.ServerGroup} channel={channel.ChannelId} environment={channel.Environment}");
                continue;
            }
            if (account == null) throw new InvalidDataException("业务请求尚未绑定账号。");
            switch (command)
            {
                case CommandType.ENUM_CMDPACKET_INFORM_NOTICE:
                case CommandType.ENUM_CMDPACKET_INFORM_NOTICE_2ND:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body,
                        NativeMailPackets.ReadId, out var noticeIndex) || noticeIndex >= 128) break;
                    int? noticeRole = command == CommandType.ENUM_CMDPACKET_INFORM_NOTICE_2ND ? activeCharacter.Character.Id : null;
                    try { _store.MarkNotice(account.Id, noticeIndex, noticeRole); }
                    catch (Exception noticeError) when (noticeError is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or IOException)
                    {
                        Log($"INFORM_NOTICE unavailable account={account.Id} reason={noticeError.Message}");
                        break;
                    }
                    // Both native notice dispatchers acknowledge with the account notice command.
                    await Reply(CommandType.ENUM_CMDPACKET_INFORM_NOTICE, [1]);
                    break;
                case CommandType.ENUM_CMDPACKET_SAVE_GAME_OPTION_1:
                    if (!TryReadTutorialRequest(command, body, NativeGameOptionPackets.ReadEtc, out var gameOptionRequest)) break;
                    bool savedGameOptions;
                    try { savedGameOptions = _store.SaveGameEtcOptions(account.Id, gameOptionRequest.Values, activeCharacter?.Character.Id); }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException)
                    { Log($"GAME_OPTION_SAVE unavailable account={account.Id} reason={e.Message}"); break; }
                    bool growAvatarVisible = NativeGameOptionPackets.GrowAvatarVisible(gameOptionRequest.Values);
                    bool growAvatarChanged = activeCharacter != null
                        && ((visibleValues & NativeGameOptionPackets.GrowAvatarVisibleFlag) != 0) != growAvatarVisible;
                    gameEtcOptions = gameOptionRequest.Values;
                    if (growAvatarChanged)
                    {
                        if (growAvatarVisible) visibleValues |= NativeGameOptionPackets.GrowAvatarVisibleFlag;
                        else visibleValues &= unchecked((byte)~NativeGameOptionPackets.GrowAvatarVisibleFlag);
                    }
                    if (growAvatarChanged) await SendCharacterVisibility();
                    if (savedGameOptions || growAvatarChanged)
                        Log($"GAME_OPTION_SAVE committed account={account.Id} changed={(savedGameOptions ? "true" : "false")} growAvatarChanged={growAvatarChanged} visibleValues={visibleValues}");
                    break;
                case CommandType.ENUM_CMDPACKET_SAVE_GAME_OPTION_QUICKCHATTING:
                    if (!TryReadTutorialRequest(command, body, NativeGameOptionPackets.ReadQuickChat, out var quickChatRequest)) break;
                    try
                    {
                        var update = NativeGameOptionPackets.ApplyQuickChat(quickChatOptions,
                            quickChatRequest, quickChatDirtySegments);
                        quickChatOptions = update.Options;
                        quickChatDirtySegments = update.DirtySegments;
                        if (update.Flush)
                        {
                            quickChatOptions = _store.SaveQuickChatSegments(account.Id, quickChatOptions, quickChatDirtySegments);
                            quickChatDirtySegments = 0;
                        }
                        Log($"QUICK_CHAT account={account.Id} type={quickChatRequest.Type} length={quickChatRequest.Text.Length} dirty={quickChatDirtySegments != 0} flushed={update.Flush}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    { Log($"QUICK_CHAT unavailable account={account.Id} type={quickChatRequest.Type} reason={e.Message}"); }
                    break;
                case CommandType.ENUM_CMDPACKET_SAVE_GAME_OPTION_CHATTING_EMOTICON:
                    if (activeCharacter == null
                        || !TryReadTutorialRequest(command, body, NativeChatEmoticonPackets.ReadChange, out var emoticonRequest)) break;
                    try
                    {
                        byte[] updatedEmoticons = _store.UpdateChatEmoticons(account.Id, settings.ChatEmoticons, emoticonRequest);
                        await Reply(command, [1]);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_EMOTICON_CONF_INFO,
                            NativeChatEmoticonPackets.Notification(updatedEmoticons));
                        Log($"CHAT_EMOTICON_SAVE committed account={account.Id} slots={emoticonRequest.Length}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        await Reply(command, [0, 1]);
                        Log($"CHAT_EMOTICON_SAVE unavailable account={account.Id} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_STACKABLE:
                    if (!TryReadTutorialRequest(command, body, StackableUsePackets.Read, out var stackableRequest)) break;
                    if (activeCharacter == null)
                    {
                        await Reply(command, StackableUsePackets.Result(stackableRequest, 19));
                        break;
                    }
                    int stackableState = tutorialDungeonStarted ? 5 : channel.IsPvp ? 6 : 3;
                    int stackablePlace = channel.IsPvp ? 3 : tutorialDungeonStarted ? 2
                        : IsSeriaRoom(activeCharacter.State.Village, activeCharacter.State.Area) ? 4 : 1;
                    try
                    {
                        long stackableNow = _time.GetUtcNow().ToUnixTimeSeconds();
                        foreach (int expired in sessionOnlyCoolTimes
                            .Where(entry => entry.Value <= stackableNow).Select(entry => entry.Key).ToArray())
                            sessionOnlyCoolTimes.Remove(expired);
                        var used = _store.UseStackable(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive,
                            stackableRequest, stackableState, stackablePlace, stackableState is 3 or 6,
                            DateTimeOffset.FromUnixTimeSeconds(stackableNow), sessionOnlyCoolTimes
                                .Select(entry => new WorldCoolTimeItem(entry.Key, entry.Value)).ToArray());
                        if (used.Error != 0)
                        {
                            await Reply(command, StackableUsePackets.Result(stackableRequest, used.Error));
                            Log($"STACKABLE_USE rejected account={account.Id} slot={stackableRequest.Slot} space={stackableRequest.ItemSpace} error={used.Error}");
                            break;
                        }
                        activeCharacter = used.Loaded;
                        if (used.SessionCooldown != null)
                            sessionOnlyCoolTimes[used.SessionCooldown.ItemId] = used.SessionCooldown.ExpireUtcSecond;
                        if (used.FatigueChanged)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE,
                                WorldPackets.Fatigue(activeCharacter.State));
                        await Reply(command, StackableUsePackets.Result(stackableRequest, 0));
                        Log($"STACKABLE_USE committed account={account.Id} character={activeCharacter.Character.Id} slot={stackableRequest.Slot} space={stackableRequest.ItemSpace} coolTimeChanged={used.CoolTimeChanged}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        await Reply(command, StackableUsePackets.Result(stackableRequest, 1));
                        Log($"STACKABLE_USE unavailable account={account.Id} slot={stackableRequest.Slot} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_GET_USERINFO:
                    if (!TryReadTutorialRequest(command, body, LobbyPackets.ReadUserInfo, out var infoRequest)) break;
                    // In mode 2 GameWorld::get_user_info always builds the requester's own account list.
                    if (infoRequest.Mode == 2) await Roster();
                    else if (activeCharacter != null && infoRequest.Mode is 0 or 1)
                    {
                        if (infoRequest.Target == worldUid)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                                SelectedUserInfo(infoRequest.Mode, settings, channel));
                        else selectedAuthority.RequestUserInfo(infoRequest.Target, infoRequest.Mode);
                    }
                    else Log($"UNSUPPORTED USERINFO mode={infoRequest.Mode} uid={infoRequest.Target}");
                    break;
                case CommandType.ENUM_CMDPACKET_CHANGE_CHARAC_SLOT:
                    if (activeCharacter != null || requestSequence <= lastRosterMove ||
                        !TryReadTutorialRequest(command, body, LobbyPackets.ReadRosterMove, out var slotMove)) break;
                    try
                    {
                        var ordered = _store.MoveRosterSlot(account.Id, roster, slotMove.From, slotMove.To);
                        if (ordered == null) await Roster();
                        else roster = ordered;
                        lastRosterMove = requestSequence;
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
                    {
                        Log($"ROSTER_MOVE unavailable account={account.Id} reason={e.Message}");
                        await Roster();
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_CHARAC_SLOT_EXTEND_EFFECT:
                    if (activeCharacter != null) { await Reply(command, [0, 7]); break; }
                    await Reply(command, _store.ConfirmSlotExpansion(account.Id));
                    break;
                case CommandType.ENUM_CMDPACKET_SAVE_CHARACTER_OPTION:
                    if (activeCharacter == null) break;
                    if (!TryReadTutorialRequest(command, body, NativeCharacterOptionPackets.ReadSave, out var characterOption)) break;
                    try
                    {
                        bool changed = _store.SaveCharacterOption(account.Id, activeCharacter.Character.Id, characterOption.Value);
                        // Native SaveCharacOption has no ACK. The client
                        // applies lock changes locally before sending this
                        // opaque per-character document for persistence.
                        Log($"CHARACTER_OPTION saved account={account.Id} character={activeCharacter.Character.Id} changed={changed}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    { Log($"CHARACTER_OPTION unavailable account={account.Id} reason={e.Message}"); }
                    break;
                case CommandType.ENUM_CMDPACKET_MERCENARY_INFO:
                    await Reply(command, LobbyPackets.Mercenary(CurrentManage())); break;
                case CommandType.ENUM_CMDPACKET_REQUEST_BLACKLIST:
                    if (activeCharacter == null) break;
                    await Reply(command, LobbyPackets.Blacklist(_store.ReadBlacklist(account.Id)));
                    break;
                case CommandType.ENUM_CMDPACKET_REGISITER_TO_BLACKLIST:
                case CommandType.ENUM_CMDPACKET_DELETE_TO_BLACKLIST:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body, NativeMailPackets.ReadName, out var blockName)) break;
                    bool registerBlock = command == CommandType.ENUM_CMDPACKET_REGISITER_TO_BLACKLIST;
                    // The native group-3 register dispatcher silently ignores two legacy byte-string names.
                    if (registerBlock && channel.ServerGroup == 3 && (blockName.AsSpan().SequenceEqual(new byte[] {0xbb,0xfe,0xbf,0xc0,0xc0,0xaf})
                        || blockName.AsSpan().SequenceEqual(new byte[] {0xbb,0xfe,0xc0,0xaf,0xb8,0xae}))) break;
                    try
                    {
                        var blockError = _store.ChangeBlacklist(activeCharacter.Character, blockName, registerBlock, _time.GetUtcNow().ToUnixTimeSeconds());
                        await Reply(command, LobbyPackets.BlacklistChange(blockError, blockName));
                    }
                    catch (Exception blockFailure) when (blockFailure is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"BLACKLIST unavailable account={account.Id} reason={blockFailure.Message}"); }
                    break;
                case CommandType.ENUM_CMDPACKET_INTEGRATE_MATCH_PVP_SCORE:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body, NativePvpRoomPackets.ReadUid, out var scoreUid)) break;
                    var scoreTarget = selectedAuthority.PvpScoreTarget(scoreUid);
                    if (scoreTarget == null) { await Reply(command, [0, 3]); break; }
                    try
                    {
                        var score = _store.IntegratedScore(scoreTarget.Value.Character, scoreUid);
                        await Reply(command, selectedAuthority.PvpScoreTarget(scoreUid) == scoreTarget ? score : [0, 1]);
                    }
                    catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    { Log($"PVP_SCORE unavailable target={scoreUid} reason={ex.Message}"); await Reply(command, [0, 1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_INTEGRATE_MATCHING_USER_COUNT:
                    if (activeCharacter != null)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_INTEGRATE_MATCHING_USER_COUNT,
                            NativeMatchingPackets.Counts(selectedAuthority.Matching.Counts()));
                    break;
                case CommandType.ENUM_CMDPACKET_INTEGRATE_MATCHING_DIRECT_COMPLETE:
                    if (activeCharacter != null && TryReadTutorialRequest(command, body, NativeMailPackets.ReadId, out var matchToken))
                    {
                        var state = activeCharacter.State;
                        var participant = new NativePvpParticipant(worldUid, account.Id, peerNetwork, state.Stamina,
                            checked((byte)state.Village), checked((ushort)state.X), checked((ushort)state.Y), state.Direction,
                            visibleValues, SelectedUserInfo(1, settings, channel))
                            { CharacterId = activeCharacter.Character.Id, Grade = activeCharacter.Character.PvpRecord.Grade };
                        selectedAuthority.Matching.Confirm(selectedAuthority.MatchingMember().Selection, matchToken, participant);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SET_PVP_READY_STATE:
                    if (activeCharacter != null && TryReadTutorialRequest(command, body, NativePvpRoomPackets.ReadChoice, out var pvpReady))
                    {
                        byte readyError = selectedAuthority.Matching.SetReady(selectedAuthority.MatchingMember().Selection, pvpReady != 0,
                            NativePvpBattleRules.For(settings, channel));
                        if (readyError != 0) await Reply(command, [0, readyError]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ASK_REMATCH:
                    if (activeCharacter != null && TryReadTutorialRequest(command, body, NativePvpRoomPackets.ReadChoice, out var rematchAnswer))
                        selectedAuthority.Matching.ChooseAfterBattle(selectedAuthority.MatchingMember().Selection, rematchAnswer,
                            NativePvpBattleRules.For(settings, channel));
                    break;
                case CommandType.ENUM_CMDPACKET_END_PVP_RESULT:
                    if (activeCharacter != null) selectedAuthority.Matching.ConfirmEnd(selectedAuthority.MatchingMember().Selection);
                    break;
                case CommandType.ENUM_CMDPACKET_RES_PVP_RANK:
                    if (activeCharacter != null && TryReadTutorialRequest(command, body, NativePvpResult.ReadReport, out var rankReport))
                    {
                        try
                        {
                            selectedAuthority.Matching.ReportRank(selectedAuthority.MatchingMember().Selection, rankReport,
                                results => _store.RecordPvpReport(activeCharacter.Character.Id, rankReport, results, _time.GetUtcNow().ToUnixTimeSeconds()));
                        }
                        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                        { Log($"PVP_RANK unavailable character={activeCharacter.Character.Id} reason={e.Message}"); }
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_PVP_TIME_OUT:
                    if (activeCharacter != null && TryReadTutorialRequest(command, body, NativePvpRoomPackets.ReadTimeoutScores, out var timeoutScores))
                    {
                        byte timeoutError = selectedAuthority.Matching.ReportTimeout(selectedAuthority.MatchingMember().Selection, timeoutScores);
                        if (timeoutError != 0) await Reply(command, [0, timeoutError]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_DIE_PVP_CHARACTER:
                    if (activeCharacter != null && TryReadTutorialRequest(command, body, NativePvpRoomPackets.ReadUid, out var killerUid))
                    {
                        byte deathError = selectedAuthority.Matching.ReportDeath(selectedAuthority.MatchingMember().Selection, killerUid);
                        if (deathError != 0) await Reply(command, [0, deathError]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_INTEGRATED_MATCHING:
                case CommandType.ENUM_CMDPACKET_CANCEL_INTEGRATED_MATCHING:
                case CommandType.ENUM_CMDPACKET_INTEGRATED_MATCHING_MODE_CHANGE:
                    if (!TryReadTutorialRequest(command, body, NativeMatchingPackets.ReadRequest, out var matchRequest)) break;
                    if (matchRequest.Bound != NativeMatchingRequest.Integrated || matchRequest.Mode > 3)
                    { await Reply(command, [0, 22]); break; }
                    if (activeCharacter == null) { await Reply(command, [0, 19]); break; }
                    var matcher = selectedAuthority.Matching;
                    var member = selectedAuthority.MatchingMember();
                    if (command == CommandType.ENUM_CMDPACKET_CANCEL_INTEGRATED_MATCHING)
                    {
                        byte cancelError = matcher.Cancel(member, matchRequest.Mode);
                        await Reply(command, cancelError == 0 ? [1] : [0, cancelError]);
                        break;
                    }
                    var modeRules = settings.PvpMatching.Find(matchRequest.Mode);
                    if (modeRules == null || channel.Environment is not (8 or 13) || dungeonSelectionOpen || tutorialDungeonStarted)
                    { await Reply(command, [0, 19]); break; }
                    if (command == CommandType.ENUM_CMDPACKET_INTEGRATED_MATCHING_MODE_CHANGE)
                        matcher.ChangeMode(member, matchRequest.Mode, modeRules, NativePvpBattleRules.For(settings, channel));
                    else
                    {
                        byte matchingError = matcher.Request(member, matchRequest.Mode, modeRules, NativePvpBattleRules.For(settings, channel));
                        await Reply(command, matchingError == 0 ? NativeMatchingPackets.Accepted(matchRequest) : [0, matchingError]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_PVP_CHANNEL_INFO:
                    if (activeCharacter == null) break;
                    var currentRole = roster.FirstOrDefault(role => role.Id == activeCharacter.Character.Id);
                    if (currentRole != null && activeCharacter.Character.Level >= settings.PvpChannels.MinimumMercenaryLevel
                        && currentRole.MercenaryFinishTime > _time.GetUtcNow().ToUnixTimeSeconds())
                    {
                        await Reply(command, [0,21]);
                        break;
                    }
                    var schoolRows = new List<(int Channel, int Members, int TeamSize)>();
                    if (account.SchoolId != 0)
                    {
                        var ready = Volatile.Read(ref _readyChannelPorts);
                        foreach (var schoolChannel in settings.Channels.Where(c => c.ServerGroup == channel.ServerGroup
                            && c.Environment == 9 && ready.Contains(c.Port)).OrderBy(c => c.ChannelId))
                        {
                            int team = 2; // CLeagueMatch static initializer
                            if (_store.SchoolMatchParameter is int param && (param & 255) == schoolChannel.ChannelId)
                                team = schoolChannel.ChannelId == 71 ? 4 : (param >> 8) & 255;
                            schoolRows.Add((schoolChannel.ChannelId,_worldSessions.SchoolUserCount(schoolChannel,account.SchoolId),team));
                        }
                    }
                    await Reply(command, LobbyPackets.SchoolPvpChannels(account.SchoolId,schoolRows));
                    break;
                case CommandType.ENUM_CMDPACKET_AUCTION_ASK_AVERAGE_PRICE when body.Length > 0 && body[0] == 0:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,NativeAuctionPackets.ReadPrice,out var quote)) break;
                    if (quote.Upgrade>31 || !settings.Auction.Items.ContainsKey(quote.ItemId)) break;
                    var priceSearch = new NativeGoldItemSearch(0,quote.Upgrade,quote.Upgrade,0,[quote.ItemId],quote.Categories,0,0);
                    try
                    {
                        var prices = _store.SearchGoldItems(priceSearch,settings.Auction,quote);
                        await Reply(command,NativeAuctionPackets.Price(prices.Average,prices.Search.Rows));
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
                    { Log($"AUCTION_PRICE unavailable reason={e.Message}"); await Reply(command,[0,140,0]); }
                    break;
                case CommandType.ENUM_CMDPACKET_AUCTION_SEARCH_BY_ITEMKEY when body.Length > 0 && body[0] == 0:
                case CommandType.ENUM_CMDPACKET_AUCTION_SEARCH_BY_NOITEMKEY when body.Length > 0 && body[0] == 0:
                    if (activeCharacter == null) break;
                    NativeGoldCategorySearch? categorySearch = null;
                    NativeGoldItemSearch itemSearch;
                    if (command == CommandType.ENUM_CMDPACKET_AUCTION_SEARCH_BY_NOITEMKEY)
                    {
                        if (!TryReadTutorialRequest(command,body,NativeAuctionPackets.ReadCategorySearch,out var parsedCategory)) break;
                        categorySearch = parsedCategory;
                        if (categorySearch.Rarity > 6 || categorySearch.MinLevel > categorySearch.MaxLevel || categorySearch.MaxLevel > 85) break;
                        itemSearch = categorySearch.Search;
                    }
                    else if (!TryReadTutorialRequest(command,body,NativeAuctionPackets.ReadItemSearch,out itemSearch)) break;
                    if (itemSearch.MinUpgrade>itemSearch.MaxUpgrade || itemSearch.MaxUpgrade>31 ||
                        itemSearch.MinRefine>itemSearch.MaxRefine || itemSearch.MaxRefine>127) break;
                    try
                    {
                        var search = _store.SearchGoldItems(itemSearch,settings.Auction,category:categorySearch);
                        await Reply(CommandType.ENUM_CMDPACKET_AUCTION_SEARCH_BY_ITEMKEY,
                            NativeAuctionPackets.Search(search.Search,_time.GetUtcNow().ToUnixTimeSeconds()));
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
                    { Log($"AUCTION_SEARCH unavailable reason={e.Message}"); await Reply(CommandType.ENUM_CMDPACKET_AUCTION_SEARCH_BY_ITEMKEY,[0,140,0]); }
                    break;
                case CommandType.ENUM_CMDPACKET_AUCTION_BIDDING when body.Length > 0 && body[0] == 0:
                    if (activeCharacter == null) break;
                    if (account.RestingUser) { await Reply(command, [0,207,0]); break; }
                    if (!TryReadTutorialRequest(command, body, NativeAuctionPackets.ReadGoldBid, out var offer)) break;
                    NativeGoldBidResult bid;
                    try
                    {
                        bid = _store.BidGoldAuction(account.Id,activeCharacter.Character.Id,offer,
                            settings.Templates[activeCharacter.Character.Job],settings,_auctionLetters,
                            _time.GetUtcNow().ToUnixTimeSeconds(),$"{id}:{requestSequence}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException or OverflowException)
                    {
                        Log($"AUCTION_BID unavailable character={activeCharacter.Character.Id} reason={e.Message}");
                        await Reply(command,[0,153,0]); break;
                    }
                    activeCharacter = bid.Loaded;
                    await Reply(command,bid.Error==0 ? [1,0] : [0,bid.Error,0]);
                    if (bid.Error == 0)
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            InventoryPackets.UpdatedSlot(activeCharacter.State,new(0,0,0)));
                    if (bid.Mail != null)
                        foreach (var delivery in bid.Mail) _worldSessions.PublishMail(delivery.Account,delivery.Character);
                    break;
                case CommandType.ENUM_CMDPACKET_AUCTION_REGIST_ITEM when body.Length > 0 && body[0] == 0:
                    if (activeCharacter == null) break;
                    if (account.RestingUser) { await Reply(command, [0,207,0]); break; }
                    if (!TryReadTutorialRequest(command, body, NativeAuctionPackets.ReadGoldListing, out var register)) break;
                    NativeGoldListingResult registration;
                    try
                    {
                        registration = _store.RegisterGoldAuction(account.Id, activeCharacter.Character.Id, register,
                            settings.Templates[activeCharacter.Character.Job], settings, _auctionLetters,
                            _time.GetUtcNow().ToUnixTimeSeconds(), $"{id}:{requestSequence}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException or IOException)
                    {
                        Log($"AUCTION_REGISTER unavailable character={activeCharacter.Character.Id} reason={e.Message}");
                        await Reply(command, [0,153,0]); break;
                    }
                    activeCharacter = registration.Loaded;
                    // The native success handler applies the local deposit and item delta.
                    // Reconcile both slots after that handler, including on a successful retry.
                    await Reply(command, registration.Restricted is { } auctionLimit ? NativeAuctionPackets.ListingRestriction(auctionLimit)
                        : registration.Error == 0 ? [1,0] : [0,registration.Error,0]);
                    if (registration.Error == 0)
                    {
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            InventoryPackets.UpdatedSlot(activeCharacter.State, new(0,0,0)));
                        await SendInventorySource(activeCharacter.State, register.Space, register.Slot);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_AUCTION_REGIST_CANCEL when body.Length > 0 && body[0] == 0:
                    if (activeCharacter == null) break;
                    if (account.RestingUser) { await Reply(command, [0, 207, 0]); break; }
                    if (!TryReadTutorialRequest(command, body, NativeAuctionPackets.ReadGoldCancellation, out var cancelKey)) break;
                    NativeAuctionCancellation cancellation;
                    try
                    {
                        cancellation = _store.CancelGoldAuction(account.Id, activeCharacter.Character.Id, cancelKey,
                            settings.Auction, _auctionLetters, _time.GetUtcNow().ToUnixTimeSeconds());
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
                    {
                        Log($"AUCTION_CANCEL deferred character={activeCharacter.Character.Id} reason={e.Message}");
                        await Reply(command, [0, 153, 0]); break;
                    }
                    await Reply(command, cancellation.Error == 0 ? [1, 0] : [0, cancellation.Error, 0]);
                    if (cancellation.Error == 0)
                    {
                        _worldSessions.PublishMail(account.Id, activeCharacter.Character.Id);
                        if (cancellation.BuyerCharacter != 0) _worldSessions.PublishMail(cancellation.BuyerAccount, cancellation.BuyerCharacter);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_AUCTION_MY_REGISTED_ITEM_INFO when body.Length > 0 && body[0] == 0:
                case CommandType.ENUM_CMDPACKET_AUCTION_MY_BIDDING_INFO when body.Length > 0 && body[0] == 0:
                    if (activeCharacter == null) break;
                    try
                    {
                        bool bidding = command == CommandType.ENUM_CMDPACKET_AUCTION_MY_BIDDING_INFO;
                        var listings = _store.GoldAuctionListings(account.Id, activeCharacter.Character.Id, bidding);
                        await Reply(command, NativeAuctionPackets.Listings(listings, _time.GetUtcNow().ToUnixTimeSeconds(), bidding));
                    }
                    catch (Exception errorReadingListings) when (errorReadingListings is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
                    {
                        Log($"AUCTION_LIST unavailable character={activeCharacter.Character.Id} reason={errorReadingListings.Message}");
                        await Reply(command, [0, 140, 0]);
                    }
                    break;
                case >= CommandType.ENUM_CMDPACKET_AUCTION_ASK_AVERAGE_PRICE and <= CommandType.ENUM_CMDPACKET_AUCTION_MY_BIDDING_INFO:
                    // Both auction proxies are currently offline. Native dispatch reads the
                    // payment byte before querying its proxy, and leaves the remaining fields unread.
                    if (body.Length == 0 || body[0] > 1 ||
                        command == CommandType.ENUM_CMDPACKET_AUCTION_MY_BIDDING_INFO && body[0] != 0) break;
                    byte payment = body[0];
                    int level = activeCharacter?.Character.Level ?? 0;
                    byte auctionError = (command, payment, level) switch
                    {
                        (CommandType.ENUM_CMDPACKET_AUCTION_REGIST_ITEM, 1, <= 30) => 117,
                        (CommandType.ENUM_CMDPACKET_AUCTION_BIDDING, 1, <= 19) => 116,
                        _ => 140
                    };
                    var auctionReply = command == CommandType.ENUM_CMDPACKET_AUCTION_SEARCH_BY_NOITEMKEY
                        ? CommandType.ENUM_CMDPACKET_AUCTION_SEARCH_BY_ITEMKEY : command;
                    await Reply(auctionReply, [0, auctionError, payment]);
                    break;
                case CommandType.ENUM_CMDPACKET_AUCTION_BUY_ITEM_APIECE:
                    if (activeCharacter == null) break;
                    if (account.RestingUser) { await Reply(command,[0,207,0]); break; }
                    if (!TryReadTutorialRequest(command,body,NativeAuctionPackets.ReadPartialPurchase,out var part)) break;
                    NativeGoldBidResult purchase;
                    try
                    {
                        purchase = _store.BuyGoldAuctionQuantity(account.Id,activeCharacter.Character.Id,part,
                            settings.Templates[activeCharacter.Character.Job],settings,_auctionLetters,
                            _time.GetUtcNow().ToUnixTimeSeconds(),$"{id}:{requestSequence}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException or OverflowException)
                    { Log($"AUCTION_PARTIAL unavailable reason={e.Message}"); await Reply(command,[0,153]); break; }
                    activeCharacter = purchase.Loaded;
                    await Reply(purchase.Error==144 ? CommandType.ENUM_CMDPACKET_AUCTION_BIDDING : command,
                        purchase.Error==0 ? [1] : [0,purchase.Error]);
                    if (purchase.Error==0)
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            InventoryPackets.UpdatedSlot(activeCharacter.State,new(0,0,0)));
                    if (purchase.Mail != null)
                        foreach (var delivery in purchase.Mail) _worldSessions.PublishMail(delivery.Account,delivery.Character);
                    break;
                case CommandType.ENUM_CMDPACKET_AUCTION_MY_AUCTION_HISTORY:
                    break; // no reply when the gold auction proxy is offline
                case CommandType.ENUM_CMDPACKET_REQUEST_INGAME_ADVERTISEMENT:
                    await Reply(command, LobbyPackets.Advertisement(body)); break;
                case CommandType.ENUM_CMDPACKET_CREATE_CHARACTER:
                    if (activeCharacter != null) { await Reply(command, [0, 19]); break; }
                    var create = new PacketReader(body); byte job = create.Byte(); byte[] name = create.Dstr(18);
                    byte ordinal = create.Byte(); byte grow = create.Byte(); create.EndWithCipherTail();
                    byte error = !settings.CharacterNames.AllowsCreation(name) ? (byte)159
                        : !settings.Templates.TryGetValue(job, out _) ? (byte)4
                        : ordinal > 127 || grow > 0 ? (byte)19
                        : _store.Create(account, name, settings.Templates[job]);
                    await Reply(command, error == 0 ? [1] : [0, error]);
                    if (error == 0) { Log($"CREATE uid={account.Id} job={job} committed=true"); await Roster(); }
                    break;
                case CommandType.ENUM_CMDPACKET_BUY_ITEM:
                case CommandType.ENUM_CMDPACKET_LIMIT_NPC_BUY_ITEM:
                    bool limited = command == CommandType.ENUM_CMDPACKET_LIMIT_NPC_BUY_ITEM;
                    if (!TryReadTutorialRequest<NativeShopBuyRequest>(command, body,
                        limited ? NativeTownEconomyPackets.ReadLimitedBuy : NativeTownEconomyPackets.ReadBuy, out var shopBuy)) break;
                    if (requestSequence <= lastPurchaseSequence) { await Reply(command, [0, 17]); break; }
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, [0, 19]); break; }
                    try
                    {
                        var purchased = _store.BuyNpcItem(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, shopBuy, equipmentSeed,
                            _time.GetUtcNow().ToUnixTimeSeconds(), limited);
                        activeCharacter = purchased.Loaded;
                        if (purchased.Error == 0) lastPurchaseSequence = requestSequence;
                        if (limited && purchased.Error == 0)
                            _worldSessions.PublishLimitedStock(channel.ServerGroup, purchased.Purchased!.ItemId);
                        await Reply(command, NativeTownEconomyPackets.BuyResult(purchased, limited));
                        if (purchased.Error == 0)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.Inventory(activeCharacter.State));
                        Log($"NPC_SHOP_BUY account={account.Id} shop={shopBuy.ShopId} item={shopBuy.ItemId} countOrSeed={shopBuy.CountOrSeed} error={purchased.Error}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        await Reply(command, [0, 1]);
                        Log($"NPC_SHOP_BUY unavailable account={account.Id} shop={shopBuy.ShopId} item={shopBuy.ItemId} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SELL_ITEM:
                    if (!TryReadTutorialRequest(command, body, NativeTownEconomyPackets.ReadSell, out var sell)) break;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, [0, 19]); break; }
                    if (requestSequence <= lastSaleSequence) { await Reply(command, [0, 17]); break; }
                    try
                    {
                        var sold = _store.SellNpcItem(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, sell);
                        activeCharacter = sold.Loaded;
                        if (sold.Error == 0) lastSaleSequence = requestSequence;
                        await Reply(command, NativeTownEconomyPackets.SellResult(sell, activeCharacter, sold.Error));
                        if (sold.Error == 22)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_MONEY_FULL,
                                NativeTownEconomyPackets.SaleMoneyFull());
                        if (sold.Error == 0)
                        {
                            displayedRedeemItems = activeCharacter.State.RedeemItems;
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_REDEEM_LIST,
                                NativeTownEconomyPackets.RedeemList(displayedRedeemItems));
                            if (sell.Space == 7)
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.CreatureFeedList(activeCharacter.State));
                            else
                            {
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.Inventory(activeCharacter.State));
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay()));
                            }
                        }
                        Log($"NPC_SHOP_SELL account={account.Id} space={sell.Space} slot={sell.Slot} count={sell.Count} price={sold.Price} error={sold.Error}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        await Reply(command, [0, 1]);
                        Log($"NPC_SHOP_SELL unavailable account={account.Id} space={sell.Space} slot={sell.Slot} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_REDEEM_LIST:
                    if (activeCharacter != null)
                    {
                        displayedRedeemItems = activeCharacter.State.RedeemItems;
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_REDEEM_LIST,
                            NativeTownEconomyPackets.RedeemList(displayedRedeemItems));
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_REDEEM:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body,
                        NativeTownEconomyPackets.ReadRedeemIndex, out var redeemIndex)) break;
                    if (requestSequence <= lastRedeemSequence || redeemIndex >= displayedRedeemItems.Length)
                    { await Reply(command, [0, 3]); break; }
                    try
                    {
                        var redemption = _store.RedeemNpcItem(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, redeemIndex,
                            displayedRedeemItems[redeemIndex].SaleId);
                        if (redemption.Error != 0) { await Reply(command, [0, redemption.Error]); break; }
                        activeCharacter = redemption.Owner;
                        lastRedeemSequence = requestSequence;
                        bool petFeed = displayedRedeemItems[redeemIndex].Item.Location == "creature";
                        using var response = new PacketWriter();
                        response.Byte(1); response.U16(checked((ushort)redemption.Slot));
                        await Reply(command, response.ToArray());
                        // CMD307 applies the price and quantity locally. Reconcile committed values afterwards.
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.Inventory(activeCharacter.State));
                        if (petFeed)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.CreatureFeedList(activeCharacter.State));
                        displayedRedeemItems = activeCharacter.State.RedeemItems;
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_REDEEM_LIST,
                            NativeTownEconomyPackets.RedeemList(displayedRedeemItems));
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"NPC_REDEEM unavailable account={account.Id} reason={e.Message}"); await Reply(command, [0, 3]); }
                    break;
                case CommandType.ENUM_CMDPACKET_REPAIR_EQUIPMENT:
                    if (!TryReadTutorialRequest(command, body, NativeTownEconomyPackets.ReadRepair, out var repair)) break;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, [0, 19]); break; }
                    try
                    {
                        var repaired = _store.RepairEquipment(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, repair);
                        activeCharacter = repaired.Loaded;
                        if (repaired.Error == 0)
                        {
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.Inventory(activeCharacter.State));
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay()));
                        }
                        await Reply(command, NativeTownEconomyPackets.RepairResult(repair, activeCharacter,
                            repaired.Error, repaired.RepairedValue));
                        Log($"EQUIPMENT_REPAIR account={account.Id} space={repair.Space} slot={repair.Slot} price={repaired.Price} error={repaired.Error}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        await Reply(command, [0, 1]);
                        Log($"EQUIPMENT_REPAIR unavailable account={account.Id} space={repair.Space} slot={repair.Slot} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_CERA:
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CERA,
                        NativeCeraPackets.Balance(_store.GetCeraWallet(account.Id)));
                    break;
                case CommandType.ENUM_CMDPACKET_BUY_CERASHOP_ITEM:
                    if (!TryReadTutorialRequest(command, body, NativeCeraPackets.ReadPurchase, out var ceraPurchase)) break;
                    async Task RejectCheckout()
                    {
                        for (int i = 0; i < ceraPurchase.Items.Length; i++)
                            await Reply(command, NativeCeraPackets.PurchaseResult(new(19, ceraPurchase.Gift, -1,
                                ceraPurchase.Items[i].GoodsNo, i + 1, ceraPurchase.Items.Length, [])));
                    }
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await RejectCheckout(); break; }
                    NativeCeraPurchaseResult boughtCera;
                    try
                    {
                        boughtCera = _store.BuyCeraItems(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, ceraPurchase,
                            $"{id}:{requestSequence}", _time.GetUtcNow(), resetHour: _checkoutResetHour);
                    }
                    catch (Exception checkoutError) when (checkoutError is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        Log($"CERA_SHOP unavailable account={account.Id} reason={checkoutError.Message}");
                        await RejectCheckout();
                        break;
                    }
                    activeCharacter = boughtCera.Loaded;
                    if (boughtCera.RecipientError != 0)
                    {
                        using var recipientFailure = new PacketWriter();
                        recipientFailure.Byte(0); recipientFailure.Byte(0); recipientFailure.U16(boughtCera.RecipientError);
                        await Reply(command, recipientFailure.ToArray());
                        break;
                    }
                    if (boughtCera.GiftDelivery is { } giftDelivery)
                        _worldSessions.PublishMail(giftDelivery.Character.AccountId, giftDelivery.Character.Id);
                    if (boughtCera.NewMail) _worldSessions.PublishMail(account.Id, activeCharacter.Character.Id);
                    foreach (int slot in boughtCera.CreatureSlots)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            WorldPackets.CreatureFeedList(activeCharacter.State, slot));
                    foreach (var line in boughtCera.Lines)
                        if (line.CapacityChange is { } capacity)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CERA_SPECIALITEM,
                                NativeCeraPackets.CapacityChanged(capacity, activeCharacter.State));
                        else if (line.ExpandedCharacterSlots is byte slots)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CERA_SPECIALITEM, [8, 0, slots]);
                    foreach (int slot in boughtCera.Changed.Select(change => change.Slot).Concat(new[] { 0, 1, 2 }).Distinct())
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, slot, 0)));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CERA, NativeCeraPackets.Balance(boughtCera.Wallet));
                    foreach (var line in boughtCera.Lines) await Reply(command, NativeCeraPackets.PurchaseResult(line));
                    Log($"CERA_SHOP account={account.Id} lines={boughtCera.Lines.Length} success={boughtCera.Lines.Count(line => line.Error == 0)} replay={boughtCera.Replayed}");
                    break;
                case CommandType.ENUM_CMDPACKET_MAILBOX_OPEN:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, [0, 19]); break; }
                    long mailPageTime = _time.GetUtcNow().ToUnixTimeSeconds();
                    var nextMailCursor = new NativeMailCursor { LastId = mailCursor.LastId };
                    NativeMailPage mailPage;
                    byte[] mailList;
                    try
                    {
                        mailPage = _store.MailPage(account.Id, activeCharacter.Character.Id,
                            mailPageTime, nextMailCursor, mailboxLoaded);
                        mailList = NativeMailPackets.List(mailPage, mailPageTime);
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException or OverflowException)
                    {
                        Log($"MAIL_OPEN unavailable account={account.Id} reason={e.Message}");
                        await Reply(command, [0, 19]);
                        break;
                    }
                    foreach (var issue in mailPage.Issues)
                        Log($"MAIL_ATTACHMENT_INVALID postal={issue.PostalId} receiver={issue.ReceiverId} code={issue.Code}");
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_MAILBOX_MAIL_LIST, mailList);
                    mailCursor = nextMailCursor;
                    mailboxLoaded = true;
                    await Reply(command, NativeMailPackets.Open(mailPage.Pending));
                    break;
                case CommandType.ENUM_CMDPACKET_MAILBOX_SEND:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, [0, 19]); break; }
                    if (!TryReadTutorialRequest(command, body, NativeMailPackets.ReadSend, out var mailSend)) break;
                    NativeMailSendResult sentMail;
                    try
                    {
                        sentMail = _store.SendMail(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, mailSend, _time.GetUtcNow(), $"{id}:{requestSequence}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException or OverflowException)
                    {
                        Log($"MAIL_SEND unavailable account={account.Id} reason={e.Message}");
                        await Reply(command, [0, 19]);
                        break;
                    }
                    activeCharacter = sentMail.Loaded;
                    if (sentMail.AttachmentIssue is { } sendIssue)
                        Log($"MAIL_ATTACHMENT_INVALID receiver={sendIssue.ReceiverId} code={sendIssue.Code} reason={sendIssue.Message}");
                    if (sentMail.Error == 0 && !sentMail.Replayed)
                    {
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, 0, 0)));
                        if (mailSend.ItemId != 0) await SendInventorySource(activeCharacter.State, mailSend.Space, mailSend.Slot);
                        _worldSessions.PublishMail(sentMail.Receiver!.Character.AccountId, sentMail.Receiver.Character.Id);
                    }
                    await Reply(command, sentMail.Error == 0 ? [1] : [0, sentMail.Error]);
                    Log($"MAIL_SEND account={account.Id} character={activeCharacter.Character.Id} postal={sentMail.PostalId} error={sentMail.Error}");
                    break;
                case CommandType.ENUM_CMDPACKET_MULTI_MAILBOX_SEND:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, [0, 19]); break; }
                    if (!TryReadTutorialRequest(command, body, NativeMailPackets.ReadMultiSend, out var multiMail)) break;
                    NativeMultiMailResult batch;
                    try
                    {
                        batch = _store.SendMultiMail(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, multiMail,
                            _time.GetUtcNow(), $"{id}:{requestSequence}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException
                        or IOException or OverflowException)
                    {
                        Log($"MAIL_MULTI_SEND unavailable account={account.Id} reason={e.Message}");
                        await Reply(command, [0, 19]);
                        break;
                    }
                    activeCharacter = batch.Loaded;
                    if (batch.ChangedSlots.Count != 0)
                    {
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, 0, 0)));
                        foreach (var slot in batch.ChangedSlots.Distinct())
                            await SendInventorySource(activeCharacter.State, slot.Space, slot.Slot);
                    }
                    if (batch.Receiver != null)
                        _worldSessions.PublishMail(batch.Receiver.Character.AccountId, batch.Receiver.Character.Id);
                    await Reply(command, batch.Error == 0 ? [1] : [0, batch.Error]);
                    Log($"MAIL_MULTI_SEND account={account.Id} delivered={batch.ChangedSlots.Count} error={batch.Error}");
                    break;
                case CommandType.ENUM_CMDPACKET_MAILBOX_EXTRACT_ITEM:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, [0, 19]); break; }
                    if (!TryReadTutorialRequest(command, body, NativeMailPackets.ReadId, out var postalId)) break;
                    NativeMailClaimResult claimed;
                    try
                    {
                        claimed = _store.ClaimMail(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, postalId,
                            _time.GetUtcNow().ToUnixTimeSeconds());
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException or OverflowException)
                    {
                        Log($"MAIL_CLAIM unavailable account={account.Id} postal={postalId} reason={e.Message}");
                        await Reply(command, [0, 19]);
                        break;
                    }
                    activeCharacter = claimed.Loaded;
                    if (claimed.AttachmentIssue is { } claimIssue)
                        Log($"MAIL_ATTACHMENT_INVALID postal={claimIssue.PostalId} receiver={claimIssue.ReceiverId} code={claimIssue.Code} reason={claimIssue.Message}");
                    if (claimed.CreatureSlot is int feedSlot)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            WorldPackets.CreatureFeedList(activeCharacter.State, feedSlot));
                    if (claimed.Error == 0)
                        foreach (int slot in claimed.Slots.Distinct())
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, slot, 0)));
                    await Reply(command, claimed.Error == 0 ? NativeMailPackets.Claimed(postalId) : [0, claimed.Error]);
                    break;
                case CommandType.ENUM_CMDPACKET_CHANGE_LETTER_STAT:
                    if (activeCharacter == null) { await Reply(command, [0, 19]); break; }
                    if (!TryReadTutorialRequest(command, body, NativeMailPackets.ReadState, out var letterChange)) break;
                    byte letterError;
                    try
                    {
                        letterError = _store.ChangeMailLetter(account.Id, activeCharacter.Character.Id,
                            letterChange.Id, letterChange.State, _time.GetUtcNow().ToUnixTimeSeconds());
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException or OverflowException)
                    {
                        Log($"MAIL_LETTER unavailable account={account.Id} postal={letterChange.Id} reason={e.Message}");
                        await Reply(command, [0, 19]);
                        break;
                    }
                    await Reply(command, letterError == 0 ? NativeMailPackets.LetterState(letterChange.Id, letterChange.State) : [0, letterError]);
                    break;
                case CommandType.ENUM_CMDPACKET_QUERY_CHARAC_INFO:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body, NativeMailPackets.ReadName, out var giftName))
                        break;
                    try
                    {
                        var (giftRole, countReceived) = _store.QueryGiftRecipient(giftName, activeCharacter.Character.Id, _time.GetUtcNow());
                        await Reply(command, giftRole == null ? [0, 21] : giftRole.Character.Id == activeCharacter.Character.Id
                            ? [0, 7] : [..NativeMailPackets.Recipient(giftRole), countReceived]);
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or ArgumentOutOfRangeException)
                    { Log($"GIFT_RECIPIENT unavailable account={account.Id} reason={e.Message}"); await Reply(command, [0, 2]); }
                    break;
                case CommandType.ENUM_CMDPACKET_QUERY_CHARAC_INFO_MAILBOX:
                    if (activeCharacter == null) { await Reply(command, [0, 19]); break; }
                    if (!TryReadTutorialRequest(command, body, NativeMailPackets.ReadName, out var recipientName)) break;
                    NativeMailRecipient? recipient;
                    try { recipient = _store.FindMailRecipient(recipientName); }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException or OverflowException)
                    {
                        Log($"MAIL_RECIPIENT unavailable account={account.Id} reason={e.Message}");
                        await Reply(command, [0, 19]);
                        break;
                    }
                    await Reply(command, recipient == null ? [0, 21]
                        : recipient.Character.Id == activeCharacter.Character.Id ? [0, 7] : NativeMailPackets.Recipient(recipient));
                    break;
                case CommandType.ENUM_CMDPACKET_PURIFY_ITEM:
                case CommandType.ENUM_CMDPACKET_INVEST_ITEM_AMPLIFY_OPTION:
                    bool invest = command == CommandType.ENUM_CMDPACKET_INVEST_ITEM_AMPLIFY_OPTION;
                    if (!TryReadTutorialRequest<NativeAmplifyRequest>(command, body, invest ? NativeTownEconomyPackets.ReadInvest
                        : NativeTownEconomyPackets.ReadPurify, out var amplifyRequest)) break;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen ||
                        (invest ? channel.IsPvp || channel.IsPvpSkillTreeChannel : channel.Environment == 7))
                    { await Reply(command, [0, invest ? (byte)19 : (byte)17]); break; }
                    if (requestSequence <= lastUpgradeSequence) { await Reply(command, [0, 17]); break; }
                    try
                    {
                        var applied = _store.ApplyAmplification(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings, amplifyRequest);
                        activeCharacter = applied.Loaded;
                        if (applied.Error == 0) lastUpgradeSequence = requestSequence;
                        await Reply(command, NativeTownEconomyPackets.AmplifyResult(amplifyRequest, applied));
                    }
                    catch (Exception e) when (e is InvalidDataException or IOException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        Log($"AMPLIFY_ITEM item={amplifyRequest.TargetId} reason={e.Message}");
                        await Reply(command, [0, 17]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_ITEM_LOCK:
                case CommandType.ENUM_CMDPACKET_REQUEST_ITEM_UNLOCK:
                case CommandType.ENUM_CMDPACKET_REQUEST_ITEM_UNLOCK_CANCEL:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body, InventoryPackets.ReadLock, out var lockRequest)) break;
                    byte lockError = 19;
                    if (!(requestSequence <= lastLockSequence))
                    {
                        try
                        {
                            var lockChange = _store.ChangeItemLock(account.Id, activeCharacter.Character.Id,
                                settings.Templates[activeCharacter.Character.Job], settings.Archive, lockRequest.Space, lockRequest.Slot,
                                command, _time.GetUtcNow().ToUnixTimeSeconds());
                            activeCharacter = lockChange.Loaded;
                            lockError = lockChange.Error;
                            if (lockError == 0) lastLockSequence = requestSequence;
                        }
                        catch (Exception e) when (e is IOException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                        {
                            Log($"ITEM_LOCK unavailable itemSpace={lockRequest.Space} slot={lockRequest.Slot} reason={e.Message}");
                            lockError = 17;
                        }
                    }
                    await Reply(command, InventoryPackets.LockResult(command, lockRequest.Space, lockRequest.Slot, lockError));
                    break;
                case CommandType.ENUM_CMDPACKET_UPGRADE_ITEM:
                    if (!TryReadTutorialRequest(command, body, NativeTownEconomyPackets.ReadUpgrade, out var upgradeRequest)) break;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, NativeTownEconomyPackets.UpgradeUnavailable(19)); break; }
                    if (requestSequence <= lastUpgradeSequence)
                    { await Reply(command, NativeTownEconomyPackets.UpgradeUnavailable(17)); break; }
                    try
                    {
                        var upgraded = _store.UpgradeEquipment(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, upgradeRequest);
                        activeCharacter = upgraded.Loaded;
                        if (upgraded.Error is 0 or 216)
                        {
                            lastUpgradeSequence = requestSequence;
                            if (upgraded.AutomaticTicketSlot is int slot)
                            {
                                await SendInventorySource(activeCharacter.State, 0, checked((short)slot));
                                await SendInventorySource(activeCharacter.State, 0, upgradeRequest.TargetSlot);
                                await SendInventorySource(activeCharacter.State, 0, upgradeRequest.MaterialSlot);
                            }
                            await SendInventorySource(activeCharacter.State, 0, 0);
                        }
                        await Reply(command, NativeTownEconomyPackets.UpgradeResult(upgraded, upgradeRequest));
                        Log($"EQUIPMENT_UPGRADE account={account.Id} target={upgradeRequest.TargetItemId} slot={upgradeRequest.TargetSlot} old={upgraded.OldUpgrade} new={upgraded.NewUpgrade} cost={upgraded.Cost} penalty={upgraded.Penalty} destroyed={upgraded.Destroyed} error={upgraded.Error}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException
                        or OverflowException or IOException)
                    {
                        await Reply(command, NativeTownEconomyPackets.UpgradeUnavailable(1));
                        Log($"EQUIPMENT_UPGRADE unavailable account={account.Id} target={upgradeRequest.TargetItemId} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SKILL_COMMAND_CUSTOMIZING:
                case CommandType.ENUM_CMDPACKET_SKILL_COMMAND_ALL_DEFAULT:
                    if (activeCharacter == null) break;
                    SkillCommandChange[]? commands = null;
                    if (command == CommandType.ENUM_CMDPACKET_SKILL_COMMAND_CUSTOMIZING &&
                        !TryReadTutorialRequest(command, body, SkillPackets.ReadCommands, out commands)) break;
                    try
                    {
                        var changed = _store.SetSkillCommands(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, commands);
                        activeCharacter = changed.Loaded;
                        await Reply(command, SkillPackets.CommandResult(changed.Error));
                    }
                    catch (Exception commandError) when (commandError is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        Log($"SKILL_COMMAND unavailable character={activeCharacter.Character.Id} reason={commandError.Message}");
                        await Reply(command, SkillPackets.CommandResult(252));
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_CHANGE_SKILLSLOT:
                    if (!TryReadTutorialRequest(command, body, SkillPackets.ReadMove, out var skillMove)) break;
                    if (activeCharacter == null) { await Reply(command, [0, 19]); break; }
                    try
                    {
                        var moved = _store.MoveSkillSlots(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, skillMove);
                        activeCharacter = moved.Loaded;
                        await Reply(command, SkillPackets.MoveResult(skillMove, activeCharacter.State.SkillTreeIndex, moved.Error));
                        Log($"SKILL_MOVE account={account.Id} character={activeCharacter.Character.Id} source={skillMove.Source} destination={skillMove.Destination} error={moved.Error}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { await Reply(command, [0, 1]); Log($"SKILL_MOVE rejected account={account.Id} reason={e.Message}"); }
                    break;
                case CommandType.ENUM_CMDPACKET_BUY_SKILL:
                    // Native BuySkill::check_state requires town state3.
                    // In particular, the GlobalTutorial's temporary preview
                    // must not turn into persistent purchases or SP changes.
                    if (tutorialDungeonStarted || dungeonSelectionOpen)
                    { Log($"SKILL_BUY ignored account={account.Id} reason=not-in-town"); break; }
                    if (!TryReadTutorialRequest(command, body, SkillPackets.ReadBuy, out var skillPurchase)) break;
                    if (activeCharacter == null || channel.IsPvp) { await Reply(command, [0, 19, skillPurchase.Entries[0].Id]); break; }
                    try
                    {
                        var purchased = _store.BuySkills(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, skillPurchase);
                        activeCharacter = purchased.Loaded;
                        await Reply(command, SkillPackets.BuyResult(purchased));
                        Log($"SKILL_BUY account={account.Id} character={activeCharacter.Character.Id} count={skillPurchase.Entries.Length} error={purchased.Error} failed={purchased.FailedSkill} sp={activeCharacter.State.Sp} sfp={activeCharacter.State.Sfp}");
                    }
                    catch (InvalidDataException e)
                    {
                        await Reply(command, [0, 1, skillPurchase.Entries[0].Id]);
                        Log($"SKILL_BUY rejected account={account.Id} reason={e.Message}");
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    {
                        await Reply(command, [0, 1, skillPurchase.Entries[0].Id]);
                        Log($"SKILL_BUY database-error account={account.Id} code={e.SqliteErrorCode}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_REFUND_SKILL:
                    if (!TryReadTutorialRequest(command, body, SkillPackets.ReadTokenRefund, out var tokenRefund)) break;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, [0, 7]); break; }
                    try
                    {
                        var refunded = _store.RefundSkillWithItem(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, tokenRefund);
                        activeCharacter = refunded.Loaded;
                        await Reply(command, SkillPackets.TokenRefundResult(tokenRefund, refunded));
                        // The ACK consumes by item ID locally. Publish the whole
                        // authoritative inventory afterwards, including duplicate
                        // stacks that its slot search may visit in another order.
                        if (refunded.Error == 0)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.Inventory(activeCharacter.State));
                        Log($"SKILL_TOKEN_REFUND account={account.Id} character={activeCharacter.Character.Id} skill={tokenRefund.Skill} count={tokenRefund.Amount} error={refunded.Error}");
                    }
                    catch (InvalidDataException e) { await Reply(command, [0, 1]); Log($"SKILL_TOKEN_REFUND rejected account={account.Id} reason={e.Message}"); }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    { await Reply(command, [0, 1]); Log($"SKILL_TOKEN_REFUND database-error account={account.Id} code={e.SqliteErrorCode}"); }
                    break;
                case CommandType.ENUM_CMDPACKET_ACCEPT_QUEST:
                case CommandType.ENUM_CMDPACKET_GIVEUP_QUEST:
                case CommandType.ENUM_CMDPACKET_SET_QUEST_TRIGGER:
                    if (activeCharacter == null)
                    {
                        Log($"QUEST_ACTION ignored account={account.Id} command={(ushort)command} reason=character-not-selected");
                        break;
                    }
                    if (channel.IsPvpSkillTreeChannel)
                    {
                        await Reply(command, [0, 1]);
                        Log($"QUEST_ACTION rejected account={account.Id} command={(ushort)command} reason=pvp-skill-tree-channel type={channel.Environment}");
                        break;
                    }
                    if (!TryReadTutorialRequest(command, body, QuestPackets.ReadAction, out var questRequest)) break;
                    if (questRequest.Command != (ushort)command) break;
                    var actionDefinition = settings.Quests.Find(questRequest.QuestId);
                    bool abandoningOrphan = command == CommandType.ENUM_CMDPACKET_GIVEUP_QUEST
                        && activeCharacter.State.ActiveQuests.Any(quest => quest.QuestId == questRequest.QuestId);
                    if (actionDefinition is { Grade: 7 }
                        || actionDefinition == null && !abandoningOrphan)
                    {
                        Log($"QUEST_ACTION ignored account={account.Id} command={(ushort)command} quest={questRequest.QuestId} reason=unknown-or-title");
                        break;
                    }
                    try
                    {
                        var questResult = command == CommandType.ENUM_CMDPACKET_SET_QUEST_TRIGGER
                            ? _store.UpdateQuestTrigger(account.Id, activeCharacter.Character.Id,
                                settings.Templates[activeCharacter.Character.Job], settings.Archive, settings.Quests, questRequest)
                            : _store.ChangeQuest(account.Id, activeCharacter.Character.Id,
                                settings.Templates[activeCharacter.Character.Job], settings.Archive, settings.Quests, questRequest);
                        activeCharacter = questResult.Loaded;
                        foreach (var changedSlot in questResult.Removed)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State, changedSlot));
                        await Reply(command, QuestPackets.ActionResult((ushort)command, questRequest.QuestId,
                            questResult.Trigger, questResult.Error, questResult.Granted, activeCharacter.State));
                        Log($"QUEST_ACTION account={account.Id} character={activeCharacter.Character.Id} command={(ushort)command} quest={questRequest.QuestId} error={questResult.Error} trigger={questResult.Trigger}");
                    }
                    catch (InvalidDataException e)
                    {
                        await Reply(command, [0, 1]);
                        Log($"QUEST_ACTION unavailable account={account.Id} quest={questRequest.QuestId} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SAVE_QUEST_NOTIFY:
                    if (activeCharacter == null
                        || !TryReadTutorialRequest(command, body, SessionReports.ReadQuestNotify, out var questNotify)) break;
                    try
                    {
                        activeCharacter = _store.SaveQuestNotify(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, settings.Quests, questNotify);
                        Log($"QUEST_NOTIFY saved account={account.Id} character={activeCharacter.Character.Id} count={questNotify.Count(id => id != 0)}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        Log($"QUEST_NOTIFY rejected account={account.Id} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SELECT_CHARACTER:
                    if (activeCharacter != null) { await Reply(command, [0, 19]); break; }
                    var select = new PacketReader(body);
                    byte selectSlot = select.Byte(); select.EndWithCipherTail();
                    var selected = selectSlot < roster.Count ? roster[selectSlot] : null;
                    if (selected == null)
                    {
                        Log($"SELECT_CHARACTER uid={account.Id} slot={selectSlot} error=21");
                        await Reply(command, [0, 21]);
                        break;
                    }
                    if (!settings.Templates.TryGetValue(selected.Job, out var selectedTemplate))
                    {
                        Log($"SELECT_CHARACTER unavailable account={account.Id} character={selected.Id} job={selected.Job} reason=missing-template");
                        await Reply(command, LobbyPackets.SelectError(21));
                        break;
                    }
                    if (!selectedAuthority.TrySelect(account.Id, selected.Id, 0, 0, account.SchoolId))
                    { await Reply(command, [0, 19]); Log($"SELECT_CHARACTER duplicate-authority account={account.Id} character={selected.Id}"); break; }
                    LoadedCharacter loaded;
                    byte[] selectResult, selectedCooldowns, selectedOptions, selectedMailAlarm, selectedNotices;
                    byte[]? dailyShopSelection;
                    IReadOnlyList<NativePacket> entryPackets;
                    try
                    {
                        PlanRecovery(RecoverClears(account.Id, selected.Id));
                        loaded = _store.EnterTownOnSelection(account.Id, selected.Id, selectedTemplate, settings.Archive,
                            settings.Towns, _channelSchedule.DayStart(_time.GetUtcNow()),
                            settings.Fatigue.Maximum(_store.MaximumFatigueFactor, _store.WeekendFatigueEvent),
                            settings.Blacklist, _time.GetUtcNow().ToUnixTimeSeconds());
                        loaded = _store.ReleaseDueItemLocks(account.Id, loaded, selectedTemplate, settings.Archive,
                            _time.GetUtcNow().ToUnixTimeSeconds()).Loaded;
                        selectResult = LobbyPackets.SelectResult(loaded, account.CreatedUtc, worldUid,
                            _store.GetCeraWallet(account.Id).Cera);
                        long coolTimeNow = _time.GetUtcNow().ToUnixTimeSeconds();
                        var activeCoolTimes = loaded.State.CoolTimeItems
                            .Where(item => item.ExpireUtcSecond > coolTimeNow).ToArray();
                        selectedCooldowns = StackableUsePackets.CoolTimeNotification(activeCoolTimes, coolTimeNow);
                        if (!settings.Towns.Towns.TryGetValue(loaded.State.Village, out var selectedTown))
                            throw new InvalidDataException($"角色所在城镇 {loaded.State.Village} 不在当前 PVF 中。");
                        visibleValues = (byte)(NativeGameOptionPackets.CharacterBaseVisible |
                            (loaded.Character.RosterGrowAvatarVisible ? NativeGameOptionPackets.GrowAvatarVisibleFlag : 0));
                        entryPackets = WorldPackets.Enter(loaded, worldUid, channel, account, selectedTown, settings.Quests, settings.Skills,
                            settings.PvpGrades, channel.Environment == 15 ? null : selectedAuthority.Matching.RoomList(),
                            visibleValues, CurrentManage().Level, CharacterDisplay());
                        selectedOptions = NativeCharacterOptionPackets.Notification(_store.LoadCharacterOption(account.Id, selected.Id));
                        selectedNotices = _store.NoticeList(account.Id, selected.Id);
                        dailyShopSelection = _store.DailyNpcShopSelection(settings.Archive, coolTimeNow);
                        selectedMailAlarm = NativeMailPackets.Count(_store.MailPending(account.Id, selected.Id, coolTimeNow));
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException or OverflowException)
                    {
                        selectedAuthority.Clear();
                        nextClearRecovery = null;
                        Log($"SELECT_CHARACTER unavailable account={account.Id} character={selected.Id} reason={e.Message}");
                        await Reply(command, LobbyPackets.SelectError(21));
                        break;
                    }
                    activeCharacter = loaded;
                    mailCursor = new NativeMailCursor(); mailboxLoaded = false;
                    selectedAuthority.UpdateLocation(loaded.State.Village, loaded.State.Area, false,
                        IsGateArea(loaded.State.Village, loaded.State.Area));
                    byte selectedHotkeyType = NativeHotkeyOptionPackets.KeyTypeForJob(selected.Job);
                    byte[]? hotkey = null;
                    try { hotkey = _store.LoadHotkeyOption(account.Id, selectedHotkeyType); }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    { Log($"HOTKEY_LOAD unavailable account={account.Id} type={selectedHotkeyType} reason={e.Message}"); }
                    if (hotkey != null && (clientHotkey is not { } previousHotkey
                        || previousHotkey.Type != selectedHotkeyType || !previousHotkey.Text.AsSpan().SequenceEqual(hotkey)))
                    {
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_HOTKEY_OPTION,
                            NativeHotkeyOptionPackets.Notification(selectedHotkeyType, hotkey));
                        clientHotkey = (selectedHotkeyType, hotkey);
                    }
                    // Inter_LoadEtc::SendResult is the native successful CMD4
                    // response.  It is emitted after the complete local
                    // character/inventory/ETC load and before USERINFO/NOTI3;
                    // sub_55E2F0 consumes all 170 bytes and installs the
                    // world UID used by the later object-table notifications.
                    await Reply(command, selectResult);
                    if (loaded.Character.BlacklistSince != 0)
                    {
                        using var notice = new PacketWriter();
                        notice.U32(loaded.Character.BlacklistSince);
                        notice.I32(loaded.Character.BlacklistPoints);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_BLACKLIST_PROBLEM_CHILD_TIME, notice.ToArray());
                    }
                    await Reply(CommandType.ENUM_CMDPACKET_AVATAR_COIN_COUNT,
                        LobbyPackets.AvatarCoinResult());
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_LOAD_COOLTIME_ITEM_INFO,
                        selectedCooldowns);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_INFORM_NOTICE_2ND, selectedNotices);
                    displayedRedeemItems = loaded.State.RedeemItems;
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_REDEEM_LIST,
                        NativeTownEconomyPackets.RedeemList(displayedRedeemItems));
                    // NOTI124 and the real tutorial flags let the client
                    // decide whether to start/resume the introduction.
                    publishedDailyShops = dailyShopSelection;
                    if (dailyShopSelection != null)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_RESET_ONE_A_DAY_ITEM_SHOP, dailyShopSelection);
                    var existingUsers = selectedAuthority.EnterWorld(loaded, account, visibleValues, channel, CharacterDisplay());
                    foreach (byte[] minimum in existingUsers)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, minimum);
                    foreach (var packet in entryPackets)
                        await Send(packet.Class, packet.Id, packet.Body);
                    if (loaded.State.Items.Any(item => item.UnlockAtUtc.HasValue))
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LOCK_LIST,
                            InventoryPackets.LockList(loaded.State, _time.GetUtcNow().ToUnixTimeSeconds()));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_LIMIT_NPC_BUY_ITEM_INFO_ALL,
                        _store.LimitedNpcStock());
                    publishedCraneIndex = NativeNpcShopCatalog.For(settings.Archive)
                        .CraneIndex(_store.CraneSeed(_time.GetUtcNow().ToUnixTimeSeconds()));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_RESET_CRANE_NEED_MATERIAL, [publishedCraneIndex.Value]);
                    nextStaminaTimer = checked(_time.GetUtcNow().ToUnixTimeMilliseconds()
                        + NativeStaminaTimerSeconds * 1000L);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CHARAC_QP_POINT,
                        QuestPackets.QuestPoints(loaded.State));
                    await SendCharacterVisibility();
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CHARACTER_OPTION, selectedOptions);
                    await RefreshChatEmoticons();
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_MAILBOX_ALARM, selectedMailAlarm);
                    Log($"SELECT_CHARACTER account={account.Id} worldUid={worldUid} slot={selectSlot} character={selected.Id} entry=sent village={loaded.State.Village} area={loaded.State.Area}");
                    break;
                case CommandType.ENUM_CMDPACKET_FINISH_QUEST:
                    if (activeCharacter == null)
                    {
                        Log($"QUEST_FINISH ignored account={account.Id} command={(ushort)command} reason=character-not-selected");
                        break;
                    }
                    if (channel.IsPvpSkillTreeChannel)
                    {
                        await Reply(command, [0, 1]);
                        Log($"QUEST_FINISH rejected account={account.Id} command={(ushort)command} reason=pvp-skill-tree-channel type={channel.Environment}");
                        break;
                    }
                    if (!TryReadTutorialRequest(command, body, QuestPackets.ReadAction, out var finishRequest)) break;
                    if (finishRequest.Command != (ushort)command) break;
                    var finishDefinition = settings.Quests.Find(finishRequest.QuestId);
                    if (finishDefinition == null || finishDefinition.Grade == 7)
                    {
                        Log($"QUEST_FINISH ignored account={account.Id} quest={finishRequest.QuestId} reason=unknown-or-title");
                        break;
                    }
                    // Native DisPatcher_QuestAction only calls quest_action
                    // when trigger_value (the multiplier) is positive. A
                    // zero or negative value produces no reward response and
                    // does not consume the per-user reward throttle.
                    if (finishRequest.Multiplier <= 0)
                    {
                        Log($"QUEST_FINISH ignored account={account.Id} quest={finishRequest.QuestId} reason=nonpositive-multiplier");
                        break;
                    }
                    if (!questRewardThrottle.TryAcquire())
                    {
                        await Reply(command, [0, 1]);
                        Log($"QUEST_FINISH throttled account={account.Id} quest={finishRequest.QuestId}");
                        break;
                    }
                    try
                    {
                        var finished = _store.FinishQuest(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, settings.Quests, settings.QuestRewards, finishRequest);
                        if (finished.Error == 0)
                        {
                            if (finished.Definition?.QuestPoint > 0)
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CHARAC_QP_POINT,
                                    QuestPackets.QuestPoints(finished.Loaded.State));
                            bool leveled = finished.Loaded.Character.Level != activeCharacter.Character.Level;
                            activeCharacter = finished.Loaded;
                            if (leveled)
                            {
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, WorldPackets.Minimum(activeCharacter, worldUid, channel, account, visibleValues, CharacterDisplay()));
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay()));
                            }
                            if (finished.Experience > 0)
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_EXP, WorldPackets.Experience(activeCharacter));
                            if (leveled && finished.ProgressBeforeQuestCompletion is { } progressed)
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                                    QuestPackets.AcceptableList(progressed, settings.Quests));
                            if (leveled) await RefreshChatEmoticons();
                        }
                        await Reply(command, QuestPackets.FinishResult(finishRequest.QuestId, finished));
                        if (finished.Error == 0)
                        {
                            if (finished.MoneyFull is { } moneyFull)
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_MONEY_FULL,
                                    QuestPackets.MoneyFullNotification(moneyFull));
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                                QuestPackets.AcceptableList(activeCharacter, settings.Quests));
                        }
                        Log($"QUEST_FINISH account={account.Id} character={activeCharacter.Character.Id} quest={finishRequest.QuestId} error={finished.Error} exp={finished.Experience} inserted={finished.Granted.Count}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        await Reply(command, [0, 1]);
                        Log($"QUEST_FINISH unavailable account={account.Id} quest={finishRequest.QuestId} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_RETURN_SELECT_CHARACTER:
                    // Native DisPatcher_ReturnToSelectCharacter ignores the
                    // request body, requires gameplay state >2 and rejects
                    // village 7 with error 19. The local gameplay state is
                    // represented by the actually loaded character/session.
                    if (activeCharacter == null || activeCharacter.State.Village == 7)
                    {
                        await Reply(command, [0, 19]);
                        Log($"RETURN_SELECT_CHARACTER rejected account={account.Id} active={activeCharacter != null}");
                        break;
                    }
                    int leavingCharacterId = activeCharacter.Character.Id;
                    // All supported tutorial progress/level changes are
                    // already committed through LocalStore transactions.
                    // Discard only the per-session dungeon and selected-user
                    // authority; preserve the authenticated account and DB.
                    activeCharacter = null;
                    nextStaminaTimer = null;
                    gameMasterMode = false;
                    sessionOnlyCoolTimes.Clear();
                    selectedAuthority.Clear(); nextClearRecovery = null;
                    returnTownDeadline = null;
                    tutorialDungeonStarted = false;
                    dungeonSelectionOpen = false;
                    tutorialRun = null;
                    initialSelectionDungeon = null;
                    globalTutorialSelected = false;
                    sessionResources.LeaveDungeon();
                    characterStatistics = null; playResult = null;
                    roster = _store.Characters(account.Id);
                    await Reply(command, [1]);
                    Log($"RETURN_SELECT_CHARACTER accepted account={account.Id} character={leavingCharacterId} roster={roster.Count}");
                    break;
                case CommandType.ENUM_CMDPACKET_REQ_URGENT_QUEST:
                    if (!TryReadTutorialRequest(command, body, QuestPackets.ReadUrgentRequest, out _)) break;
                    if (activeCharacter == null) break;
                    try
                    {
                        var urgent = _store.RequestUrgentQuest(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, settings.Quests);
                        activeCharacter = urgent.Loaded;
                        await Reply(command, QuestPackets.UrgentResult(urgent.QuestId, urgent.Error));
                        Log($"URGENT_QUEST account={account.Id} level={activeCharacter.Character.Level} quest={urgent.QuestId?.ToString() ?? "none"} error={urgent.Error}");
                    }
                    catch (InvalidDataException e)
                    {
                        await Reply(command, QuestPackets.UrgentResult(null, 1));
                        Log($"URGENT_QUEST unavailable account={account.Id} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SET_USER_AREA:
                    if (!TryReadTutorialRequest(command, body, SessionReports.TownArea, out var areaRequest)) break;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen) break;
                    try
                    {
                        var originTravel = settings.TownTravel.Areas.GetValueOrDefault(
                            (activeCharacter.State.Village, activeCharacter.State.Area));
                        var destinationTravel = settings.TownTravel.Areas.GetValueOrDefault(
                            ((int)areaRequest.Village, (int)areaRequest.Area));
                        var moved = _store.MoveTownArea(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, areaRequest, channel.IsPvp);
                        if (moved.Error != 0)
                        {
                            await Reply(command, [0, moved.Error, moved.ErrorArea]);
                            Log($"TOWN_AREA denied account={account.Id} character={activeCharacter.Character.Id} from={activeCharacter.State.Village}/{activeCharacter.State.Area} target={areaRequest.Village}/{areaRequest.Area} position={areaRequest.X},{areaRequest.Y} direction={areaRequest.Direction} gate={areaRequest.GateVillage}/{areaRequest.GateArea} error={moved.Error}");
                            break;
                        }
                        activeCharacter = moved.Loaded;
                        selectedAuthority.UpdateLocation(activeCharacter.State.Village, activeCharacter.State.Area, false,
                            IsGateArea(activeCharacter.State.Village, activeCharacter.State.Area));
                        if (moved.Changed)
                            foreach (var packet in WorldPackets.TownAreaEntry(activeCharacter, worldUid,
                                settings.Towns.Towns[areaRequest.Village], visibleValues))
                                await Send(packet.Class, packet.Id, packet.Body);
                        // Native move_area stores the client-computed PVF
                        // destination; it does not clamp to a server-picked
                        // spawn or reject based on destination geometry.
                        Log($"TOWN_AREA account={account.Id} character={activeCharacter.Character.Id} village={areaRequest.Village} area={areaRequest.Area} changed={moved.Changed} position={areaRequest.X},{areaRequest.Y} direction={areaRequest.Direction} pvfRoute={originTravel?.HasRouteTo(areaRequest.Village, areaRequest.Area)} pvfVirtualPosition={destinationTravel?.ContainsVirtualPosition(areaRequest.X, areaRequest.Y)}");
                    }
                    catch (InvalidDataException e)
                    {
                        await Reply(command, [0, 21, 0]);
                        Log($"TOWN_AREA rejected account={account.Id} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SET_USER_POSITION:
                    if (!TryReadTutorialRequest(command, body, SessionReports.TownPosition, out var position)) break;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen) break;
                    try
                    {
                        activeCharacter = _store.MoveTownPosition(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, position);
                        bool visible = (visibleValues & NativeGameOptionPackets.CharacterBaseVisible) != 0;
                        // Area::insert_user sends the gate roster privately and returns before adding a member.
                        if (visible && IsGateArea(activeCharacter.State.Village, activeCharacter.State.Area)) break;
                        byte[] positionBody = WorldPackets.TownPosition(worldUid, position);
                        if (visible) selectedAuthority.PublishTownPosition(positionBody);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_POSITION, positionBody);
                    }
                    catch (InvalidDataException e) { Log($"TOWN_POSITION rejected account={account.Id} reason={e.Message}"); }
                    break;
                case CommandType.ENUM_CMDPACKET_ENTER_SELECT_DUNGEON:
                    if (activeCharacter == null || channel.IsPvp || tutorialDungeonStarted || dungeonSelectionOpen)
                    {
                        Log($"DUNGEON_SELECT rejected uid={account.Id} active={activeCharacter != null} pvp={channel.IsPvp} alreadyStarted={tutorialDungeonStarted} selectionOpen={dungeonSelectionOpen}");
                        break;
                    }
                    // Native CMD15 enters the party's selection phase; it is
                    // also used after the first-run tutorial. Keep that state
                    // until CMD16 succeeds or CMD132 returns to the village.
                    // Resolving a first-run scene here for a completed role
                    // incorrectly ties the general selector to that tutorial.
                    initialSelectionDungeon = LocalStore.HasLeftIntroduction(activeCharacter.State)
                        ? null : NativeTutorial.DungeonIdFor(activeCharacter.Character.Job);
                    globalTutorialSelected = false;
                    sessionResources.SelectDungeon(settingsLease);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_AREA,
                        WorldPackets.TutorialEntryVanished(activeCharacter, worldUid, visibleValues));
                    selectedAuthority.UpdateLocation(activeCharacter.State.Village, activeCharacter.State.Area, true, false);
                    foreach (var packet in WorldPackets.EnterDungeonSelection(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay()))
                        await Send(packet.Class, packet.Id, packet.Body);
                    dungeonSelectionOpen = true;
                    Log(initialSelectionDungeon == null ? $"DUNGEON_SELECT ready uid={account.Id} introductionComplete=True"
                        : $"TUTORIAL_SELECT ready uid={account.Id} dungeon={initialSelectionDungeon}");
                    break;
                case CommandType.ENUM_CMDPACKET_SELECT_DUNGEON:
                    if (activeCharacter == null || tutorialDungeonStarted)
                    {
                        Log($"TUTORIAL_DUNGEON rejected uid={account.Id} selectionOpen={dungeonSelectionOpen}");
                        break;
                    }
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadSelectDungeon, out var dungeonRequest)) break;
                    ushort dungeonId = dungeonRequest.DungeonId; byte difficulty = dungeonRequest.Difficulty;
                    byte dungeonMode = dungeonRequest.Mode; byte requestFlag = dungeonRequest.Flag;
                    if (NativeTutorial.IsInitialModeFourSelection(activeCharacter.Character.Job,
                        activeCharacter.Character.Level, activeCharacter.State.TutorialFlags, dungeonSelectionOpen,
                        dungeonId, difficulty, dungeonMode, requestFlag))
                    {
                        dungeonMode = 0;
                        Log($"TUTORIAL_DUNGEON normalized initial mode=4 uid={account.Id} job={activeCharacter.Character.Job} dungeon={dungeonId}");
                    }
                    if (!dungeonSelectionOpen)
                    {
                        Log($"TUTORIAL_DUNGEON rejected uid={account.Id} selectionOpen=false dungeon={dungeonId}");
                        await Reply(command, [0, 21]);
                        break;
                    }
                    byte entryJob = activeCharacter.Character.Job;
                    bool isGlobalTutorial = initialSelectionDungeon == null && LocalStore.HasLeftIntroduction(activeCharacter.State)
                        && settings.GlobalTutorials.TryGet(entryJob, out var globalTutorial) && globalTutorial.DungeonId == dungeonId;
                    bool ordinary = initialSelectionDungeon == null && LocalStore.HasLeftIntroduction(activeCharacter.State)
                        && !settings.GlobalTutorials.IsDungeon(dungeonId)
                        && settings.Dungeons.Index.ContainsKey(dungeonId)
                        && !settings.Templates.Keys.Any(job => NativeTutorial.DungeonIdFor(job) == dungeonId);
                    if ((initialSelectionDungeon != dungeonId && !isGlobalTutorial && !ordinary)
                        || (!ordinary && difficulty != 0) || dungeonMode != 0 || requestFlag != 0)
                    {
                        Log($"TUTORIAL_DUNGEON rejected uid={account.Id} dungeon={dungeonId} difficulty={difficulty} mode={dungeonMode} flag={requestFlag}");
                        await Reply(command, [0, 21]);
                        // Native SelectDungeon::send emits only the error.
                        // The client leaves its selector via CMD132 after it
                        // handles that error. Sending town packets now races
                        // the client's still-pending scene transition.
                        break;
                    }
                    IReadOnlyList<NativePacket> startPackets;
                    try
                    {
                        TutorialScene scene;
                        if (ordinary)
                        {
                            var dungeon = settings.Dungeons.Get(dungeonId);
                            byte entryError = NativeSoloDungeon.CheckEntry(settings.Archive, activeCharacter, dungeon, difficulty);
                            if (entryError != 0)
                            {
                                await Reply(command, entryError is 17 or 22 ? [0, entryError, 0] : [0, entryError]);
                                break;
                            }
                            scene = NativeSoloDungeon.Load(settings, activeCharacter, dungeon);
                        }
                        else
                            scene = isGlobalTutorial ? settings.GlobalTutorials.LoadScene(entryJob, settings.Maps)
                                : _tutorialSceneFactoryForTest?.Invoke(settings.Archive, entryJob)
                                    ?? NativeTutorial.Load(settings.Archive, entryJob, settings.Maps);
                        if (scene.DungeonId != dungeonId || scene.Job != entryJob)
                            throw new InvalidDataException("Selected scene differs from the requested dungeon or job.");
                        if (!NativeTutorial.MeetsEntryRequirements(activeCharacter, scene))
                        { await Reply(command, [0, 19]); break; }
                        var run = new TutorialRun(scene, checked((ushort)Random.Shared.Next(1000, 50000)), _time,
                            monsterDrops: _tutorialDropGenerator(settings.Archive), startMapForTest: _tutorialStartMapForTest);
                        startPackets = WorldPackets.StartTutorialDungeon(scene, run.Current);
                        var entered = _store.TryEnterDungeon(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, scene, settings.Luck);
                        if (entered == null) { await Reply(command, [0, 19]); break; }
                        activeCharacter = entered;
                        tutorialRun = run;
                        globalTutorialSelected = isGlobalTutorial;
                    }
                    catch (Exception e) when (e is InvalidDataException or IOException or OverflowException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        Log($"DUNGEON_ENTRY unavailable account={account.Id} dungeon={dungeonId} reason={e.Message}");
                        await Reply(command, [0, 21]); break;
                    }
                    characterStatistics = null; playResult = null; returnTownDeadline = null;
                    foreach (var packet in startPackets)
                        await Send(packet.Class, packet.Id, packet.Body);
                    tutorialDungeonStarted = true;
                    selectedAuthority.UpdateLocation(activeCharacter.State.Village, activeCharacter.State.Area, true, false);
                    dungeonSelectionOpen = false;
                    Log($"{(ordinary ? "SOLO_DUNGEON" : "TUTORIAL_DUNGEON")} started uid={account.Id} run={tutorialRun.InstanceId:N} dungeon={dungeonId} global={globalTutorialSelected} map={tutorialRun.Current.MapId} monsters={tutorialRun.Current.Monsters.Count} enemyCount={tutorialRun.Current.EnemiesRemaining}");
                    break;
                case CommandType.ENUM_CMDPACKET_CHANGE_TUTORIAL_FLAG:
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadFlag, out var tutorialRequest)) break;
                    uint tutorialFlag = tutorialRequest.Flag; byte reward = tutorialRequest.Reward;
                    // Native stores the flag independently of its optional
                    // reward byte. Keep the returned complete state in the
                    // live session; otherwise Escalade flags would be
                    // persisted but later USERINFO would still publish a
                    // stale all-zero 16-byte block.
                    if (activeCharacter != null && tutorialFlag <= 77)
                    {
                        try
                        {
                            var flagUpdate = _store.SetTutorialFlag(account.Id, activeCharacter.Character.Id,
                                tutorialFlag, settings.TutorialRewards, reward);
                            activeCharacter = activeCharacter with { State = flagUpdate.State };
                            if (flagUpdate.RewardItems is { Count: > 0 } awarded)
                            {
                                await Reply(command, InventoryPackets.TutorialReward(awarded, flagUpdate.State));
                            }
                            Log($"TUTORIAL_FLAG {(flagUpdate.Changed ? "persisted" : "duplicate")} uid={account.Id} char={activeCharacter.Character.Id} flag={tutorialFlag} reward={reward} granted={flagUpdate.RewardItems?.Count ?? 0}");
                            if (tutorialFlag == 31 && flagUpdate.Changed && tutorialDungeonStarted)
                            {
                                // Native Dispatcher_ChangeTutorialFlag invokes
                                // party->giveup_game on the first flag31 write.
                                await ReturnToTown("flag31");
                            }
                        }
                        catch (InvalidDataException e) { Log($"TUTORIAL_REWARD rejected uid={account.Id} flag={tutorialFlag} error={e.Message}"); }
                    }
                    else Log($"TUTORIAL_FLAG rejected uid={account.Id} flag={tutorialFlag} reward={reward}");
                    break;
                case CommandType.ENUM_CMDPACKET_DELETE_ITEM:
                    if (!TryReadTutorialRequest(command, body, InventoryPackets.ReadConsume, out var consumption)) break;
                    var consumed = activeCharacter == null ? null : _store.ConsumeItems(account.Id,
                        activeCharacter.Character.Id, settings.Templates[activeCharacter.Character.Job], settings.Archive, consumption);
                    await Reply(command, InventoryPackets.ConsumeResult(consumption, consumed == null ? (byte)21 : (byte)0));
                    if (consumed != null)
                    {
                        activeCharacter = consumed;
                        if (!globalTutorialSelected)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.Inventory(consumed.State));
                    }
                    Log($"CONSUME_ITEM uid={account.Id} accepted={consumed != null} records={consumption.Items.Length} clientChecksum={consumption.Checksum:X8}");
                    break;
                case CommandType.ENUM_CMDPACKET_SORT_ITEM:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body, InventoryPackets.ReadSortSpace, out var sortSpace))
                        break;
                    try
                    {
                        var sorted = _store.SortInventory(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, sortSpace);
                        if (sorted.Error != 0) { await Reply(command, [0, sorted.Error, sortSpace]); break; }
                        activeCharacter = sorted.Loaded;
                        await Reply(command, [1, sortSpace]);
                        if (sortSpace == 7) await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CREATURE_ITEM_LIST, [0]);
                        byte[] sortedList = sortSpace switch
                        {
                            0 => WorldPackets.Inventory(activeCharacter.State),
                            2 => WorldPackets.Cargo(activeCharacter.State),
                            7 => WorldPackets.CreatureFeedList(activeCharacter.State),
                            _ => throw new InvalidDataException("没有物品列表的整理空间。")
                        };
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, sortedList);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LOCK_LIST,
                            InventoryPackets.LockList(activeCharacter.State, _time.GetUtcNow().ToUnixTimeSeconds(), sortSpace));
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        await Reply(command, [0, 1, sortSpace]);
                        Log($"SORT_ITEM rejected account={account.Id} space={sortSpace} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_MOVE_ITEMSPACE:
                    if (!TryReadTutorialRequest(command, body, InventoryPackets.ReadMove, out var itemMove)) break;
                    // Native DisPatcher_MoveItem::check_error returns -1 for
                    // a negative source_add_info. IPacketDispatcher treats a
                    // negative process result as a silent preflight reject:
                    // no swap, error ACK, or session teardown.
                    if (itemMove.SourceCount < 0)
                    {
                        Log($"MOVE_ITEM ignored uid={account.Id} source={itemMove.SourceSpace}/{itemMove.SourceSlot} reason=negative-source-add-info");
                        break;
                    }
                    if (activeCharacter == null)
                    {
                        await Reply(command, InventoryPackets.MoveResult(itemMove, 21, itemMove.DestinationSlot));
                        break;
                    }
                    try
                    {
                        var moved = _store.MoveInventory(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, itemMove, channel.RevisesCharacterLevel);
                        if (moved.Error == 0)
                        {
                            activeCharacter = moved.Loaded;
                            // Native move/delete/skill ACKs apply the local
                            // change themselves. Preserve GlobalTutorial's
                            // temporary preview rather than replacing it
                            // with the owner's real low-level loadout.
                            if (!tutorialDungeonStarted && !dungeonSelectionOpen
                                && (itemMove.SourceSpace == 3 || itemMove.DestinationSpace == 3))
                            {
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                                    WorldPackets.Minimum(activeCharacter, worldUid, channel, account, visibleValues, CharacterDisplay()));
                            }
                        }
                        await Reply(command, InventoryPackets.MoveResult(itemMove, moved.Error, moved.DestinationSlot));
                        Log($"MOVE_ITEM uid={account.Id} character={activeCharacter.Character.Id} source={itemMove.SourceSpace}/{itemMove.SourceSlot} destination={itemMove.DestinationSpace}/{moved.DestinationSlot} error={moved.Error}");
                    }
                    catch (InvalidDataException e)
                    {
                        await Reply(command, InventoryPackets.MoveResult(itemMove, 21, itemMove.DestinationSlot));
                        Log($"MOVE_ITEM rejected uid={account.Id} error={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_FINISH_LOADING:
                    if (!tutorialDungeonStarted || activeCharacter == null || tutorialRun == null)
                    {
                        Log($"FINISH_LOADING rejected uid={account.Id} tutorialStarted={tutorialDungeonStarted}");
                        break;
                    }
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadFinishLoading, out var checksums)) break;
                    uint inventoryChecksum = checksums.InventoryChecksum; uint skillChecksum = checksums.SkillChecksum;
                    if (tutorialRun.Scene.OrdinaryDungeon && !tutorialRun.EntryTicketConsumed &&
                        settings.Dungeons.Get(tutorialRun.Scene.DungeonId).RequiredItem is { Consume: true } ticket)
                    {
                        try
                        {
                            var charge = _store.ConsumeDungeonTicket(account.Id, activeCharacter.Character.Id,
                                settings.Templates[activeCharacter.Character.Job], settings.Archive, ticket.Id, ticket.Count);
                            activeCharacter = charge.Owner;
                            if (charge.Slot is not int ticketSlot)
                            {
                                await ReturnToTown("missing-entry-ticket");
                                break;
                            }
                            tutorialRun.EntryTicketConsumed = true;
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, ticketSlot, 0)));
                        }
                        catch (Microsoft.Data.Sqlite.SqliteException e)
                        {
                            Log($"DUNGEON_TICKET storage-error run={tutorialRun.InstanceId:N} code={e.SqliteErrorCode}");
                            break;
                        }
                    }
                    tutorialRun.FinishLoading();
                    await Reply(command, [1]);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING, WorldPackets.TutorialFinishLoading());
                    Log($"TUTORIAL_LOADING complete uid={account.Id} map={tutorialRun.Current.MapId} clientInventoryChecksum={inventoryChecksum:X8} clientSkillChecksum={skillChecksum:X8}");
                    break;
                case CommandType.ENUM_CMDPACKET_DUNGEON_EVENT_STORY_PAUSE:
                    if (!tutorialDungeonStarted || activeCharacter == null)
                    {
                        Log($"STORY_PAUSE rejected uid={account.Id} tutorialStarted={tutorialDungeonStarted}");
                        break;
                    }
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadStoryPause, out var storyRequest)) break;
                    byte pauseState = storyRequest.PauseState; byte storyType = storyRequest.StoryType;
                    if (storyType is 1 or 2)
                    {
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_EVENT_STORY_PAUSE,
                            WorldPackets.TutorialStoryPause(worldUid, pauseState, storyType));
                        Log($"STORY_PAUSE forwarded uid={account.Id} pause={pauseState} type={storyType}");
                    }
                    else if (storyType == 0)
                    {
                        bool questMatches = tutorialRun != null && activeCharacter.State.ActiveQuests.Any(quest =>
                            settings.QuestDialogs.Matches(quest.QuestId, tutorialRun.Scene.DungeonId, tutorialRun.Current.MapId));
                        if (questMatches)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_EVENT_STORY_PAUSE,
                                WorldPackets.TutorialStoryPause(worldUid, pauseState, storyType));
                        Log($"STORY_PAUSE quest-match={questMatches} account={account.Id} pause={pauseState} type={storyType}");
                    }
                    else Log($"STORY_PAUSE rejected uid={account.Id} pause={pauseState} type={storyType}");
                    break;
                case CommandType.ENUM_CMDPACKET_USE_SKILL:
                    if (tutorialDungeonStarted && activeCharacter != null)
                    {
                        if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadSkill, out var skillUse)) break;
                        // Native UseSkill has no response and records the
                        // party member's skill-use count; the client owns the
                        // immediate animation/hit simulation.
                        tutorialRun?.RecordSkillUse();
                        Log($"TUTORIAL_SKILL uid={account.Id} kind={skillUse.Kind} slot={skillUse.Slot} skill={skillUse.SkillId} value={skillUse.Value}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_DIE_MONSTER:
                    if (!tutorialDungeonStarted || activeCharacter == null || tutorialRun == null)
                    {
                        Log($"TUTORIAL_KILL rejected uid={account.Id} tutorialStarted={tutorialDungeonStarted}");
                        break;
                    }
                    TutorialDieMonsterRequest death;
                    try { death = TutorialCombatPackets.ReadDieMonster(body); }
                    catch (InvalidDataException e)
                    {
                        Log($"TUTORIAL_KILL malformed uid={account.Id} bytes={body.Length} error={e.Message}");
                        break;
                    }
                    if (!tutorialRun.CanKill(death, out var liveMonster) || liveMonster == null)
                    {
                        await Reply(command, TutorialCombatPackets.RejectedDieMonster(death.MonsterUniqueId));
                        Log($"TUTORIAL_KILL rejected uid={account.Id} map={tutorialRun.Current.MapId} monsterUid={death.MonsterUniqueId} passive={death.PassiveObject} reportedType={death.ReportedMonsterType} enemiesRemaining={tutorialRun.Current.EnemiesRemaining}");
                        break;
                    }
                    NativeGroundDrop[] pendingDrops;
                    byte[] deathNotification;
                    try
                    {
                        if (liveMonster.Id is <= 0 or > ushort.MaxValue)
                            throw new InvalidDataException("Tutorial monster item source exceeds its native u16 field.");
                        var plannedItems = tutorialRun.GenerateMonsterDrops(death, liveMonster,
                            activeCharacter.Character.Level, activeCharacter.State.Money,
                            activeCharacter.State.LuckPoint,
                            detail => Log($"TUTORIAL_DROP_EQUIPMENT_OMITTED uid={account.Id} map={tutorialRun.Current.MapId} monster={liveMonster.Id} {detail}"));
                        pendingDrops = tutorialRun.PrepareGroundItems(plannedItems,
                            checked((ushort)liveMonster.Id), amplifierResolved: true);
                        deathNotification = MonsterDropPackets.TutorialDieMonster(death.MonsterUniqueId,
                            liveMonster.Kind, pendingDrops, NativeItemCatalog.For(settings.Archive),
                            liveMonster.Kind == 0 ? -1 : 0);
                    }
                    catch (Exception e) when (e is InvalidDataException or NotSupportedException or ArgumentOutOfRangeException)
                    {
                        // The native owner treats the kill and its drop as
                        // separate steps: a monster that died is dead even if
                        // its drop route is not modelled yet. Rejecting the
                        // whole death packet made the monster alive again, so
                        // the room never emptied and the exit gate stayed
                        // locked. Degrade to "this monster drops nothing" and
                        // still commit the kill below; never invent drop data.
                        pendingDrops = [];
                        deathNotification = MonsterDropPackets.TutorialDieMonster(death.MonsterUniqueId,
                            liveMonster.Kind, pendingDrops, NativeItemCatalog.For(settings.Archive),
                            liveMonster.Kind == 0 ? -1 : 0);
                        Log($"TUTORIAL_DROP omitted uid={account.Id} map={tutorialRun.Current.MapId} monsterUid={death.MonsterUniqueId} monster={liveMonster.Id} reason={e.Message}");
                    }
                    if (!tutorialRun.TryKill(death, out var killedMonster) || killedMonster == null)
                    {
                        await Reply(command, TutorialCombatPackets.RejectedDieMonster(death.MonsterUniqueId));
                        Log($"TUTORIAL_KILL race-rejected uid={account.Id} map={tutorialRun.Current.MapId} monsterUid={death.MonsterUniqueId}");
                        break;
                    }
                    if (!tutorialRun.CommitGroundItems(pendingDrops))
                        throw new InvalidDataException("Prepared tutorial map items no longer match the current room UID allocation.");
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER,
                        deathNotification);
                    Log($"TUTORIAL_KILL accepted uid={account.Id} map={tutorialRun.Current.MapId} monsterUid={death.MonsterUniqueId} template={killedMonster.Id} team={killedMonster.Team} kind={killedMonster.Kind} drops={pendingDrops.Length} reportedType={death.ReportedMonsterType} suppressRewards={death.SuppressRewards} markCompleted={death.MarkCompleted} damageHistory={death.DamageHistory} hitHistory={death.HitHistory} alive={tutorialRun.Current.Monsters.Count} enemiesRemaining={tutorialRun.Current.EnemiesRemaining}");
                    if (tutorialRun.TryComplete())
                    {
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENABLE_CLEAR_DUNGEON, []);
                        Log($"TUTORIAL_CLEAR enabled uid={account.Id} map={tutorialRun.Current.MapId} playingMs={tutorialRun.Clock.PlayingMilliseconds} mapMoves={tutorialRun.MapMoves}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_BOSS_DIE_CHECK:
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadBossCheck, out var bossCheck)) break;
                    var bossResult = tutorialDungeonStarted && tutorialRun != null
                        ? tutorialRun.CheckBossDeath(bossCheck) : new TutorialBossCheckResult(false, false);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_BOSS_DIE_CHECK, WorldPackets.BossDeathChecked(bossCheck, bossResult));
                    Log($"TUTORIAL_BOSS_CHECK uid={account.Id} reported={bossCheck.ClientReportedMonsterId} monsterUid={bossCheck.MonsterUid} accepted={bossResult.Accepted} depleted={bossResult.Depleted} malformedReport={bossCheck.ClientReportedMonsterId == ushort.MaxValue}");
                    break;
                case CommandType.ENUM_CMDPACKET_GET_ITEM:
                    if (!TryReadTutorialRequest(command, body, MonsterItemPickupPackets.Read, out var pickupRequest)) break;
                    if (!tutorialDungeonStarted || activeCharacter == null || tutorialRun == null
                        || !tutorialRun.Current.Loaded)
                    {
                        await Reply(command, MonsterItemPickupPackets.Error(19));
                        break;
                    }
                    if (!MonsterItemPickupPackets.IsEncodedCheckValid(pickupRequest.EncodedCheck))
                        Log($"MONSTER_ITEM_PICKUP checksum-invalid account={account.Id} uid={pickupRequest.DropUniqueId} x={pickupRequest.ValidationX} y={pickupRequest.ValidationY}");
                    if (!tutorialRun.TryGetGroundItem(pickupRequest.DropUniqueId, out var groundDrop)
                        || groundDrop == null)
                    {
                        byte missingError = pickupRequest.ClientRarity <= 3 ? (byte)21 : (byte)81;
                        await Reply(command, MonsterItemPickupPackets.Error(missingError));
                        Log($"MONSTER_ITEM_PICKUP missing account={account.Id} map={tutorialRun.Current.MapId} uid={pickupRequest.DropUniqueId} error={missingError}");
                        break;
                    }
                    if (groundDrop.Item.ItemId == 0)
                    {
                        MonsterGoldPickupResult goldPickup;
                        try
                        {
                            goldPickup = _store.PickupMonsterGold(account.Id, activeCharacter.Character.Id,
                                settings.Templates[activeCharacter.Character.Job], settings.Archive,
                                groundDrop.Item.Count);
                        }
                        catch (Microsoft.Data.Sqlite.SqliteException e)
                        {
                            await Reply(command, MonsterItemPickupPackets.Error(1));
                            Log($"MONSTER_GOLD_PICKUP database-error account={account.Id} uid={groundDrop.UniqueId} code={e.SqliteErrorCode}");
                            break;
                        }
                        if (goldPickup.Error != 0)
                        {
                            await Reply(command, MonsterItemPickupPackets.Error(goldPickup.Error));
                            break;
                        }
                        if (!tutorialRun.RemoveGroundItemAfterCommit(pickupRequest.DropUniqueId, groundDrop))
                            throw new InvalidDataException("Committed monster-gold pickup no longer matches the room UID registry.");
                        activeCharacter = goldPickup.Loaded;
                        if (goldPickup.Gained < goldPickup.Requested)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_MONEY_FULL,
                                MonsterItemPickupPackets.MoneyFullNotification(goldPickup.Requested, goldPickup.Gained));
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_GET_ITEM,
                            MonsterItemPickupPackets.GoldSuccessNotification(groundDrop, worldUid, goldPickup.Gained));
                        await Reply(command, [1]);
                        Log($"MONSTER_GOLD_PICKUP committed account={account.Id} character={activeCharacter.Character.Id} map={tutorialRun.Current.MapId} uid={groundDrop.UniqueId} requested={goldPickup.Requested} gained={goldPickup.Gained}");
                        break;
                    }
                    if (!groundDrop.Item.Stackable)
                    {
                        MonsterEquipmentPickupResult equipmentPickup;
                        try
                        {
                            equipmentPickup = _store.PickupMonsterEquipment(account.Id, activeCharacter.Character.Id,
                                settings.Templates[activeCharacter.Character.Job], settings.Archive, groundDrop.Item,
                                objectDrop: groundDrop.MonsterType == 0);
                        }
                        catch (Microsoft.Data.Sqlite.SqliteException e)
                        {
                            await Reply(command, MonsterItemPickupPackets.Error(1));
                            Log($"MONSTER_EQUIPMENT_PICKUP database-error account={account.Id} uid={groundDrop.UniqueId} code={e.SqliteErrorCode}");
                            break;
                        }
                        catch (InvalidDataException e)
                        {
                            await Reply(command, MonsterItemPickupPackets.Error(19));
                            Log($"MONSTER_EQUIPMENT_PICKUP rejected account={account.Id} uid={groundDrop.UniqueId} reason={e.Message}");
                            break;
                        }
                        if (equipmentPickup.Error != 0)
                        {
                            await Reply(command, MonsterItemPickupPackets.Error(equipmentPickup.Error));
                            Log($"MONSTER_EQUIPMENT_PICKUP inventory-rejected account={account.Id} uid={groundDrop.UniqueId} error={equipmentPickup.Error}");
                            break;
                        }
                        if (!tutorialRun.RemoveGroundItemAfterCommit(pickupRequest.DropUniqueId, groundDrop))
                        {
                            Log($"MONSTER_EQUIPMENT_PICKUP registry-invariant-failed account={account.Id} uid={groundDrop.UniqueId} inventory-committed=1");
                            await Reply(command, MonsterItemPickupPackets.Error(1));
                            break;
                        }
                        activeCharacter = equipmentPickup.Loaded;
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_GET_ITEM,
                            MonsterItemPickupPackets.SuccessNotification(groundDrop, worldUid,
                                equipmentPickup.DestinationSlot, 0));
                        await Reply(command, [1]);
                        Log($"MONSTER_EQUIPMENT_PICKUP committed account={account.Id} character={activeCharacter.Character.Id} map={tutorialRun.Current.MapId} uid={groundDrop.UniqueId} item={groundDrop.Item.ItemId} addInfo={groundDrop.Item.AdditionalInfo} upgrade={groundDrop.Item.Attributes & 0x1f} durability={groundDrop.Item.Durability} slot={equipmentPickup.DestinationSlot}");
                        break;
                    }
                    MonsterStackablePickupResult pickup;
                    try
                    {
                        pickup = _store.PickupMonsterStackable(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, groundDrop.Item);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    {
                        await Reply(command, MonsterItemPickupPackets.Error(1));
                        Log($"MONSTER_ITEM_PICKUP database-error account={account.Id} uid={groundDrop.UniqueId} code={e.SqliteErrorCode}");
                        break;
                    }
                    catch (InvalidDataException e)
                    {
                        await Reply(command, MonsterItemPickupPackets.Error(19));
                        Log($"MONSTER_ITEM_PICKUP rejected account={account.Id} uid={groundDrop.UniqueId} reason={e.Message}");
                        break;
                    }
                    if (pickup.Error != 0)
                    {
                        await Reply(command, MonsterItemPickupPackets.Error(pickup.Error));
                        Log($"MONSTER_ITEM_PICKUP inventory-rejected account={account.Id} uid={groundDrop.UniqueId} error={pickup.Error}");
                        break;
                    }
                    if (!tutorialRun.RemoveGroundItemAfterCommit(pickupRequest.DropUniqueId, groundDrop))
                    {
                        Log($"MONSTER_ITEM_PICKUP registry-invariant-failed account={account.Id} uid={groundDrop.UniqueId} inventory-committed=1");
                        await Reply(command, MonsterItemPickupPackets.Error(1));
                        break;
                    }
                    activeCharacter = pickup.Loaded;
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_GET_ITEM,
                        MonsterItemPickupPackets.SuccessNotification(groundDrop, worldUid,
                            pickup.DestinationSlot, pickup.NotificationCategory));
                    await Reply(command, [1]);
                    Log($"MONSTER_ITEM_PICKUP committed account={account.Id} character={activeCharacter.Character.Id} map={tutorialRun.Current.MapId} uid={groundDrop.UniqueId} item={groundDrop.Item.ItemId} count={groundDrop.Item.Count} slot={pickup.DestinationSlot}");
                    break;
                case CommandType.ENUM_CMDPACKET_GIVEUP_GAME:
                    if (activeCharacter == null || (!tutorialDungeonStarted && !dungeonSelectionOpen))
                    { Log($"GIVEUP rejected account={account.Id} state=19"); break; }
                    await ReturnToTown("giveup42");
                    // IPacketDispatcher's base send() is empty. This command
                    // completes through the world transition, without an ACK.
                    break;
                case CommandType.ENUM_CMDPACKET_BACK_2_VILLAGE:
                    if (!TryReadTutorialRequest(command, body, requestBody =>
                        { new PacketReader(requestBody).EndWithCipherTail(); return true; }, out _)) break;
                    // Dispatcher_Back2Village accepts state5/EPLP0 only.
                    // A live dungeon has EPLP1 and must use CMD42/CMD72.
                    // There is no command ACK, including on ignored replays.
                    if (activeCharacter == null || !dungeonSelectionOpen || tutorialDungeonStarted)
                    { Log($"BACK2_VILLAGE ignored account={account.Id} selectionOpen={dungeonSelectionOpen} dungeonStarted={tutorialDungeonStarted}"); break; }
                    await ReturnToTown("back2-village132");
                    break;
                case CommandType.ENUM_CMDPACKET_DECREASE_DURABILITY:
                    if (!TryReadTutorialRequest(command, body, SessionReports.EquipmentUse, out var equipmentSlot)) break;
                    if (!tutorialDungeonStarted || activeCharacter == null)
                    { await Reply(command, [0, 19]); break; }
                    var equipmentUse = _store.UseEquipment(account.Id, activeCharacter.Character.Id,
                        settings.Templates[activeCharacter.Character.Job], settings.Archive, equipmentSlot);
                    await Reply(command, equipmentUse.Error == 0 ? [1, equipmentSlot] : [0, equipmentUse.Error]);
                    if (equipmentUse.Error == 0)
                    {
                        activeCharacter = equipmentUse.Loaded;
                        // Native UseEquip::send sends only the slot ACK;
                        // the original callback decrements local endurance.
                        // A full USERINFO refresh overwrites GlobalTutorial's
                        // client-owned temporary equipment/skills/stats.
                    }
                    Log($"EQUIPMENT_USE account={account.Id} slot={equipmentSlot} error={equipmentUse.Error}");
                    break;
                case CommandType.ENUM_CMDPACKET_SAVE_GAME_OPTION_2:
                    if (!TryReadTutorialRequest(command, body, NativeHotkeyOptionPackets.Read, out var hotkeyRequest)) break;
                    if (activeCharacter == null)
                    { Log($"HOTKEY_SAVE ignored account={account.Id} reason=no-selected-character"); break; }
                    byte saveHotkeyType = NativeHotkeyOptionPackets.KeyTypeForJob(activeCharacter.Character.Job);
                    try
                    {
                        bool changed = _store.SaveHotkeyOption(account.Id, saveHotkeyType, hotkeyRequest.Text);
                        clientHotkey = (saveHotkeyType, hotkeyRequest.Text);
                        Log($"HOTKEY_SAVE {(changed ? "committed" : "unchanged")} account={account.Id} character={activeCharacter.Character.Id} type={saveHotkeyType} bytes={hotkeyRequest.Text.Length}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        clientHotkey = null;
                        Log($"HOTKEY_SAVE unavailable account={account.Id} type={saveHotkeyType} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SECURITY_STATUS:
                    if (TryReadTutorialRequest(command, body, SessionReports.SecurityStatus, out var securityStatus))
                        Log($"SECURITY_STATUS account={account.Id} status={securityStatus}");
                    break;
                case CommandType.ENUM_CMDPACKET_CHARACTER_STATISTIC:
                    if (activeCharacter != null && TryReadTutorialRequest(command, body, SessionReports.Statistics, out var statistics))
                    {
                        characterStatistics = statistics;
                        Log($"CHARACTER_STATISTIC account={account.Id} character={activeCharacter.Character.Id} received=true");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SET_PLAY_RESULT:
                    if (tutorialDungeonStarted && tutorialRun?.ClearNotificationSent == true
                        && TryReadTutorialRequest(command, body, SessionReports.PlayResult, out var resultReport))
                    {
                        if (tutorialRun.Scene.OrdinaryDungeon && activeCharacter != null && playResult == null)
                        {
                            try
                            {
                                var run = tutorialRun;
                                var owner = activeCharacter;
                                run.SoloClear ??= new(() => NativeSoloClearPlan.Generate(run, resultReport, owner, channel,
                                    settings, _store.MonsterRewards, _store.ClearRewardEvents, CurrentManage()));
                                var plan = run.SoloClear.Value;
                                NativeDungeonClearPrepared prepared;
                                lock (_clearFlowGate)
                                {
                                    prepared = _store.PrepareDungeonClear(run, plan.Result, settings.Archive,
                                        settings.Templates, [plan.Member, null, null, null], _time.GetUtcNow().ToUnixTimeMilliseconds());
                                }
                                activeCharacter = prepared.Members.Single();
                                playResult = resultReport;
                                PlanPendingClears();
                                if (prepared.Created)
                                {
                                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_PLAY_RESULT,
                                        DungeonResultPackets.SoloPlayResult(plan.Result, prepared.BestTimes.Single(), worldUid));
                                    if (owner.Character.Level != activeCharacter.Character.Level)
                                    {
                                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                                            WorldPackets.Minimum(activeCharacter, worldUid, channel, account, visibleValues, CharacterDisplay()));
                                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                                            WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay()));
                                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                                            QuestPackets.AcceptableList(activeCharacter, settings.Quests));
                                        await RefreshChatEmoticons();
                                    }
                                    var presentation = DungeonRewardNotifications.InitialPresentation(prepared, account.Id,
                                        activeCharacter.Character.Id, new(0, false, false, false))!;
                                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CLEAR_DUNGEON_REWARD,
                                        DungeonRewardPackets.ClearReward(presentation));
                                }
                            }
                            catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                            {
                                Log($"DUNGEON_RESULT unavailable account={account.Id} run={tutorialRun.InstanceId:N} reason={e.Message}");
                                break;
                            }
                        }
                        playResult ??= resultReport;
                        Log($"TUTORIAL_PLAY_RESULT account={account.Id} members={playResult.Members.Length} rankPoint={playResult.RankPoint} statisticsReceived={characterStatistics != null}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SCORE_SCROLL_STATE:
                case CommandType.ENUM_CMDPACKET_CARD_SELECT_RIGHT_STATE:
                case CommandType.ENUM_CMDPACKET_SELECT_CARD:
                    NativeCardSelectRequest? cardSelection = null;
                    if (command == CommandType.ENUM_CMDPACKET_SELECT_CARD)
                    {
                        if (!TryReadTutorialRequest(command, body, DungeonRewardPackets.ReadSelect, out var parsedSelection)) break;
                        cardSelection = parsedSelection;
                    }
                    if (!tutorialDungeonStarted || activeCharacter == null || tutorialRun?.ClearNotificationSent != true)
                    { Log($"CLEAR_CARDS rejected account={account.Id} command={(ushort)command} reason=no-completed-run"); break; }
                    try
                    {
                        // Only a real committed preparation for this exact
                        // live instance may enter the card/payment owners.
                        // No pending round from an old run is selected here.
                        lock (_clearFlowGate)
                        {
                            var operation = command == CommandType.ENUM_CMDPACKET_SCORE_SCROLL_STATE
                                ? NativeDungeonCardOperation.ScoreScroll : command == CommandType.ENUM_CMDPACKET_CARD_SELECT_RIGHT_STATE
                                    ? NativeDungeonCardOperation.Rights : NativeDungeonCardOperation.Select;
                            var committed = _store.AdvanceDungeonCards(tutorialRun.InstanceId, settings.Archive, settings.Templates,
                                operation, account.Id, activeCharacter.Character.Id, _time.GetUtcNow().ToUnixTimeMilliseconds(), cardSelection);
                            _worldSessions.Publish(committed);
                            if (committed.Change.Settle)
                                _worldSessions.Publish(_store.PayDungeonClear(tutorialRun.InstanceId, settings.Archive, settings.Templates));
                            PlanPendingClears();
                            Log($"CLEAR_CARDS committed account={account.Id} run={tutorialRun.InstanceId:N} command={(ushort)command} phase={committed.Stored.Document.Cards.Phase} revision={committed.Stored.Revision} charged={committed.Change.ChargedGold}");
                        }
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        Log($"CLEAR_CARDS unavailable account={account.Id} run={tutorialRun.InstanceId:N} command={(ushort)command} reason={e.Message}");
                        // A failed payout may leave a committed phase5. Its
                        // existing deadline/receipt recovery must still run.
                        PlanPendingClears();
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_EPLP_COMMAND:
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadEplp, out var eplpRequest)) break;
                    if (tutorialDungeonStarted && globalTutorialSelected && activeCharacter != null)
                    {
                        // Native GlobalTutorial is exempt from the ordinary
                        // EPLP2/settled-card gate and returns immediately via
                        // ReturnToVillage. No clear reward is manufactured.
                        await Reply(command, [1, eplpRequest.Request, eplpRequest.Command]);
                        if (eplpRequest.Request != 1 || eplpRequest.Command == 3) break;
                        if (eplpRequest.Command > 3) await Reply(command, [0, 1, eplpRequest.Command]);
                        await ReturnToTown("global-tutorial-eplp72");
                        break;
                    }
                    if (!tutorialDungeonStarted || activeCharacter == null || tutorialRun?.ClearNotificationSent != true
                        || eplpRequest.Request > 1)
                    {
                        Log($"EPLP_COMMAND ignored account={account.Id} request={eplpRequest.Request} command={eplpRequest.Command} reason=invalid-tutorial-state");
                        break;
                    }
                    try
                    {
                        // Native DGN10003 uses the ordinary clear path. Its
                        // EPLP state becomes2 only after clear_reward and all
                        // card work have committed; NOTI31 alone is not that
                        // state and cannot authorize a return success.
                        lock (_clearFlowGate)
                        {
                            var committed = _store.LoadDungeonRound(tutorialRun.InstanceId, settings.Archive);
                            if (!committed.Settled || committed.Document.Cards.Phase != 5)
                                throw new InvalidDataException("原生翻牌阶段尚未完成，不能接受CMD72。");
                        }
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        Log($"EPLP_COMMAND ignored account={account.Id} run={tutorialRun.InstanceId:N} request={eplpRequest.Request} command={eplpRequest.Command} reason={e.Message}");
                        break;
                    }
                    if (eplpRequest.Command > 3)
                    {
                        await Reply(command, [0, 1, eplpRequest.Command]);
                        Log($"EPLP_COMMAND rejected account={account.Id} command={eplpRequest.Command} error=1");
                        break;
                    }
                    // The native dispatcher broadcasts the response before
                    // acting. A request-only packet never schedules a return.
                    await Reply(command, [1, eplpRequest.Request, eplpRequest.Command]);
                    if (eplpRequest.Request == 0) break;
                    if (eplpRequest.Command == 3)
                    {
                        Log($"EPLP_COMMAND selected account={account.Id} run={tutorialRun.InstanceId:N} command=3");
                        break;
                    }
                    int delaySeconds = eplpRequest.Command == 2 ? 1 : 3;
                    returnTownDeadline = checked(_time.GetUtcNow().ToUnixTimeMilliseconds() + delaySeconds * 1000L);
                    Log($"EPLP_COMMAND accepted account={account.Id} run={tutorialRun.InstanceId:N} command={eplpRequest.Command} delay={delaySeconds}");
                    break;
                case CommandType.ENUM_CMDPACKET_TUTORIAL_LEVEL_UP:
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadLevelUp, out _)) break;
                    if (!tutorialDungeonStarted || activeCharacter == null || tutorialRun == null
                        || !tutorialRun.Current.Loaded
                        || tutorialRun.Scene.OrdinaryDungeon || tutorialRun.Current.MapId != NativeTutorial.LevelUpMapIdFor(activeCharacter.Character.Job)
                        || activeCharacter.Character.Job != tutorialRun.Scene.Job
                        || activeCharacter.Character.Level is not (1 or 2))
                    {
                        await Reply(command, [0, 19]);
                        Log($"TUTORIAL_LEVEL_UP rejected uid={account.Id} map={tutorialRun?.Current.MapId}");
                        break;
                    }
                    if (activeCharacter.Character.Level == 2)
                    {
                        await Reply(command, [1]);
                        Log($"TUTORIAL_LEVEL_UP replay uid={account.Id} character={activeCharacter.Character.Id} exp={activeCharacter.State.Experience}");
                        break;
                    }
                    try
                    {
                        activeCharacter = _store.TutorialLevelUp(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, tutorialRun.Current.MapId);
                    }
                    catch (InvalidDataException e)
                    {
                        await Reply(command, [0, 19]);
                        Log($"TUTORIAL_LEVEL_UP rejected uid={account.Id} error={e.Message}");
                        break;
                    }
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                        QuestPackets.AcceptableList(activeCharacter, settings.Quests));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_EXP, WorldPackets.Experience(activeCharacter));
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                            WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay()));
                    await RefreshChatEmoticons();
                    await Reply(command, [1]);
                    Log($"TUTORIAL_LEVEL_UP committed uid={account.Id} character={activeCharacter.Character.Id} level={activeCharacter.Character.Level} exp={activeCharacter.State.Experience} sp={activeCharacter.State.Sp}");
                    break;
                case CommandType.ENUM_CMDPACKET_MOVE_MAP:
                    if (!tutorialDungeonStarted || activeCharacter == null || tutorialRun == null)
                    {
                        Log($"TUTORIAL_MOVE rejected uid={account.Id} tutorialStarted={tutorialDungeonStarted}");
                        break;
                    }
                    TutorialMoveMapRequest move;
                    try { move = TutorialCombatPackets.ReadMoveMap(body); }
                    catch (InvalidDataException e)
                    {
                        Log($"TUTORIAL_MOVE malformed uid={account.Id} bytes={body.Length} error={e.Message}");
                        await Reply(command, [0, 21]);
                        break;
                    }
                    var from = tutorialRun.Current;
                    if (move.LayeredMap != 0 || Math.Abs(move.X - from.X) + Math.Abs(move.Y - from.Y) != 1
                        || !tutorialRun.Scene.GridTypes.ContainsKey((move.X, move.Y)))
                    {
                        Log($"TUTORIAL_MOVE rejected uid={account.Id} from={from.X},{from.Y} target={move.X},{move.Y} layered={move.LayeredMap}");
                        await Reply(command, [0, 21]);
                        break;
                    }
                    byte moveError;
                    NativePacket? preparedRoom = null;
                    try
                    {
                        moveError = tutorialRun.Move(move, room =>
                        {
                            preparedRoom = WorldPackets.MoveTutorialDungeon(tutorialRun.Scene, room);
                            if (!tutorialRun.Scene.NoFatigue)
                                activeCharacter = _store.EnterNewRoom(account.Id, activeCharacter.Character.Id,
                                    settings.Templates[activeCharacter.Character.Job], settings.Archive, settings.Luck);
                        });
                    }
                    catch (Exception e) when (e is InvalidDataException or IOException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    {
                        Log($"DUNGEON_MOVE unavailable account={account.Id} run={tutorialRun.InstanceId:N} reason={e.Message}");
                        await Reply(command, [0, 21]); break;
                    }
                    if (moveError != 0)
                    {
                        Log($"TUTORIAL_MOVE rejected uid={account.Id} error={moveError} from={from.X},{from.Y} target={move.X},{move.Y}");
                        await Reply(command, [0, moveError]);
                        break;
                    }
                    var nextRoom = tutorialRun.Current;
                    // Native CParty::move_map emits START_MAP directly.  The
                    // loading timer and finish-loading reset are server-side
                    // state; NOTI487 is only emitted by dungeon_start during
                    // the initial CMD16 admission.
                    var roomPacket = preparedRoom ?? WorldPackets.MoveTutorialDungeon(tutorialRun.Scene, nextRoom);
                    await Send(roomPacket.Class, roomPacket.Id, roomPacket.Body);
                    Log($"TUTORIAL_MOVE accepted uid={account.Id} from={from.X},{from.Y} to={move.X},{move.Y} map={nextRoom.MapId} monsters={nextRoom.Monsters.Count} enemyCount={nextRoom.EnemiesRemaining}");
                    break;
                case CommandType.ENUM_CMDPACKET_DELETE_CHARACTER:
                    if (activeCharacter != null) { await Reply(command, LobbyPackets.DeleteResult(19)); break; }
                    byte deleteError;
                    int deleteId = 0;
                    try
                    {
                        var remove = LobbyPackets.ReadDelete(body);
                        // The client sends the last published list index, not
                        // the DB slot. Bind it to that snapshot's stable ID.
                        var character = remove.Slot < roster.Count ? roster[remove.Slot] : null;
                        deleteId = character?.Id ?? 0;
                        deleteError = character == null ? (byte)21
                            : _store.Delete(account.Id, character.Id, remove.Name, DateTimeOffset.UtcNow);
                    }
                    catch (InvalidDataException) { deleteError = 21; }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    { Log($"DELETE database-error uid={account.Id} code={e.SqliteErrorCode}"); deleteError = 2; }
                    await Reply(command, LobbyPackets.DeleteResult(deleteError));
                    Log($"DELETE uid={account.Id} character={deleteId} error={deleteError} committed={deleteError == 0}");
                    if (deleteError == 0) await Roster();
                    break;
                case CommandType.ENUM_CMDPACKET_GM_COMMAND:
                    // Dispatcher_GM_Command subcommand zero changes mode without an ACK.
                    if (activeCharacter == null || body.Length == 0 || body[0] != 0) break;
                    var gmToggle = new PacketReader(body);
                    _ = gmToggle.Byte();
                    if (gmToggle.Remaining >= 16) break;
                    if (_store.GameMasterLevel(account.Id) is > 0)
                    {
                        gameMasterMode = !gameMasterMode;
                        Log($"GM_MODE account={account.Id} character={activeCharacter.Character.Id} enabled={gameMasterMode}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_GMDEBUG_COMMAND:
                    if (activeCharacter == null || !gameMasterMode || _store.GameMasterLevel(account.Id) is not > 0
                        || !TryReadTutorialRequest(command, body, GameMasterPackets.ReadDebugCommand, out var gmCommand))
                        break;
                    if (gmCommand != "kill") break;
                    if (!tutorialDungeonStarted || tutorialRun == null || !tutorialRun.Current.Loaded) break;
                    var gmKills = tutorialRun.GmKillCurrentRoom();
                    foreach (var (monsterUid, monster) in gmKills)
                    {
                        var itemCatalog = NativeItemCatalog.For(settings.Archive);
                        int role = NativeDungeonKillStatistics.MonsterRole(monster.Kind);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER,
                            MonsterDropPackets.TutorialDieMonster(monsterUid, monster.Kind, [], itemCatalog,
                                role == 0 ? -1 : 0));
                    }
                    if (tutorialRun.TryComplete())
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENABLE_CLEAR_DUNGEON, []);
                    Log($"GM_KILL_ROOM account={account.Id} character={activeCharacter.Character.Id} dungeon={tutorialRun.Scene.DungeonId} map={tutorialRun.Current.MapId} kills={gmKills.Count} remaining={tutorialRun.Current.EnemiesRemaining} cleared={tutorialRun.ClearNotificationSent}");
                    break;
                case CommandType.ENUM_CMDPACKET_EXIT:
                    await Reply(command, [1]); return;
                case CommandType.ENUM_CMDPACKET_SET_UDP_IP_PORT:
                    if (dungeonSelectionOpen || tutorialDungeonStarted
                        || !TryReadTutorialRequest(command, body, SessionReports.ReadUdpAddress, out var reportedIp)) break;
                    peerNetwork = reportedIp;
                    if (SessionReports.RequiresProxyLookup(reportedIp.ExternalIp, ((IPEndPoint)client.Client.RemoteEndPoint!).Address))
                    {
                        // DB_SelectAllowProxyUser only signals the game server for a missing row.
                        try
                        {
                            if (!_store.AllowsProxy(account.Id))
                            {
                                await Reply(command, [0, 7]);
                                Log($"UDP_ADDRESS rejected account={account.Id} reason=proxy");
                                return;
                            }
                        }
                        catch (Microsoft.Data.Sqlite.SqliteException lookupError)
                        { Log($"UDP_ADDRESS unavailable account={account.Id} code={lookupError.SqliteErrorCode}"); }
                        break;
                    }
                    await Reply(command, [1]);
                    Log($"UDP_ADDRESS accepted account={account.Id}");
                    break;
                case CommandType.ENUM_CMDPACKET_CLIENT_SPEC_STATISTIC:
                case CommandType.ENUM_CMDPACKET_COMPATIBILITY_INDEX:
                case CommandType.ENUM_CMDPACKET_ANTIBOT:
                case CommandType.ENUM_CMDPACKET_DPROTO_CALLBACK:
                    // Native informational/callback requests have no lobby ACK.
                    break;
                case CommandType.ENUM_CMDPACKET_DPROTO:
                    // Native Antibot_DP decrypts a complete nested C2S frame
                    // and redispatches it. This is not telemetry: ignoring it
                    // can lose ordinary commands wrapped by the plug-in.
                    // Until that foreign checker is available, keep this
                    // boundary explicit and never guess the nested opcode.
                    Log($"DPROTO unavailable account={account.Id} bytes={body.Length} reason=native-checker-not-implemented");
                    break;
                default: Log($"UNSUPPORTED native command={header.Type}; no legacy dispatch"); break;
            }
        }
    }

    private NativeDungeonRecoveryResult RecoverClears(int? accountId = null, int? characterId = null)
    {
        lock (_clearFlowGate)
        {
        var result = _clearRecovery.RecoverDue(accountId, characterId);
        foreach (var commit in result.CardCommits) _worldSessions.Publish(commit);
        foreach (var round in result.Rounds)
            if (round.Payout is { Applied: true } payout) _worldSessions.Publish(payout);
        foreach (var failure in result.Failures) Log($"CLEAR_RECOVERY rejected run={failure.RunId} reason={failure.Error}");
        return result;
        }
    }
    private void Log(string text) { lock (_log) _log.WriteLine($"[{DateTimeOffset.Now:HH:mm:ss.fff}] {text}"); }
    public ValueTask DisposeAsync()
    {
        lock (_lifecycle)
            return new ValueTask(_disposeTask ??= DisposeAfterRun(_runTask, _stop.CancelAsync()));
    }

    private async Task DisposeAfterRun(Task? run, Task cancellation)
    {
        try { await cancellation.ConfigureAwait(false); }
        finally
        {
            // Run remains responsible for its own failure and for stopping its listeners.
            if (run != null) await run.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            _stop.Dispose();
            _pvf.Dispose();
        }
    }
}
