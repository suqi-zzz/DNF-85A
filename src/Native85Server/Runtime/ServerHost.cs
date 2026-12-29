using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed class ServerHost : IAsyncDisposable
{
    internal int ChannelPort => _channelSchedule.DirectoryEndpoint.Port;
    private const int NativeStaminaTimerSeconds = 60;
    private readonly IReadOnlyList<ChannelDefinition> _channels;
    private readonly NativePvfRuntime _pvf;
    private readonly string _startupInfo;
    private readonly LocalStore _store;
    private readonly string? _dprotoDirectory;
    private readonly NativeDungeonRecovery _clearRecovery;
    private readonly TimeProvider _time;
    private readonly NativeMt19937 _trapRandom=new(unchecked((uint)Random.Shared.NextInt64()));
    private readonly int _checkoutResetHour;
    private readonly NativeChannelSchedule _channelSchedule;
    private readonly NativeChannelCapacity _channelCapacity;
    internal NativeStunService? Stun { private get; init; }
    private readonly NativeAuctionLetters _auctionLetters;
    private readonly NativeMemberRules _memberRules;
    private readonly NativeWorldSessions _worldSessions;
    private readonly object _clearFlowGate = new();
    private readonly WorldUidAllocator _worldUids = new();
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
        int? tutorialStartMapForTest = null, int? checkoutResetHour = null, string? snapshotTempRootForTest = null,
        IReadOnlyList<ChannelDefinition>? channelsForTest = null,uint? compoundSeedForTest=null)
    {
        _log = log;
        _time = time ?? TimeProvider.System;
        _channelWire = new(_time);
        if (checkoutResetHour is < 0 or > 23)
            throw new ArgumentOutOfRangeException(nameof(checkoutResetHour));
        _channelSchedule = NativeChannelSchedule.Load(dataDirectory);
        _channelCapacity = new NativeChannelCapacity(dataDirectory);
        _auctionLetters = new(dataDirectory);
        _memberRules = new(dataDirectory);
        _checkoutResetHour = checkoutResetHour ?? _channelSchedule.ResetHour;
        _tutorialDropGenerator = tutorialDropGenerator ?? NativeTutorialMonsterDropGenerator.For;
        _tutorialSceneFactoryForTest = tutorialSceneFactoryForTest;
        _tutorialStartMapForTest = tutorialStartMapForTest;
        _pvf = new(archive.Path, snapshotTempRootForTest: snapshotTempRootForTest, channels: channelsForTest);
        try
        {
        using var settingsLease = _pvf.Acquire();
        var settings = settingsLease.Resources;
        // This standalone database belongs to Siroco. Only publish and listen
        // to that actual PVF group; another group must never share its roster.
        _channels = settings.Channels;
        foreach (var channel in _channels) _ = ChannelCatalog.GroupName(channel.ServerGroup);
        _startupInfo = $"jobs={settings.Templates.Count} tutorial-says={settings.TutorialInfo.Says.Count} tutorial-monster-scripts={settings.Tutorial.MonsterResources.Count} tutorial-object-scripts={settings.Tutorial.PassiveObjectResources.Count} pvf-generation={settings.Generation}";
        _store = new LocalStore(Path.Combine(dataDirectory, "native85.db"), _time, _channelSchedule);
        if(compoundSeedForTest.HasValue) _store.SeedAvatarCompoundForTest(compoundSeedForTest.Value);
        _store.BindLegacyGoldAuctionTerms(settings, Log);
        _worldSessions = new(_time, _store, Log) { QuickPartyDrops=_tutorialDropGenerator };
        _store.QuestMailDelivered += _worldSessions.PublishMail;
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
            var listener = listenerForTest?.Invoke(port) ?? new TcpListener(_channelSchedule.DirectoryEndpoint.Address, port);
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
        try
        {
            if (_channels.Any(channel => channel.Port == ChannelPort))
                throw new InvalidDataException($"频道目录和游戏频道使用了相同的 TCP 端口 {ChannelPort}。");
            foreach (var channel in _channels) Add(channel.Port, channel);
            Add(ChannelPort, null);
            Log($"READY native85-only groups={_channels.Select(c => c.ServerGroup).Distinct().Count()} channels={_channels.Count} {_startupInfo} channel-port={ChannelPort} sdk-configured={_dprotoDirectory != null} channel-ip={_channelSchedule.DirectoryEndpoint.Address}");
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
                        generation = settings.Generation;
                        Log($"PVF_ACTIVE generation={generation} channels={settings.Channels.Count} tutorial-maps={settings.Tutorial.Monsters.Count} revision-check={(_pvf.UsesLocalFileIdentityCache ? "file-id" : "full-hash")}");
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
            byte[] response;
            switch (header[1])
            {
                case 11: response = wire.ConnectReply(body); break;
                case 9: response = wire.Reply(10, LocalChannelTable.Script, true); break;
                case 1:
                    using (var list = new PacketWriter())
                    {
                        var groups = _channels.GroupBy(c => c.ServerGroup).ToArray();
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
            ?? throw new InvalidDataException("该频道未在本地服务端启用。");
        if (channelEnvironmentOverrideForTest is int testEnvironment)
            channel = channel with { Environment = testEnvironment };
        using var fairSkillSession=new NativeFairSkillSession(channel.IsPvpSkillTreeChannel);
        using var worldUidLease = _worldUids.Allocate();
        ushort worldUid = worldUidLease.Id;
        using var selectedAuthority = _worldSessions.ForConnection(id, channel.ServerGroup, channel.ChannelId, channel.IsPvp, inbox.Publications, worldUid);
        Log($"WORLD_UID session={id} uid={worldUid}");
        LocalAccount? account = null;
        NativeUdpReport peerNetwork = default;
        short[] gameEtcOptions = NativeGameOptionPackets.Defaults();
        byte[] quickChatOptions = new byte[NativeGameOptionPackets.QuickChatBytes * 2];
        var sessionOnlyCoolTimes = new Dictionary<int, long>();
        var pendingEffectExpiries = new Dictionary<int, long>();
        long? revivalBlessingUntil=null, lastTimedItemUse=null;
        var contractEnds = new Dictionary<byte,long>();
        byte quickChatDirtySegments = 0;
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible;
        IReadOnlyList<LocalCharacter> roster = [];
        var inspectedStrikerSkills = new HashSet<int>();
        long? lastRosterMove = null;
        bool initializeCombos=false;
        long? lastComboEdit=null;
        long? lastCharacterLink = null;
        long? lastNpcGift = null, lastRenameCard = null;
        long? lastCapacityTicket = null;
        long? lastCargoTransport = null;
        async Task SendAuraCooldown(WorldState state)
        {
            using var w=new PacketWriter();
            w.Byte(3);
            for(byte type=0;type<3;type++)
            {
                w.Byte(type); w.I32(type==0 ? checked((int)Math.Max(0,state.PartyTeleportUntil-_time.GetUtcNow().ToUnixTimeSeconds())) : 0);
            }
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_AURA_TYPE_COOLTIME,w.ToArray());
        }

        async Task SendEventPanel(int ownerAccount,NativePvfResources resources)
        {
            var panel=_store.EventPanel(ownerAccount,resources.Fatigue.Events);
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EVENT_INIT_INFO,panel.Init);
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EVENT_HISTORY_INFO,panel.History);
        }

        long? lastCreatureRename = null;
        long? lastCreatureFeed = null;
        long? lastPlayerDrop = null;
        long? lastAvatarSocket = null;
        long? lastHiddenOption = null;
        long? lastAvatarEmblems = null;
        long? lastEmblemCompound = null;
        long? lastPetCompound = null;
        long? lastCollectionChange = null;
        long? lastGuildBoardMutation = null, lastGuildDonation = null;
        long? lastGuildLevelUp = null;
        long? lastGuildApplication = null;
        long? lastGuildDeparture = null;
        long? lastGuildRoleChange = null;
        long? lastOptionReset = null;
        long? lastBooster = null;
        long? lastLottery = null;
        long? lastChronicle = null;
        bool? gmChronicle=null;
        long? lastLimitCube = null;
        long? lastStaminaPurchase = null;
        long? lastPurchaseSequence = null, lastSaleSequence = null, lastRedeemSequence = null,
            lastUpgradeSequence = null, lastLockSequence = null, lastTeleportSequence = null, lastStatusItemSequence = null;
        long? lastRainbowSequence = null;
        long? lastCargoSequence = null;
        long? lastFriendSequence = null;
        long? lastDisassemblySequence = null;
        long? lastPvpRoomChange = null;
        (int Role,byte Grade,long Generation,long Sequence)? fairOffer=null;
        async Task OfferFairEquipment(LoadedCharacter owner,long sequence)
        {
            fairOffer=null;
            if(channel.Environment is not (15 or 16) || !settings.PvpChannels.FairEquipment.Due(owner)) return;
            if(settings.PvpChannels.FairEquipment.Package(owner.Character)==null)
            {
                Log($"FAIR_EQUIPMENT missing package job={owner.Character.Job} grade={owner.Character.PvpRecord.Grade}");
                return;
            }
            fairOffer=(owner.Character.Id,owner.Character.PvpRecord.Grade,settings.Generation,sequence);
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_GIVE_ITEM,[]);
        }
        byte FairRoomError(LoadedCharacter owner)
        {
            if(channel.Environment!=16) return 0;
            if(owner.Character.PvpRecord.Grade>settings.PvpChannels.MaximumGrade(channel)) return 13;
            return settings.PvpChannels.FairEquipment.Due(owner) ? (byte)7 : (byte)0;
        }
        long? lastPartySequence = null;
        long? lastCargoMoveSequence = null;
        long? lastTradeSequence = null;
        long? lastCraftSequence = null;
        long? lastStorePurchase = null;
        long? lastAchievementReport = null;
        long? lastMachineService = null;
        long? lastBeadEnchantment = null;
        long? lastSelfEnchant = null;
        long? lastGrowthStage = null;
        long? lastVending = null;
        long? lastConsumption = null;
        long? lastRent = null;
        long? lastPcScroll=null;
        using var craneRound = new NativeCraneRound();
        var vendorNotices=new Queue<(long Due,byte[] Body,bool Text)>();
        long? lastAvatarCompound = null;
        long? lastAvatarRoll = null;
        long? lastCardBind = null;
        long? lastExtraction = null;
        long? lastSecretShopPurchase = null;
        long? lastQuestShopChange = null;
        bool awaitingTownActor=false;
        async Task RefreshMainSlots(WorldState state,IEnumerable<int> vacated)
        {
            // NOTI13 clears the entire page. NOTI14 addresses the existing actor's slots individually.
            var slots=vacated.Concat(state.Items.Where(i=>i.Location=="main").Select(i=>i.Slot).Order());
            foreach(var batch in slots.Chunk(8))
            {
                using var w=new PacketWriter();w.Byte(0);w.U16((ushort)batch.Length);
                foreach(int slot in batch)
                    w.Bytes(InventoryPackets.UpdatedSlot(state,new(0,slot,0))[3..]);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,w.ToArray());
            }
        }
        async Task PublishTownMissions(LoadedCharacter loaded)
        {
            if(!awaitingTownActor) return;
            awaitingTownActor=false;
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_PVP_MISSION_LIST,
                settings.PvpMissions.Packet(loaded.State.PvpMissions!));
        }
        long? lastMercenaryChange = null;
        byte[]? guildName = null;
        byte[] guildAddress = [];
        WorldRedeemItem[] displayedRedeemItems = [];
        byte[]? publishedDailyShops = null;
        byte? publishedCraneIndex = null;
        LimitedShopRow[] publishedEditions=[];
        long? lastEditionBuy=null;
        LoadedCharacter? activeCharacter = null;
        TownAreaRequest? channelPosition=null;
        LoadedCharacter ChannelView(LoadedCharacter character) => channelPosition is { } p
            ? character with {State=character.State with {Village=p.Village,Area=p.Area,X=p.X,Y=p.Y,Direction=p.Direction}}
            : character;
        long publishedSkillGeneration = 0;
        long? lastSkillTreeSwitch = null;
        long? lastSkillReset = null;
        bool gameMasterMode = false;
        Guid? gmAutoKillRun = null;
        bool? gmNextUpgrade = null;
        bool gmBlockNextDungeon = false;
        byte? gmResultRank = null;
        bool gmMileageShop=true;
        async Task NotifyCreatureEvolution(int species,WorldState state)
        {
            using var evolution = new PacketWriter();
            evolution.Byte(unchecked((byte)species));
            evolution.U16(worldUid);
            var notice = evolution.ToArray();
            selectedAuthority.PublishTownPosition(notice,NotificationType.ENUM_NOTIPACKET_EVOLUTE_CREATURE);
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EVOLUTE_CREATURE,notice);
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                InventoryPackets.UpdatedSlot(state,new(3,23,0)));
        }
        async Task GmMessage(string text)
        {
            using var message = new PacketWriter();
            message.U32(0); message.Ascii(text);
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_MESSAGE, message.ToArray());
        }
        long? lastGmRequest = null;
        var gmReadyQuests=new HashSet<ushort>();
        bool gmAutoPass=false;
        var mailCursor = new NativeMailCursor();
        var loadedItemMail=new HashSet<int>();
        bool mailboxLoaded = false;
        long? highestRequestSequence = null;
        (byte Type, byte[] Text)? clientHotkey = null;
        bool dungeonSelectionOpen = false;
        Guid? partyVisit = null;
        long? partyLoadDue = null;
        long? partyRoomSequence = null;
        bool partyFirstRoom = false;
        bool accelerationBuffSent = false;
        int championBuffSent=0;
        Guid? partyRewardRun = null;
        bool tutorialDungeonStarted = false;
        var questRewardThrottle = new NativeQuestRewardThrottle(_time);
        TutorialRun? tutorialRun = null;
        NativeTournamentRun? tournamentRun = null;
        NativeDeathTowerRun? deathTowerRun = null;
        NativeBossTowerRun? bossTowerRun = null;
        NativeBloodRun? bloodRun = null;
        bool altarOpen = false;
        long? lastAltarShopSequence=null;
        long? lastGuildCargoChange = null;
        long? lastSkillChange = null;
        long? lastSkillMove = null;
        int? displayedGuildCapacity = null;
        NativeAltarRun? altarRun = null;
        DungeonMerchant? CurrentMerchant() => partyVisit is Guid visit ? selectedAuthority.PartyMerchant(visit) : tutorialRun?.Merchant;
        async Task CommitTowerClear(TutorialRun run, NativePvfResources resources)
        {
            if (run.TowerRewardPacket != null || activeCharacter == null) return;
            var reward = _store.ClearTowerFloor(activeCharacter.Character,resources,run,_time.GetUtcNow().ToUnixTimeSeconds());
            run.TowerRewardPacket = reward.Packet;
            activeCharacter = reward.Owner;
            if(run.Scene.Aincrad)
            {
                run.TowerRewardDue=null;
                run.TowerRewardSent=true;
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ENABLE_CLEAR_DUNGEON,[]);
            }
            if(reward.AdvancedFloor is int floor) selectedAuthority.BroadcastAincradFloor(floor);
            foreach (int slot in reward.Slots)
                await SendInventorySource(activeCharacter.State,0,checked((short)slot));
            if (reward.Mail) _worldSessions.PublishMail(activeCharacter.Character.AccountId,activeCharacter.Character.Id);
        }
        long? returnTownDeadline = null;
        async Task PublishDungeonClear(TutorialRun run)
        {
            if(run.Scene.Practice)
            {
                returnTownDeadline=_time.GetUtcNow().ToUnixTimeMilliseconds()+60000;
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXERCISE_MODE_CLEAR,[]);
                return;
            }
            if(run.Scene.MarbleDungeon) selectedAuthority.ClearedMarbleDungeon(run.Scene.DungeonId);
            if (run.Scene.TowerFloor > 0)
            {
                run.TowerRewardDue = checked(_time.GetUtcNow().ToUnixTimeMilliseconds() + 2000);
                try { await CommitTowerClear(run,settings); }
                catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                { Log($"TOD_REWARD pending run={run.InstanceId:N} reason={ex.Message}"); }
                return;
            }
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENABLE_CLEAR_DUNGEON, []);
            if (activeCharacter != null && run.Merchant?.OpenStock(activeCharacter.Character.Id, _store.SecretShopEvent) is { } menu)
                await Send(menu.Class, menu.Id, menu.Body);
        }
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
        long? nextStaminaTimer = null;
        long? nextCoinReset=null,lastDailyCoinClaim=null;
        HashSet<NativeScheduleKey> publishedSchedules = [];
        async Task PublishEditions()
        {
            long now=_time.GetUtcNow().ToUnixTimeSeconds();
            var current=_store.LimitedShop(channel.ServerGroup,now);
            var removed=publishedEditions.Select(r=>r.Number).Except(current.Select(r=>r.Number)).ToArray();
            if(removed.Length>0)
            {
                using var w=new PacketWriter(); w.Byte(1); w.Byte((byte)removed.Length);
                foreach(uint goods in removed) w.U32(goods);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIMIT_EDITION_INFO,w.ToArray());
            }
            var changed=current.Except(publishedEditions).ToArray();
            if(changed.Length>0)
            {
                using var w=new PacketWriter(); w.Byte(0); w.Byte((byte)changed.Length);
                foreach(var row in changed) row.Write(w,now);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIMIT_EDITION_INFO,w.ToArray());
            }
            publishedEditions=current;
        }
        async Task PublishSchedules(NativeDailySchedules schedules, bool selection)
        {
            var now = _time.GetUtcNow();
            var active = schedules.Active(now, id => _store.IsScheduleEventActive(id,now.ToUnixTimeSeconds()));
            if (!selection)
                foreach (var ended in publishedSchedules.Except(active.Keys))
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DAILYSCHEDULE_CONTENTS_STATE,ended.Packet(0,0));
            foreach (var (key, seconds) in active)
                if (selection || !publishedSchedules.Contains(key))
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DAILYSCHEDULE_CONTENTS_STATE,
                        key.Packet(selection ? 2 : 1, selection ? 0 : seconds));
            publishedSchedules = active.Keys.ToHashSet();
        }
        async Task RefreshSchedules()
        {
            // Live schedule notices follow the current PVF even while the room uses a pinned generation.
            using var currentSchedule=_pvf.Acquire();
            await PublishSchedules(currentSchedule.Resources.Schedules,false);
        }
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
            long sendStarted = Stopwatch.GetTimestamp();
            byte[]? wrapped = sdk == null ? null : await sdk.Wrap(cls, code, body);
            byte[] frame = wrapped == null ? wire.Encode(cls, code, body) :
                wire.EncodeSdkNotification(NotificationType.ENUM_NOTIPACKET_DPROTO, wrapped);
            long encoded = Stopwatch.GetTimestamp();
            await stream.WriteAsync(frame, token);
            long sent = Stopwatch.GetTimestamp();
            if (Stopwatch.GetElapsedTime(sendStarted, sent).TotalSeconds >= 1)
                Log($"SLOW_SEND session={id} class={cls} id={code} encode-sdk-ms={Stopwatch.GetElapsedTime(sendStarted, encoded).TotalMilliseconds:F0} write-ms={Stopwatch.GetElapsedTime(encoded, sent).TotalMilliseconds:F0}");
            string head = cls == 0 && code is (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE
                or (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_INFO
                or (ushort)NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE
                or (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP
                or (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_EVENT_STORY_PAUSE
                ? $" head={Convert.ToHexString(body.AsSpan(0, Math.Min(body.Length, 32)))}"
                : string.Empty;
            Log($"SEND session={id} class={cls} id={code} body={body.Length} wire={frame.Length}{head}");
            if(cls==0 && code==(ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO &&
                activeCharacter is { Character.Job:NativeComboSkills.Job } comboOwner)
            {
                var comboBody=NativeComboSkills.Packet(comboOwner.State,settings.Templates[NativeComboSkills.Job],initializeCombos);
                initializeCombos=false;
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_COMBO_SKILL_INFO,comboBody);
            }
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
        async Task SendDungeonPacket(NativePacket packet,int? dungeon,bool ordinary)
        {
            if(packet.Class==0 && packet.Id==(ushort)NotificationType.ENUM_NOTIPACKET_CHARACTER_ADD_BUFF)
                championBuffSent=BinaryPrimitives.ReadInt32LittleEndian(packet.Body.AsSpan(1));
            if (packet.Class != 0 || packet.Id != (ushort)NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE ||
                activeCharacter == null)
            {
                await Send(packet.Class,packet.Id,packet.Body);
                return;
            }
            var policy = settings.Acceleration;
            byte[] state = policy.Packet(activeCharacter.State,dungeon,ordinary);
            if (accelerationBuffSent)
            {
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CHARACTER_DEL_BUFF,policy.BuffPacket(false));
                accelerationBuffSent = false;
            }
            if (dungeon.HasValue && state[2] == 1)
            {
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CHARACTER_ADD_BUFF,policy.BuffPacket(true));
                accelerationBuffSent = true;
            }
            await Send(packet.Class,packet.Id,state);
        }
        async Task SendMonsterDeath(ushort uid, byte kind, byte[] dropList, byte keyCount)
        {
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER,
                MonsterDropPackets.DieMonster(uid, kind, dropList, keyCount));
            if (NativeDungeonKillStatistics.MonsterRole(kind) == 1)
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_KEY_COUNT, [keyCount]);
        }
        async Task<bool> KillDungeonMonster(TutorialRun run, TutorialDieMonsterRequest death, bool bossCleanup = false)
        {
            if (activeCharacter == null || account == null) throw new InvalidOperationException("击杀处理缺少当前角色。");
            if (!run.CanKill(death, out var liveMonster, bossCleanup) || liveMonster == null)
            {
                Log($"TUTORIAL_KILL rejected uid={account.Id} map={run.Current.MapId} monsterUid={death.MonsterUniqueId} passive={death.PassiveObject} reportedType={death.ReportedMonsterType} enemiesRemaining={run.Current.EnemiesRemaining}");
                return false;
            }
            NativeLootLuck? lootLuck=new([(activeCharacter.Character.Level,activeCharacter.State.LuckPoint)]);
            NativeGroundDrop[] pendingDrops;
            byte[] dropList;
            try
            {
                if (liveMonster.Id is <= 0 or > ushort.MaxValue)
                    throw new InvalidDataException("Tutorial monster item source exceeds its native u16 field.");
                var plannedItems = run.GenerateMonsterDrops(death, liveMonster,
                    activeCharacter.Character.Level, activeCharacter.State.Money,
                    activeCharacter.State.LuckPoint,
                    detail => Log($"TUTORIAL_DROP_EQUIPMENT_OMITTED uid={account.Id} map={run.Current.MapId} monster={liveMonster.Id} {detail}"),lootLuck:lootLuck,
                    standardDropRate:_worldSessions.Effects(channel).MonsterDropRate(_store.MonsterTableRatio),tableRatio:_store.MonsterTableRatio,
                    growthMembers:activeCharacter.Character.GrowthContractUntil>run.CurrentUtcSecond ? 1 : 0,
                    pcDrops:_store.PcDropEvents(selectedAuthority.PcRoomActive(activeCharacter.Character)));
                pendingDrops = run.PrepareGroundItems(plannedItems,
                    checked((ushort)liveMonster.Id), amplifierResolved: true);
                dropList = MonsterDropPackets.DropList(pendingDrops, NativeItemCatalog.For(settings.Archive));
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
                lootLuck=null;
                pendingDrops = [];
                dropList = [0];
                Log($"TUTORIAL_DROP omitted uid={account.Id} map={run.Current.MapId} monsterUid={death.MonsterUniqueId} monster={liveMonster.Id} reason={e.Message}");
            }
            var beforeKill = activeCharacter;
            NativeHuntingExperience hunting = default;
            List<WorldItem> questKillItems = [];
            if (run.Scene.OrdinaryDungeon && !run.Scene.Practice)
            {
                try
                {
                    (activeCharacter, hunting, questKillItems) = _store.AwardSoloMonsterKill(account.Id,
                        activeCharacter.Character.Id, settings, run.Scene, liveMonster,death.SuppressRewards == 0,lootLuck,run.Escort is { Started:true,Complete:false });
                }
                catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or OverflowException or InvalidDataException)
                {
                    Log($"SOLO_KILL reward-failed run={run.InstanceId:N} monsterUid={death.MonsterUniqueId} reason={e.Message}");
                    return false;
                }
            }
            bool championBefore=run.ChampionSuccess;
            if (!run.TryKill(death, out var killedMonster, bossCleanup) || killedMonster == null)
            {
                Log($"TUTORIAL_KILL race-rejected uid={account.Id} map={run.Current.MapId} monsterUid={death.MonsterUniqueId}");
                return false;
            }
            if (!run.CommitGroundItems(pendingDrops))
                throw new InvalidDataException("Prepared tutorial map items no longer match the current room UID allocation.");
            if(!championBefore && run.ChampionSuccess)
                await Send(0,(ushort)NotificationType.ENUM_NOTIPAKCET_SUCCESS_CHAMPION_BREAK_SYSTEM,[]);
            if (run.Scene.OrdinaryDungeon && !run.Scene.Practice)
            {
                foreach (var item in questKillItems)
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST, InventoryPackets.UpdatedQuestMaterial(item));
                bool leveled = activeCharacter.Character.Level != beforeKill.Character.Level;
                foreach (byte[] notice in NativeGrowthEquipmentRules.Notices(beforeKill.State,activeCharacter.State))
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_GROWTH_ITEM_RENEW_DATA,notice);
                if (leveled)
                {
                    await SendProgressionChanges(beforeKill, activeCharacter);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                        QuestPackets.AcceptableList(activeCharacter, settings.Quests));
                }
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_EXP, WorldPackets.Experience(activeCharacter, hunting));
                if (leveled)
                {
                    await RefreshChatEmoticons();
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                        WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay(), settings.Archive));
                }
            }
            bool towerCleared = run.Scene.TowerFloor > 0 && run.TryComplete();
            if (towerCleared) await PublishDungeonClear(run);
            await SendMonsterDeath(death.MonsterUniqueId, killedMonster.Kind, dropList, unchecked((byte)run.KeyCount));
            Log($"TUTORIAL_KILL accepted uid={account.Id} map={run.Current.MapId} monsterUid={death.MonsterUniqueId} template={killedMonster.Id} team={killedMonster.Team} kind={killedMonster.Kind} drops={pendingDrops.Length} reportedType={death.ReportedMonsterType} suppressRewards={death.SuppressRewards} markCompleted={death.MarkCompleted} damageHistory={death.DamageHistory} hitHistory={death.HitHistory} alive={run.Current.Monsters.Count} enemiesRemaining={run.Current.EnemiesRemaining}");
            if (!bossCleanup && run.LastBossInOrdinaryBossRoom(killedMonster)) run.ScheduleBossResolution();
            bool ordinaryCleanup = run.Scene.OrdinaryDungeon && run.Scene.TowerFloor == 0 && (bossCleanup || run.BossResolutionDue.HasValue);
            if (!towerCleared && !ordinaryCleanup && run.TryComplete())
            {
                await PublishDungeonClear(run);
                Log($"TUTORIAL_CLEAR enabled uid={account.Id} map={run.Current.MapId} playingMs={run.Clock.PlayingMilliseconds} mapMoves={run.MapMoves}");
            }
            return true;
        }
        async Task SendContractNotice(NativePremiumTime contract)
        {
            using var notice = new PacketWriter();
            notice.U16(2);
            notice.Byte(contract.Type);
            notice.I32(contract.Seconds);
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CERA_SPECIALITEM, notice.ToArray());
        }

        Task SendPcScrolls(LoadedCharacter member) =>
            Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_PCROOM_DAYILY_REWARD_STATE,
                [selectedAuthority.PcRoomActive(member.Character) ? _store.PcScrollsLeft(member.Character.AccountId) : (byte)0]);

        async Task SendActivatedContracts(IReadOnlyList<NativePremiumTime> contracts, LoadedCharacter before)
        {
            if (contracts.Count == 0) return;
            long now = _time.GetUtcNow().ToUnixTimeSeconds();
            var active = _store.ActiveContracts(before.Character.AccountId,now);
            foreach (var row in contracts)
            {
                var current = active.FirstOrDefault(c => c.Type == row.Type);
                if (row.Seconds==0 || current==null) contractEnds.Remove(row.Type);
                else contractEnds[row.Type] = now + current.Seconds;
                await SendContractNotice(row);
            }
            if (contracts.Any(row => row.Type == 33 && row.Seconds > 0) && active.Any(row => row.Type == 33))
                foreach (var packet in WorldPackets.LetheTreeChanges(before.State,activeCharacter!.State))
                    await Send(packet.Class,packet.Id,packet.Body);
            await SendProgressionChanges(before,activeCharacter!);
            if(contracts.Any(c=>c.Type==12)) await SendPcScrolls(activeCharacter!);
            if(before.State.MaximumFatigue!=activeCharacter!.State.MaximumFatigue)
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE,WorldPackets.Fatigue(activeCharacter.State));
            if(before.Character.PcRoomUntil!=activeCharacter.Character.PcRoomUntil ||
                before.Character.PrivateStorePermit!=activeCharacter.Character.PrivateStorePermit)
            {
                selectedAuthority.UpdateWorldView(activeCharacter,visibleValues,peerNetwork);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(0,settings,channel));
            }
        }

        async Task SendExpertProgress(NativeExpertProgressNotice? notice)
        {
            if(notice==null) return;
            var basic=WorldPackets.Minimum(notice.Owner,worldUid,channel,account!,visibleValues,CharacterDisplay());
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,basic);
            if(notice.Skills==null) return;
            selectedAuthority.PublishCharacterAppearance(notice.Owner,basic);
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO,notice.Skills);
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,notice.Quests!);
        }

        async Task SendActivatedSkillStyle(LoadedCharacter owner)
        {
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO, WorldPackets.Skills(owner, settings.Skills));
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                WorldPackets.Minimum(owner, worldUid, channel, account!, visibleValues, CharacterDisplay()));
        }

        async Task SendItemLevelUp(LoadedCharacter before,LoadedCharacter after,bool syncExperience)
        {
            await SendProgressionChanges(before,after);
            if(!before.State.ClearedQuests.AsSpan().SequenceEqual(after.State.ClearedQuests))
            {
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CLEAR_QUEST_LIST,QuestPackets.Completions(after.State));
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CHARAC_QP_POINT,QuestPackets.QuestPoints(after.State));
                if(before.State.Money!=after.State.Money) await SendInventorySource(after.State,0,0);
            }
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,QuestPackets.AcceptableList(after,settings.Quests));
            bool fighting=tutorialDungeonStarted || selectedAuthority.InPvpRoom;
            if(fighting || syncExperience)
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXP,WorldPackets.Experience(after));
            var levelInfo=SelectedUserInfo(fighting ? (byte)1 : (byte)0,settings,channel);
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,levelInfo);
            if(!fighting) selectedAuthority.PublishTownPosition(levelInfo,NotificationType.ENUM_NOTIPACKET_USERINFO);
            await RefreshChatEmoticons();
        }
        async Task<bool> UseSelectedStackable(LoadedCharacter selected,NativeStackableUseRequest stackableRequest,long requestSequence)
        {
            var useCommand=stackableRequest.Action.HasValue ? CommandType.ENUM_CMDPACKET_USE_STACKABLE_ACTION :
                CommandType.ENUM_CMDPACKET_USE_STACKABLE;
            if((stackableRequest.Action.HasValue || stackableRequest.Argument2==48) && (selectedAuthority.InTrade || stackableRequest.ItemSpace!=0 ||
                tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InPvpRoom))
            { await Reply(useCommand,StackableUsePackets.Result(stackableRequest,selectedAuthority.InTrade ? (byte)216 : (byte)19));return false; }
            int stackableState = tutorialDungeonStarted ? 5 : channel.IsPvp ? 6 : 3;
            bool feeding = stackableRequest.ItemSpace == 7;
            if (feeding && (selectedAuthority.InTrade || requestSequence <= lastCreatureFeed))
            { await Reply(CommandType.ENUM_CMDPACKET_USE_STACKABLE, StackableUsePackets.Result(stackableRequest,19)); return false; }
            int stackablePlace = channel.IsPvp ? 3 : tutorialDungeonStarted ? 2
                : IsSeriaRoom(selected.State.Village, selected.State.Area) ? 4 : 1;
            try
            {
                long stackableNow = _time.GetUtcNow().ToUnixTimeSeconds();
                if(requestSequence<=lastTimedItemUse) { await Reply(useCommand,StackableUsePackets.Result(stackableRequest,19)); return false; }
                // 0x9AE520 sends the item ID as the second int for the ordinary right-click path.
                if(!stackableRequest.Action.HasValue && stackableRequest.Argument2==690001540)
                {
                    if(stackableState!=3 || dungeonSelectionOpen || selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore ||
                        stackableRequest.ItemSpace!=0 || stackableRequest.Slot>152 || requestSequence<=lastStatusItemSequence)
                    { await Reply(useCommand,StackableUsePackets.Result(stackableRequest,19));return false; }
                    var upgrade=_store.UseStatusItem(selected.Character.AccountId,selected.Character.Id,settings,
                        selected.Character.Job,(short)stackableRequest.Slot,false,expectedItem:stackableRequest.Argument2);
                    if(upgrade.Error!=0)
                    { await Reply(useCommand,StackableUsePackets.Result(stackableRequest,upgrade.Error));return false; }
                    lastTimedItemUse=lastStatusItemSequence=requestSequence;
                    activeCharacter=upgrade.Owner;
                    await SendItemLevelUp(selected,activeCharacter,true);
                    await Reply(useCommand,StackableUsePackets.Result(stackableRequest,0));
                    return true;
                }
                foreach (int expired in sessionOnlyCoolTimes
                    .Where(entry => entry.Value <= stackableNow).Select(entry => entry.Key).ToArray())
                    sessionOnlyCoolTimes.Remove(expired);
                var restrictedRoom=tournamentRun?.Dungeon;
                if(deathTowerRun!=null) restrictedRoom=settings.Dungeons.Get(deathTowerRun.DungeonId);
                else if(tutorialRun is {Scene.TowerFloor:>0}) restrictedRoom=settings.Dungeons.Get(tutorialRun.Scene.DungeonId);
                var used = selectedAuthority.UseStackable(selected.Character,settings,
                    stackableRequest, stackableState, stackablePlace,
                    sessionOnlyCoolTimes
                        .Select(entry => new WorldCoolTimeItem(entry.Key, entry.Value)).ToArray(),partyVisit,tutorialRun,restrictedRoom);
                if (used.Error != 0)
                {
                    await Reply(useCommand, StackableUsePackets.Result(stackableRequest, used.Error));
                    Log($"STACKABLE_USE rejected account={selected.Character.AccountId} slot={stackableRequest.Slot} space={stackableRequest.ItemSpace} error={used.Error}");
                    return false;
                }
                if (!selected.State.LearnedRecipeSlots.AsSpan().SequenceEqual(used.Loaded.State.LearnedRecipeSlots))
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXPERT_JOB_INFO,WorldPackets.Profession(used.Loaded.State,settings.ExpertJobs));
                if (feeding && used.Loaded.State.EquippedCreature is { Creature: { } fed } companion)
                {
                    lastCreatureFeed = requestSequence;
                    if (selected.State.EquippedCreature?.Creature?.Stomach == 0)
                    {
                        using var revival = new PacketWriter();
                        revival.U16(worldUid);
                        var bodyRevived = revival.ToArray();
                        selectedAuthority.PublishTownPosition(bodyRevived,NotificationType.ENUM_NOTIPACKET_REVIVAL_CREATURE);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_REVIVAL_CREATURE,bodyRevived);
                    }
                    using var hunger = new PacketWriter();
                    hunger.I32(companion.AdditionalInfo); hunger.I32(fed.Stomach);
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CREATURE_STATE,hunger.ToArray());
                }
                activeCharacter = used.Loaded;
                if(used.DiscountCard is {} discountCard)
                {
                    lastTimedItemUse=requestSequence;
                    await SendActivatedContracts([discountCard],selected);
                }
                if(used.StartsRevivalBlessing)
                {
                    // CAlchemist::UseRevivalItem schedules timer 130 for 1200 seconds independently of the item's cooldown.
                    revivalBlessingUntil=stackableNow+1200;
                }
                if(used.StartsRevivalBlessing || used.ApcPotionUntil.HasValue || used.UpdatedWallet!=null || used.UsesDisguise || used.FatigueChanged)
                    lastTimedItemUse=requestSequence;
                if(used.UpdatedWallet is { } credited)
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CERA,NativeCeraPackets.Balance(credited));
                foreach (var effect in used.Loaded.State.EffectItems)
                    if (effect.NotifyOnExpiry && effect.ExpireUtcSecond > stackableNow)
                        pendingEffectExpiries[effect.ItemId] = effect.ExpireUtcSecond;
                if (used.SessionCooldown != null)
                    sessionOnlyCoolTimes[used.SessionCooldown.ItemId] = used.SessionCooldown.ExpireUtcSecond;
                if (used.FatigueChanged)
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE,
                        WorldPackets.Fatigue(activeCharacter.State));
                await Reply(useCommand, StackableUsePackets.Result(stackableRequest, 0));
                Log($"STACKABLE_USE committed account={selected.Character.AccountId} character={selected.Character.Id} slot={stackableRequest.Slot} space={stackableRequest.ItemSpace} coolTimeChanged={used.CoolTimeChanged}");
                return true;
            }
            catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
            {
                await Reply(useCommand, StackableUsePackets.Result(stackableRequest, 1));
                Log($"STACKABLE_USE unavailable account={selected.Character.AccountId} slot={stackableRequest.Slot} reason={e.Message}");
                return false;
            }
        }

        async Task MarkGmQuestReady(LocalAccount owner, LoadedCharacter role, ushort questId)
        {
            var changed=_store.UpdateQuestTrigger(owner.Id,role.Character.Id,settings.Templates[role.Character.Job],
                settings.Archive,settings.Quests,new(33,questId),gmReady:true);
            activeCharacter=changed.Loaded;
            await Reply(CommandType.ENUM_CMDPACKET_SET_QUEST_TRIGGER,QuestPackets.ActionResult(33,questId,
                changed.Trigger,changed.Error,changed.Granted,changed.Loaded.State));
            if(changed.Error==0) gmReadyQuests.Add(questId);
        }

        async Task SendProgressionChanges(LoadedCharacter before, LoadedCharacter after, NativePvfResources? resources = null)
        {
            bool Changed(int index)
            {
                var previous = before.State.GetSkillTree(index);
                var current = after.State.GetSkillTree(index);
                var backup = index == 0 ? before.State.OneDayLetheBackup : before.State.OneDayLetheSecondBackup;
                var remaining = index == 0 ? after.State.OneDayLetheBackup : after.State.OneDayLetheSecondBackup;
                return !previous.Skills.SequenceEqual(current.Skills) || backup != null && remaining == null
                    && (previous.Sp != current.Sp || previous.Sfp != current.Sfp);
            }
            resources??=settings;
            if(before.Character.InventoryPercent!=after.Character.InventoryPercent)
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(1,resources,channel));
            if(before.Character.Level<20 && after.Character.Level>=20) await SendTowerInvitation(after.State);
            if (!globalTutorialSelected && (Changed(0) || Changed(1)))
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO, WorldPackets.Skills(after, resources.Skills));
        }

        async Task SendTowerInvitation(WorldState state)
        {
            foreach(var invitation in state.Items.Where(i=>i.Location=="main" && i.ItemId==LocalStore.TowerInvitationId))
                await SendInventorySource(state,0,checked((short)invitation.Slot));
        }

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
        async Task SendGuildInfo(LoadedCharacter member)
        {
            if (member.State.GuildId > 0 && _store.GuildInfo(member.Character.Id) is { } info)
            {
                // The NPC menu reads the local actor's grade (NOTI127), independently of NOTI70's master flag.
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_GUILD_MEMBER_INFO,[info.Grade]);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_GUILD_INFO,info.Body);
            }
        }
        void AttendGuild(LoadedCharacter member)
        {
            if (member.State.GuildId>0 && _store.GuildAttendance(member.Character.Id,true) is { Awarded:true } attendance)
                selectedAuthority.PublishGuildAttendance(attendance);
        }
        CharacterDisplayRules CharacterDisplay() => selectedAuthority.ApplyWarDisplay(settings.PvpChannels.CharacterDisplay(channel) with {Disguise=selectedAuthority.Disguise});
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
            var display = selectedAuthority.ApplyWarDisplay(resources.PvpChannels.CharacterDisplay(currentChannel) with {Disguise=selectedAuthority.Disguise});
            return mode == 0
                ? WorldPackets.Minimum(activeCharacter!, worldUid, currentChannel, account!, visibleValues, display)
                : WorldPackets.Detail(activeCharacter!, worldUid, visibleValues,
                    _store.CharacterManage(account!.Id, resources.CharacterManage).Level, display, resources.Archive);
        }
        async Task GmClearRoom(TutorialRun run,NativeGmOperation mode=NativeGmOperation.KillRoom)
        {
            bool alreadyTriggered=run.ChampionSuccess;
            var gmKills = run.GmKillCurrentRoom(mode);
            if(!alreadyTriggered && run.ChampionSuccess)
                await Send(0,(ushort)NotificationType.ENUM_NOTIPAKCET_SUCCESS_CHAMPION_BREAK_SYSTEM,[]);
            bool gmTowerCleared = run.Scene.TowerFloor > 0 && run.TryComplete();
            if (gmTowerCleared) await PublishDungeonClear(run);
            foreach (var kill in gmKills)
                await SendMonsterDeath(kill.Uid, kill.Monster.Kind, [0], kill.KeyCount);
            foreach (var kill in gmKills)
                if(kill.Confirmation is { } confirmation)
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_BOSS_DIE_CHECK,confirmation);
            if(run.DeferredBossConfirmation is { } deferred && !run.HasBossCleanupTargets)
            {
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_BOSS_DIE_CHECK,deferred);
                run.DeferredBossConfirmation=null;
            }
            if (!gmTowerCleared && run.TryComplete())
                await PublishDungeonClear(run);
            Log($"GM_KILL_ROOM account={account!.Id} character={activeCharacter!.Character.Id} dungeon={run.Scene.DungeonId} map={run.Current.MapId} kills={gmKills.Count} remaining={run.Current.EnemiesRemaining} cleared={run.ClearNotificationSent}");
        }

        async Task SendInventorySource(WorldState state, byte space, short slot)
        {
            if (space == 1)
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.AvatarList(state));
            else if (space == 7)
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.CreatureFeedList(state));
            else
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                    InventoryPackets.UpdatedSlot(state, new(space, slot, 0)));
        }

        async Task AnnounceAvatarGrant(WorldState state,int[] slots)
        {
            // NOTI13 suppresses the new-slot effect. NOTI465 displays quantities independently of avatar lifetimes.
            using var rewards=new PacketWriter();
            rewards.Byte(checked((byte)slots.Length));
            foreach(int slot in slots)
            {
                var item=state.Items.Single(i=>i.Location=="avatar" && i.Slot==slot);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,WorldPackets.AvatarList(state,slot));
                rewards.I32(item.ItemId);rewards.I32(1);
            }
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_REWARD_ITEMS,rewards.ToArray());
        }

        async Task Roster()
        {
            (account, roster) = _store.LobbyRoster(account!);
            var manage = settings.CharacterManage.Calculate(roster.Select(character => character.Level));
            var contracts=_store.ActiveContracts(account.Id,_time.GetUtcNow().ToUnixTimeSeconds());
            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, LobbyPackets.Roster(account, roster, settings.CharacterNames, manage,
                CharacterDisplay().SuppressUpgrades,contracts.Any(c=>c.Type==8),selectedAuthority.RealmPcRoom || contracts.Any(c=>c.Type==12)));
        }
        async Task FinishTournamentRound(NativeTournamentRun run,TutorialDieMonsterRequest? report)
        {
            bool lost=report==null;
            var before=activeCharacter!;
            var opponent=run.Matches[run.Round];
            var luck=new NativeLootLuck([(before.Character.Level,before.State.LuckPoint)]);
            NativeGroundDrop[] drops=[];
            if(report is {SuppressRewards:0} kill)
            {
                var generated=_tutorialDropGenerator(settings.Archive).TournamentDrops(run,before,luck,
                    _worldSessions.Effects(channel).MonsterDropRate(_store.MonsterTableRatio),_store.MonsterTableRatio,
                    _store.PcDropEvents(selectedAuthority.PcRoomActive(before.Character)),
                    reason=>Log($"TOURNAMENT_DROP dungeon={run.Dungeon.Id} round={run.Round} reason={reason}"));
                drops=run.Ground.Prepare(generated,kill.ReportedMonsterType,true);
            }
            var list=MonsterDropPackets.DropList(drops,NativeItemCatalog.For(settings.Archive));
            var round=_store.TournamentRound(before.Character,settings,run,lost,luck);
            activeCharacter=round.Owner;
            if(!run.Ground.CommitPrepared(drops)) throw new InvalidOperationException("武斗大会地面物品编号已改变。");
            if(!lost) run.Advance();
            if(activeCharacter.State.PendingTournament != null)
            {
                run.SettlementPhase=1;
                run.CardDue=_time.GetUtcNow().ToUnixTimeMilliseconds()+40000;
            }
            if(!lost)
            {
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER,
                    MonsterDropPackets.DieMonster(opponent.Uid,opponent.Role,list,0));
                if(activeCharacter.State.UsedFatigue!=before.State.UsedFatigue)
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE,WorldPackets.Fatigue(activeCharacter.State));
            }
            if(before.Character.Level<20 && activeCharacter.Character.Level>=20) await SendTowerInvitation(activeCharacter.State);
            if(before.Character.Level!=activeCharacter.Character.Level)
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Detail(activeCharacter,worldUid,visibleValues,CurrentManage().Level,CharacterDisplay(),settings.Archive));
            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXP,WorldPackets.Experience(activeCharacter,round.Award));
            if(run.SettlementPhase==1)
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TOURNAMENT_CLEAR_REWARD,activeCharacter.State.PendingTournament!.Notice());
        }

        async Task OpenTournamentCards(NativeTournamentRun run)
        {
            if(run.SettlementPhase!=1 || activeCharacter==null) return;
            run.SettlementPhase=2;
            run.CardDue=_time.GetUtcNow().ToUnixTimeMilliseconds()+4000;
            await Reply(CommandType.ENUM_CMDPACKET_TOURNAMENT_REWARD_SELECT_STATE,[1,
                activeCharacter.State.Fatigue==activeCharacter.State.MaximumFatigue ? (byte)0 : (byte)1,255,255,255,255,255,255,255]);
        }

        async Task SelectTournamentCard(NativeTournamentRun run,int group,int option,bool auto)
        {
            var award=_store.PickTournamentCard(activeCharacter!.Character,settings,group,option,auto);
            if(award.Owner==null) return;
            activeCharacter=award.Owner;
            if(award.Paid)
            {
                run.SettlementPhase=3;
                run.CardDue=null;
                returnTownDeadline=_time.GetUtcNow().ToUnixTimeMilliseconds()+60000;
            }
            await Reply(CommandType.ENUM_CMDPACKET_TOURNAMENT_REWARD_SELECT,award.Selection!.Selection());
            if(award.Paid)
            {
                foreach(int slot in award.Slots) await SendInventorySource(activeCharacter.State,0,checked((short)slot));
                var state=activeCharacter.State;
                byte reason=!run.Dungeon.NoFatigue && state.Fatigue>=state.MaximumFatigue ? (byte)1 :
                    run.Dungeon.RequiredItem is {} ticket && NativeSoloDungeon.FindTicket(state,settings.Archive,ticket.Id,ticket.Count)==null ? (byte)2 :
                    run.Dungeon.Id==122 && !gameMasterMode && NativeDungeonEntryCounts.For(settings.Archive).Remaining(state,122)==0 ? (byte)7 : (byte)9;
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EPLP_RECHALLENGE,[reason]);
            }
        }

        async Task SendTowerGoldLimits(TowerPayout payout)
        {
            foreach(var (requested,credited) in payout.CappedGold)
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_MONEY_FULL,MonsterItemPickupPackets.MoneyFullNotification(requested,credited));
        }

        async Task ReturnToTown(string reason, bool giveup = false, int? failedDungeon = null)
        {
            if(selectedAuthority.CurrentInvasionFight is { } villageFight)
            {
                selectedAuthority.FinishVillageFight(villageFight,false);
                using var ghost=new PacketWriter();ghost.I32(30);ghost.I32(30);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_REMAIN_GHOST_TIME,ghost.ToArray());
            }
            bool marbleReturn=selectedAuthority.InMarble && (tutorialRun?.Scene.MarbleDungeon==true || dungeonSelectionOpen);
            if (selectedAuthority.QuickPartyPending) selectedAuthority.CancelQuickParty();
            if (partyVisit is Guid leaving)
            {
                var abandoned=selectedAuthority.LeavePartyDungeon(leaving);
                if(giveup) failedDungeon=abandoned;
            }
            partyVisit = null;
            partyLoadDue = null;
            partyRewardRun = null;
            if (activeCharacter == null) throw new InvalidDataException("缺少返回城镇的已选角色。");
            if(tournamentRun!=null && activeCharacter.State.PendingTournament!=null)
            {
                var payout=_store.PickTournamentCard(activeCharacter.Character,settings,0,0,true);
                if(payout.Owner!=null) activeCharacter=payout.Owner;
            }
            bool penalized = false;
            if (giveup && !marbleReturn && tutorialRun is { Scene.OrdinaryDungeon: true, Scene.Practice:false, BattleEnded:false } run)
                failedDungeon=run.Scene.DungeonId;
            if (failedDungeon is int failed && !gameMasterMode && !settings.LightServerGroups.Contains(channel.ServerGroup)
                && !settings.Dungeons.Get(failed).ExemptFromGiveupPenalty
                && !selectedAuthority.PcRoomActive(activeCharacter.Character))
            {
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        (activeCharacter, penalized) = _store.ApplySoloGiveupPenalty(account!.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive);
                        break;
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException error) when (attempt < 3)
                    {
                        Log($"{(tutorialRun==null ? "PARTY_GIVEUP" : "SOLO_GIVEUP")} write-retry dungeon={failed} code={error.SqliteErrorCode}");
                        await Task.Delay(TimeSpan.FromMilliseconds(250 << attempt), _time, token);
                    }
                }
            }
            bool restoreGlobalSkills = globalTutorialSelected;
            bool restoreAltarShortcuts = altarRun != null;
            if (bloodRun is { Victory:true } bloodClear)
            {
                if(bloodClear.ResultStep==0 && activeCharacter.State.PendingBlood==null)
                    activeCharacter=_store.PrepareBloodResult(activeCharacter.Character,settings,channel,CurrentManage(),bloodClear);
                activeCharacter=_store.PayBloodResult(activeCharacter.Character,settings) ?? activeCharacter;
            }
            if (deathTowerRun != null)
            {
                if (deathTowerRun.Settlement != null && deathTowerRun.ResultStep < 3)
                    activeCharacter = _store.PayTower(activeCharacter.Character,settings)?.Owner ?? activeCharacter;
                activeCharacter = _store.LeaveDeathTower(activeCharacter.Character,settings);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.Inventory(activeCharacter.State));
            }
            if(bossTowerRun?.ResultDue!=null && _store.PayTower(activeCharacter.Character,settings) is { } earlyPayout)
            {
                activeCharacter=earlyPayout.Owner;
                await SendTowerGoldLimits(earlyPayout);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.Inventory(activeCharacter.State));
                if(earlyPayout.CreatureInventoryChanged)
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.CreatureFeedList(activeCharacter.State));
            }
            returnTownDeadline = null;
            var returning=ChannelView(activeCharacter);
            var packets = WorldPackets.ReturnFromTutorial(returning, worldUid, channel,
                account!, settings.Towns.Towns[returning.State.Village], visibleValues, CharacterDisplay(), penalized);
            selectedAuthority.UpdateLocation(returning.State.Village, returning.State.Area, false,
                IsGateArea(returning.State.Village, returning.State.Area));
            tutorialDungeonStarted = false; dungeonSelectionOpen = false; tutorialRun = null; initialSelectionDungeon = null;
            revivalBlessingUntil=null;
            tournamentRun = null;
            bloodRun = null;
            deathTowerRun = null;
            bossTowerRun=null;
            altarOpen = false;
            altarRun = null;
            globalTutorialSelected = false;
            characterStatistics = null; playResult = null;
            foreach (var packet in packets) await SendDungeonPacket(packet,null,false);
            if(championBuffSent!=0)
            {
                using var clear=new PacketWriter();clear.Byte(1);clear.I32(championBuffSent);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CHARACTER_DEL_BUFF,clear.ToArray());
                championBuffSent=0;
            }
            // Refresh both occupied and empty shortcuts after the rider UI leaves the map.
            if (restoreAltarShortcuts)
                for (short slot=3;slot<=8;slot++) await SendInventorySource(activeCharacter.State,0,slot);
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
            if(marbleReturn) selectedAuthority.ResumeMarbleBoard();
            Log($"TUTORIAL_RETURN town account={account!.Id} worldUid={worldUid} character={activeCharacter.Character.Id} reason={reason}");
        }
        async Task FinishSoloResult(TutorialRun run, NativeSoloClearPlan plan, LoadedCharacter owner, LocalAccount selectedAccount)
        {
            try
            {
                var result = plan.PublishedScore;
                if (result == null)
                {
                    result = NativeDungeonResult.FromCompletedRun(run, settings.Ranks, plan.Report);
                    var best = _store.RecordDungeonBestTime(owner.Character.AccountId, owner.Character.Id,
                        settings.Templates[owner.Character.Job], settings.Archive, result);
                    owner = activeCharacter = best.Loaded;
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_PLAY_RESULT,
                        DungeonResultPackets.SoloPlayResult(result, best, worldUid));
                    plan.PublishedScore = result;
                }
                plan.Member ??= plan.GenerateMember(run, result, owner, channel, settings,
                    _store.MonsterRewards, _store.ClearRewardEvents, CurrentManage(), worldUid,globalExperience:_worldSessions.Effects(channel).Value(2),
                    pcRoom:selectedAuthority.PcRoomActive(owner.Character));
                NativeDungeonClearPrepared prepared;
                lock (_clearFlowGate)
                {
                    prepared = _store.PrepareDungeonClear(run, result, settings.Archive,
                        settings.Templates, [plan.Member, null, null, null], _time.GetUtcNow().ToUnixTimeMilliseconds());
                }
                activeCharacter = prepared.Members.Single();
                playResult = plan.Report;
                plan.RetryAtMilliseconds = null;
                PlanPendingClears();
                if (prepared.Created)
                {
                    if (owner.Character.Level != activeCharacter.Character.Level)
                    {
                        await SendProgressionChanges(owner, activeCharacter);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                            WorldPackets.Minimum(activeCharacter, worldUid, channel, selectedAccount, visibleValues, CharacterDisplay()));
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                            WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay(), settings.Archive));
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                            QuestPackets.AcceptableList(activeCharacter, settings.Quests));
                        await RefreshChatEmoticons();
                    }
                    if(prepared.EventSlots.TryGetValue(activeCharacter.Character.Id,out var eventSlots))
                        foreach(int slot in eventSlots) await SendInventorySource(activeCharacter.State,0,(short)slot);
                    var presentation = DungeonRewardNotifications.InitialPresentation(prepared, selectedAccount.Id,
                        activeCharacter.Character.Id, new(0, false, false, false))!;
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CLEAR_DUNGEON_REWARD,
                        DungeonRewardPackets.ClearReward(presentation));
                    int clearedDungeon = result.DungeonId;
                    byte permission = activeCharacter.State.DungeonPermissions!.GetValueOrDefault(clearedDungeon);
                    if (permission > (owner.State.DungeonPermissions?.GetValueOrDefault(clearedDungeon) ?? 0))
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_PERMISSION,
                            DungeonResultPackets.Permissions([new(clearedDungeon, permission)]));
                }
            }
            catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
            {
                Log($"DUNGEON_RESULT unavailable account={owner.Character.AccountId} run={run.InstanceId:N} reason={e.Message}");
            }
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
            if (selectedAuthority.QuickPartyDue is long matchDue)
                nextTimer = Math.Min(nextTimer ?? matchDue, matchDue);
            if (tutorialRun?.TowerRewardDue is long towerDue)
                nextTimer = Math.Min(nextTimer ?? towerDue,towerDue);
            if (tutorialRun?.ClearMenuDeadline is long menuDue)
                nextTimer = Math.Min(nextTimer ?? menuDue, menuDue);
            if (tutorialRun?.SoloClear?.RetryAtMilliseconds is long resultDue)
                nextTimer = nextTimer.HasValue ? Math.Min(nextTimer.Value, resultDue) : resultDue;
            if ((tutorialRun?.DefeatDue ?? bloodRun?.DefeatDue) is long defeatDue)
                nextTimer = nextTimer.HasValue ? Math.Min(nextTimer.Value, defeatDue) : defeatDue;
            if (tutorialRun?.LoadingDue is long loadingDue)
                nextTimer = nextTimer.HasValue ? Math.Min(nextTimer.Value, loadingDue) : loadingDue;
            if (partyLoadDue is long partyDue)
                nextTimer = Math.Min(nextTimer ?? partyDue, partyDue);
            long? partyDefeat=partyVisit is Guid defeatVisit ? selectedAuthority.PartyDefeatAt(defeatVisit) : null;
            if (partyDefeat is long allDeadAt) nextTimer=Math.Min(nextTimer ?? allDeadAt,allDeadAt);
            if (bloodRun?.LoadingDue is long bloodLoad)
                nextTimer=Math.Min(nextTimer ?? bloodLoad,bloodLoad);
            if (bloodRun?.TickDue is long bloodTick)
                nextTimer=Math.Min(nextTimer ?? bloodTick,bloodTick);
            if(bloodRun?.ResultDue is long bloodResultDue)
                nextTimer=Math.Min(nextTimer ?? bloodResultDue,bloodResultDue);
            if(selectedAuthority.InvasionDue is long invasionDue) nextTimer=Math.Min(nextTimer??invasionDue,invasionDue);
            if(selectedAuthority.CurrentInvasionFight is { } villageBattle) nextTimer=Math.Min(nextTimer??villageBattle.Deadline,villageBattle.Deadline);
            if(selectedAuthority.WarDue is long warDue)
                nextTimer=Math.Min(nextTimer ?? warDue,warDue);
            if (deathTowerRun?.LoadingDue is long deathTowerLoad)
                nextTimer = Math.Min(nextTimer ?? deathTowerLoad, deathTowerLoad);
            if(bossTowerRun?.LoadingDue is long bossLoad) nextTimer=Math.Min(nextTimer ?? bossLoad,bossLoad);
            if(vendorNotices.TryPeek(out var pendingNotice)) nextTimer=Math.Min(nextTimer ?? pendingNotice.Due,pendingNotice.Due);
            if (tournamentRun?.Due is long tournamentDeadline)
                nextTimer=Math.Min(nextTimer ?? tournamentDeadline,tournamentDeadline);
            long? escortDeadline=partyVisit is Guid escortVisit ? selectedAuthority.PartyEscortDeadline(escortVisit) : tutorialRun?.Escort?.Deadline;
            if (escortDeadline is long escortDeparture) nextTimer=Math.Min(nextTimer ?? escortDeparture,escortDeparture);
            long? escortClaimDue=partyVisit is Guid claimVisit ? selectedAuthority.PartyEscortClaimDue(claimVisit)
                : activeCharacter!=null ? tutorialRun?.Escort?.ClaimDue(activeCharacter.Character.Id) : null;
            if (escortClaimDue is long payday) nextTimer=Math.Min(nextTimer ?? payday,payday);
            if (deathTowerRun?.ResultDue is long settlementDeadline)
                nextTimer = Math.Min(nextTimer ?? settlementDeadline, settlementDeadline);
            if(bossTowerRun?.ResultDue is long payoutDue) nextTimer=Math.Min(nextTimer ?? payoutDue,payoutDue);
            if (tutorialRun?.BossResolutionDue is long bossDue)
                nextTimer = nextTimer.HasValue ? Math.Min(nextTimer.Value, bossDue) : bossDue;
            if (altarRun?.TickDue is long waveDue)
                nextTimer = Math.Min(nextTimer ?? waveDue, waveDue);
            if (altarRun?.ResultDue is long altarResult)
                nextTimer = Math.Min(nextTimer ?? altarResult,altarResult);
            long? voteDeadline = partyVisit is Guid routingVisit ? selectedAuthority.RoutingDeadline(routingVisit) : null;
            if (voteDeadline is long routeDue) nextTimer = Math.Min(nextTimer ?? routeDue,routeDue);
            if (revivalBlessingUntil is long blessingEnd)
                nextTimer=Math.Min(nextTimer ?? blessingEnd*1000,blessingEnd*1000);
            if (activeCharacter != null && pendingEffectExpiries.Count > 0)
            {
                long effectDue = pendingEffectExpiries.Values.Min() * 1000;
                nextTimer = Math.Min(nextTimer ?? effectDue, effectDue);
            }
            if (activeCharacter != null) selectedAuthority.UpdateWorldView(activeCharacter, visibleValues, peerNetwork,
                gameEtcOptions[27] == 1, gameEtcOptions[6] != 0, gameEtcOptions[31] != 0, gameEtcOptions[30] != 0,
                gameEtcOptions[29] == 1);
            TimeSpan? tick = nextTimer == null ? null : TimeSpan.FromMilliseconds(
                Math.Clamp(nextTimer.Value - _time.GetUtcNow().ToUnixTimeMilliseconds(), 0, 500));
            if (contractEnds.Count > 0)
            {
                var untilExpiry = DateTimeOffset.FromUnixTimeSeconds(contractEnds.Values.Min()) - _time.GetUtcNow();
                if (tick == null || untilExpiry < tick) tick = untilExpiry > TimeSpan.Zero ? untilExpiry : TimeSpan.Zero;
            }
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
            if(activeCharacter!=null && nextCoinReset is long coinReset)
            {
                TimeSpan until=DateTimeOffset.FromUnixTimeSeconds(coinReset)-_time.GetUtcNow();
                if(tick==null || until<tick) tick=until>TimeSpan.Zero ? until : TimeSpan.Zero;
            }
            var incoming = await inbox.Next(tick);
            if(activeCharacter!=null && nextCoinReset<=_time.GetUtcNow().ToUnixTimeSeconds())
            {
                using var current=sessionResources.Acquire();
                var resetCoins=_store.DailyCoins(activeCharacter.Character,current.Resources,DailyCoinAction.Reset);
                activeCharacter=resetCoins.Owner;nextCoinReset=resetCoins.NextReset;
                lastDailyCoinClaim=highestRequestSequence;
                if(!activeCharacter.State.DailyCoinClosed)
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SHOP_COIN_EVENT,resetCoins.Notice());
            }
            if (revivalBlessingUntil<=_time.GetUtcNow().ToUnixTimeSeconds())
            {
                revivalBlessingUntil=null;
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_REVIVAL_CHARAC_TIMEOUT,[]);
            }
            if (activeCharacter != null && contractEnds.Count > 0)
            {
                long now = _time.GetUtcNow().ToUnixTimeSeconds();
                if (contractEnds.Values.Min() <= now)
                {
                    var dueContracts = contractEnds.Where(entry => entry.Value <= now).Select(entry => entry.Key).ToArray();
                    var active = _store.ActiveContracts(activeCharacter.Character.AccountId,now);
                    var before = activeCharacter;
                    using var lease = sessionResources.Acquire();
                    activeCharacter = _store.RefreshContractSkills(before.Character,lease.Resources,selectedAuthority.RealmPcRoom);
                    if(before.State.Items.Any(i=>i.RentalType==1) && !activeCharacter.State.Items.Any(i=>i.RentalType==1))
                    {
                        foreach(var item in before.State.Items.Where(i=>i.RentalType==1 && i.Location!="reserve_equipment"))
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,InventoryPackets.RemovedSlot(item.ItemSpace,item.Slot));
                        if(before.State.Items.Any(i=>i.RentalType==1 && i.Location=="reserve_equipment"))
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXPAND_EQUIPSLOT_INFO,
                                WorldPackets.ExpandedEquip(worldUid,activeCharacter.State,CharacterDisplay(),lease.Resources.Archive));
                        if(before.State.Items.Any(i=>i.RentalType==1 && i.Location=="equipment"))
                        {
                            var appearance=SelectedUserInfo(1,lease.Resources,channel);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,appearance);
                            selectedAuthority.PublishCharacterAppearance(activeCharacter,appearance);
                        }
                    }
                    if(before.State.MaximumFatigue!=activeCharacter.State.MaximumFatigue)
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE,WorldPackets.Fatigue(activeCharacter.State));
                    if(before.Character.PcRoomUntil!=activeCharacter.Character.PcRoomUntil ||
                        before.Character.PrivateStorePermit!=activeCharacter.Character.PrivateStorePermit)
                    {
                        selectedAuthority.UpdateWorldView(activeCharacter,visibleValues,peerNetwork);
                        if(before.Character.PcRoomUntil!=activeCharacter.Character.PcRoomUntil) await SendPcScrolls(activeCharacter);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(0,lease.Resources,channel));
                    }
                    foreach (byte type in dueContracts)
                    {
                        var current = active.FirstOrDefault(c => c.Type == type);
                        if (current == null) contractEnds.Remove(type);
                        else contractEnds[type] = now + current.Seconds;
                        await SendContractNotice(current ?? new(type,0));
                    }
                    await SendProgressionChanges(before,activeCharacter,lease.Resources);
                }
            }
            if (activeCharacter != null && pendingEffectExpiries.Count > 0)
            {
                long now = _time.GetUtcNow().ToUnixTimeSeconds();
                foreach (var entry in pendingEffectExpiries.Where(entry => entry.Value <= now).ToArray())
                {
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_LOAD_EFFECT_ITEM_INFO,
                        StackableUsePackets.ContinuousItemNotification([new(entry.Key, entry.Value)], now));
                    pendingEffectExpiries.Remove(entry.Key);
                }
            }
            if(selectedAuthority.InvasionDue<=_time.GetUtcNow().ToUnixTimeMilliseconds())
                selectedAuthority.TickInvasion(_time.GetUtcNow().ToUnixTimeMilliseconds());
            if(selectedAuthority.CurrentInvasionFight is { } timedFight && timedFight.Deadline<=_time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FINISH_VILLAGE_MONSTER_FIGHTING,[0]);
                await ReturnToTown("village-fight-timeout");
            }
            if(selectedAuthority.WarDue<=_time.GetUtcNow().ToUnixTimeMilliseconds())
                selectedAuthority.TickWar(_time.GetUtcNow().ToUnixTimeMilliseconds());
            if (bloodRun?.TickDue is long spawnAt && spawnAt<=_time.GetUtcNow().ToUnixTimeMilliseconds())
                foreach(var packet in bloodRun.Tick(_time.GetUtcNow().ToUnixTimeMilliseconds()))
                    await Send(packet.Class,packet.Id,packet.Body);
            if (bloodRun is {Victory:true,ResultDue:long bloodDue} completedBlood && activeCharacter!=null &&
                bloodDue<=_time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                using var lease=sessionResources.Acquire();
                long now=_time.GetUtcNow().ToUnixTimeMilliseconds();
                try
                {
                    if(completedBlood.ResultStep==0)
                    {
                        activeCharacter=_store.PrepareBloodResult(activeCharacter.Character,lease.Resources,channel,CurrentManage(),completedBlood);
                        await Send(0,208,activeCharacter.State.PendingBlood!.Ranking);
                        completedBlood.ResultStep=1;completedBlood.ResultDue=now+8000;
                    }
                    else if(completedBlood.ResultStep==1)
                    {
                        await Send(0,209,activeCharacter.State.PendingBlood!.Items);
                        completedBlood.ResultStep=2;completedBlood.ResultDue=now+8000;
                    }
                    else
                    {
                        activeCharacter=_store.PayBloodResult(activeCharacter.Character,lease.Resources) ?? activeCharacter;
                        completedBlood.ResultStep=3;completedBlood.ResultDue=null;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.Inventory(activeCharacter.State));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(1,lease.Resources,channel));
                        var gate=_store.BloodEntry(activeCharacter.Character,lease.Resources,completedBlood.Dungeon,
                            completedBlood.Difficulty,false,gameMasterMode);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EPLP_RECHALLENGE,
                            [gate.Error==0 ? (byte)9 : (byte)7]);
                        returnTownDeadline=now+60000;
                    }
                }
                catch(Exception ex) when(ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                { completedBlood.ResultDue=now+1000; Log($"BLOOD_RESULT run={completedBlood.Id} reason={ex.Message}"); }
            }
            if (partyVisit is Guid pendingVote && voteDeadline <= _time.GetUtcNow().ToUnixTimeMilliseconds())
                selectedAuthority.SubmitRoute(pendingVote,null,0);
            while(vendorNotices.TryPeek(out var vendorNotice) && vendorNotice.Due<=_time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                vendorNotices.Dequeue();
                if(vendorNotice.Text) selectedAuthority.BroadcastVendingText(vendorNotice.Body);
                else selectedAuthority.BroadcastLottery(vendorNotice.Body);
            }
            if (altarRun?.TickDue is long altarTick && altarTick <= _time.GetUtcNow().ToUnixTimeMilliseconds())
                foreach (var spawn in altarRun.Tick(_time.GetUtcNow().ToUnixTimeMilliseconds()))
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ADVANCE_ALTAR_SPAWN_UNIT,spawn);
            if (altarRun?.ResultDue is long altarEnd && altarEnd <= _time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                using var result = new PacketWriter();
                result.I32(altarRun.EndType); result.Byte(activeCharacter?.State.Altar?.FreeTickets > 0 ? (byte)1 : (byte)0); result.Zeros(3);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ADVANCE_ALTAR_EPLP_STATE,result.ToArray());
                altarRun.ResultSent();
                returnTownDeadline = _time.GetUtcNow().ToUnixTimeMilliseconds() + 50000;
            }
            if (escortClaimDue is long dueClaim && dueClaim<=_time.GetUtcNow().ToUnixTimeMilliseconds() && activeCharacter!=null)
            {
                long now=_time.GetUtcNow().ToUnixTimeMilliseconds();
                try
                {
                    var payout=partyVisit is Guid rewardVisit ? selectedAuthority.DeliverEscort(rewardVisit,channel,now)
                        : tutorialRun?.Escort?.Deliver(activeCharacter.Character,_store,channel,_worldSessions.Effects(channel).Value(2),0,false);
                    if (payout!=null)
                    {
                        var beforeEscort=activeCharacter;
                        activeCharacter=payout.Owner;
                        foreach(var packet in payout.Packets) await Send(packet.Class,packet.Id,packet.Body);
                        if (beforeEscort.Character.Level!=activeCharacter.Character.Level) await SendProgressionChanges(beforeEscort,activeCharacter);
                        if (payout.Mail) _worldSessions.PublishMail(activeCharacter.Character.AccountId,activeCharacter.Character.Id);
                        if(partyVisit is Guid shownVisit) selectedAuthority.EscortResultShown(shownVisit);
                        else
                        {
                            var escort=tutorialRun!.Escort!;
                            escort.ResultShown(activeCharacter.Character.Id,_time.GetUtcNow().ToUnixTimeMilliseconds());
                            returnTownDeadline=escort.ReturnDue;
                        }
                    }
                }
                catch(Microsoft.Data.Sqlite.SqliteException ex)
                { tutorialRun?.Escort?.Retry(now); Log($"ESCORT_PAYOUT retry character={activeCharacter.Character.Id} reason={ex.Message}"); }
            }
            if (escortDeadline is long dueEscort && dueEscort<=_time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                long now=_time.GetUtcNow().ToUnixTimeMilliseconds();
                if (partyVisit is Guid visit) selectedAuthority.TickPartyEscort(visit,now);
                else if (tutorialRun?.Escort is { } escort)
                    foreach (var packet in escort.Tick(now)) await Send(packet.Class,packet.Id,packet.Body);
            }
            if (tournamentRun is { Due:long tournamentDue } endingTournament && tournamentDue<=_time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                using var tournamentLease=sessionResources.Acquire();
                settings=tournamentLease.Resources;
                if(endingTournament.SettlementPhase==0) await FinishTournamentRound(endingTournament,null);
                else if(endingTournament.SettlementPhase==1) await OpenTournamentCards(endingTournament);
                else if(endingTournament.SettlementPhase==2) await SelectTournamentCard(endingTournament,0,0,true);
            }
            if(bossTowerRun is { ResultDue:long bossDueTime } bossEnding && activeCharacter!=null && bossDueTime<=_time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                using var bound=sessionResources.Acquire();
                var before=activeCharacter;
                var receipt=before.State.PendingDeathTower ?? throw new InvalidDataException("首领塔结算定时器缺少奖励凭据。");
                var payout=_store.PayTower(before.Character,bound.Resources)
                    ?? throw new InvalidDataException("首领塔结算时奖励凭据已失效。");
                activeCharacter=payout.Owner;
                bossEnding.MarkPaid();
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_BOSS_TOWER_STATE_REWARD,receipt.Reward.DisplayPacket(bossTower:true));
                await SendTowerGoldLimits(payout);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.Inventory(activeCharacter.State));
                if(payout.CreatureInventoryChanged)
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.CreatureFeedList(activeCharacter.State));
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXP,WorldPackets.Experience(activeCharacter));
                if(activeCharacter.Character.Level!=before.Character.Level)
                {
                    await SendProgressionChanges(before,activeCharacter,bound.Resources);
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,QuestPackets.AcceptableList(activeCharacter,bound.Resources.Quests));
                }
                var now=_time.GetUtcNow();
                bool canReplay=bound.Resources.Schedules.Active(now,id=>_store.IsScheduleEventActive(id,now.ToUnixTimeSeconds())).ContainsKey(new(0,bossEnding.Dungeon.Id))
                    && (bossEnding.Dungeon.RequiredItem is not { } req || NativeSoloDungeon.FindTicket(activeCharacter.State,bound.Resources.Archive,req.Id,req.Count)!=null);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_BOSS_TOWER_STATE_EPLP,[canReplay ? (byte)1 : (byte)0]);
                returnTownDeadline=now.ToUnixTimeMilliseconds()+20000;
            }
            if (deathTowerRun is { Settlement: { } finishedTower, ResultDue: long settlementDue } ending &&
                activeCharacter != null && _time.GetUtcNow().ToUnixTimeMilliseconds() >= settlementDue)
            {
                using var lease = sessionResources.Acquire();
                long now = _time.GetUtcNow().ToUnixTimeMilliseconds();
                if (ending.ResultStep == 0)
                {
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DEATH_TOWER_STATE_RANKING,finishedTower.Ranking);
                    ending.ResultStep = 1; ending.ResultDue = now + 1000;
                }
                else if (ending.ResultStep == 1)
                {
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DEATH_TOWER_STATE_REWARD,finishedTower.Reward.DisplayPacket());
                    ending.ResultStep = 2; ending.ResultDue = now + 5000;
                }
                else
                {
                    try
                    {
                        var before = activeCharacter;
                        activeCharacter = _store.PayTower(before.Character,lease.Resources)?.Owner ?? before;
                        byte replay = (byte)(activeCharacter.State.Items.Any(i => i.Location=="main" && i.ItemId==0x1057) ? 1 : 0);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DEATH_TOWER_STATE_EPLP,[replay]);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.Inventory(activeCharacter.State));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXP,WorldPackets.Experience(activeCharacter));
                        if (activeCharacter.Character.Level != before.Character.Level)
                        {
                            await SendProgressionChanges(before,activeCharacter);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                                QuestPackets.AcceptableList(activeCharacter,lease.Resources.Quests));
                        }
                        ending.ResultStep = 3; ending.ResultDue = null;
                        returnTownDeadline = now + 60000;
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidDataException)
                    { ending.ResultDue = now + 1000; Log($"DEATH_TOWER_PAYOUT run={finishedTower.Run} error={e.Message}"); }
                }
            }
            if (tutorialRun is { TowerRewardDue: long dueTower } towerRun && activeCharacter != null &&
                dueTower <= _time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                using var towerLease = sessionResources.Acquire();
                try
                {
                    await CommitTowerClear(towerRun,towerLease.Resources);
                    if(!towerRun.Scene.Aincrad)
                    {
                        towerRun.TowerRewardDue = null;
                        towerRun.TowerRewardSent = true;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TOD_CLEAR_REWARD,towerRun.TowerRewardPacket!);
                        returnTownDeadline = checked(_time.GetUtcNow().ToUnixTimeMilliseconds() + 60000);
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                {
                    towerRun.TowerRewardDue = checked(_time.GetUtcNow().ToUnixTimeMilliseconds()+5000);
                    Log($"TOD_REWARD character={activeCharacter.Character.Id} reason={ex.Message}");
                }
            }
            if (selectedAuthority.QuickPartyDue <= _time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                try { selectedAuthority.StartQuickParty(timer:true); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or OverflowException or Microsoft.Data.Sqlite.SqliteException)
                { Log($"QUICK_PARTY timer failed session={id} reason={ex.Message}"); }
            }
            if (partyLoadDue <= _time.GetUtcNow().ToUnixTimeMilliseconds() && partyVisit is Guid expiring)
            {
                partyLoadDue = null;
                if (selectedAuthority.PartyLoadMissing(expiring))
                    await ReturnToTown("party-map-load-timeout");
            }
            if ((returnTownDeadline ?? tutorialRun?.ClearMenuDeadline) is long townDue && townDue <= _time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                using var townLease = sessionResources.Acquire();
                settings = townLease.Resources;
                await ReturnToTown("eplp-command");
            }
            if (tutorialRun is { BossResolutionDue: long bossDeadline } bossRun
                && bossDeadline <= _time.GetUtcNow().ToUnixTimeMilliseconds()
                && (bossRun.DefeatDue == null || bossDeadline < bossRun.DefeatDue))
            {
                using var bossLease = sessionResources.Acquire();
                settings = bossLease.Resources;
                bossRun.CompleteBossResolution();
                var remaining = bossRun.BossCleanupTargets.ToArray();
                foreach (ushort uid in remaining)
                {
                    if (bossRun.ClearNotificationSent) break;
                    if (!await KillDungeonMonster(bossRun, new(uid, ushort.MaxValue, 0, 0, 0, 0, 0, 0), bossCleanup: true))
                    {
                        bossRun.ScheduleBossResolution();
                        break;
                    }
                }
                if (bossRun.Scene.OrdinaryDungeon && bossRun.Scene.TowerFloor == 0 && !bossRun.BossResolutionDue.HasValue)
                {
                    if (bossRun.DeferredBossConfirmation is { } confirmation)
                    {
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_BOSS_DIE_CHECK, confirmation);
                        bossRun.DeferredBossConfirmation = null;
                    }
                    if (bossRun.TryComplete()) await PublishDungeonClear(bossRun);
                }
            }
            if ((bloodRun?.LoadingDue ?? deathTowerRun?.LoadingDue ?? bossTowerRun?.LoadingDue ?? tutorialRun?.LoadingDue) is long loadDeadline && loadDeadline <= _time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                using var loadLease = sessionResources.Acquire();
                settings = loadLease.Resources;
                await ReturnToTown("map-load-timeout");
            }
            if (partyVisit is Guid deadParty && partyDefeat is long partyExpiry && partyExpiry<=_time.GetUtcNow().ToUnixTimeMilliseconds())
                selectedAuthority.ExpirePartyDefeat(deadParty,_time.GetUtcNow().ToUnixTimeMilliseconds());
            if ((tutorialRun?.DefeatDue ?? bloodRun?.DefeatDue) is long expiry && expiry <= _time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                using var defeatLease = sessionResources.Acquire();
                settings = defeatLease.Resources;
                await ReturnToTown("solo-defeat", giveup: true);
            }
            if (account != null && activeCharacter != null && tutorialRun?.SoloClear is { RetryAtMilliseconds: long due } pendingResult
                && due <= _time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                // TimerSetPlayResult is a one-shot retry for this exact party/run.
                pendingResult.RetryAtMilliseconds = null;
                using var lease = sessionResources.Acquire();
                settings = lease.Resources;
                await FinishSoloResult(tutorialRun, pendingResult, activeCharacter, account);
            }
            if (account != null && activeCharacter?.State.FatigueDayStartUtc is long previousDay)
            {
                long day = _channelSchedule.DayStart(_time.GetUtcNow());
                if (previousDay < day)
                {
                    using var currentLease = sessionResources.Acquire();
                    var current = currentLease.Resources;
                    var reset = _store.RefreshDailyFatigue(account.Id, activeCharacter.Character.Id,
                        current.Templates[activeCharacter.Character.Job], current.Archive, day,
                        current.Fatigue.Maximum(_store.MaximumFatigueFactor, _store.WeekendFatigueEvent),loadedItemMail);
                    activeCharacter=reset.Character;
                    if(selectedAuthority.PcRoomActive(activeCharacter.Character)) await SendPcScrolls(activeCharacter);
                    var beforeReset=reset.Before;
                    var afterReset=activeCharacter.State;
                    foreach(var ids in reset.RemovedMail.Chunk(20))
                    {
                        using var notice=new PacketWriter();notice.I32(ids.Length);
                        foreach(int removedPostalId in ids) notice.I32(removedPostalId);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_MAILBOX_REMOVE_MAIL,notice.ToArray());
                    }
                    loadedItemMail.ExceptWith(reset.RemovedMail);
                    foreach(int slot in reset.SharedSlots)
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,InventoryPackets.RemovedSlot(12,slot));
                    if(beforeReset.Items!=afterReset.Items)
                    {
                        foreach(var item in beforeReset.Items.ExceptBy(afterReset.Items.Select(i=>(i.Location,i.Slot)),i=>(i.Location,i.Slot)))
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.RemovedSlot(item.ItemSpace,item.Slot));
                    }
                    foreach(int slot in reset.UpdatedSlots)
                        await SendInventorySource(afterReset,0,checked((short)slot));
                    if(beforeReset.BookTitles!=afterReset.BookTitles)
                        foreach(var page in NativeTitleBookPackets.List(afterReset,current.TitleBook))
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TITLE_BOOK_LIST,page);
                    if(beforeReset.RedeemItems!=afterReset.RedeemItems)
                    {
                        displayedRedeemItems=afterReset.RedeemItems;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_REDEEM_LIST,NativeTownEconomyPackets.RedeemList(displayedRedeemItems));
                    }
                    if(beforeReset.Items!=afterReset.Items && beforeReset.Items.Except(afterReset.Items).Any(i=>i.Location=="equipment") ||
                        beforeReset.VisibleCloneTitle(current.Archive)!=afterReset.VisibleCloneTitle(current.Archive))
                    {
                        var appearance=SelectedUserInfo(1,current,channel);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,appearance);
                        selectedAuthority.PublishCharacterAppearance(activeCharacter,appearance);
                    }
                    await SendEventPanel(account.Id,current);
                    AttendGuild(activeCharacter);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE, WorldPackets.Fatigue(activeCharacter.State));
                    if(!awaitingTownActor)
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_PVP_MISSION_LIST,current.PvpMissions.Packet(afterReset.PvpMissions!));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                        QuestPackets.AcceptableList(activeCharacter, current.Quests));
                }
            }
            if (account != null && activeCharacter != null && nextStaminaTimer is long staminaDue
                && staminaDue <= _time.GetUtcNow().ToUnixTimeMilliseconds())
            {
                using var timerLease = sessionResources.Acquire();
                var timerResources = timerLease.Resources;
                await RefreshSchedules();
                await PublishEditions();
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
                    var roundId = committed.Stored.Document.RunId;
                    if (tutorialDungeonStarted && (tutorialRun?.InstanceId ?? partyRewardRun) == roundId
                        && (!cardPublications.TryGetValue(roundId, out long revision) || revision < committed.Stored.Revision))
                    {
                        foreach (var packet in DungeonRewardNotifications.Cards(committed))
                            await Send(packet.Class, packet.Id, packet.Body);
                        cardPublications[roundId] = committed.Stored.Revision;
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
            if(incoming.Publication is NativeScheduleRefresh scheduleRefresh)
            {
                if(activeCharacter!=null && selectedAuthority.IsCurrent(scheduleRefresh.Selection))
                    await RefreshSchedules();
                continue;
            }
            if(incoming.Publication is PcRoomActivated pcActivation)
            {
                if(activeCharacter!=null && selectedAuthority.IsCurrent(pcActivation.Selection))
                    await SendPcScrolls(activeCharacter);
                continue;
            }
            if (incoming.Publication is GuildInfoChanged guildUpdate)
            {
                if (activeCharacter?.State.GuildId == guildUpdate.Guild && selectedAuthority.IsCurrent(guildUpdate.Selection))
                {
                    using var guildLease = sessionResources.Acquire();
                    var current = guildLease.Resources;
                    activeCharacter = _store.LoadCharacter(activeCharacter.Character.AccountId,activeCharacter.Character.Id,
                        current.Templates[activeCharacter.Character.Job],current.Archive);
                    await SendGuildInfo(activeCharacter);
                }
                continue;
            }
            if (incoming.Publication is GuildMembershipChanged admission)
            {
                if (activeCharacter != null && account != null && selectedAuthority.IsCurrent(admission.Selection))
                {
                    using var lease = sessionResources.Acquire();
                    var resources = lease.Resources;
                    activeCharacter = _store.LoadCharacter(account.Id,activeCharacter.Character.Id,
                        resources.Templates[activeCharacter.Character.Job],resources.Archive);
                    AttendGuild(activeCharacter);
                    var display = resources.PvpChannels.CharacterDisplay(channel);
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Minimum(activeCharacter,worldUid,channel,account,visibleValues,display));
                    if(activeCharacter.State.GuildId>0) await SendGuildInfo(activeCharacter);
                    else await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_GUILD_MEMBER_INFO,[5]); // Actor default at 0xA78EBD.
                    selectedAuthority.PublishCharacterAppearance(activeCharacter,account,channel,visibleValues,display);
                }
                continue;
            }
            if (incoming.Publication is WarRoomReply joinedWar)
            {
                if (selectedAuthority.IsCurrent(joinedWar.Selection))
                    await Reply(joinedWar.Command, joinedWar.Reply);
                continue;
            }
            if (incoming.Publication is WarRoomExit leftWar)
            {
                if(selectedAuthority.IsCurrent(leftWar.Selection) && selectedAuthority.InWarRoomIndex(leftWar.Room))
                    selectedAuthority.LeaveWarRoom();
                continue;
            }
            if (incoming.Publication is NativePvpReturn returned)
            {
                if (activeCharacter != null && selectedAuthority.IsCurrent(returned.Selection))
                {
                    using var lease = sessionResources.Acquire();
                    var lobby=ChannelView(activeCharacter);
                    var town = lease.Resources.Towns.Towns[lobby.State.Village];
                    foreach (var packet in WorldPackets.TownAreaEntry(lobby, worldUid, town, visibleValues))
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
            if(incoming.Publication is PartyEscortMenu escortNotice)
            {
                if(partyVisit!=escortNotice.Visit) continue;
                foreach(var reply in escortNotice.Replies) await Reply(CommandType.ENUM_CMDPACKET_EPLP_COMMAND,reply);
                returnTownDeadline=escortNotice.Due;
                continue;
            }
            if (incoming.Publication is PartyDungeonNotice partyNotice)
            {
                if (activeCharacter == null || !selectedAuthority.IsCurrent(partyNotice.Selection)) continue;
                if (partyNotice.Phase == PartyDungeonPhase.Defeat)
                {
                    if (partyVisit == partyNotice.Visit)
                    {
                        using var bound=sessionResources.Acquire();
                        settings=bound.Resources;
                        await ReturnToTown("party-defeat",failedDungeon:partyNotice.Dungeon);
                    }
                    continue;
                }
                if (partyNotice.Phase == PartyDungeonPhase.Town)
                {
                    if (partyVisit == partyNotice.Visit) await ReturnToTown("party-selector-cancelled");
                    continue;
                }
                using var lease = selectedAuthority.AcquirePartyDungeon(partyNotice.Visit);
                if (lease == null) continue;
                if (partyNotice.Phase == PartyDungeonPhase.QuickMatch)
                {
                    partyVisit = partyNotice.Visit;
                    sessionResources.LeaveDungeon();
                    sessionResources.SelectDungeon(lease);
                    settings = lease.Resources;
                    dungeonSelectionOpen = true;
                }
                else if (partyNotice.Phase == PartyDungeonPhase.Selector)
                {
                    partyVisit = partyNotice.Visit;
                    sessionResources.SelectDungeon(lease);
                    settings = lease.Resources;
                    dungeonSelectionOpen = true;
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_AREA,
                        WorldPackets.TutorialEntryVanished(activeCharacter, worldUid, visibleValues));
                    selectedAuthority.UpdateLocation(activeCharacter.State.Village, activeCharacter.State.Area, true, false);
                }
                else if (partyVisit != partyNotice.Visit) continue;
                else if (partyNotice.Phase is PartyDungeonPhase.FirstRoom or PartyDungeonPhase.NextRoom)
                {
                    dungeonSelectionOpen = false;
                    tutorialDungeonStarted = true;
                    partyFirstRoom = partyNotice.Phase == PartyDungeonPhase.FirstRoom;
                    partyLoadDue = partyNotice.LoadingDue;
                    partyRoomSequence = highestRequestSequence;
                    activeCharacter = _store.LoadCharacter(account!.Id, activeCharacter.Character.Id,
                        lease.Resources.Templates[activeCharacter.Character.Job], lease.Resources.Archive);
                    if (partyNotice.Refilled)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE, WorldPackets.Fatigue(activeCharacter.State));
                }
                else partyLoadDue = null;
                foreach (var packet in partyNotice.Packets) await SendDungeonPacket(packet,partyNotice.Dungeon,true);
                continue;
            }
            if (incoming.Publication is PartyClearNotice clearNotice)
            {
                if (account == null || activeCharacter == null || clearNotice.Visit != partyVisit || !selectedAuthority.IsCurrent(clearNotice.Selection)) continue;
                using var lease = sessionResources.Acquire();
                settings = lease.Resources;
                partyRewardRun = clearNotice.Run;
                var before = activeCharacter;
                activeCharacter = _store.LoadCharacter(account.Id, before.Character.Id,settings.Templates[before.Character.Job],settings.Archive);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_PLAY_RESULT,clearNotice.Score);
                if (before.Character.Level != activeCharacter.Character.Level)
                {
                    await SendProgressionChanges(before,activeCharacter);
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Detail(activeCharacter,worldUid,visibleValues,CurrentManage().Level,CharacterDisplay(),settings.Archive));
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,QuestPackets.AcceptableList(activeCharacter,settings.Quests));
                    await RefreshChatEmoticons();
                }
                if(clearNotice.Prepared.EventSlots.TryGetValue(before.Character.Id,out var eventSlots))
                    foreach(int slot in eventSlots) await SendInventorySource(activeCharacter.State,0,(short)slot);
                var presentation = DungeonRewardNotifications.InitialPresentation(clearNotice.Prepared,account.Id,before.Character.Id,new(clearNotice.HellPercent,false,false,false));
                if (presentation != null) await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CLEAR_DUNGEON_REWARD,DungeonRewardPackets.ClearReward(presentation));
                int cleared = clearNotice.Prepared.Stored.Document.Result.DungeonId;
                byte permission = activeCharacter.State.DungeonPermissions!.GetValueOrDefault(cleared);
                if (permission > (before.State.DungeonPermissions?.GetValueOrDefault(cleared) ?? 0))
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DUNGEON_PERMISSION,DungeonResultPackets.Permissions([new(cleared,permission)]));
                PlanPendingClears();
                continue;
            }
            if (incoming.Publication is PartyInventoryReload inventoryReload)
            {
                if (activeCharacter != null && account != null && partyVisit == inventoryReload.Visit && selectedAuthority.IsCurrent(inventoryReload.Selection))
                {
                    using var lease = sessionResources.Acquire();
                    activeCharacter = _store.LoadCharacter(account.Id, activeCharacter.Character.Id,
                        lease.Resources.Templates[activeCharacter.Character.Job], lease.Resources.Archive);
                }
                continue;
            }
            if (incoming.Publication is PartyHuntingAward partyAward)
            {
                if (activeCharacter == null || account == null || partyAward.Visit != partyVisit || !selectedAuthority.IsCurrent(partyAward.Selection)) continue;
                using var lease = sessionResources.Acquire();
                settings = lease.Resources;
                var previousOwner = activeCharacter;
                activeCharacter = _store.LoadCharacter(account.Id, activeCharacter.Character.Id, settings.Templates[activeCharacter.Character.Job], settings.Archive);
                foreach (var item in partyAward.Items)
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST, InventoryPackets.UpdatedQuestMaterial(item));
                foreach (byte[] notice in NativeGrowthEquipmentRules.Notices(previousOwner.State,activeCharacter.State))
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_GROWTH_ITEM_RENEW_DATA,notice);
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_EXP, WorldPackets.Experience(activeCharacter, partyAward.Experience));
                if (previousOwner.Character.Level != activeCharacter.Character.Level)
                {
                    await SendProgressionChanges(previousOwner, activeCharacter);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST, QuestPackets.AcceptableList(activeCharacter, settings.Quests));
                    await RefreshChatEmoticons();
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                        WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay(), settings.Archive));
                }
                continue;
            }
            if (incoming.Publication is UpgradeRoomReply upgradeReply)
            {
                if (selectedAuthority.IsCurrent(upgradeReply.Selection)) await Reply(upgradeReply.Command,upgradeReply.Body);
                continue;
            }
            if (incoming.Publication is PvpBuddyReply buddyReply)
            {
                if (selectedAuthority.IsCurrent(buddyReply.Selection)) await Reply(buddyReply.Command,buddyReply.Body);
                continue;
            }
            if (incoming.Publication is NativeMatchingPublication matchingUpdate)
            {
                if (selectedAuthority.IsCurrent(matchingUpdate.Selection))
                    await Send(0, (ushort)matchingUpdate.Type, matchingUpdate.Body);
                continue;
            }
            if (incoming.Publication is EnchantReply commission)
            {
                if (selectedAuthority.IsCurrent(commission.Selection)) await Reply(commission.Command,commission.Body);
                continue;
            }
            if (incoming.Publication is PartyTravelArrival partyArrival)
            {
                if(activeCharacter!=null && selectedAuthority.IsCurrent(partyArrival.Selection))
                {
                    using var arrivalLease=sessionResources.Acquire();
                    var current=arrivalLease.Resources;
                    var role=activeCharacter.Character;
                    activeCharacter=_store.LoadCharacter(role.AccountId,role.Id,current.Templates[role.Job],current.Archive);
                    var coord=activeCharacter.State;
                    selectedAuthority.UpdateLocation(coord.Village,coord.Area,false,IsGateArea(coord.Village,coord.Area));
                    foreach(var packet in WorldPackets.TownAreaEntry(activeCharacter,worldUid,current.Towns.Towns[coord.Village],visibleValues))
                        await Send(packet.Class,packet.Id,packet.Body);
                    await SendAuraCooldown(coord);
                }
                continue;
            }
            if (incoming.Publication is NativeExpertProgressNotice expertNotice)
            {
                if(selectedAuthority.IsCurrent(expertNotice.Selection)) await SendExpertProgress(expertNotice);
                continue;
            }
            if(incoming.Publication is VillageFatigueChanged fatigueRefresh)
            {
                if(selectedAuthority.IsCurrent(fatigueRefresh.Selection) && activeCharacter!=null)
                {
                    using var resources=sessionResources.Acquire();
                    var current=activeCharacter.Character;
                    activeCharacter=_store.LoadCharacter(current.AccountId,current.Id,resources.Resources.Templates[current.Job],resources.Resources.Archive);
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE,WorldPackets.Fatigue(activeCharacter.State));
                }
                continue;
            }
            if (incoming.Publication is NativeTradeInventoryReload reload)
            {
                if (selectedAuthority.IsCurrent(reload.Selection) && activeCharacter != null && account != null)
                {
                    using var lease = sessionResources.Acquire();
                    activeCharacter = _store.LoadCharacter(account.Id, activeCharacter.Character.Id,
                        lease.Resources.Templates[activeCharacter.Character.Job], lease.Resources.Archive);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.Inventory(activeCharacter.State));
                }
                continue;
            }
            if (incoming.Publication is NativeTownPositionPublication positionUpdate)
            {
                if (selectedAuthority.CanReceive(positionUpdate))
                    await Send(0, (ushort)positionUpdate.Type, positionUpdate.Body);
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
                    if(tutorialRun is { Scene.Aincrad:true } saoClear && saoClear.InstanceId==recoveredPayout.Stored.Document.RunId)
                    {
                        var tower=current.Aincrad;
                        int floor=_store.CurrentAincradFloor(tower);
                        byte eligibility=tower.Admission(activeCharacter,current,floor,
                            _channelSchedule.DayStart(_time.GetUtcNow()),gameMasterMode,null);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EPLP_RECHALLENGE,
                            [eligibility switch {0=>(byte)9,17=>(byte)2,_=>(byte)7}]);
                        saoClear.ClearMenuDeadline=_time.GetUtcNow().ToUnixTimeMilliseconds()+60000;
                    }
                    if (tutorialRun is { Scene.OrdinaryDungeon: true, Scene.MarbleDungeon: false } cleared &&
                        cleared.InstanceId == recoveredPayout.Stored.Document.RunId)
                    {
                        var scene = cleared.Scene;
                        var dungeon = current.Dungeons.Get(scene.DungeonId);
                        byte reason = activeCharacter.State.Fatigue >= activeCharacter.State.MaximumFatigue ? (byte)1
                            : dungeon.RequiredItem is { Consume: true } entry && NativeSoloDungeon.FindTicket(activeCharacter.State,
                                current.Archive, entry.Id, entry.Count) == null ? (byte)2
                            : dungeon.DeclaredTags.Contains("[dimension dungeon]") && NativeDungeonEntryCounts.For(current.Archive)
                                .Remaining(activeCharacter.State, dungeon.Id) == 0 ? (byte)4
                            : scene.HellDifficulty != 0 && NativeHellParty.EntryItems(current.Archive, activeCharacter, dungeon) == null ? (byte)8
                            : (byte)9;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EPLP_RECHALLENGE,[reason]);
                        if (!returnTownDeadline.HasValue)
                            cleared.ClearMenuDeadline = _time.GetUtcNow().ToUnixTimeMilliseconds() +
                                (cleared.Merchant?.ReturnWaitMinutes ?? 1) * 60000L;
                    }
                    PlanPendingClears();
                    Log($"CLEAR_RECOVERY_NOTIFY session={id} account={account.Id} character={activeCharacter.Character.Id} run={recoveredPayout.Stored.Document.RunId}");
                }
                continue;
            }
            if (incoming.Frame == null)
            {
                if (account != null && activeCharacter != null && nextClearRecovery <= _time.GetUtcNow().ToUnixTimeMilliseconds())
                    PlanRecovery(RecoverClears(account.Id, activeCharacter.Character.Id));
                continue;
            }
            var header = incoming.Frame.Header; byte[] encrypted = incoming.Frame.Encrypted;
            long dispatchStarted = Stopwatch.GetTimestamp();
            var queued = Stopwatch.GetElapsedTime(incoming.Frame.ReceivedAt, dispatchStarted);
            if (queued.TotalSeconds >= 1)
                Log($"SLOW_DISPATCH session={id} id={header.Type} seq={header.Sequence} after-read-ms={queued.TotalMilliseconds:F0}");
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
                Log($"DPROTO command={header.Type} seq={header.Sequence} body={body.Length} session={id} transport-seq={incoming.Frame.Header.Sequence}");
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
            long acquireStarted = Stopwatch.GetTimestamp();
            using var settingsLease = sessionResources.Acquire();
            if (header.Type is 16 or 36 or 37 or 45 or 183)
                Log($"REQUEST_READY session={id} id={header.Type} seq={transportSequence} after-read-ms={queued.TotalMilliseconds:F0} decode-sdk-ms={Stopwatch.GetElapsedTime(dispatchStarted, acquireStarted).TotalMilliseconds:F0} pvf-ms={Stopwatch.GetElapsedTime(acquireStarted).TotalMilliseconds:F0}");
            settings = settingsLease.Resources;
            selectedAuthority.UpdateChannelType(channel.IsPvp);
            if(fairSkillSession.SetMode(channel.IsPvpSkillTreeChannel) && activeCharacter!=null)
            {
                var role=activeCharacter.Character;
                activeCharacter=_store.LoadCharacter(role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO,WorldPackets.Skills(activeCharacter,settings.Skills));
            }
            var command = (CommandType)header.Type;
            if (command == CommandType.ENUM_CMDPACKET_LOGIN)
            {
                if (account != null) throw new InvalidDataException("重复登录。");
                var ticket = LocalLoginTicket.Read(body, ((IPEndPoint)client.Client.RemoteEndPoint!).Address, ChannelPort);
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
            if (activeCharacter != null && publishedSkillGeneration != settings.Generation)
            {
                var refunds = new List<NativeTreeRefund>();
                activeCharacter = _store.RefreshSkillTrees(account.Id, activeCharacter.Character.Id,
                    settings.Templates[activeCharacter.Character.Job], settings.Archive, refunds, channel.IsPvpSkillTreeChannel);
                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO, WorldPackets.Skills(activeCharacter, settings.Skills));
                foreach (var refund in refunds)
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_SP_RETURN_INFO, SkillPackets.PointReturn(refund));
                publishedSkillGeneration = settings.Generation;
            }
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
                case CommandType.ENUM_CMDPACKET_ATTENDANCE_CHECK:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,bytes =>
                    {
                        var r = new PacketReader(bytes);
                        ushort value = r.U16(); r.EndWithCipherTail(); return value;
                    },out var attendanceValue)) break;
                    try
                    {
                        var claim = _store.ClaimAttendance(activeCharacter.Character,settings,attendanceValue,
                            !tutorialDungeonStarted && !dungeonSelectionOpen,selectedAuthority.InTrade);
                        if (claim.Owner != null)
                        {
                            activeCharacter = claim.Owner;
                            foreach (int slot in claim.Slots)
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                    InventoryPackets.UpdatedSlot(activeCharacter.State,new(0,slot,0)));
                            if (claim.Mail) _worldSessions.PublishMail(account.Id,activeCharacter.Character.Id);
                        }
                        await Reply(command,claim.Reply);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    {
                        Log($"ATTENDANCE account={account.Id} reason={ex.Message}");
                        using var failure = new PacketWriter(); failure.Byte(0); failure.Byte(17); failure.U16(attendanceValue);
                        await Reply(command,failure.ToArray());
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ITEM_HYPERLINK_MESSAGE:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,NativeChatMessage.ReadHyperlink,out var linkChat)) break;
                    if (linkChat.Type is 36 or 37 or 33 or 7) { await Reply(command,[0,255]); break; }
                    if (linkChat.Type is not (1 or 2 or 3 or 6 or 39)) { await Reply(command,[0,17]); break; }
                    selectedAuthority.SendText(linkChat,settings);
                    await Reply(command,[1]);
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_ADD_PVP_BUDDY:
                case CommandType.ENUM_CMDPACKET_RESPONSE_ADD_PVP_BUDDY:
                case CommandType.ENUM_CMDPACKET_REMOVE_PVP_BUDDY:
                case CommandType.ENUM_CMDPACKET_PVP_BUDDY_CONN_LIST:
                    if (activeCharacter == null || !channel.IntegratedPvp) break;
                    if (!TryReadTutorialRequest(command,body,bytes =>
                    {
                        var reader = new PacketReader(bytes);
                        var target = command == CommandType.ENUM_CMDPACKET_PVP_BUDDY_CONN_LIST ?
                            (Realm:(byte)0,Name:Array.Empty<byte>()) : (Realm:reader.Byte(),Name:reader.Dstr(29));
                        reader.EndWithCipherTail();
                        return target;
                    },out var buddyTarget)) break;
                    try
                    {
                        var buddyResponse = selectedAuthority.PvpBuddyCommand(command,buddyTarget.Realm,buddyTarget.Name);
                        if (buddyResponse != null) await Reply(command,buddyResponse);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException ex)
                    { Log($"PVP_BUDDY account={account.Id} reason={ex.Message}"); await Reply(command,[0,3]); }
                    break;
                case CommandType.ENUM_CMDPACKET_SEND_MESSAGE:
                    if (activeCharacter != null && TryReadTutorialRequest(command, body, NativeChatMessage.Read, out var chat))
                        selectedAuthority.SendText(chat, settings);
                    break;
                case CommandType.ENUM_CMDPACKET_OPEN_GUILD_CREATE_WINDOW:
                    guildName = null;
                    guildAddress = [];
                    break;
                case CommandType.ENUM_CMDPACKET_BUY_CHARAC_STATUS_USING_QP:
                case CommandType.ENUM_CMDPACKET_CLEAR_USED_QP:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || requestSequence <= lastQuestShopChange) break;
                    bool resetPoints = command == CommandType.ENUM_CMDPACKET_CLEAR_USED_QP;
                    if (!TryReadTutorialRequest(command,body,bytes =>
                        {
                            var reader = new PacketReader(bytes);
                            var row = resetPoints ? (Id:(byte)0, Count:(byte)0) : (Id:reader.Byte(), Count:reader.Byte());
                            reader.EndWithCipherTail(); return row;
                        },out var purchaseQp)) break;
                    try
                    {
                        var qp = _store.ChangeQuestShop(activeCharacter.Character,settings,resetPoints,purchaseQp.Id,purchaseQp.Count);
                        using var receipt = new PacketWriter();
                        if (qp.Error != 0) { receipt.Byte(0); receipt.U16(qp.Error); await Reply(command,receipt.ToArray()); break; }
                        activeCharacter = qp.Owner;
                        lastQuestShopChange = requestSequence;
                        receipt.Byte(1);
                        if (resetPoints) receipt.I32(activeCharacter.State.Money);
                        else { receipt.Byte(purchaseQp.Id); receipt.U16(qp.Count); }
                        await Reply(command,receipt.ToArray());
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CHARAC_QP_POINT,QuestPackets.QuestPoints(activeCharacter.State));
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException ex)
                    { Log($"QUEST_SHOP deferred character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command,[0,1,0]); }
                    break;
                case CommandType.ENUM_CMDPACKET_ACHIEVEMENT_TRIGGER:
                    if (activeCharacter == null || requestSequence <= lastAchievementReport ||
                        !TryReadTutorialRequest(command,body,NativeAchievement.Read,out var achievement)) break;
                    try
                    {
                        var progress = _store.UpdateAchievement(activeCharacter.Character,settings,achievement);
                        activeCharacter = progress.Owner;
                        if (progress.Reply[0] == 1) lastAchievementReport = requestSequence;
                        await Reply(command,progress.Reply);
                        if (progress.Complete != null)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACHIEVEMENT_COMPLETE,progress.Complete);
                    }
                    catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
                    { Log($"ACHIEVEMENT deferred character={activeCharacter.Character.Id} reason={ex.Message}"); }
                    break;
                case CommandType.ENUM_CMDPACKET_GIVEUP_EXPERT_JOB:
                    if (activeCharacter == null) break;
                    try
                    {
                        var givenUp = _store.GiveUpProfession(activeCharacter.Character,settings);
                        if (givenUp.Owner == null) { await Reply(command,[0,givenUp.Error]); break; }
                        activeCharacter = givenUp.Owner;
                        var updated = activeCharacter.State;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,InventoryPackets.UpdatedSlot(updated,new(0,0,0)));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO,WorldPackets.Skills(activeCharacter,settings.Skills));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CLEAR_QUEST_LIST,QuestPackets.Completions(updated));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,QuestPackets.AcceptableList(activeCharacter,settings.Quests));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Minimum(activeCharacter,worldUid,channel,account,visibleValues,CharacterDisplay()));
                        selectedAuthority.PublishCharacterAppearance(activeCharacter,account,channel,visibleValues,CharacterDisplay());
                        using var result = new PacketWriter(); result.Byte(1); result.I32(updated.Money); result.Byte(updated.ExpertGiveups);
                        await Reply(command,result.ToArray());
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    { Log($"EXPERT_GIVEUP deferred character={activeCharacter.Character.Id} reason={e.Message}"); await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_UPGRADE_DISJOINT_MACHINE:
                case CommandType.ENUM_CMDPACKET_REPAIR_DISJOINT_MACHINE:
                    if (activeCharacter == null || activeCharacter.State.ExpertJobType != 3 || requestSequence <= lastMachineService) break;
                    bool machineUpgrade = command == CommandType.ENUM_CMDPACKET_UPGRADE_DISJOINT_MACHINE;
                    try
                    {
                        var service = _store.ServiceDisjointMachine(activeCharacter.Character,settings,machineUpgrade);
                        if (service.Owner == null) { await Reply(command,[0,service.Error]); break; }
                        activeCharacter = service.Owner; lastMachineService = requestSequence;
                        using var receipt = new PacketWriter(); receipt.Byte(1); receipt.I32(activeCharacter.State.Money);
                        if (machineUpgrade) receipt.I32(activeCharacter.State.DisjointGrade+1);
                        receipt.I32(activeCharacter.State.DisjointEndurance);
                        await Reply(command,receipt.ToArray());
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException ex)
                    { Log($"DISJOINT_MACHINE deferred character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_CREATE_DISJOINT_STORE:
                    if (activeCharacter == null || activeCharacter.State.ExpertJobType != 3 ||
                        !TryReadTutorialRequest(command,body,MachineOffer.Read,out var machineOffer)) break;
                    byte openError = selectedAuthority.OpenMachine(machineOffer,activeCharacter,settings);
                    await Reply(command,openError == 0 ? [1] : [0,openError]);
                    break;
                case CommandType.ENUM_CMDPACKET_CLOSE_DISJOINT_STORE:
                    if (activeCharacter != null && !selectedAuthority.CloseMachine()) await Reply(command,[0,19]);
                    break;
                case CommandType.ENUM_CMDPACKET_ENTER_DISJOINT_STORE:
                    if (activeCharacter != null && TryReadTutorialRequest(command,body,bytes =>
                        { var r = new PacketReader(bytes); var uid = r.U16(); r.EndWithCipherTail(); return uid; },out var machineUid))
                        await Reply(command,selectedAuthority.InspectMachine(machineUid,settings));
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_DISJOINT_ITEM:
                    if (activeCharacter == null || requestSequence <= lastDisassemblySequence ||
                        !TryReadTutorialRequest(command,body,bytes =>
                        {
                            var r = new PacketReader(bytes); ushort uid = r.U16();
                            var req = new NativeDisassemblyRequest(unchecked((short)r.U16()),r.Byte(),ushort.MaxValue);
                            r.EndWithCipherTail(); return (Uid:uid, Item:req);
                        },out var serviceOrder)) break;
                    try
                    {
                        var service = selectedAuthority.RequestMachine(serviceOrder.Uid,serviceOrder.Item,settings);
                        if (service.Customer == null || service.Merchant == null || service.Output == null)
                        {
                            if (serviceOrder.Uid==worldUid && service.Error is 10 or 189)
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_REQUEST_DISJOINT_ITEM,[0,service.Error]);
                            if (service.Error==10)
                            {
                                using var closed=new PacketWriter();closed.U16(serviceOrder.Uid);
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CLOSE_DISJOINT_STORE,closed.ToArray());
                            }
                            await Reply(command,[0,service.Error]); break;
                        }
                        activeCharacter = service.Customer; lastDisassemblySequence = requestSequence;
                        if(serviceOrder.Uid==worldUid)
                            await SendExpertProgress(NativeExpertProgressNotice.Create(selectedAuthority.SelectionId,service.Merchant,service.Progress,settings));
                        using var receipt = new PacketWriter();
                        receipt.Bytes(NativeDisassemblyPackets.Result(serviceOrder.Item,new(activeCharacter,0,service.Output)));
                        receipt.I32(activeCharacter.State.Money); receipt.I32(service.Merchant.State.DisjointEndurance);
                        await Reply(command,receipt.ToArray());
                    }
                    catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    { Log($"DISJOINT_SERVICE deferred character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_VERIFY_CREATURE_QUEST:
                    if (activeCharacter != null && NativeCreatureCatalog.For(settings.Archive).OffersEvolutionQuest(activeCharacter.State))
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                            QuestPackets.AcceptableList(activeCharacter,settings.Quests));
                    break;
                case CommandType.ENUM_CMDPACKET_COMPOUND_CREATURE:
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade ||
                        selectedAuthority.BusyPrivateStore || requestSequence<=lastPetCompound)
                    { await Reply(command,[0,22]);break; }
                    if(!TryReadTutorialRequest(command,body,PetCompoundRequest.Read,out var petPair))
                    { await Reply(command,[0,17]);break; }
                    try
                    {
                        var result=_store.CompoundPets(activeCharacter.Character,settings,petPair);
                        if(result.Owner==null) { await Reply(command,[0,result.Error]);break; }
                        activeCharacter=result.Owner;lastPetCompound=requestSequence;
                        await Reply(command,result.Reply);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,WorldPackets.CreatureFeedList(activeCharacter.State,petPair.First));
                    }
                    catch(Exception e) when(e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"CREATURE_COMPOUND reason={e.Message}");await Reply(command,[0,22]); }
                    break;
                case CommandType.ENUM_CMDPACKET_RENAME_CREATURE:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen) break;
                    if (!TryReadTutorialRequest(command, body, bytes =>
                    {
                        var reader = new PacketReader(bytes);
                        var result = (Slot: reader.U16(), Space: reader.Byte(), Name: reader.Dstr(12));
                        reader.EndWithCipherTail();
                        return result;
                    }, out var petRename)) break;
                    if (requestSequence <= lastCreatureRename) { await Reply(command,[0,4]); break; }
                    try
                    {
                        var renamed = _store.RenameCreature(activeCharacter.Character, settings, petRename.Slot,
                            petRename.Space, petRename.Name);
                        if (renamed.Owner == null) { await Reply(command,[0,renamed.Error]); break; }
                        activeCharacter = renamed.Owner;
                        lastCreatureRename = requestSequence;
                        using var notice = new PacketWriter();
                        notice.U16(worldUid);
                        notice.Dstr(activeCharacter.State.EquippedCreature!.Creature!.NameBytes);
                        var notification = notice.ToArray();
                        selectedAuthority.PublishTownPosition(notification, NotificationType.ENUM_NOTIPACKET_RENAME_CREATURE);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_RENAME_CREATURE,notification);
                        using var reply = new PacketWriter();
                        reply.Byte(1); reply.U16(petRename.Slot); reply.Byte(petRename.Space);
                        await Reply(command,reply.ToArray());
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"CREATURE_RENAME character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command,[0,2]); }
                    break;
                case CommandType.ENUM_CMDPACKET_HATCH_CREATURE:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,bytes =>
                        { var r = new PacketReader(bytes); var value = (Space:r.Byte(),Slot:r.U16()); r.EndWithCipherTail(); return value; },
                        out var egg)) break;
                    try
                    {
                        var hatch = _store.HatchCreature(activeCharacter.Character,settings,egg.Space,egg.Slot);
                        if (hatch.Owner == null) { await Reply(command,[0,hatch.Error]); break; }
                        activeCharacter = hatch.Owner;
                        await Reply(command,[1]);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CREATURE_ITEM_LIST,
                            WorldPackets.CreatureDetails(activeCharacter.State,settings.Archive,egg.Slot));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            WorldPackets.CreatureFeedList(activeCharacter.State,egg.Slot));
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"HATCH_CREATURE deferred character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command,[0,2]); }
                    break;
                case CommandType.ENUM_CMDPACKET_DISGUISE_REQUEST:
                case CommandType.ENUM_CMDPACKET_DISGUISE_CANCEL:
                    if(activeCharacter==null || dungeonSelectionOpen || tutorialDungeonStarted || selectedAuthority.InPvpRoom) break;
                    if(command==CommandType.ENUM_CMDPACKET_DISGUISE_REQUEST)
                    {
                        if(selectedAuthority.BusyPrivateStore || !TryReadTutorialRequest(command,body,TownDisguise.Read,out var disguise)) break;
                        if(selectedAuthority.Disguise!=null) { await Reply(command,[0,18]); break; }
                        selectedAuthority.SetDisguise(disguise);
                    }
                    else
                    {
                        if(!TryReadTutorialRequest(command,body,bytes=>{ new PacketReader(bytes).EndWithCipherTail(); return true; },out _)) break;
                        if(selectedAuthority.Disguise==null) await Reply(command,[0,3]);
                        selectedAuthority.SetDisguise(null);
                    }
                    var disguiseInfo=SelectedUserInfo(0,settings,channel);
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,disguiseInfo);
                    selectedAuthority.PublishCharacterAppearance(activeCharacter,disguiseInfo);
                    break;
                case CommandType.ENUM_CMDPACKET_SET_CLONE_TITLE:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen)
                    { await Reply(command,[0,1]); break; }
                    if (!TryReadTutorialRequest(command,body,bytes =>
                    {
                        var r = new PacketReader(bytes); int item = r.I32(); r.EndWithCipherTail(); return item;
                    },out int cloneTitle)) break;
                    try
                    {
                        var owner = _store.SetCloneTitle(activeCharacter.Character,settings,cloneTitle);
                        if (owner == null) { await Reply(command,[0,1]); break; }
                        activeCharacter = owner;
                        using var ack = new PacketWriter(); ack.Byte(1); ack.I32(cloneTitle);
                        await Reply(command,ack.ToArray());
                        var appearance = WorldPackets.Detail(owner,worldUid,visibleValues,CurrentManage().Level,CharacterDisplay(),settings.Archive);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,appearance);
                        selectedAuthority.PublishCharacterAppearance(owner,appearance);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException ex)
                    { Log($"CLONE_TITLE id={cloneTitle} reason={ex.Message}"); await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_TITLE_BOOK_PUT:
                case CommandType.ENUM_CMDPACKET_TITLE_BOOK_GET:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,TitleMove.Read,out var titleMove)) break;
                    try
                    {
                        var moveTitle = _store.MoveTitle(activeCharacter.Character,settings,titleMove,command == CommandType.ENUM_CMDPACKET_TITLE_BOOK_PUT);
                        await Reply(command,NativeTitleBookPackets.Response(titleMove,moveTitle.Error,moveTitle.Slot));
                        if (moveTitle.Owner == null) break;
                        activeCharacter = moveTitle.Owner;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            InventoryPackets.UpdatedSlot(activeCharacter.State,new((byte)(titleMove.Space == 0 ? 0 : 3),moveTitle.Slot,0)));
                        foreach (var page in NativeTitleBookPackets.List(activeCharacter.State,settings.TitleBook))
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TITLE_BOOK_LIST,page);
                        if (titleMove.Space != 0)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Minimum(activeCharacter,worldUid,channel,account,visibleValues,CharacterDisplay()));
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
                    {
                        Log($"TITLE_BOOK deferred character={activeCharacter.Character.Id} reason={e.Message}");
                        await Reply(command,NativeTitleBookPackets.Response(titleMove,2,0));
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_OTHER_USER_TITLE_BOOK_LIST:
                    if (activeCharacter != null && TryReadTutorialRequest(command,body,bytes =>
                        { var r = new PacketReader(bytes); ushort uid = r.U16(); r.EndWithCipherTail(); return uid; },out var bookUid))
                        selectedAuthority.RequestTitleBook(bookUid,settings.TitleBook);
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_MEMBER_ENTER:
                case CommandType.ENUM_CMDPACKET_MEMBER_SECEDE:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,bytes =>
                    {
                        var r = new PacketReader(bytes); var name = r.Dstr(29); r.EndWithCipherTail(); return name;
                    },out var relationName)) break;
                    if (command == CommandType.ENUM_CMDPACKET_MEMBER_SECEDE)
                    {
                        if (selectedAuthority.LeaveMentor(relationName) is { } response) await Reply(command,response);
                    }
                    else
                    {
                        byte relationError = selectedAuthority.RequestMentor(relationName,_memberRules);
                        using var response = new PacketWriter();
                        response.Byte((byte)(relationError == 0 ? 1 : 0));
                        if (relationError != 0) response.Byte(relationError);
                        response.Dstr(relationName);
                        await Reply(command,response.ToArray());
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_MEMBER_ENTER_REPLY:
                    if (activeCharacter != null && TryReadTutorialRequest(command,body,bytes =>
                    {
                        var r = new PacketReader(bytes); byte decision = r.Byte(); r.EndWithCipherTail(); return decision;
                    },out byte relationDecision) && selectedAuthority.AnswerMentor(relationDecision,_memberRules) is { } mentorAnswer)
                        await Reply(mentorAnswer.Type,mentorAnswer.Body);
                    break;
                case CommandType.ENUM_CMDPACKET_CALL_MEMER_LIST:
                    if (activeCharacter != null && selectedAuthority.ListMentors(_memberRules) is { } relations)
                        await Reply(command,relations);
                    break;
                case CommandType.ENUM_CMDPACKET_GUILD_CARGO_PUSH_ITEM:
                case CommandType.ENUM_CMDPACKET_GUILD_CARGO_POP_ITEM:
                    bool deposit = command == CommandType.ENUM_CMDPACKET_GUILD_CARGO_PUSH_ITEM;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InPvpRoom ||
                        !TryReadTutorialRequest<GuildCargoTransfer>(command, body, deposit ? GuildCargoTransfer.Deposit : GuildCargoTransfer.Withdraw,
                            out var transferItem)) break;
                    if (requestSequence <= lastGuildCargoChange) { await Reply(command,[0,202]); break; }
                    try
                    {
                        var guildTransfer = _store.TransferGuildItem(activeCharacter.Character, settings, transferItem, deposit);
                        if (guildTransfer.Error != 0)
                        {
                            await Reply(guildTransfer.Error is 100 or 181 ? CommandType.ENUM_CMDPACKET_GUILD_CARGO : command, [0,guildTransfer.Error]);
                            break;
                        }
                        activeCharacter = guildTransfer.Owner!;
                        lastGuildCargoChange = requestSequence;
                        using var ack = new PacketWriter();
                        ack.Byte(1);
                        if (!deposit) ack.U16(checked((ushort)guildTransfer.CargoSlot));
                        ack.Byte(transferItem.Space); ack.U16(checked((ushort)guildTransfer.InventorySlot)); ack.I32(guildTransfer.Value);
                        if (deposit) ack.U16(checked((ushort)guildTransfer.CargoSlot));
                        await Reply(command, ack.ToArray());
                    }
                    catch (Exception guildError) when (guildError is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException or System.Text.Json.JsonException)
                    {
                        Log($"GUILD_CARGO transfer failed role={activeCharacter.Character.Id} reason={guildError.Message}");
                        await Reply(command,[0,197]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_GUILD_CARGO_MOVE_ITEM:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InPvpRoom ||
                        !TryReadTutorialRequest(command, body, GuildCargoMove.Read, out var cargoMove)) break;
                    byte cargoMoveError = requestSequence <= lastGuildCargoChange ? (byte)202 :
                        _store.MoveGuildCargo(activeCharacter.Character.Id, cargoMove);
                    if (cargoMoveError == 0) lastGuildCargoChange = requestSequence;
                    if (cargoMoveError is 100 or 181) await Reply(CommandType.ENUM_CMDPACKET_GUILD_CARGO, [0, cargoMoveError]);
                    else await Reply(command, cargoMove.Reply(cargoMoveError));
                    break;
                case CommandType.ENUM_CMDPACKET_GUILD_CARGO:
                    if (activeCharacter != null && !tutorialDungeonStarted && !dungeonSelectionOpen && !selectedAuthority.InPvpRoom)
                    {
                        var cargo = _store.GuildCargo(activeCharacter.Character.Id);
                        displayedGuildCapacity = cargo[0] == 1 ? BinaryPrimitives.ReadInt32LittleEndian(cargo.AsSpan(1)) : null;
                        await Reply(command,cargo);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_UPGRADE_GUILD_CARGO:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InPvpRoom) break;
                    if (requestSequence <= lastGuildCargoChange) { await Reply(command,[0,1]); break; }
                    try
                    {
                        var upgraded = _store.UpgradeGuildCargo(activeCharacter.Character, settings, displayedGuildCapacity);
                        if (upgraded.Error != 0) { await Reply(command,[0,upgraded.Error]); break; }
                        activeCharacter = upgraded.Owner!;
                        lastGuildCargoChange = requestSequence;
                        if (upgraded.MaterialSlot >= 0) await SendInventorySource(activeCharacter.State,0,upgraded.MaterialSlot);
                        selectedAuthority.PublishGuildInfo(activeCharacter.State.GuildId);
                        await Reply(command,[1]);
                        var cargo = _store.GuildCargo(activeCharacter.Character.Id);
                        displayedGuildCapacity = cargo[0]==1 ? BinaryPrimitives.ReadInt32LittleEndian(cargo.AsSpan(1)) : null;
                        await Reply(CommandType.ENUM_CMDPACKET_GUILD_CARGO,cargo);
                    }
                    catch (Exception cargoError) when (cargoError is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    { Log($"GUILD_CARGO upgrade failed role={activeCharacter.Character.Id} reason={cargoError.Message}"); await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_GUILD_CARGO_HISTORY:
                    if (activeCharacter != null && !tutorialDungeonStarted && !dungeonSelectionOpen && !selectedAuthority.InPvpRoom)
                    {
                        var history = _store.GuildCargoHistory(activeCharacter.Character.Id);
                        await Reply(history is [0, 100 or 181] ? CommandType.ENUM_CMDPACKET_GUILD_CARGO : command, history);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_GUILD_INFO:
                    if(activeCharacter==null || !TryReadTutorialRequest(command,body,bytes=>{
                        var reader=new PacketReader(bytes);
                        int count=reader.Byte();
                        if(count>95) throw new InvalidDataException($"公会查询数量 {count} 超过 95");
                        var keys=new int[count];
                        for(int i=0;i<count;i++) keys[i]=reader.I32();
                        reader.EndWithCipherTail();return keys;
                    },out var guildKeys)) break;
                    await Reply(command,_store.GuildSummaries(guildKeys));
                    break;
                case CommandType.ENUM_CMDPACKET_REFRESH_GUILD_INFO:
                    if (activeCharacter != null) await SendGuildInfo(activeCharacter);
                    break;
                case CommandType.ENUM_CMDPACKET_NOTIFY_MESSAGE_TO_GUILD:
                case CommandType.ENUM_CMDPACKET_WRITE_GUILD_MEMBER_MEMO:
                    if(activeCharacter==null) break;
                    bool announce=command==CommandType.ENUM_CMDPACKET_NOTIFY_MESSAGE_TO_GUILD;
                    if(!TryReadTutorialRequest(command,body,bytes=>{
                        var r=new PacketReader(bytes);var message=r.Dstr(announce ? 100 : 20);r.EndWithCipherTail();return message;
                    },out var guildText)) break;
                    try
                    {
                        var written=_store.WriteGuildMessage(activeCharacter.Character.Id,guildText,announce,settings.CharacterNames);
                        if(written.Error!=0) { await Reply(command,[0,written.Error]); break; }
                        await Reply(command,[1]);
                        using var note=new PacketWriter();
                        if(!announce) note.Dstr(activeCharacter.Character.Name);
                        note.Dstr(guildText);
                        if(announce) selectedAuthority.PublishGuildMessage(written.Guild,note.ToArray());
                        else await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_GUILD_MEMBER_MEMO,note.ToArray());
                    }
                    catch(Microsoft.Data.Sqlite.SqliteException ex)
                    {Log($"GUILD_MESSAGE reason={ex.Message}");await Reply(command,[0,1]);}
                    break;
                case CommandType.ENUM_CMDPACKET_GUILD_ATTENDANCE_INFO:
                    if(activeCharacter?.State.GuildId>0 && TryReadTutorialRequest(command,body,InventoryPackets.ReadSortSpace,out var attendanceKind) &&
                        _store.GuildAttendance(activeCharacter.Character.Id,false) is { } attendanceInfo)
                        await Reply(command,attendanceInfo.Reply(attendanceKind));
                    break;
                case CommandType.ENUM_CMDPACKET_GUILD_MEMER_LIST:
                case CommandType.ENUM_CMDPACKET_GUILD_ALL_MEMBER_LIST:
                    if (!TryReadTutorialRequest(command, body, bytes =>
                    {
                        new PacketReader(bytes).EndWithCipherTail();
                        return true;
                    }, out _) || activeCharacter is not { State.GuildId: > 0 } guildViewer) break;
                    {
                        var online = _worldSessions.GuildChannels(channel.ServerGroup, guildViewer.State.GuildId);
                        foreach (var page in _store.GuildRoster(guildViewer.Character, online,
                            command == CommandType.ENUM_CMDPACKET_GUILD_ALL_MEMBER_LIST))
                            await Reply(page.Type, page.Body);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_CALL_GUILD_INVITE:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,bytes =>
                        { var r = new PacketReader(bytes); var name = r.Dstr(29); r.EndWithCipherTail(); return name; },out var inviteName)) break;
                    var inviteError = selectedAuthority.InviteToGuild(inviteName);
                    await Reply(command,inviteError == 0 ? [1] : [0,inviteError]);
                    break;
                case CommandType.ENUM_CMDPACKET_REPLY_GUILD_INVITE:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,InventoryPackets.ReadSortSpace,out var guildDecision)) break;
                    var acceptedGuild = selectedAuthority.ReplyToGuild(guildDecision,settings);
                    if (acceptedGuild.Error != 0) { await Reply(command,[0,acceptedGuild.Error,0,0,0]); break; }
                    await Reply(command,[1]);
                    if (acceptedGuild.Owner != null)
                    {
                        activeCharacter = acceptedGuild.Owner;
                        AttendGuild(activeCharacter);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Minimum(activeCharacter,worldUid,channel,account,visibleValues,CharacterDisplay()));
                        await SendGuildInfo(activeCharacter);
                        selectedAuthority.PublishCharacterAppearance(activeCharacter,account,channel,visibleValues,CharacterDisplay());
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SET_SUB_GUILD_MASTER:
                case CommandType.ENUM_CMDPACKET_GUILD_MASTER_DELEGATE:
                    if (activeCharacter==null || requestSequence<=lastGuildRoleChange) break;
                    bool delegateGuild = command==CommandType.ENUM_CMDPACKET_GUILD_MASTER_DELEGATE;
                    if (!TryReadTutorialRequest(command,body,bytes => {
                        var r=new PacketReader(bytes); byte[] name=r.Dstr(29);
                        byte grade=delegateGuild ? (byte)1 : r.Byte(); r.EndWithCipherTail(); return (Name:name,Grade:grade);
                    },out var gradeRequest) || !delegateGuild && gradeRequest.Grade==1) break;
                    try
                    {
                        var changed = _store.ChangeGuildRole(activeCharacter.Character.Id,gradeRequest.Name,gradeRequest.Grade,delegateGuild);
                        if (changed.Error!=0) { await Reply(command,[0,changed.Error]); break; }
                        lastGuildRoleChange=requestSequence;
                        using var w = new PacketWriter(); w.Byte(1);
                        if (!delegateGuild) { w.Byte(0); w.Dstr(gradeRequest.Name); w.Byte(gradeRequest.Grade); }
                        await Reply(command,w.ToArray()); selectedAuthority.PublishGuildRole(changed,gradeRequest.Grade,delegateGuild);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    { Log($"GUILD_GRADE deferred account={account.Id} reason={e.Message}"); await Reply(command,[0,2]); }
                    break;
                case CommandType.ENUM_CMDPACKET_REQ_GUILD_SECEDE:
                    if (activeCharacter==null || requestSequence<=lastGuildDeparture ||
                        !TryReadTutorialRequest(command,body,NativeMailPackets.ReadName,out var departName)) break;
                    try
                    {
                        var departure=_store.LeaveGuild(activeCharacter.Character,departName,settings);
                        if (departure.Error!=0) { await Reply(command,[0,departure.Error]); break; }
                        lastGuildDeparture=requestSequence;
                        if (departure.Departed!.Character.Id==activeCharacter.Character.Id)
                        {
                            activeCharacter=departure.Departed;
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.Inventory(activeCharacter.State));
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.Cargo(activeCharacter.State));
                            displayedRedeemItems=activeCharacter.State.RedeemItems;
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_REDEEM_LIST,NativeTownEconomyPackets.RedeemList(displayedRedeemItems));
                        }
                        await Reply(command,departure.Reply!);
                        selectedAuthority.PublishGuildDeparture(departure);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LOCK_LIST,
                            InventoryPackets.LockList(activeCharacter.State,_time.GetUtcNow().ToUnixTimeSeconds()));
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    { Log($"GUILD_DEPARTURE deferred account={account.Id} reason={e.Message}"); await Reply(command,[0,2]); }
                    break;
                case CommandType.ENUM_CMDPACKET_CHECK_JOIN_GUILD:
                case CommandType.ENUM_CMDPACKET_REQUEST_JOIN_GUILD:
                case CommandType.ENUM_CMDPACKET_CANCEL_JOIN_GUILD:
                case CommandType.ENUM_CMDPACKET_DENY_JOIN_GUILD:
                case CommandType.ENUM_CMDPACKET_APPROVE_JOIN_GUILD:
                case CommandType.ENUM_CMDPACKET_GUILD_JOIN_LIST:
                case CommandType.ENUM_CMDPACKET_JOIN_GUILD_INFO:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InPvpRoom) break;
                    bool apply = command == CommandType.ENUM_CMDPACKET_REQUEST_JOIN_GUILD;
                    bool decide = command is CommandType.ENUM_CMDPACKET_CANCEL_JOIN_GUILD or CommandType.ENUM_CMDPACKET_DENY_JOIN_GUILD or CommandType.ENUM_CMDPACKET_APPROVE_JOIN_GUILD;
                    if ((apply || decide) && requestSequence <= lastGuildApplication) break;
                    try
                    {
                        byte[]? outcome;
                        if (command == CommandType.ENUM_CMDPACKET_GUILD_JOIN_LIST)
                            outcome = _store.GuildApplicants(activeCharacter.Character);
                        else if (command == CommandType.ENUM_CMDPACKET_JOIN_GUILD_INFO)
                        {
                            var pendingGuild = _store.ApplyToGuild(activeCharacter.Character,null,null,out _);
                            if (pendingGuild != null) await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_JOIN_GUILD_INFO,pendingGuild);
                            break;
                        }
                        else if (decide)
                        {
                            if (!TryReadTutorialRequest(command,body,NativeMailPackets.ReadId,out var applicationTarget)) break;
                            var resolved = _store.ResolveGuildApplication(activeCharacter.Character,unchecked((int)applicationTarget),command,settings);
                            if (resolved.Joined != null) selectedAuthority.NotifyGuildAdmission(resolved.Joined.Character);
                            outcome = resolved.Reply;
                        }
                        else
                        {
                            if (!TryReadTutorialRequest(command,body,bytes => {
                                var r = new PacketReader(bytes);
                                var data = (Name:r.Dstr(22),Memo:apply ? r.Dstr(25) : null);
                                r.EndWithCipherTail(); return data;
                            },out var application)) break;
                            outcome = _store.ApplyToGuild(activeCharacter.Character,application.Name,application.Memo,out var notification);
                            if(notification is {} notice)
                                selectedAuthority.NotifyGuildApplication(notice.Guild,notice.Officers,activeCharacter.Character.Name);
                        }
                        if (outcome == null) break;
                        if ((apply || decide) && outcome[0] == 1) lastGuildApplication = requestSequence;
                        await Reply(command,outcome);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    {
                        Log($"GUILD_APPLICATION deferred account={account.Id} reason={e.Message}");
                        if (command != CommandType.ENUM_CMDPACKET_JOIN_GUILD_INFO) await Reply(command,[0,2]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_CHECK_GUILD_NAME_DOUBLE:
                case CommandType.ENUM_CMDPACKET_CHECK_GUILD_ADDREASS_DOUBLE:
                    bool isAddress = command == CommandType.ENUM_CMDPACKET_CHECK_GUILD_ADDREASS_DOUBLE;
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body, bytes =>
                        { var r = new PacketReader(bytes); var value = r.Dstr(isAddress ? 12 : 22); r.EndWithCipherTail(); return value; },
                        out var checkedIdentity)) break;
                    byte guildCheck = _store.CheckGuildIdentity(checkedIdentity, isAddress, settings.CharacterNames);
                    if (isAddress) guildAddress = guildCheck == 0 ? checkedIdentity : [];
                    else guildName = guildCheck == 0 ? checkedIdentity : null;
                    await Reply(command, guildCheck == 0 ? [1] : [0,guildCheck]);
                    break;
                case CommandType.ENUM_CMDPACKET_CALL_GUILD_CREATE_RIGHT:
                    if (activeCharacter == null) break;
                    if (activeCharacter.State.GuildId != 0) { await Reply(command,[0,32]); break; }
                    if (guildName == null) { await Reply(command,[0,109]); break; }
                    try
                    {
                        var guildResult = _store.CreateGuild(activeCharacter.Character, guildName, guildAddress, settings);
                        if (guildResult.Owner == null) { await Reply(command,[0,guildResult.Error]); break; }
                        activeCharacter = guildResult.Owner;
                        AttendGuild(activeCharacter);
                        guildName = null; guildAddress = [];
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,InventoryPackets.UpdatedSlot(activeCharacter.State,new(0,0,0)));
                        await Reply(command,[1]);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Minimum(activeCharacter,worldUid,channel,account,visibleValues,CharacterDisplay()));
                        selectedAuthority.PublishCharacterAppearance(activeCharacter, account, channel, visibleValues, CharacterDisplay());
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    { Log($"GUILD_CREATE deferred account={account.Id} reason={e.Message}"); await Reply(command,[0,1]); break; }
                    await SendGuildInfo(activeCharacter);
                    break;
                case CommandType.ENUM_CMDPACKET_CREATE_PRIVATE_STORE:
                    if (activeCharacter == null || dungeonSelectionOpen || tutorialDungeonStarted ||
                        !TryReadTutorialRequest(command, body, PrivateStorePosition.Read, out var storePosition)) break;
                    byte stallError = selectedAuthority.CreatePrivateStore(storePosition, settings, channel, activeCharacter);
                    await Reply(command, stallError == 0 ? [1] : [0, stallError]);
                    break;
                case CommandType.ENUM_CMDPACKET_REMOVE_PRIVATE_STORE:
                    byte closeError = activeCharacter == null ? (byte)21 : selectedAuthority.RemovePrivateStore();
                    await Reply(command, closeError == 0 ? [1] : [0, closeError]);
                    break;
                case CommandType.ENUM_CMDPACKET_COMPLETE_DISPLAY:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen
                        || !TryReadTutorialRequest(command, body, StoreDisplay.Read, out var stallDisplay)) break;
                    try
                    {
                        var displayResult = selectedAuthority.DisplayPrivateStore(stallDisplay, settings);
                        if (displayResult.Character == null) { await Reply(command, [0, displayResult.Error]); break; }
                        activeCharacter = displayResult.Character;
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, WorldPackets.Inventory(activeCharacter.State));
                        await Reply(command, [1,stallDisplay.DollSlot==ushort.MaxValue ? (byte)0 : (byte)1]);
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or IOException)
                    {
                        Log($"PRIVATE_STORE display failed character={activeCharacter.Character.Id} reason={e.Message}");
                        await Reply(command, [0, 17]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ENTER_PRIVATE_STORE:
                    if (activeCharacter != null && !dungeonSelectionOpen && !tutorialDungeonStarted &&
                        TryReadTutorialRequest(command, body, bytes =>
                        { var r = new PacketReader(bytes); ushort uid = r.U16(); r.EndWithCipherTail(); return uid; }, out var merchantUid))
                        await Reply(command, selectedAuthority.VisitStore(merchantUid));
                    break;
                case CommandType.ENUM_CMDPACKET_EXIT_PRIVATE_STORE:
                    await Reply(command, selectedAuthority.ExitStore());
                    break;
                case CommandType.ENUM_CMDPACKET_VERIFY_PRIVATE_STORE_ITEM:
                case CommandType.ENUM_CMDPACKET_BUY_PRIVATE_STORE_ITEM:
                    bool previewStore = command == CommandType.ENUM_CMDPACKET_VERIFY_PRIVATE_STORE_ITEM;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || !previewStore && requestSequence <= lastStorePurchase ||
                        !TryReadTutorialRequest(command, body, bytes =>
                        { var r = new PacketReader(bytes); var buy = (Slot: r.U16(), Count: r.I32()); r.EndWithCipherTail(); return buy; }, out var shopOrder)) break;
                    try
                    {
                        var stallPurchase = selectedAuthority.BuyFromStore(shopOrder.Slot, shopOrder.Count, settings, channel.Environment,
                            _channelSchedule.DayStart(_time.GetUtcNow()), previewStore);
                        if (stallPurchase.Buyer != null) { activeCharacter = stallPurchase.Buyer; lastStorePurchase = requestSequence; }
                        await Reply(command, stallPurchase.Reply);
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or IOException or OverflowException)
                    {
                        Log($"PRIVATE_STORE purchase deferred character={activeCharacter.Character.Id} reason={e.Message}");
                        await Reply(command, [0,17]);
                    }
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
                case CommandType.ENUM_CMDPACKET_RECOVER_STAMINA:
                    if (activeCharacter == null || requestSequence <= lastStaminaPurchase) break;
                    if (tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InPvpRoom)
                    { await Reply(command,[0,99]); break; }
                    try
                    {
                        var recovery = _store.PurchaseStaminaRecovery(activeCharacter.Character, settings);
                        if (recovery.Error != 0) { await Reply(command,[0,recovery.Error]); break; }
                        activeCharacter = recovery.Loaded;
                        lastStaminaPurchase = requestSequence;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_STAMINA,[activeCharacter.State.Stamina]);
                        using var balance = new PacketWriter();
                        balance.Byte(1); balance.I32(activeCharacter.State.Money);
                        await Reply(command,balance.ToArray());
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    {
                        Log($"STAMINA_PURCHASE deferred account={account.Id} reason={e.Message}");
                        await Reply(command,[0,19]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_UPGRADE_GAGE:
                case CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_SUMMON_UNIT:
                    if (!TryReadTutorialRequest(command,body,bytes => {
                        var r = new PacketReader(bytes); r.Bytes(13); byte slot = r.Byte(); r.Bytes(2);
                        var fields = (Slot:slot, Item:r.I32(), Level:r.I32()); r.EndWithCipherTail(); return fields;
                    },out var unitCommand)) break;
                    using (var result = new PacketWriter())
                    {
                        result.Byte(1); result.I32(0);
                        if (command == CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_UPGRADE_GAGE)
                        {
                            int before = altarRun?.GaugeLevel ?? 0;
                            result.I32(altarRun?.UpgradeGauge(requestSequence) ?? 3); result.I32(before); result.I32(altarRun?.GaugeLevel ?? 0);
                        }
                        else
                        {
                            result.I32(altarRun?.Summon(unitCommand.Slot,unitCommand.Item,unitCommand.Level,requestSequence) ?? 3);
                            result.Byte(unitCommand.Slot); result.Zeros(3); result.I32(unitCommand.Item);
                        }
                        result.I32(altarRun?.Gauge ?? 0);
                        await Reply(command,result.ToArray());
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_PAUSE:
                    if (!TryReadTutorialRequest(command,body,bytes => {
                        var r = new PacketReader(bytes); var payload = r.Bytes(14); r.EndWithCipherTail();
                        return payload[13] != 0;
                    },out bool altarPause)) break;
                    bool pausedOk = altarRun?.Pause(altarPause,_time.GetUtcNow().ToUnixTimeMilliseconds()) == true;
                    using (var result = new PacketWriter())
                    {
                        result.Byte(1); result.I32(0); result.I32(pausedOk ? 0 : 1);
                        result.Byte(altarRun?.Paused == true ? (byte)1 : (byte)0); result.Zeros(3);
                        await Reply(command,result.ToArray());
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_GET_ACHIEVEMENT_REWARD:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,bytes =>
                    {
                        var r = new PacketReader(bytes);
                        r.Bytes(16);
                        int id = r.I32();
                        r.EndWithCipherTail();
                        return id;
                    },out int altarAchievementId)) break;
                    using (var response = new PacketWriter())
                    {
                        int claimError;
                        NativeAltarPrize[] prizes = [];
                        try
                        {
                            var claim = _store.ClaimAltarAchievement(activeCharacter.Character,settings,altarAchievementId);
                            claimError = claim.Error;
                            prizes = claim.Prizes;
                            if (claim.Owner != null) activeCharacter = claim.Owner;
                            if (claim.Mail) _worldSessions.PublishMail(account.Id,activeCharacter.Character.Id);
                        }
                        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                        {
                            Log($"ALTAR_ACHIEVEMENT id={altarAchievementId} reason={ex.Message}");
                            claimError = 3;
                        }
                        response.Byte(1); response.I32(0); response.I32(claimError); response.I32(altarAchievementId);
                        response.I32(prizes.Length);
                        foreach (var prize in prizes)
                        {
                            response.I32(prize.EventOnly ? 1 : 0); response.I32(prize.Item); response.I32(prize.Count);
                        }
                        await Reply(command,response.ToArray());
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_SET_SLOT:
                case CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_EXCHANGE_SLOT:
                case CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_BUY_ITEM:
                case CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_RESET_STAR:
                    if(activeCharacter==null || requestSequence<=lastAltarShopSequence) break;
                    var shopTime=_time.GetUtcNow();
                    var openShop=settings.Schedules.Active(shopTime,id=>_store.IsScheduleEventActive(id,shopTime.ToUnixTimeSeconds())).ContainsKey(new(4,10));
                    if(command is CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_SET_SLOT or CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_EXCHANGE_SLOT)
                    {
                        bool exchange=command==CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_EXCHANGE_SLOT;
                        if(!TryReadTutorialRequest(command,body,bytes=>AltarSlotEdit.Read(bytes,exchange),out var edit)) break;
                        if(!openShop) { await Reply(command,edit.Reply(1)); break; }
                        try
                        {
                            var updated=_store.EditAltarSlots(activeCharacter.Character,settings,edit);
                            if(updated.Owner!=null) { activeCharacter=updated.Owner; lastAltarShopSequence=requestSequence; }
                            await Reply(command,edit.Reply(updated.Error));
                        }
                        catch(Exception ex) when(ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
                        { Log($"ALTAR_SLOT reason={ex.Message}"); await Reply(command,edit.Reply(3)); }
                    }
                    else if(command==CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_BUY_ITEM)
                    {
                        if(!TryReadTutorialRequest(command,body,AltarUpgradeRequest.Read,out var order)) break;
                        if(!openShop) { await Reply(command,order.Reply(1)); break; }
                        try
                        {
                            var bought=_store.BuyAltarUpgrade(activeCharacter.Character,settings,order);
                            if(bought.Owner!=null) { activeCharacter=bought.Owner; lastAltarShopSequence=requestSequence; }
                            await Reply(command,bought.Reply);
                        }
                        catch(Exception ex) when(ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                        { Log($"ALTAR_BUY reason={ex.Message}"); await Reply(command,order.Reply(3)); }
                    }
                    else
                    {
                        if(!TryReadTutorialRequest(command,body,bytes=>
                        { var r=new PacketReader(bytes); r.Bytes(16); int kind=r.I32(); r.EndWithCipherTail(); return kind; },out var resetMode)) break;
                        int resetError=1;
                        if(openShop)
                        {
                            try
                            {
                                var reset=_store.ResetAltarStars(activeCharacter.Character,settings,resetMode);
                                resetError=reset.Error;
                                if(reset.Owner!=null)
                                {
                                    activeCharacter=reset.Owner; lastAltarShopSequence=requestSequence;
                                    await SendInventorySource(activeCharacter.State,0,0);
                                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ADVANCE_ALTAR_UPDATE_RIDABLE,
                                        activeCharacter.State.Altar!.UpdatedProfile());
                                }
                            }
                            catch(Exception ex) when(ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                            { resetError=2; Log($"ALTAR_RESET reason={ex.Message}"); }
                        }
                        using var w=new PacketWriter(); w.Byte(1); w.I32(0); w.I32(resetError); w.I32(0);
                        await Reply(command,w.ToArray());
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ADVANCE_ALTAR_START_GAME:
                    var altarNow = _time.GetUtcNow();
                    var openActivities = settings.Schedules.Active(altarNow, eventId => _store.IsScheduleEventActive(eventId,altarNow.ToUnixTimeSeconds()));
                    int altarError = 0;
                    if (!openActivities.ContainsKey(new(4,10))) altarError = 1;
                    else if (activeCharacter == null || dungeonSelectionOpen || tutorialDungeonStarted || selectedAuthority.InPvpRoom) altarError = 3;
                    else if (activeCharacter.Character.Level < 50) altarError = 4;
                    else if (_store.MercenaryRoster(account.Id,settings.PvpChannels.MinimumMercenaryLevel)
                        .Any(m => m.Character == activeCharacter.Character.Id && m.End > altarNow.ToUnixTimeSeconds()) ||
                        selectedAuthority.BusyPrivateStore) altarError = 3;
                    else if (selectedAuthority.InTrade) altarError = 2;
                    else if (selectedAuthority.HasDisjointStore || selectedAuthority.HasTownParty || channel.IsPvp) altarError = 3;
                    if (altarError != 0) { await Reply(command,AltarRidable.Entry(altarError)); break; }
                    try
                    {
                        activeCharacter = _store.EnterAltar(activeCharacter!.Character,settings,_channelSchedule.DayStart(altarNow));
                        var state = activeCharacter.State;
                        byte[] profile = AltarRidable.Entry(0,state.Altar);
                        altarOpen = dungeonSelectionOpen = true;
                        selectedAuthority.UpdateLocation(state.Village,state.Area,true,false);
                        using var area = new PacketWriter();
                        area.U16(worldUid); area.Byte((byte)state.Village); area.Byte(255);
                        area.U16((ushort)state.X); area.U16((ushort)state.Y); area.Byte(state.Direction); area.Byte(visibleValues);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USER_AREA,area.ToArray());
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE,[1,(byte)worldUid,(byte)(worldUid >> 8),1]);
                        selectedAuthority.PublishAltarEntryState();
                        await Reply(command,profile);
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
                    { Log($"ALTAR_ENTRY deferred account={account.Id} reason={e.Message}"); await Reply(command,AltarRidable.Entry(3)); }
                    break;
                case CommandType.ENUM_CMDPACKET_ENCHANT_3RD_CHRONICLE_ITEM:
                    if(activeCharacter==null || selectedAuthority.InTrade || tutorialDungeonStarted || dungeonSelectionOpen ||
                        requestSequence<=lastChronicle || !TryReadTutorialRequest(command,body,ChronicleRequest.Read,out var spirit)) break;
                    var enchant=_store.EnchantChronicle(activeCharacter.Character,spirit,settings,
                        gameMasterMode && _store.GameMasterLevel(account.Id) is >0 ? gmChronicle : null);
                    activeCharacter=enchant.Owner;
                    if(enchant.Error==0)
                    {
                        lastChronicle=requestSequence;
                        await SendInventorySource(activeCharacter.State,0,(short)spirit.TargetSlot);
                    }
                    await Reply(command,enchant.Body);
                    break;
                case CommandType.ENUM_CMDPACKET_UPGRADE_CHRONICLE:
                    if (activeCharacter==null || selectedAuthority.InTrade || requestSequence<=lastChronicle ||
                        !TryReadTutorialRequest(command,body,ChronicleRequest.Read,out var chronicle)) break;
                    try
                    {
                        var converted=_store.UpgradeChronicle(activeCharacter.Character,chronicle,settings);
                        if(converted.Owner!=null)
                        {
                            activeCharacter=converted.Owner;
                            lastChronicle=requestSequence;
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State,new(0,chronicle.TargetSlot,0)));
                        }
                        await Reply(command,converted.Reply);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"UPGRADE_CHRONICLE account={account.Id} reason={ex.Message}"); await Reply(command,[0,174]); }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_LIMIT_CUBE:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InPvpRoom ||
                        requestSequence <= lastLimitCube || !TryReadTutorialRequest(command,body,LimitCubeRequest.Read,out var cubeRequest)) break;
                    try
                    {
                        var conversion = _store.UseLimitCube(activeCharacter.Character,settings,cubeRequest);
                        if (conversion.Owner == null) { await Reply(command,[0,conversion.Error]); break; }
                        lastLimitCube = requestSequence;
                        activeCharacter = conversion.Owner;
                        foreach (int slot in conversion.Slots!) await SendInventorySource(activeCharacter.State,0,checked((short)slot));
                        using var receipt = new PacketWriter();
                        receipt.Byte(1); receipt.I32(conversion.Item); receipt.U16((ushort)conversion.Count);
                        await Reply(command,receipt.ToArray());
                    }
                    catch (Exception e) when (e is InvalidDataException or OverflowException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"LIMIT_CUBE deferred account={account.Id} reason={e.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_RANDOMBOX_ITEM:
                    if (activeCharacter==null || selectedAuthority.InTrade || requestSequence<=lastLottery ||
                        !TryReadTutorialRequest(command,body,bytes=>{
                            var reader=new PacketReader(bytes);
                            var slots=(Box:reader.U16(),Key:reader.U16());
                            reader.EndWithCipherTail(); return slots;
                        },out var boxSlots)) { await Reply(command,[0,17]); break; }
                    try
                    {
                        var openedBox=_store.OpenMultiBox(activeCharacter.Character,settings,boxSlots.Box,boxSlots.Key);
                        if (openedBox.Owner==null) { await Reply(command,[0,openedBox.Error]); break; }
                        lastLottery=requestSequence;
                        var beforeBox=activeCharacter;
                        activeCharacter=openedBox.Owner;
                        await SendActivatedContracts(openedBox.ActivatedContracts,beforeBox);
                        await Reply(command,openedBox.Packet!);
                        foreach(var resultText in openedBox.MailResults)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_MESSAGE,resultText);
                        foreach (var item in openedBox.BoxChanges)
                        {
                            if (item.Location=="creature")
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,WorldPackets.CreatureFeedList(activeCharacter.State,item.Slot));
                            else await SendInventorySource(activeCharacter.State,0,item.Slot==-1 ? (short)1 : (short)item.Slot);
                        }
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"MULTIBOX slot={boxSlots.Box} reason={ex.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_LOTTERY_ITEM:
                    if (activeCharacter == null || requestSequence <= lastLottery) break;
                    if (selectedAuthority.InTrade) { await Reply(command,[0,218]); break; }
                    if (!TryReadTutorialRequest(command,body,NativePvpRoomPackets.ReadUid,out var potSlot)) break;
                    try
                    {
                        var lottery=_store.OpenLotteryPot(activeCharacter.Character,settings,potSlot,worldUid);
                        if (lottery.Owner==null) { await Reply(command,[0,lottery.Error]); break; }
                        lastLottery=requestSequence; activeCharacter=lottery.Owner;
                        if (lottery.Charged) await SendInventorySource(activeCharacter.State,0,0);
                        await Reply(command,lottery.Packet!);
                        if (lottery.Broadcast!=null) selectedAuthority.BroadcastLottery(lottery.Broadcast);
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    { Log($"LOTTERY deferred account={account.Id} reason={e.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_OPEN_CERAPACKAGE:
                    if (activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade ||
                        selectedAuthority.InPvpRoom || selectedAuthority.InWarRoom) { await Reply(command,[0,19]); break; }
                    if (requestSequence<=lastBooster) { await Reply(command,[0,1]); break; }
                    if (!TryReadTutorialRequest(command,body,bytes=>{
                        var r=new PacketReader(bytes); ushort slot=r.U16(); byte count=r.Byte();
                        if(count>35) throw new InvalidDataException("商城礼包选项过多。");
                        var options=new NativeCeraOption[count];
                        for(int i=0;i<count;i++) options[i]=new(r.U32(),r.Byte());
                        r.EndWithCipherTail(); return (Slot:slot, Choices:options);
                    },out var parcel)) break;
                    try
                    {
                        var opened=_store.OpenCeraPackage(activeCharacter.Character,settings,parcel.Slot,parcel.Choices);
                        if(opened.Owner==null) { await Reply(command,[0,opened.Error]); break; }
                        var before=activeCharacter;
                        activeCharacter=opened.Owner; lastBooster=requestSequence;
                        foreach(int changed in opened.Slots!) await SendInventorySource(activeCharacter.State,0,checked((short)changed));
                        if(activeCharacter.State.Items.Count(i=>i.Location=="avatar")!=before.State.Items.Count(i=>i.Location=="avatar"))
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.AvatarList(activeCharacter.State));
                        if(opened.Mail) _worldSessions.PublishMail(account.Id,activeCharacter.Character.Id);
                        await SendActivatedContracts(opened.ActivatedContracts,before);
                        await Reply(command,opened.Reply!);
                    }
                    catch(Exception e) when(e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"OPEN_CERAPACKAGE reason={e.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_BOOSTER_ITEM:
                    if (activeCharacter == null || requestSequence <= lastBooster) break;
                    if (selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore) { await Reply(command,[0,19]); break; }
                    if (!TryReadTutorialRequest(command,body,bytes => new PacketReader(bytes).U16(),out ushort boxSlot)) break;
                    try
                    {
                        var opened = _store.OpenBooster(activeCharacter.Character, settings, boxSlot,
                            !tutorialDungeonStarted && !dungeonSelectionOpen && !selectedAuthority.InPvpRoom && !selectedAuthority.InWarRoom,
                            sessionOnlyCoolTimes,body);
                        if (opened.Owner == null) { await Reply(command,[0,opened.Error]); break; }
                        lastBooster = requestSequence;
                        int previousAvatarCount=activeCharacter.State.Items.Count(i=>i.Location=="avatar");
                        var before=activeCharacter;
                        activeCharacter = opened.Owner;
                        await SendActivatedContracts(opened.ActivatedContracts,before);
                        await Reply(command,opened.Reply!);
                        foreach (int petSlot in opened.CreatureSlots)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                WorldPackets.CreatureFeedList(activeCharacter.State,petSlot));
                        if(activeCharacter.State.Items.Count(i=>i.Location=="avatar")!=previousAvatarCount)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.AvatarList(activeCharacter.State));
                        if (opened.SessionCooldown is { } boxCooldown) sessionOnlyCoolTimes[boxCooldown.ItemId] = boxCooldown.ExpireUtcSecond;
                        foreach (int changed in opened.Slots!) await SendInventorySource(activeCharacter.State,0,checked((short)changed));
                        if (opened.Mail) _worldSessions.PublishMail(account.Id,activeCharacter.Character.Id);
                    }
                    catch (Exception e) when (e is InvalidDataException or OverflowException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        Log($"BOOSTER unavailable account={account.Id} slot={boxSlot} reason={e.Message}");
                        await Reply(command,[0,17]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ONEDAY_LETHE:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen ||
                        selectedAuthority.InPvpRoom || selectedAuthority.InWarRoom || selectedAuthority.InTrade ||
                        channel.IsPvp && !channel.IsPvpSkillTreeChannel)
                    { await Reply(command,[0,1]); break; }
                    if (!TryReadTutorialRequest(command,body,bytes =>
                    {
                        var reader = new PacketReader(bytes);
                        byte request = reader.Byte();
                        reader.EndWithCipherTail();
                        if (request != 1) throw new InvalidDataException("遗忘契约技能重置标志无效。");
                        return request;
                    },out _)) break;
                    try
                    {
                        var reset = _store.ResetLetheSkills(activeCharacter.Character,settings);
                        if (reset.Owner == null) { await Reply(command,[0,reset.Error]); break; }
                        activeCharacter=reset.Owner;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO,
                            WorldPackets.Skills(activeCharacter,settings.Skills));
                        await Reply(command,[1]);
                    }
                    catch(Exception letheError) when(letheError is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        Log($"LETHE_RESET unavailable account={account.Id} reason={letheError.Message}");
                        await Reply(command,[0,1]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_JUMPING_CHAR_TICKET:
                    if(!TryReadTutorialRequest(command,body,JumpingTicketRequest.Read,out var jump)) break;
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp ||
                        selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore || requestSequence<=lastStatusItemSequence)
                    { await Reply(command,[0,19]);break; }
                    var beforeJump=activeCharacter;
                    try
                    {
                        var used=_store.UseJumpingTicket(beforeJump.Character,settings,jump);
                        if(used.Owner==null) { await Reply(command,[0,used.Error]);break; }
                        activeCharacter=used.Owner;
                    }
                    catch(Exception e) when(e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    {
                        Log($"JUMP_TICKET failed type={jump.Kind} slot={jump.Slot} reason={e.Message}");
                        await Reply(command,[0,19]);break;
                    }
                    lastStatusItemSequence=requestSequence;
                    await SendInventorySource(activeCharacter.State,0,(short)jump.Slot);
                    await SendItemLevelUp(beforeJump,activeCharacter,true);
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(0,settings,channel));
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(1,settings,channel));
                    selectedAuthority.PublishCharacterAppearance(activeCharacter,account,channel,visibleValues,CharacterDisplay());
                    await Reply(command,[1]);
                    break;
                case CommandType.ENUM_CMDPACKET_INCREASE_STATUS:
                case CommandType.ENUM_CMDPACKET_REQUEST_EVENT_SERVER_LEVEL_UP:
                    if (activeCharacter == null || requestSequence <= lastStatusItemSequence) break;
                    bool ticketRequest=command==CommandType.ENUM_CMDPACKET_REQUEST_EVENT_SERVER_LEVEL_UP;
                    byte? ticketSpace=null;
                    if (!TryReadTutorialRequest(command, body, payload =>
                    {
                        var reader = new PacketReader(payload); short slot = unchecked((short)reader.U16());
                        if(ticketRequest) ticketSpace=reader.Byte();
                        reader.EndWithCipherTail(); return slot;
                    }, out short statusSlot)) break;
                    if(ticketRequest && (tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp ||
                        selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore))
                    { await Reply(command,[0,23]);break; }
                    if(ticketSpace is not (null or 0)) { await Reply(command,[0,17]);break; }
                    try
                    {
                        var beforeUse = activeCharacter;
                        var used = _store.UseStatusItem(account.Id, activeCharacter.Character.Id, settings,
                            activeCharacter.Character.Job, statusSlot, channel.IsPvpSkillTreeChannel,
                            ticketRequest ? IsSeriaRoom(activeCharacter.State.Village,activeCharacter.State.Area) ? 4 : 1 : null);
                        if (used.Error != 0) { await Reply(command, [0, used.Error]); break; }
                        if (used.Status is not byte status) break;
                        lastStatusItemSequence = requestSequence;
                        activeCharacter = used.Owner;
                        if (used.AvatarCoins is uint balance)
                            await Reply(CommandType.ENUM_CMDPACKET_AVATAR_COIN_COUNT, LobbyPackets.AvatarCoinResult(balance));
                        if (activeCharacter.Character.Level != beforeUse.Character.Level)
                            await SendItemLevelUp(beforeUse,activeCharacter,false);
                        using var completed = new PacketWriter();
                        completed.Byte(1); completed.U16((ushort)statusSlot); completed.Byte(ticketSpace ?? status);
                        completed.I32(used.Value); completed.U16(used.SpGain); completed.U16(used.SfpGain);
                        await Reply(command, completed.ToArray());
                        if (tutorialDungeonStarted && status == 25)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, SelectedUserInfo(1, settings, channel));
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        await Reply(command, [0, 17]);
                        Log($"STATUS_ITEM unavailable account={account.Id} slot={statusSlot} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_STACKABLE:
                case CommandType.ENUM_CMDPACKET_USE_STACKABLE_ACTION:
                    if (!TryReadTutorialRequest<NativeStackableUseRequest>(command,body,
                        command==CommandType.ENUM_CMDPACKET_USE_STACKABLE ? StackableUsePackets.Read : StackableUsePackets.ReadAction,
                        out var stackableRequest)) break;
                    if (activeCharacter == null)
                    {
                        await Reply(command, StackableUsePackets.Result(stackableRequest, 19));
                        break;
                    }
                    await UseSelectedStackable(activeCharacter,stackableRequest,requestSequence);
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
                case CommandType.ENUM_CMDPACKET_REQUEST_CHARAC_SKILL_INFO:
                case CommandType.ENUM_CMDPACKET_SELECT_STRIKER:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen) break;
                    bool chooseStriker = command == CommandType.ENUM_CMDPACKET_SELECT_STRIKER;
                    if (!TryReadTutorialRequest(command, body, bytes =>
                    {
                        var reader = new PacketReader(bytes);
                        byte slot = reader.Byte(), skill = chooseStriker ? reader.Byte() : (byte)0;
                        reader.EndWithCipherTail();
                        return (Slot: slot, Skill: skill);
                    }, out var strikerRequest)) break;
                    if (strikerRequest.Slot >= roster.Count) { await Reply(command, [0,57]); break; }
                    try
                    {
                        var candidate = roster[strikerRequest.Slot];
                        if (!chooseStriker)
                        {
                            var partner = _store.LoadCharacter(account.Id,candidate.Id,settings.Templates[candidate.Job],settings.Archive);
                            if (partner.Character.Level < settings.Strikers.MinimumLevel) { await Reply(command,[0,14]); break; }
                            await Reply(command,WorldPackets.StrikerSkills(strikerRequest.Slot,partner));
                            inspectedStrikerSkills.Add(candidate.Id);
                        }
                        else
                        {
                            var selection = _store.SelectStriker(activeCharacter.Character,candidate,strikerRequest.Skill,
                                inspectedStrikerSkills.Contains(candidate.Id),settings);
                            if (selection.Error != 0) { await Reply(command,[0,selection.Error]); break; }
                            if (selection.Partner != null)
                            {
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TAG_CHARACTER_INFO,
                                    WorldPackets.Strikers([(worldUid,selection.Partner)],CharacterDisplay(),settings));
                                await Reply(command,[1]);
                            }
                        }
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"STRIKER account={account.Id} reason={ex.Message}"); await Reply(command,[0,21]); }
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
                case CommandType.ENUM_CMDPACKET_CONNECT_LINK_CHARAC:
                case CommandType.ENUM_CMDPACKET_DISCONNECT_LINK_CHARAC:
                    bool connectLink = command == CommandType.ENUM_CMDPACKET_CONNECT_LINK_CHARAC;
                    if (activeCharacter != null || requestSequence <= lastCharacterLink)
                    { await Reply(command, [0, 1]); break; }
                    if (!TryReadTutorialRequest(command, body, bytes => CharacterLinkRequest.Read(bytes, connectLink), out var linkRequest)) break;
                    bool linked;
                    try { linked = _store.SetCharacterLink(account.Id, roster, linkRequest, connectLink, settings.CharacterLinks); }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"CHARAC_LINK account={account.Id} reason={ex.Message}"); linked = false; }
                    if (linked) lastCharacterLink = requestSequence;
                    await Reply(command, linked ? [1] : [0, 1]);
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
                case CommandType.ENUM_CMDPACKET_ITEM_DICTIONARY:
                    await Reply(command, activeCharacter == null ? [0, 1] : [1]);
                    break;
                case CommandType.ENUM_CMDPACKET_MERCENARY_INFO:
                    await Reply(command, LobbyPackets.Mercenary(CurrentManage(),
                        _store.MercenaryRoster(account.Id,settings.PvpChannels.MinimumMercenaryLevel),_time.GetUtcNow().ToUnixTimeSeconds())); break;
                case CommandType.ENUM_CMDPACKET_FATIGUE_ACCELERATION_STATE_CHANGE:
                    if (activeCharacter == null) break;
                    if (tutorialDungeonStarted || dungeonSelectionOpen) { await Reply(command,[0,19]); break; }
                    if (!TryReadTutorialRequest(command,body,InventoryPackets.ReadSortSpace,out var enableAcceleration) || enableAcceleration>1)
                    { await Reply(command,[0,1]); break; }
                    var toggle = _store.ToggleAcceleration(activeCharacter.Character,settings,enableAcceleration==1);
                    if (toggle.Error!=0) { await Reply(command,[0,toggle.Error]); break; }
                    activeCharacter=toggle.Owner;
                    await Reply(command,[1]);
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE,settings.Acceleration.Packet(activeCharacter.State));
                    break;
                case CommandType.ENUM_CMDPACKET_MERCENARY_COMPETITION:
                case CommandType.ENUM_CMDPACKET_MERCENARY_RETURN:
                    if(activeCharacter==null || dungeonSelectionOpen || tutorialDungeonStarted || requestSequence<=lastMercenaryChange) break;
                    bool dispatchMercenary=command==CommandType.ENUM_CMDPACKET_MERCENARY_COMPETITION;
                    if(!TryReadTutorialRequest(command,body,bytes=>
                    {
                        var r=new PacketReader(bytes);
                        byte reason=dispatchMercenary ? (byte)0 : r.Byte();
                        int target=r.I32(); byte area=dispatchMercenary ? r.Byte() : (byte)0;
                        byte period=dispatchMercenary ? r.Byte() : (byte)0; r.EndWithCipherTail();
                        return (Target:target,Area:area,Period:period,Reason:reason);
                    },out var mercenary)) break;
                    if(dispatchMercenary && mercenary.Target==activeCharacter.Character.Id && selectedAuthority.HasTownParty) break;
                    try
                    {
                        var operation=_store.ChangeMercenary(account.Id,mercenary.Target,settings,dispatchMercenary ? (mercenary.Area,mercenary.Period) : null);
                        using var receipt=new PacketWriter();
                        receipt.Byte(operation.Accepted ? (byte)1 : (byte)0);
                        if(dispatchMercenary)
                        {
                            if(operation.Accepted){receipt.I32(mercenary.Target);receipt.Byte(mercenary.Area);receipt.Byte(mercenary.Period);}
                            else receipt.Byte(21);
                        }
                        else
                        {
                            receipt.Byte(mercenary.Reason); receipt.I32(mercenary.Target); receipt.I32(operation.Return.Base);
                            receipt.I32(operation.Return.Extra); receipt.Byte(operation.Return.Item ? (byte)1 : (byte)0);
                        }
                        if(operation.Accepted || operation.Return.Applied) lastMercenaryChange=requestSequence;
                        await Reply(command,receipt.ToArray());
                    }
                    catch(Exception ex) when(ex is InvalidDataException or IOException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"MERCENARY deferred target={mercenary.Target} reason={ex.Message}"); }
                    break;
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
                case CommandType.ENUM_CMDPACKET_BLUE_MARBLE:
                    if(activeCharacter!=null && TryReadTutorialRequest(command,body,NativePvpRoomPackets.ReadChoice,out var boardAction))
                    {
                        try
                        {
                            if (!selectedAuthority.MarbleAction(boardAction)) break;
                            await Reply(command,[1]);
                            if (boardAction is 4 or 7) activeCharacter=_store.LoadCharacter(account.Id,activeCharacter.Character.Id,
                                settings.Templates[activeCharacter.Character.Job],settings.Archive);
                            if(boardAction==5 && tutorialRun?.Scene.MarbleDungeon==true) await ReturnToTown("marble-board");
                        }
                        catch(Exception e) when(e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                        { Log($"BLUE_MARBLE action={boardAction} reason={e.Message}"); await Reply(command,[0,19]); }
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ENTER_WARROOM:
                    if (activeCharacter == null || channel.IsPvp || dungeonSelectionOpen || tutorialDungeonStarted) break;
                    if (!TryReadTutorialRequest(command,body,bytes => {
                        var r = new PacketReader(bytes); ushort index = r.U16(); r.EndWithCipherTail(); return index;
                    },out var warIndex)) break;
                    var warState = activeCharacter.State;
                    var warPlayer = new NativePvpParticipant(worldUid, account.Id, peerNetwork, warState.Stamina,
                        checked((byte)warState.Village),checked((ushort)warState.X),checked((ushort)warState.Y),
                        warState.Direction,visibleValues,SelectedUserInfo(1,settings,channel));
                    byte warError = selectedAuthority.JoinWarRoom(warIndex,settingsLease,activeCharacter,warPlayer);
                    if (warError != 0) await Reply(command,[0,warError]);
                    break;
                case CommandType.ENUM_CMDPACKET_SET_WARROOM_SEAT_STATE:
                    if (TryReadTutorialRequest(command,body,bytes => {
                        var r = new PacketReader(bytes); var seat = (Slot:r.Byte(),State:r.Byte()); r.EndWithCipherTail(); return seat;
                    },out var warSeat)) selectedAuthority.SetWarSeat(warSeat.Slot,warSeat.State);
                    break;
                case CommandType.ENUM_CMDPACKET_DIE_WARROOM_CHARACTER:
                    if(!TryReadTutorialRequest(command,body,InventoryPackets.ReadSortSpace,out var killerSeat)) break;
                    byte warDeath=killerSeat is >5 and not 255 ? (byte)1 : selectedAuthority.WarDeath(killerSeat,requestSequence);
                    if(warDeath!=0) await Reply(command,[0,warDeath]);
                    break;
                case CommandType.ENUM_CMDPACKET_WARROOM_WP_PER_MONSTER:
                    if(selectedAuthority.InWarRoom && TryReadTutorialRequest(command,body,bytes=>{
                        var r=new PacketReader(bytes); var hit=(Monster:r.I32(),Hp:r.I32(),Target:r.U16());
                        _=r.U16();r.EndWithCipherTail();return hit;
                    },out var warHit)) selectedAuthority.ReportWarHit(warHit.Monster,warHit.Hp,warHit.Target);
                    break;
                case CommandType.ENUM_CMDPACKET_QUICK_JOIN_ROOM when body.Length>0 && body[0]==2:
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen)
                    { await Reply(command,[0,23]);break; }
                    if(!TryReadTutorialRequest(command,body,NativePvpRoomPackets.ReadChoice,out _)) break;
                    var boardError=selectedAuthority.JoinMarble(activeCharacter,settingsLease,visibleValues);
                    if(boardError!=0) await Reply(command,[0,boardError]);
                    break;
                case CommandType.ENUM_CMDPACKET_SELECT_ITEM:
                    if(activeCharacter==null || channel.Environment is not (15 or 16) || selectedAuthority.InTrade ||
                        selectedAuthority.InPvpRoom || selectedAuthority.BusyPrivateStore || tutorialDungeonStarted || dungeonSelectionOpen)
                    { await Reply(command,[0,19]);break; }
                    if(!TryReadTutorialRequest(command,body,bytes=>{
                        var r=new PacketReader(bytes);var indexes=r.Bytes(r.Byte());r.EndWithCipherTail();return indexes;
                    },out var fairChoices)) break;
                    if(fairOffer is not { } offerStamp || requestSequence<=offerStamp.Sequence)
                    { await Reply(command,[0,7]);break; }
                    if(offerStamp.Role!=activeCharacter.Character.Id || offerStamp.Grade!=activeCharacter.Character.PvpRecord.Grade ||
                        offerStamp.Generation!=settings.Generation)
                    {
                        await Reply(command,[0,7]);await OfferFairEquipment(activeCharacter,requestSequence);break;
                    }
                    try
                    {
                        var equipment=_store.SelectFairEquipment(activeCharacter.Character,settings,fairChoices);
                        if(equipment.Owner==null) { await Reply(command,[0,equipment.Error]);break; }
                        activeCharacter=equipment.Owner;fairOffer=null;
                        foreach(int slot in equipment.Slots) await SendInventorySource(activeCharacter.State,0,checked((short)slot));
                        await Reply(command,[1]);
                    }
                    catch(Microsoft.Data.Sqlite.SqliteException ex)
                    { Log($"FAIR_EQUIPMENT CMD403 sqlite={ex.SqliteErrorCode}");await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_QUICK_JOIN_ROOM:
                case CommandType.ENUM_CMDPACKET_MAKE_PVP_ROOM:
                case CommandType.ENUM_CMDPACKET_ENTER_PVP_ROOM:
                    if (activeCharacter == null || !channel.IsPvp || channel.Environment is 9 or 10 or 14 or 15 ||
                        tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade || selectedAuthority.InPvpRoom)
                    { await Reply(command,[0,19]); break; }
                    if (selectedAuthority.BusyPrivateStore) { await Reply(command,[0,60]); break; }
                    if(requestSequence<=lastPvpRoomChange) break;
                    byte fairRoomError=FairRoomError(activeCharacter);
                    if(fairRoomError!=0) {await Reply(command,[0,fairRoomError]);break;}
                    var manualMember = selectedAuthority.MatchingMember();
                    var manualState = ChannelView(activeCharacter).State;
                    var manualPlayer = new NativePvpParticipant(worldUid, account.Id, peerNetwork, manualState.Stamina,
                        checked((byte)manualState.Village), checked((ushort)manualState.X), checked((ushort)manualState.Y),
                        manualState.Direction, visibleValues, SelectedUserInfo(1, settings, channel))
                        { CharacterId = activeCharacter.Character.Id, Grade = activeCharacter.Character.PvpRecord.Grade };
                    byte manualError;
                    if(command==CommandType.ENUM_CMDPACKET_QUICK_JOIN_ROOM)
                    {
                        if(!TryReadTutorialRequest(command,body,NativePvpRoomPackets.ReadChoice,out var kind)) break;
                        if(kind>2) break;
                          manualError=kind==0 ? selectedAuthority.QuickJoin(manualPlayer,NativePvpBattleRules.For(settings,channel)) : (byte)4;
                    }
                    else if (command == CommandType.ENUM_CMDPACKET_MAKE_PVP_ROOM)
                    {
                        if (!TryReadTutorialRequest(command, body, NativePvpRoomPackets.ReadCreate, out var roomOptions)) break;
                        manualError = _store.HasRestrictedPartyTitle(roomOptions.Title) ? (byte)159 :
                            selectedAuthority.Matching.CreateManualRoom(manualMember, manualPlayer, roomOptions,
                                NativePvpBattleRules.For(settings, channel));
                    }
                    else
                    {
                        if (!TryReadTutorialRequest(command, body, NativePvpRoomPackets.ReadJoin, out var joinRoom)) break;
                        manualError = manualState.Village == 7 ? (byte)19 :
                            selectedAuthority.Matching.JoinManualRoom(manualMember, manualPlayer, joinRoom.Index, joinRoom.Password);
                    }
                    if (manualError != 0) await Reply(command, [0,manualError]);
                    else { lastPvpRoomChange=requestSequence; if(selectedAuthority.HasTownParty) selectedAuthority.LeaveParty(); }
                    break;
                case CommandType.ENUM_CMDPACKET_INTEGRATE_MATCHING_DIRECT_COMPLETE:
                    if (activeCharacter != null && TryReadTutorialRequest(command, body, NativeMailPackets.ReadId, out var matchToken))
                    {
                        var state = ChannelView(activeCharacter).State;
                        var participant = new NativePvpParticipant(worldUid, account.Id, peerNetwork, state.Stamina,
                            checked((byte)state.Village), checked((ushort)state.X), checked((ushort)state.Y), state.Direction,
                            visibleValues, SelectedUserInfo(1, settings, channel))
                            { CharacterId = activeCharacter.Character.Id, Grade = activeCharacter.Character.PvpRecord.Grade };
                        selectedAuthority.Matching.Confirm(selectedAuthority.MatchingMember().Selection, matchToken, participant);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SET_PVP_TEAM_MODE:
                    if(activeCharacter!=null && selectedAuthority.InPvpRoom &&
                        TryReadTutorialRequest(command,body,NativePvpRoomPackets.ReadChoice,out var newMode))
                    {
                        var arenaRules=NativePvpBattleRules.For(settings,channel);
                        byte modeError=selectedAuthority.Matching.ChangeManualMode(selectedAuthority.MatchingMember().Selection,newMode,arenaRules.Maps);
                        if(modeError!=0) await Reply(command,[0,modeError]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SET_PVP_MAP_INDEX:
                    if(activeCharacter!=null && selectedAuthority.InPvpRoom && TryReadTutorialRequest(command,body,bytes=>
                    {
                        var r=new PacketReader(bytes); ushort index=r.U16(); r.EndWithCipherTail(); return index;
                    },out var requestedMap))
                    {
                        var arenaRules=NativePvpBattleRules.For(settings,channel);
                        byte mapError=selectedAuthority.Matching.ChangeManualMap(selectedAuthority.MatchingMember().Selection,requestedMap,arenaRules.Maps);
                        if(mapError!=0) await Reply(command,[0,mapError,0,0,0]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SET_PVP_SEAT_STATE:
                    if(activeCharacter!=null && selectedAuthority.InPvpRoom && !(requestSequence<=lastPvpRoomChange) && TryReadTutorialRequest(command,body,bytes=>
                    {
                        var r=new PacketReader(bytes); var value=(Seat:r.Byte(),State:r.Byte()); r.EndWithCipherTail(); return value;
                    },out var seatChange))
                    {
                        byte seatError=selectedAuthority.Matching.SetManualSeat(selectedAuthority.MatchingMember().Selection,seatChange.Seat,seatChange.State);
                        if(seatError==0) lastPvpRoomChange=requestSequence;
                        if(seatError!=0) await Reply(command,[0,seatError]);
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
                case CommandType.ENUM_CMDPACKET_PVP_REQUEST_FIGHT:
                    if (activeCharacter != null && selectedAuthority.InPvpRoom)
                        selectedAuthority.Matching.RequestRelayFight(selectedAuthority.MatchingMember().Selection);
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
                    if (modeRules == null || channel.Environment is not (8 or 13 or 16) || dungeonSelectionOpen || tutorialDungeonStarted)
                    { await Reply(command, [0, 19]); break; }
                    byte fairMatchError=FairRoomError(activeCharacter);
                    if(fairMatchError!=0) {await Reply(command,[0,fairMatchError]);break;}
                    if (command == CommandType.ENUM_CMDPACKET_INTEGRATED_MATCHING_MODE_CHANGE)
                        matcher.ChangeMode(member, matchRequest.Mode, modeRules, NativePvpBattleRules.For(settings, channel));
                    else
                    {
                        byte matchingError = matcher.Request(member, matchRequest.Mode, modeRules, NativePvpBattleRules.For(settings, channel));
                        await Reply(command, matchingError == 0 ? NativeMatchingPackets.Accepted(matchRequest) : [0, matchingError]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_PVP_CHANNEL_INFO:
                    selectedAuthority.SetDisguise(null);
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
                        foreach (var schoolChannel in settings.Channels.Where(c => c.ServerGroup == channel.ServerGroup
                            && c.Environment == 9).OrderBy(c => c.ChannelId))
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
                    // The gold auction service's onAUCTION_MY_AUCTION_HISTORY_GA returns without sending a packet.
                    break;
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
                    if(error==0 && job==NativeComboSkills.Job) initializeCombos=true;
                    await Reply(command, error == 0 ? [1] : [0, error]);
                    if (error == 0) { Log($"CREATE uid={account.Id} job={job} committed=true"); await Roster(); }
                    break;
                case CommandType.ENUM_CMDPACKET_SELECT_COLLECTBOX:
                case CommandType.ENUM_CMDPACKET_ADD_COLLECTBOX_ITEM:
                case CommandType.ENUM_CMDPACKET_REMOVE_COLLECTBOX_ITEM:
                case CommandType.ENUM_CMDPACKET_EXTEND_COLLECTBOX_EXPIRY_DATE:
                    bool collectionMutation = command != CommandType.ENUM_CMDPACKET_SELECT_COLLECTBOX;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade ||
                        selectedAuthority.BusyPrivateStore || collectionMutation && requestSequence <= lastCollectionChange)
                    { await Reply(command,[0,1]); break; }
                    if (!TryReadTutorialRequest(command,body,bytes=>CollectionBoxRequest.Read(bytes,command),out var boxRequest)) break;
                    try
                    {
                        long now = _time.GetUtcNow().ToUnixTimeSeconds();
                        var result = _store.ChangeCollectionBox(activeCharacter.Character,settings,command,boxRequest,now);
                        if (result.Owner == null) { await Reply(command,[0,result.Error]); break; }
                        activeCharacter = result.Owner;
                        if (collectionMutation) lastCollectionChange = requestSequence;
                        if (result.Slot >= 0) await SendInventorySource(activeCharacter.State,0,checked((short)result.Slot));
                        using var answer = new PacketWriter(); answer.Byte(1);
                        if (!collectionMutation || command==CommandType.ENUM_CMDPACKET_EXTEND_COLLECTBOX_EXPIRY_DATE) answer.Byte(boxRequest.Box);
                        if (command==CommandType.ENUM_CMDPACKET_EXTEND_COLLECTBOX_EXPIRY_DATE) answer.I32(boxRequest.Item);
                        await Reply(command,answer.ToArray());
                        var storedBox = activeCharacter.State.CollectionBoxes.GetValueOrDefault(boxRequest.Box) ?? settings.CollectionBox.Default;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_COLLECT_BOX,settings.CollectionBox.Packet(storedBox,now));
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"COLLECT_BOX account={account.Id} reason={ex.Message}"); await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_CHANGE_CHARAC_NAME:
                    if (activeCharacter != null) break;
                    byte renameError;
                    try
                    {
                        var rename = CharacterRenameRequest.Read(body);
                        int displayedId = rename.Slot < roster.Count ? roster[rename.Slot].Id : -1;
                        renameError = _store.RenameCharacter(account.Id, displayedId, rename, settings.CharacterNames);
                    }
                    catch (InvalidDataException) { renameError = 7; }
                    catch (Microsoft.Data.Sqlite.SqliteException ex)
                    { Log($"CHANGE_CHARAC_NAME account={account.Id} database={ex.SqliteErrorCode}"); renameError = 2; }
                    await Reply(command, renameError == 0 ? [1] : [0, renameError]);
                    if (renameError == 0) await Roster();
                    break;
                case CommandType.ENUM_CMDPACKET_GIVE_GIFT_TO_NPC:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp ||
                        selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore)
                    { await Reply(command, [0, 19]); break; }
                    if (requestSequence <= lastNpcGift) { await Reply(command, [0, 17]); break; }
                    if (!TryReadTutorialRequest(command, body, NpcGiftRequest.Read, out var gift)) break;
                    NpcGiftResult npcGift;
                    try
                    {
                        var giftTime = _time.GetUtcNow();
                        npcGift = _store.GiveNpcGift(activeCharacter.Character, gift, settings, channel.ChannelId,
                            giftTime.ToUnixTimeSeconds(), _channelSchedule.DayStart(giftTime));
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"NPC_GIFT character={activeCharacter.Character.Id} npc={gift.Npc} reason={ex.Message}"); await Reply(command, [0, 1]); break; }
                    await Reply(command, npcGift.Packet(gift));
                    if (npcGift.Owner != null)
                    {
                        activeCharacter = npcGift.Owner;
                        lastNpcGift = requestSequence;
                        foreach (var changed in npcGift.ChangedSlots)
                            await SendInventorySource(activeCharacter.State, 0, checked((short)changed.Slot));
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_UNSEAL_RANDOM_OPTION:
                    if(activeCharacter==null || selectedAuthority.InTrade || !TryReadTutorialRequest(command,body,bytes=>
                    {
                        var r=new PacketReader(bytes); var pair=(Slot:r.U16(),Scroll:r.U16()); r.EndWithCipherTail(); return pair;
                    },out var unseal)) break;
                    try
                    {
                        var result=_store.UnsealOptions(activeCharacter.Character,settings,unseal.Slot,unseal.Scroll);
                        if(result.Owner==null) { await Reply(command,[0,result.Error]); break; }
                        activeCharacter=result.Owner;
                        if(unseal.Scroll!=ushort.MaxValue) await SendInventorySource(activeCharacter.State,0,(short)unseal.Scroll);
                        await SendInventorySource(activeCharacter.State,0,0);
                        await Reply(command,[1]);
                        await SendInventorySource(activeCharacter.State,0,(short)unseal.Slot);
                    }
                    catch(Exception e) when(e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"UNSEAL_OPTION account={account.Id} reason={e.Message}"); await Reply(command,[0,19]); }
                    break;
                case CommandType.ENUM_CMDPACKET_REGENERATION_RANDOM_OPTION:
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp ||
                        selectedAuthority.InTrade || requestSequence<=lastOptionReset ||
                        !TryReadTutorialRequest(command,body,RegenerateRequest.Read,out var combine)) break;
                    var regenerated=_store.RegenerateEquipment(activeCharacter.Character,settings,combine);
                    using(var response=new PacketWriter())
                    {
                        if(regenerated.Owner==null) { response.Byte(0); response.I32(regenerated.Error); }
                        else
                        {
                            activeCharacter=regenerated.Owner; lastOptionReset=requestSequence;
                            foreach(int slot in new int[]{0,combine.Left,combine.Right,regenerated.Slot}.Distinct())
                                await SendInventorySource(activeCharacter.State,0,(short)slot);
                            response.Byte(1); response.U16((ushort)regenerated.Slot);
                        }
                        await Reply(command,response.ToArray());
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_CHANGE_RANDOM_OPTION:
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp ||
                        selectedAuthority.InTrade || requestSequence<=lastOptionReset ||
                        !TryReadTutorialRequest(command,body,bytes=>{
                            var r=new PacketReader(bytes); var slot=r.U16();
                            _=r.U16(); // Native payment slot is ignored. This operation always charges gold.
                            var number=r.Byte(); r.EndWithCipherTail(); return (slot,number);
                        },out var changeOption)) break;
                    var changeResult=_store.ChangeEquipmentOption(activeCharacter.Character,settings,changeOption.slot,changeOption.number);
                    if(changeResult.Owner==null) { await Reply(command,[0,changeResult.Error]); break; }
                    lastOptionReset=requestSequence;
                    activeCharacter=changeResult.Owner;
                    await SendInventorySource(activeCharacter.State,0,0);
                    await SendInventorySource(activeCharacter.State,0,(short)changeOption.slot);
                    await Reply(command,[1]);
                    break;
                case CommandType.ENUM_CMDPACKET_RESET_RANDOM_OPTION:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp ||
                        selectedAuthority.InTrade || requestSequence <= lastOptionReset ||
                        !TryReadTutorialRequest(command, body, OptionResetRequest.Read, out var resetRequest)) break;
                    try
                    {
                        var reset = _store.ResetEquipmentOption(activeCharacter.Character, settings, resetRequest);
                        if (reset.Owner == null) { await Reply(command, [0, reset.Error]); break; }
                        activeCharacter = reset.Owner;
                        lastOptionReset = requestSequence;
                        foreach (ushort slot in new[] { resetRequest.ItemSlot, resetRequest.MaterialSlot })
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, slot, 0)));
                        await Reply(command, [1]);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    {
                        Log($"OPTION_RESET deferred account={account.Id} reason={e.Message}");
                        await Reply(command, [0, 17]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_CALL_GUILD_LEVEL_UP:
                    if (activeCharacter == null || requestSequence <= lastGuildLevelUp) break;
                    try
                    {
                        byte upgradeError = _store.LevelUpGuild(activeCharacter.Character.Id, settings.GuildGrowth);
                        if (upgradeError == 0) lastGuildLevelUp = requestSequence;
                        await Reply(command, [upgradeError == 0 ? (byte)1 : (byte)0, upgradeError]);
                        if (upgradeError == 0) selectedAuthority.PublishGuildInfo(activeCharacter.State.GuildId);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    {
                        Log($"GUILD_LEVEL_UP deferred account={account.Id} reason={e.Message}");
                        await Reply(command, [0, 34]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_DONATE_GUILD_FUND:
                    if (activeCharacter == null || activeCharacter.State.GuildId == 0) break;
                    if (requestSequence <= lastGuildDonation) { await Reply(command, [0, 10]); break; }
                    if (!TryReadTutorialRequest(command, body, InventoryPackets.ReadCargoMoney, out int donation)) break;
                    try
                    {
                        var donated = _store.DonateGuildFund(activeCharacter.Character, donation, settings);
                        if (donated.Owner == null) { await Reply(command, [0, donated.Error]); break; }
                        activeCharacter = donated.Owner;
                        lastGuildDonation = requestSequence;
                        await Reply(command, [1]);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException ex)
                    { Log($"GUILD_DONATION account={account.Id} error={ex.SqliteErrorCode}"); await Reply(command, [0, 10]); }
                    break;
                case CommandType.ENUM_CMDPACKET_OPEN_GUILD_BOARD:
                case CommandType.ENUM_CMDPACKET_WRITE_ON_THE_GUILDBOARD:
                case CommandType.ENUM_CMDPACKET_DELETE_GUILDBOARD_TEXT:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen) break;
                    bool mutateBoard = command != CommandType.ENUM_CMDPACKET_OPEN_GUILD_BOARD;
                    if (mutateBoard && requestSequence <= lastGuildBoardMutation) { await Reply(command, [0, 1]); break; }
                    try
                    {
                        var reader = new PacketReader(body);
                        byte[]? memo = null;
                        int? memoId = null;
                        if (command == CommandType.ENUM_CMDPACKET_WRITE_ON_THE_GUILDBOARD) memo = reader.Dstr(119);
                        else if (command == CommandType.ENUM_CMDPACKET_DELETE_GUILDBOARD_TEXT) memoId = reader.I32();
                        else _ = reader.Byte();
                        reader.EndWithCipherTail();
                        var pages = _store.GuildBoard(activeCharacter.Character, memo, memoId, settings.CharacterNames);
                        if (mutateBoard && pages[0][0] == 1) lastGuildBoardMutation = requestSequence;
                        foreach (var page in pages) await Reply(command, page);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"GUILD_BOARD account={account.Id} reason={ex.Message}"); await Reply(command, [0, 1]); }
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
                        ushort previousWarPoints=activeCharacter.State.UserWarPoints;
                        var purchased = _store.BuyNpcItem(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, shopBuy, equipmentSeed,
                            _time.GetUtcNow().ToUnixTimeSeconds(), limited);
                        activeCharacter = purchased.Loaded;
                        if (purchased.Error == 0) lastPurchaseSequence = requestSequence;
                        if (limited && purchased.Error == 0)
                            _worldSessions.PublishLimitedStock(channel.ServerGroup, purchased.Purchased!.ItemId);
                        await Reply(command, NativeTownEconomyPackets.BuyResult(purchased, limited));
                        if(purchased.Error==0 && previousWarPoints!=activeCharacter.State.UserWarPoints)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(0,settings,channel));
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
                case CommandType.ENUM_CMDPACKET_CREATE_UPGRADE_ROOM:
                case CommandType.ENUM_CMDPACKET_DESTROY_UPGRADE_ROOM:
                case CommandType.ENUM_CMDPACKET_JOIN_SPECTATOR_UPGRADE_ROOM:
                case CommandType.ENUM_CMDPACKET_LEAVE_SPECTATOR_UPGRADE_ROOM:
                case CommandType.ENUM_CMDPACKET_UPGRADE_ROOM_MASTER_MESSAGE:
                case CommandType.ENUM_CMDPACKET_UPGRADE_ROOM_PUT_UP_ITEM:
                    if (activeCharacter == null) break;
                    try
                    {
                        byte roomError = selectedAuthority.UpgradeRoomCommand(command,body,activeCharacter,settings);
                        selectedAuthority.ReplyUpgradeRoom(command,roomError);
                    }
                    catch (Exception badRoom) when (badRoom is InvalidDataException or System.Text.DecoderFallbackException)
                    { Log($"UPGRADE_ROOM rejected command={(ushort)command} reason={badRoom.Message}"); }
                    break;
                case CommandType.ENUM_CMDPACKET_SELL_ITEM:
                    if (!TryReadTutorialRequest(command, body, NativeTownEconomyPackets.ReadSell, out var sell)) break;
                    bool canSellInDungeon = tutorialDungeonStarted && (partyVisit is Guid saleVisit
                        ? selectedAuthority.CanSellInPartyDungeon(saleVisit)
                        : tutorialRun?.CanSellToNpc==true);
                    if (activeCharacter == null || dungeonSelectionOpen || channel.IsPvp
                        || (tutorialDungeonStarted && !canSellInDungeon) || selectedAuthority.InTrade)
                    { await Reply(command, [0, 19]); break; }
                    if (selectedAuthority.BusyPrivateStore) { await Reply(command, [0, 60]); break; }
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
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay(), settings.Archive));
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
                    bool ordinarySoloRepair = tutorialRun is { Scene.OrdinaryDungeon: true, Current.Loaded: true } && partyVisit == null;
                    if (activeCharacter == null || tutorialDungeonStarted && !ordinarySoloRepair || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, [0, 19]); break; }
                    try
                    {
                        var repaired = _store.RepairEquipment(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, repair);
                        activeCharacter = repaired.Loaded;
                        if (repaired.Error == 0)
                        {
                            // Store::RepairEquip sends slot updates. CMD23 itself carries the new gold balance.
                            if(repair.Slot==-1)
                            {
                                foreach(var item in activeCharacter.State.Items.Where(i=>!i.Stackable &&
                                    (i.Location=="equipment" && i.Slot is >=11 and <=22 || i.Location=="main" && i.Slot is >=3 and <=8)))
                                    await SendInventorySource(activeCharacter.State,item.ItemSpace,checked((short)item.Slot));
                            }
                            else
                            {
                                await SendInventorySource(activeCharacter.State,repair.Space,repair.Slot);
                                if(repair.TicketSlot!=ushort.MaxValue)
                                    await SendInventorySource(activeCharacter.State,0,checked((short)repair.TicketSlot));
                            }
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
                case CommandType.ENUM_CMDPACKET_CRANE_START_USE:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen ||
                        requestSequence <= craneRound.LastStart || !TryReadTutorialRequest(command,body,bytes =>
                        {
                            var r = new PacketReader(bytes); short slot = unchecked((short)r.U16());
                            r.EndWithCipherTail(); return slot;
                        },out short craneSlot)) break;
                    try
                    {
                        var started = _store.StartCrane(activeCharacter.Character,settings,craneSlot);
                        if (started.Owner == null) { await Reply(command,[0,started.Error]); break; }
                        activeCharacter = started.Owner;
                        craneRound.Start(settingsLease,requestSequence);
                        using var ack = new PacketWriter();
                        ack.Byte(1); ack.U16((ushort)craneSlot); ack.I32(started.Remaining);
                        await Reply(command,ack.ToArray());
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"CRANE_START reason={ex.Message}"); await Reply(command,[0,22]); }
                    break;
                case CommandType.ENUM_CMDPACKET_CRANE_PICKUP:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen)
                    { await Reply(command,[0,19]); break; }
                    if (craneRound.Rules is not { } paidRules || requestSequence <= craneRound.LastStart)
                    { await Reply(command,[0,17]); break; }
                    if (!TryReadTutorialRequest(command,body,bytes =>
                    {
                        var r = new PacketReader(bytes);
                        var selection = (Index:unchecked((short)r.U16()),Item:r.I32()); r.EndWithCipherTail(); return selection;
                    },out var cranePick)) { craneRound.Dispose(); break; }
                    try
                    {
                        var prize = _store.PickCrane(activeCharacter.Character,paidRules.Resources,cranePick.Index,cranePick.Item,
                            selectedAuthority.InTrade);
                        craneRound.Dispose();
                        if (prize.Owner == null) { await Reply(command,[0,prize.Error]); break; }
                        activeCharacter = prize.Owner;
                        foreach (int slot in prize.Slots) await SendInventorySource(activeCharacter.State,0,checked((short)slot));
                        if (prize.Mail) _worldSessions.PublishMail(account.Id,activeCharacter.Character.Id);
                        using var ack = new PacketWriter();
                        ack.Byte(1); ack.I32(cranePick.Item); ack.U16((ushort)prize.Count);
                        await Reply(command,ack.ToArray());
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"CRANE_PICK reason={ex.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_PCROOM_DAYILY_REWARD:
                    if(activeCharacter==null || tutorialDungeonStarted || selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore ||
                        requestSequence<=lastPcScroll) {await Reply(command,[0,1]);break;}
                    if(!TryReadTutorialRequest(command,body,NativeMailPackets.ReadId,out var scrollId)) break;
                    (byte Error,LoadedCharacter? Owner,int Slot,byte Remaining) scroll;
                    try {scroll=_store.ClaimPcScroll(activeCharacter.Character,settings,scrollId,selectedAuthority.RealmPcRoom);}
                    catch(Exception scrollError) when(scrollError is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
                    {Log($"PC_SCROLL item={scrollId} rejected reason={scrollError.Message}");await Reply(command,[0,1]);break;}
                    if(scroll.Error!=0) {await Reply(command,[0,scroll.Error]);break;}
                    activeCharacter=scroll.Owner!;lastPcScroll=requestSequence;
                    await Reply(command,[1]);
                    await SendInventorySource(activeCharacter.State,0,checked((short)scroll.Slot));
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_PCROOM_DAYILY_REWARD_STATE,[scroll.Remaining]);
                    break;
                case CommandType.ENUM_CMDPACKET_PC_ROOM_RENT_ITEM:
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen)
                    { await Reply(command,[0,3]); break; }
                    if(requestSequence<=lastRent || !TryReadTutorialRequest(command,body,RentalSelection.Read,out var rental)) break;
                    try
                    {
                        var rent=_store.RentItems(activeCharacter.Character,settings,rental,channel.Environment,selectedAuthority.RealmPcRoom);
                        if(rent.Owner==null) { await Reply(command,[0,rent.Error]); break; }
                        activeCharacter=rent.Owner; lastRent=requestSequence;
                        await Reply(command,rent.Reply!);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,rent.Update!);
                        if(rent.Reserve)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXPAND_EQUIPSLOT_INFO,
                                WorldPackets.ExpandedEquip(worldUid,activeCharacter.State,CharacterDisplay(),settings.Archive));
                        if(rent.Equipment)
                        {
                            var appearance=SelectedUserInfo(1,settings,channel);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,appearance);
                            selectedAuthority.PublishCharacterAppearance(activeCharacter,appearance);
                        }
                    }
                    catch(Exception ex) when(ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"DIMENSION_RENT reason={ex.Message}"); await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_VENDING_MACHINE:
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade ||
                        requestSequence<=lastVending || !TryReadTutorialRequest(command,body,VendorRequest.Read,out var vend)) break;
                    try
                    {
                        var sale=_store.Vend(activeCharacter.Character,settings,vend,_worldSessions.Effects(channel));
                        if(sale==null) break;
                        if(sale.Owner==null) { await Reply(command,[0,sale.Error]); break; }
                        lastVending=requestSequence; activeCharacter=sale.Owner;
                        await Reply(command,sale.Reply!);
                        foreach(var resultText in sale.MailResults)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_MESSAGE,resultText);
                        if(sale.Announcement is { } prize)
                        {
                            using var notice=new PacketWriter(); notice.Byte(3); notice.Byte(1); notice.U16(worldUid);
                            notice.I32(prize.Item); notice.Byte(0); notice.I32(prize.Count);
                            vendorNotices.Enqueue((_time.GetUtcNow().ToUnixTimeMilliseconds()+5000,notice.ToArray(),false));
                        }
                        else if(sale.QuantityMessage is { } textNotice)
                            vendorNotices.Enqueue((_time.GetUtcNow().ToUnixTimeMilliseconds()+5000,textNotice,true));
                    }
                    catch(Exception ex) when(ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"VENDING_MACHINE account={account.Id} reason={ex.Message}"); await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_KIRI_CARGO_PURCHASE:
                case CommandType.ENUM_CMDPACKET_KIRI_CARGO_GET_BONUS:
                    bool claimCargo=command==CommandType.ENUM_CMDPACKET_KIRI_CARGO_GET_BONUS;
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade)
                    { await Reply(command,[0,claimCargo ? (byte)21 : (byte)20]); break; }
                    if(!TryReadTutorialRequest(command,body,bytes=>{new PacketReader(bytes).EndWithCipherTail(); return true;},out _)) break;
                    try
                    {
                        var cargo=_store.KiriCargo(activeCharacter.Character,settings,claimCargo,_time.GetUtcNow().ToUnixTimeSeconds());
                        if(cargo.Owner==null) { await Reply(command,[0,cargo.Error]); break; }
                        activeCharacter=cargo.Owner;
                        await SendInventorySource(activeCharacter.State,0,checked((short)cargo.Slot));
                        await Reply(command,[1]);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_KIRI_CARGO_INFO,cargo.Info!);
                    }
                    catch(Exception ex) when(ex is InvalidDataException or IOException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"KIRI_CARGO account={account.Id} reason={ex.Message}"); await Reply(command,[0,claimCargo ? (byte)22 : (byte)20]); }
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_RAINBOW_POINT:
                    if (activeCharacter == null) { await Reply(command, [0, 1]); break; }
                    var rainbow = _store.GetRainbowPoints(account.Id);
                    using (var points = new PacketWriter())
                    {
                        points.Byte(1); points.Byte(rainbow.Stage); points.U16(rainbow.Points);
                        await Reply(command, points.ToArray());
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_ADD_RAINBOW_POINT:
                    if (activeCharacter == null || body.Length < 2 || requestSequence <= lastRainbowSequence)
                    { await Reply(command, [0, 1]); break; }
                    try
                    {
                        short delta = BinaryPrimitives.ReadInt16LittleEndian(body);
                        bool changed = _store.ChangeRainbowPoints(account.Id, delta);
                        if (changed) lastRainbowSequence = requestSequence;
                        await Reply(command, changed ? [1] : [0, 1]);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    {
                        Log($"RAINBOW_POINT write-failed account={account.Id} code={e.SqliteErrorCode}");
                        await Reply(command, [0, 1]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_RAINBOW_POINT_REWARD:
                    if (activeCharacter == null || requestSequence <= lastRainbowSequence) { await Reply(command, [0, 1]); break; }
                    try
                    {
                        var prize = _store.ClaimRainbowReward(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings);
                        if (prize.Error != 0) { await Reply(command, [0, prize.Error]); break; }
                        activeCharacter = prize.Owner;
                        lastRainbowSequence = requestSequence;
                        foreach (int slot in prize.Slots)
                        {
                            if (prize.CreatureInventory)
                            {
                                var item = activeCharacter.State.Items.Single(i => i.Location == "creature" && i.Slot == slot);
                                if (item.Creature is { Egg: false })
                                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CREATURE_ITEM_LIST,
                                        WorldPackets.CreatureDetails(activeCharacter.State, settings.Archive, slot));
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                    InventoryPackets.UpdatedCreature(activeCharacter.State, slot, settings.Archive));
                            }
                            else await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, slot, 0)));
                        }
                        await Reply(command, [1]);
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        Log($"RAINBOW_REWARD unavailable account={account.Id} reason={e.Message}");
                        await Reply(command, [0, 1]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_AVATAR_ROULETTE:
                    if(requestSequence<=lastAvatarRoll || !TryReadTutorialRequest(command,body,AvatarRouletteRequest.Read,out var roll)) break;
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade || channel.IsPvp)
                    { await Reply(command,[0,7]);break; }
                    try
                    {
                        var result=_store.RollAvatar(activeCharacter.Character,settings,roll);
                        if(result.Owner!=null)
                        {
                            activeCharacter=result.Owner;
                            lastAvatarRoll=requestSequence;
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,WorldPackets.AvatarList(activeCharacter.State,result.Slot));
                            await Reply(CommandType.ENUM_CMDPACKET_AVATAR_COIN_COUNT,LobbyPackets.AvatarCoinResult(result.Balance));
                        }
                        await Reply(command,result.Reply);
                    }
                    catch(Exception ex) when(ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"AVATAR_ROULETTE job={roll.Job} part={roll.Part} reason={ex.Message}");await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_AVATAR_COIN_COUNT:
                    if (activeCharacter != null)
                        await Reply(command, LobbyPackets.AvatarCoinResult(_store.AvatarCoins(account.Id)));
                    break;
                case CommandType.ENUM_CMDPACKET_CERA:
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CERA,
                        NativeCeraPackets.Balance(_store.GetCeraWallet(account.Id)));
                    break;
                case CommandType.ENUM_CMDPACKET_BUY_CERASHOP_LIMIT_ITEM:
                case CommandType.ENUM_CMDPACKET_BUY_CERASHOP_ITEM:
                    bool limitedOrder=command==CommandType.ENUM_CMDPACKET_BUY_CERASHOP_LIMIT_ITEM;
                    if (!TryReadTutorialRequest(command, body, limitedOrder ? NativeCeraPackets.ReadLimitedPurchase : NativeCeraPackets.ReadPurchase,
                        out NativeCeraBuyRequest ceraPurchase)) break;
                    async Task RejectCheckout()
                    {
                        if(limitedOrder) { await Reply(command,[0,19]); return; }
                        for (int i = 0; i < ceraPurchase.Items.Length; i++)
                            await Reply(command, NativeCeraPackets.PurchaseResult(new(19, ceraPurchase.Gift, -1,
                                ceraPurchase.Items[i].GoodsNo, i + 1, ceraPurchase.Items.Length, [])));
                    }
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await RejectCheckout(); break; }
                    if(limitedOrder && (selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore))
                    { await RejectCheckout(); break; }
                    long editionNow=_time.GetUtcNow().ToUnixTimeSeconds();
                    if(limitedOrder && editionNow-lastEditionBuy<30) { await Reply(command,[0,9]); break; }
                    NativeCeraPurchaseResult boughtCera;
                    try
                    {
                        boughtCera = _store.BuyCeraItems(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, ceraPurchase,
                            limitedOrder ? $"edition:{id}:{requestSequence}" : $"{id}:{requestSequence}", _time.GetUtcNow(),
                            resetHour:_checkoutResetHour,editionBuyer:limitedOrder ? account : null,editionGroup:channel.ServerGroup,
                            mileageShopOpen:gmMileageShop);
                    }
                    catch (Exception checkoutError) when (checkoutError is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        Log($"CERA_SHOP unavailable account={account.Id} reason={checkoutError.Message}");
                        await RejectCheckout();
                        break;
                    }
                    var beforeCheckout = activeCharacter;
                    activeCharacter = boughtCera.Loaded;
                    if(limitedOrder)
                    {
                        if(boughtCera.Lines[0].Error!=0) { await Reply(command,[0,(byte)boughtCera.Lines[0].Error]); break; }
                        lastEditionBuy=editionNow;
                        await PublishEditions();
                    }
                    if (boughtCera.RecipientError != 0)
                    {
                        using var recipientFailure = new PacketWriter();
                        recipientFailure.Byte(0); recipientFailure.Byte(0); recipientFailure.U16(boughtCera.RecipientError);
                        await Reply(command, recipientFailure.ToArray());
                        break;
                    }
                    if (boughtCera.Lines.Any(line => line.CartAction != CeraCartAction.Reply))
                    {
                        foreach (var failure in boughtCera.Replies()) await Reply(command, NativeCeraPackets.PurchaseResult(failure));
                        Log($"CERA_SHOP cart rejected account={account.Id} lines={boughtCera.Lines.Length} replay={boughtCera.Replayed}");
                        break;
                    }
                    if (boughtCera.GiftDelivery is { } giftDelivery)
                        _worldSessions.PublishMail(giftDelivery.Character.AccountId, giftDelivery.Character.Id);
                    if (boughtCera.NewMail) _worldSessions.PublishMail(account.Id, activeCharacter.Character.Id);
                    if (boughtCera.AvatarCoins is uint purchasedAvatarCoins)
                        await Reply(CommandType.ENUM_CMDPACKET_AVATAR_COIN_COUNT, LobbyPackets.AvatarCoinResult(purchasedAvatarCoins));
                    foreach (int slot in boughtCera.CreatureSlots)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            WorldPackets.CreatureFeedList(activeCharacter.State, slot));
                    foreach (int slot in boughtCera.AvatarSlots)
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,WorldPackets.AvatarList(activeCharacter.State,slot));
                    await SendActivatedContracts(boughtCera.ActivatedContracts,beforeCheckout);
                    foreach (var line in boughtCera.Lines)
                        if (line.UnlockedSkillStyle)
                            await SendActivatedSkillStyle(activeCharacter);
                        else if (line.CapacityChange is { } capacity)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CERA_SPECIALITEM,
                                NativeCeraPackets.CapacityChanged(capacity, activeCharacter.State));
                        else if (line.ExpandedCharacterSlots is byte slots)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CERA_SPECIALITEM, [8, 0, slots]);
                    foreach (int slot in boughtCera.Changed.Select(change => change.Slot).Concat(new[] { 0, 1, 2 }).Distinct())
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, slot, 0)));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CERA, NativeCeraPackets.Balance(boughtCera.Wallet));
                    foreach (var line in boughtCera.Replies()) await Reply(CommandType.ENUM_CMDPACKET_BUY_CERASHOP_ITEM, NativeCeraPackets.PurchaseResult(line));
                    Log($"CERA_SHOP account={account.Id} lines={boughtCera.Lines.Length} success={boughtCera.Lines.Count(line => line.Error == 0)} replay={boughtCera.Replayed}");
                    break;
                case CommandType.ENUM_CMDPACKET_UPDATE_CONTRACT_OF_CUBE_INFO:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body, bytes =>
                    {
                        var reader = new PacketReader(bytes);
                        var value = (Enabled: reader.Byte(), Cube: reader.Byte());
                        reader.EndWithCipherTail();
                        return value;
                    }, out var cubeSelection)) break;
                    bool savedCube = _store.SetContractCube(account.Id, activeCharacter.Character.Id,
                        cubeSelection.Enabled != 0, cubeSelection.Cube, _time.GetUtcNow().ToUnixTimeSeconds());
                    await Reply(command, [savedCube ? (byte)1 : (byte)0, cubeSelection.Enabled, cubeSelection.Cube]);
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
                    loadedItemMail.UnionWith(mailPage.Rows.Where(r=>r.Item!=null &&
                        LocalStore.MailAttachmentAvailable(r,mailPageTime)).Select(r=>r.Id));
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
                    var beforeClaim=activeCharacter;
                    activeCharacter = claimed.Loaded;
                    await SendActivatedContracts(claimed.ActivatedContracts,beforeClaim);
                    if (claimed.AvatarCoins is uint receivedAvatarCoins)
                        await Reply(CommandType.ENUM_CMDPACKET_AVATAR_COIN_COUNT, LobbyPackets.AvatarCoinResult(receivedAvatarCoins));
                    if (claimed.SkillStyleActivated) await SendActivatedSkillStyle(activeCharacter);
                    if (claimed.AttachmentIssue is { } claimIssue)
                        Log($"MAIL_ATTACHMENT_INVALID postal={claimIssue.PostalId} receiver={claimIssue.ReceiverId} code={claimIssue.Code} reason={claimIssue.Message}");
                    if (claimed.CreatureSlot is int feedSlot)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            WorldPackets.CreatureFeedList(activeCharacter.State, feedSlot));
                    if (claimed.AvatarSlot is int mailAvatarSlot)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            WorldPackets.AvatarList(activeCharacter.State, mailAvatarSlot));
                    if (claimed.Error == 0)
                    {
                        loadedItemMail.Remove((int)postalId);
                        foreach (int slot in claimed.Slots.Distinct())
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, slot, 0)));
                    }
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
                case CommandType.ENUM_CMDPACKET_ADD_FRIEND:
                case CommandType.ENUM_CMDPACKET_REMOVE_FRIEND:
                    if (activeCharacter == null || requestSequence <= lastFriendSequence
                        || !TryReadTutorialRequest(command, body, NativeMailPackets.ReadName, out var friendName)) break;
                    bool addFriend = command == CommandType.ENUM_CMDPACKET_ADD_FRIEND;
                    (byte Error, NativeMailRecipient? Target) friendship;
                    try { friendship = _store.ChangeFriend(activeCharacter.Character, friendName, addFriend); }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    {
                        Log($"FRIEND unavailable character={activeCharacter.Character.Id} code={e.SqliteErrorCode}");
                        await Reply(command, [0, 3]);
                        break;
                    }
                    if (friendship.Error == 0) lastFriendSequence = requestSequence;
                    await Reply(command, friendship.Target == null ? [0, friendship.Error] :
                        NativeFriendPackets.Result(friendship.Target, addFriend, _worldSessions.FriendChannel(friendship.Target.Character.Id)));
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
                case CommandType.ENUM_CMDPACKET_COMPOUND_ITEM:
                case CommandType.ENUM_CMDPACKET_COMPOUND_ITEM_BY_EXPERT_JOB:
                    bool professional = command == CommandType.ENUM_CMDPACKET_COMPOUND_ITEM_BY_EXPERT_JOB;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade ||
                        requestSequence <= lastCraftSequence || !TryReadTutorialRequest<NativeCraftRequest>(command, body,
                            professional ? NativeCraftPackets.ReadProfession : NativeCraftPackets.Read, out var craft)) break;
                    NativeCraftResult crafted;
                    try
                    {
                        crafted = _store.Craft(account.Id, activeCharacter.Character.Id, settings.Templates[activeCharacter.Character.Job], settings, craft, professional);
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    { Log($"COMPOUND unavailable character={activeCharacter.Character.Id} reason={e.Message}"); await Reply(command,[0,17]); break; }
                    await SendExpertProgress(NativeExpertProgressNotice.Create(selectedAuthority.SelectionId,crafted.Owner,crafted.Progress,settings));
                    await Reply(command, NativeCraftPackets.Result(crafted));
                    if (crafted.Error == 0)
                    {
                        activeCharacter = crafted.Owner; lastCraftSequence = requestSequence;
                        foreach (var output in crafted.Outputs.Where(row => !NativeItemCatalog.For(settings.Archive).Get(row.ItemId).Stackable))
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State,new(0,output.Slot,0)));
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_PUT_ITEM_FOR_ENCHANT:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,bytes => {
                        var r = new PacketReader(bytes); var x = (Type:r.Byte(),Value:r.I32()); r.EndWithCipherTail(); return x;
                    },out var putEnchant)) break;
                    byte? putError = selectedAuthority.PutEnchant(putEnchant.Type,putEnchant.Value,settings);
                    if (putError is > 0) await Reply(command,[0,putError.Value]);
                    break;
                case CommandType.ENUM_CMDPACKET_TRY_ENCHANT when body.Length > 0 && body[0] == 2:
                    selectedAuthority.CloseEnchant();
                    break;
                case CommandType.ENUM_CMDPACKET_AGREE_ENCHANT:
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,InventoryPackets.ReadSortSpace,out var decision)) break;
                    try
                    {
                        var result = selectedAuthority.DecideEnchant(decision);
                        if (result != null) await Reply(command,result);
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    { Log($"ENCHANT_AGREEMENT deferred account={account.Id} reason={e.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_TRY_ENCHANT:
                    if (activeCharacter != null && body.Length >= 6 && body[0] <= 1)
                    {
                        var reader = new PacketReader(body);
                        byte action = reader.Byte(); int itemId = reader.I32(); byte entries = reader.Byte();
                        var itemCatalog = NativeItemCatalog.For(settings.Archive);
                        if (itemCatalog.Contains(itemId) && itemCatalog.Get(itemId).GrowthStage.HasValue &&
                            reader.Remaining >= entries * 3 && reader.Remaining - entries * 3 < 16)
                        {
                            if (action==0 && requestSequence <= lastGrowthStage) break;
                            if (entries != (action==1 ? 0 : 1)) { await Reply(command,[0,21]); break; }
                            int output = 0; ushort slot = 0;
                            if (action==0)
                            {
                                byte space = reader.Byte(); slot=reader.U16();
                                if (space!=0 || slot>=352) { await Reply(command,[0,21]); break; }
                                try
                                {
                                    var change = _store.AdvanceGrowthEquipment(activeCharacter.Character,settings,itemId,slot);
                                    if (change.Error!=0) { await Reply(command,[0,change.Error]); break; }
                                    activeCharacter=change.Owner; output=change.Output; lastGrowthStage=requestSequence;
                                }
                                catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                                { Log($"GROWTH_STAGE deferred account={account.Id} reason={e.Message}"); await Reply(command,[0,17]); break; }
                            }
                            using var result = new PacketWriter();
                            result.Byte(1); result.Byte(action); result.Byte(entries); result.I32(activeCharacter.State.ExpertJobExperience);
                            result.I32(activeCharacter.State.Money); result.Byte(entries);
                            if (entries==1) { result.Byte(0); result.U16(slot); result.I32(output); }
                            await Reply(command,result.ToArray());
                            if (entries==1)
                            {
                                using var change = new PacketWriter(); change.Byte(1); change.Byte(1); change.Byte(0); change.U16(slot);
                                change.I32(output); change.U16(0); change.Byte(0);
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_GROWTH_ITEM_CHANGE_DATA,change.ToArray());
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.Inventory(activeCharacter.State));
                            }
                            break;
                        }
                    }
                    if (activeCharacter == null || !TryReadTutorialRequest(command,body,bytes => {
                        var r = new PacketReader(bytes); var mode = r.Byte(); int recipe = r.I32(); r.Byte();
                        var fields = (Mode:mode,Recipe:recipe,Space:r.Byte(),Slot:r.U16()); r.EndWithCipherTail(); return fields;
                    },out var cast)) break;
                    try
                    {
                        if (cast.Mode == 1)
                        {
                            byte errorCode = selectedAuthority.TryCommissionEnchant(cast.Recipe,settingsLease);
                            if (errorCode != 0) await Reply(command,[0,errorCode]);
                        }
                        else if (cast.Mode == 0 && requestSequence > (lastSelfEnchant ?? long.MinValue))
                        {
                            var target = activeCharacter.State.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==cast.Slot);
                            if (cast.Space!=0 || target==null) { await Reply(command,[0,21]); break; }
                            var role = activeCharacter.Character;
                            var selfCast = _store.CommissionEnchant(role,role,0,false,target,null,cast.Recipe,settings,true);
                            if (selfCast.Error!=0) { await Reply(command,[0,selfCast.Error]); break; }
                            lastSelfEnchant = requestSequence; activeCharacter = selfCast.Artisan!;
                            await SendExpertProgress(NativeExpertProgressNotice.Create(selectedAuthority.SelectionId,activeCharacter,selfCast.Progress,settings));
                            if (selfCast.Success) await SendInventorySource(activeCharacter.State,0,checked((short)target.Slot));
                            await Reply(command,selfCast.Report!);
                        }
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    { Log($"ENCHANT_TRY deferred account={account.Id} reason={e.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_ENCHANT_BY_BEAD:
                    if (activeCharacter == null || requestSequence <= lastBeadEnchantment ||
                        !TryReadTutorialRequest(command, body, BeadRequest.Read, out var beadRequest)) break;
                    try
                    {
                        var enchantment = _store.EnchantWithBead(activeCharacter.Character, settings, beadRequest);
                        if (enchantment.Owner == null) { await Reply(command, [0, enchantment.Error]); break; }
                        activeCharacter = enchantment.Owner;
                        lastBeadEnchantment = requestSequence;
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            InventoryPackets.EnchantedEquipment(activeCharacter.State, beadRequest));
                        await Reply(command, [1]);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"ENCHANT_BY_BEAD failed character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command, [0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_EXPERT_EXTRACTION:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || requestSequence <= lastExtraction) break;
                    if (channel.IsPvp) { await Reply(command,[0,96]); break; }
                    if (!TryReadTutorialRequest(command,body,ExtractionRequest.Read,out var extraction)) break;
                    try
                    {
                        var result = _store.ExtractEquipment(activeCharacter.Character,settings,extraction);
                        if (result.Owner != null) { lastExtraction = requestSequence; activeCharacter = result.Owner; }
                        await Reply(command,result.Reply);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"EXTRACTION account={account.Id} reason={ex.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_COMPOUND_AVATAR:
                    if (activeCharacter == null || selectedAuthority.InTrade || requestSequence <= lastAvatarCompound ||
                        !TryReadTutorialRequest(command, body, AvatarCompoundRequest.Read, out var compoundAvatar)) break;
                    try
                    {
                        var result = _store.CompoundAvatars(activeCharacter.Character,compoundAvatar,settings,_time.GetUtcNow().ToUnixTimeSeconds());
                        if (result.Owner != null)
                        {
                            activeCharacter = result.Owner;
                            lastAvatarCompound = requestSequence;
                        }
                        await Reply(command,result.Reply);
                        if(result.Owner!=null)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.AvatarList(result.Owner.State));
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"COMPOUND_AVATAR account={account.Id} reason={ex.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_MONSTERCARD_BIND:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen ||
                        selectedAuthority.InTrade || channel.IsPvp || requestSequence <= lastCardBind) break;
                    if (!TryReadTutorialRequest(command, body, CardBindRequest.Read, out var bind)) break;
                    try
                    {
                        var result = _store.BindCards(activeCharacter.Character, bind, settings);
                        if (result.Owner == null || result.Output == null) { await Reply(command, [0, result.Error]); break; }
                        activeCharacter = result.Owner;
                        lastCardBind = requestSequence;
                        using var w = new PacketWriter();
                        w.Byte(1); w.U16(bind.Tool); w.U16(bind.First); w.U16(bind.Second);
                        w.Byte(1); w.U16(checked((ushort)result.Output.Slot));
                        w.I32(result.Output.ItemId); w.I32(result.Output.Count);
                        await Reply(command, w.ToArray());
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"MONSTERCARD_BIND account={account.Id} reason={ex.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_DISJOINT_ITEM:
                    if (activeCharacter == null || requestSequence <= lastDisassemblySequence ||
                        !TryReadTutorialRequest(command, body, NativeDisassemblyPackets.Read, out var disjoint)) break;
                    NativeDisassembly disassembled;
                    try
                    {
                        disassembled = _store.Disassemble(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings, disjoint, channel.IsPvp);
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    {
                        Log($"DISJOINT unavailable character={activeCharacter.Character.Id} reason={e.Message}");
                        await Reply(command, [0, 17]); break;
                    }
                    if (disassembled.Error == 0)
                    {
                        activeCharacter = disassembled.Loaded;
                        lastDisassemblySequence = requestSequence;
                        if (disjoint.MaterialSlot != ushort.MaxValue)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, disjoint.MaterialSlot, 1)));
                    }
                    await Reply(command, NativeDisassemblyPackets.Result(disjoint, disassembled));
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
                case CommandType.ENUM_CMDPACKET_UPGRADE_ITEM_SEPARATE:
                    if (!TryReadTutorialRequest(command,body,ForgeRequest.Read,out var forging) ||
                        activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade ||
                        channel.IsPvp || requestSequence<=lastUpgradeSequence)
                    { await Reply(command,NativeTownEconomyPackets.UpgradeUnavailable(17)); break; }
                    try
                    {
                        var forged = _store.ForgeWeapon(activeCharacter.Character,settings,forging);
                        activeCharacter = forged.Owner;
                        if (forged.Reply[0]==1) lastUpgradeSequence = requestSequence;
                        await Reply(command,forged.Reply);
                    }
                    catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    {
                        Log($"FORGE failed item={forging.Item} reason={ex.Message}");
                        await Reply(command,NativeTownEconomyPackets.UpgradeUnavailable(1));
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_RESET_ITEM_ATTR:
                    if (!TryReadTutorialRequest(command,body,ResealRequest.Read,out var waxRequest) ||
                        activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp ||
                        selectedAuthority.InTrade || requestSequence <= lastUpgradeSequence)
                    { await Reply(command,[0,17]); break; }
                    try
                    {
                        var sealedGear = _store.Reseal(activeCharacter.Character,settings,waxRequest);
                        if (sealedGear.Error != 0) { await Reply(command,[0,sealedGear.Error]); break; }
                        activeCharacter = sealedGear.Owner;
                        lastUpgradeSequence = requestSequence;
                        using var receipt = new PacketWriter();
                        receipt.Byte(1); receipt.U16(waxRequest.MaterialSlot); receipt.I32(sealedGear.Remaining); receipt.U16(sealedGear.Mode);
                        await Reply(command,receipt.ToArray());
                        await SendInventorySource(activeCharacter.State,0,checked((short)waxRequest.TargetSlot));
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    {
                        Log($"RESEAL failed item={waxRequest.ItemId} reason={ex.Message}");
                        await Reply(command,[0,1]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_UPGRADE_ITEM:
                    if (!TryReadTutorialRequest(command, body, NativeTownEconomyPackets.ReadUpgrade, out var upgradeRequest))
                    { await Reply(command, NativeTownEconomyPackets.UpgradeUnavailable(19)); break; }
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp)
                    { await Reply(command, NativeTownEconomyPackets.UpgradeUnavailable(19)); break; }
                    if (requestSequence <= lastUpgradeSequence)
                    { await Reply(command, NativeTownEconomyPackets.UpgradeUnavailable(17)); break; }
                    try
                    {
                        var upgraded = _store.UpgradeEquipment(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, upgradeRequest,
                            channelEffect:_worldSessions.Effects(channel).Value(3),
                            gmSuccess:gameMasterMode && gmNextUpgrade.HasValue && _store.GameMasterLevel(account.Id) is > 0 ? gmNextUpgrade : null);
                        activeCharacter = upgraded.Loaded;
                        if (upgraded.Error is 0 or 216)
                        {
                            gmNextUpgrade = null;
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
                case CommandType.ENUM_CMDPACKET_COMBO_SKILL_INFO:
                case CommandType.ENUM_CMDPACKET_COMBO_SKILL_EXTENSION_QUICK_SLOT_RESET:
                    if(activeCharacter?.Character.Job!=NativeComboSkills.Job || requestSequence<=lastComboEdit) break;
                    bool resetExtension=command==CommandType.ENUM_CMDPACKET_COMBO_SKILL_EXTENSION_QUICK_SLOT_RESET;
                    if(!TryReadTutorialRequest(command,body,bytes=> resetExtension ?
                        new ComboEdit(NativePvpRoomPackets.ReadChoice(bytes),[]) : ComboEdit.Read(bytes),out var comboEdit)) break;
                    if(comboEdit.Tree>1) { await Reply(command,[0,19]); break; }
                    try
                    {
                        activeCharacter=_store.UpdateCombos(activeCharacter.Character,settings,comboEdit,resetExtension);
                        lastComboEdit=requestSequence;
                        if(resetExtension) await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO,WorldPackets.Skills(activeCharacter,settings.Skills));
                        await Reply(command,[1]);
                    }
                    catch(Exception e) when(e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"COMBO_SKILL character={activeCharacter.Character.Id} reason={e.Message}"); await Reply(command,[0,19]); }
                    break;
                case CommandType.ENUM_CMDPACKET_SKILL_INIT:
                    if(activeCharacter==null || requestSequence<=lastSkillReset ||
                        !TryReadTutorialRequest(command,body,InventoryPackets.ReadSortSpace,out var resetTree)) break;
                    if (!activeCharacter.State.MatchesSkillTree(resetTree)) { await Reply(command,[0,19]); break; }
                    try
                    {
                        var reset=_store.ResetSkills(activeCharacter.Character,settings,resetTree);
                        if(reset.Owner==null) { await Reply(command,[0,reset.Error]); break; }
                        activeCharacter=reset.Owner; lastSkillReset=requestSequence;
                        await Reply(command,[1,reset.Tree]);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO,WorldPackets.Skills(activeCharacter,settings.Skills));
                    }
                    catch(Exception ex) when(ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    { Log($"SKILL_INIT reason={ex.Message}"); await Reply(command,[0,19]); }
                    break;
                case CommandType.ENUM_CMDPACKET_CHANGE_ANOTHER_SKILL_TREE:
                    if (!TryReadTutorialRequest(command, body, SkillPackets.ReadSelectedTree, out var expectedTree)) break;
                    if (activeCharacter == null || dungeonSelectionOpen || tutorialDungeonStarted || selectedAuthority.InPvpRoom)
                    { await Reply(command, [0, 19]); break; }
                    if (lastSkillTreeSwitch >= requestSequence) break;
                    try
                    {
                        var switched = _store.SwitchSkillTree(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, expectedTree);
                        activeCharacter = switched.Owner;
                        if (switched.Switched)
                        {
                            lastSkillTreeSwitch = requestSequence;
                            await Reply(command, [1, (byte)activeCharacter.State.SkillTreeIndex]);
                        }
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    {
                        Log($"SKILL_TREE write-failed character={activeCharacter.Character.Id} code={e.SqliteErrorCode}");
                        await Reply(command, [0, 1]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_CHANGE_SKILLSLOT:
                    if (!TryReadTutorialRequest(command, body, SkillPackets.ReadMove, out var skillMove)) break;
                    if (activeCharacter == null || requestSequence <= lastSkillMove) { await Reply(command, [0, 19]); break; }
                    try
                    {
                        var moved = _store.MoveSkillSlots(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, skillMove);
                        if(moved.Error==0) lastSkillMove=requestSequence;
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
                    if (activeCharacter == null || selectedAuthority.InPvpRoom || selectedAuthority.InWarRoom)
                    { await Reply(command, [0, 19, skillPurchase.Entries[0].Id]); break; }
                    bool buyingGuildSkill = skillPurchase.Entries.Any(e => e.Id is >= 200 and <= 208 && e.Kind == 0);
                    if (requestSequence <= lastSkillChange)
                    { await Reply(command,[0,19,skillPurchase.Entries[0].Id]); break; }
                    try
                    {
                        var purchased = _store.BuySkills(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, skillPurchase);
                        if(purchased.Error==0) lastSkillChange=requestSequence;
                        activeCharacter = purchased.Loaded;
                        await Reply(command, SkillPackets.BuyResult(purchased));
                        if (purchased.Error == 0 && buyingGuildSkill)
                        {
                            selectedAuthority.PublishGuildInfo(activeCharacter.State.GuildId);
                        }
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
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen ||
                        selectedAuthority.InPvpRoom || selectedAuthority.InWarRoom)
                    { await Reply(command, [0, 7]); break; }
                    if (requestSequence <= lastSkillChange)
                    { await Reply(command, [0, 19]); break; }
                    try
                    {
                        var refunded = _store.RefundSkillWithItem(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, tokenRefund);
                        if (refunded.Error == 0) lastSkillChange = requestSequence;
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
                        if (questResult.Error == 0 && command == CommandType.ENUM_CMDPACKET_GIVEUP_QUEST)
                            gmReadyQuests.Remove(questRequest.QuestId);
                        foreach (var changedSlot in questResult.Removed)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State, changedSlot));
                        await Reply(command, QuestPackets.ActionResult((ushort)command, questRequest.QuestId,
                            questResult.Trigger, questResult.Error, questResult.Granted, activeCharacter.State));
                        if (command==CommandType.ENUM_CMDPACKET_ACCEPT_QUEST && questResult.Error==0 && gmAutoPass &&
                            gameMasterMode && _store.GameMasterLevel(account.Id) is >0)
                            await MarkGmQuestReady(account,activeCharacter,questRequest.QuestId);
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
                    fairSkillSession.Role=selected.Id;
                    LoadedCharacter loaded;
                    TowerPayout? recoveredTower;
                    var selectionRefunds = new List<NativeTreeRefund>();
                    var selectionLetheNotices = new List<NativePacket>();
                    IReadOnlyList<NativePremiumTime> selectedContracts;
                    long contractTime;
                    DailyCoinResult dailyCoins;
                    byte[] selectResult, selectedCooldowns, selectedEffects, selectedOptions, selectedNotices;
                    byte[]? dailyShopSelection;
                    IReadOnlyList<NativePacket> entryPackets;
                    try
                    {
                        _store.RecallStoreGoods(selected.Id);
                        PlanRecovery(RecoverClears(account.Id, selected.Id));
                        _store.PickTournamentCard(selected,settings,0,0,true);
                        recoveredTower=_store.PayTower(selected,settings);
                        _store.PayBloodResult(selected,settings);
                        var specialTown=settings.Towns.ChannelTown(channel);
                        loaded = _store.EnterTownOnSelection(account.Id, selected.Id, selectedTemplate, settings.Archive,
                            settings.Towns, _channelSchedule.DayStart(_time.GetUtcNow()),
                            settings.Fatigue.Maximum(_store.MaximumFatigueFactor, _store.WeekendFatigueEvent),
                            settings.Blacklist, _time.GetUtcNow().ToUnixTimeSeconds(), selectionRefunds, channel.IsPvpSkillTreeChannel,
                            selectionLetheNotices,preservePosition:specialTown!=null,
                            fairRewards:channel.Environment is 15 or 16 ? settings.PvpChannels.FairEquipment : null);
                        loaded = _store.ReleaseDueItemLocks(account.Id, loaded, selectedTemplate, settings.Archive,
                            _time.GetUtcNow().ToUnixTimeSeconds()).Loaded;
                        contractTime = _time.GetUtcNow().ToUnixTimeSeconds();
                        selectedContracts = _store.ActiveContracts(account.Id,contractTime);
                        selectResult = LobbyPackets.SelectResult(loaded, account.CreatedUtc, worldUid,
                            _store.GetCeraWallet(account.Id).Cera, selectedContracts);
                        long coolTimeNow = _time.GetUtcNow().ToUnixTimeSeconds();
                        var activeCoolTimes = loaded.State.CoolTimeItems
                            .Where(item => item.ExpireUtcSecond > coolTimeNow).ToArray();
                        selectedCooldowns = StackableUsePackets.ContinuousItemNotification(activeCoolTimes, coolTimeNow);
                        selectedEffects = StackableUsePackets.ContinuousItemNotification(
                            loaded.State.EffectItems.Where(item => item.ExpireUtcSecond > coolTimeNow).ToArray(), coolTimeNow);
                        channelPosition=null;
                        if(specialTown!=null)
                        {
                            if(!specialTown.Areas.TryGetValue(specialTown.GateArea,out var gate) ||
                                gate.Type!="[gate]" || gate.Arguments.Length<2)
                                throw new InvalidDataException($"专属城镇入口或坐标缺失：{specialTown.Resource}");
                            channelPosition=new(checked((byte)specialTown.Id),(byte)gate.Id,checked((ushort)gate.Arguments[0]),
                                checked((ushort)gate.Arguments[1]),loaded.State.Direction,0,0);
                        }
                        var entering=ChannelView(loaded);
                        if (!settings.Towns.Towns.TryGetValue(entering.State.Village, out var selectedTown))
                            throw new InvalidDataException($"角色所在城镇 {loaded.State.Village} 不在当前 PVF 中。");
                        visibleValues = (byte)(NativeGameOptionPackets.CharacterBaseVisible |
                            (loaded.Character.RosterGrowAvatarVisible ? NativeGameOptionPackets.GrowAvatarVisibleFlag : 0));
                        entryPackets = WorldPackets.Enter(entering, worldUid, channel, account, selectedTown, settings.Quests, settings.Skills,
                            settings.PvpGrades, channel.Environment == 15 ? null : selectedAuthority.Matching.RoomList(),
                            visibleValues, CurrentManage().Level, CharacterDisplay() with { PcRoom=selectedAuthority.PcRoomActive(loaded.Character) },
                            settings.Archive, _store.AccountCargo(account.Id));
                        dailyCoins=_store.DailyCoins(loaded.Character,settings,DailyCoinAction.Select);
                        loaded=dailyCoins.Owner;
                        selectedOptions = NativeCharacterOptionPackets.Notification(_store.LoadCharacterOption(account.Id, selected.Id));
                        selectedNotices = _store.NoticeList(account.Id, selected.Id);
                        dailyShopSelection = _store.DailyNpcShopSelection(settings.Archive, coolTimeNow);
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
                    displayedGuildCapacity = null;
                    contractEnds.Clear();
                    foreach (var row in selectedContracts) contractEnds[row.Type] = contractTime + row.Seconds;
                    pendingEffectExpiries.Clear();
                    foreach (var effect in loaded.State.EffectItems)
                        if (effect.NotifyOnExpiry) pendingEffectExpiries.Add(effect.ItemId, effect.ExpireUtcSecond);
                    publishedSkillGeneration = settings.Generation;
                    mailCursor = new NativeMailCursor(); mailboxLoaded = false;loadedItemMail.Clear();
                    var townView=ChannelView(loaded);
                    selectedAuthority.UpdateLocation(townView.State.Village, townView.State.Area, false,
                        IsGateArea(townView.State.Village, townView.State.Area));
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
                    if(recoveredTower!=null) await SendTowerGoldLimits(recoveredTower);
                    if (selectedContracts.Any(row => row.Type == 92))
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CONTRACT_OF_CUBE_INFO,
                            _store.ContractCubeSelection(selected.Id));
                    if (loaded.Character.BlacklistSince != 0)
                    {
                        using var notice = new PacketWriter();
                        notice.U32(loaded.Character.BlacklistSince);
                        notice.I32(loaded.Character.BlacklistPoints);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_BLACKLIST_PROBLEM_CHILD_TIME, notice.ToArray());
                    }
                    await Reply(CommandType.ENUM_CMDPACKET_AVATAR_COIN_COUNT,
                        LobbyPackets.AvatarCoinResult(_store.AvatarCoins(account.Id)));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_LOAD_COOLTIME_ITEM_INFO,
                        selectedCooldowns);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_LOAD_EFFECT_ITEM_INFO, selectedEffects);
                    foreach (var packet in selectionLetheNotices)
                        await Send(packet.Class,packet.Id,packet.Body);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_INFORM_NOTICE_2ND, selectedNotices);
                    displayedRedeemItems = loaded.State.RedeemItems;
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_REDEEM_LIST,
                        NativeTownEconomyPackets.RedeemList(displayedRedeemItems));
                    // The 85A combo mission reader dereferences the town actor at 0x126FAFE.
                    awaitingTownActor=loaded.State.PvpMissions!.Active.Keys.Any(kind=>kind is 31 or 32);
                    if(!awaitingTownActor)
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_PVP_MISSION_LIST,settings.PvpMissions.Packet(loaded.State.PvpMissions));
                    // NOTI124 and the real tutorial flags let the client
                    // decide whether to start/resume the introduction.
                    publishedDailyShops = dailyShopSelection;
                    if (dailyShopSelection != null)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_RESET_ONE_A_DAY_ITEM_SHOP, dailyShopSelection);
                    if(_worldSessions.Effects(channel).Current() is { } currentEffects)
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_GLOBAL_EFFECT_INFO,currentEffects);
                    await SendEventPanel(account.Id,settings);
                    nextCoinReset=dailyCoins.NextReset;
                    lastDailyCoinClaim=requestSequence;
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SHOP_COIN_EVENT,dailyCoins.Notice());
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_KIRI_CARGO_INFO,_store.KiriInfo(account.Id,_time.GetUtcNow()));
                    if(loaded.State.PartyTeleportUntil>0) await SendAuraCooldown(loaded.State);
                    var existingUsers = selectedAuthority.EnterWorld(townView, account, visibleValues, channel, CharacterDisplay());
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_WARROOM_INFO,
                        selectedAuthority.WarRoomList(settings.WarRooms));
                    AttendGuild(loaded);
                    if(loaded.State.GuildId>0)
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TODAY_GUILD_MEMBER,_store.GuildFeaturedMember(loaded.State.GuildId,false));
                    await PublishSchedules(settings.Schedules, true);
                    publishedEditions=[]; await PublishEditions();
                    var friends = _store.Friends(loaded.Character.Id);
                    if (friends.Count != 0)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_BUDDY_CONN_LIST,
                            NativeFriendPackets.List(friends, _worldSessions.FriendChannel));
                    foreach (byte[] minimum in existingUsers)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, minimum);
                    foreach (var packet in entryPackets)
                        await Send(packet.Class, packet.Id, packet.Body);
                    // NOTI70 at 0x5ADB10 applies the guild level through the actor created by USERINFO/AREA_USERS.
                    await SendGuildInfo(loaded);
                    await SendPcScrolls(loaded);
                    if(channel.Environment is 15 or 16)
                    {
                        using var bonusCount=new PacketWriter();bonusCount.U16(settings.PvpChannels.FairEquipment.BonusCount);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_PVP_BONUS_COUNT,bonusCount.ToArray());
                    }
                    await OfferFairEquipment(loaded,requestSequence);
                    if(loaded.State.GuildId>0 && _store.PendingGuildApplications(loaded.Character.Id) is >0 and int pendingCount)
                    {
                        using var reminder=new PacketWriter();reminder.U32(0);
                        reminder.Dstr(System.Text.Encoding.UTF8.GetBytes($"有 {pendingCount} 条入会申请待审核。"));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_MESSAGE,reminder.ToArray());
                    }
                    foreach (var page in NativeTitleBookPackets.List(loaded.State,settings.TitleBook))
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TITLE_BOOK_LIST,page);
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXPERT_JOB_INFO,WorldPackets.Profession(loaded.State,settings.ExpertJobs));
                    if (loaded.State.ItemMakingPoints.Any(p=>p!=0))
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TOTAL_ITEM_MAKING_SKILL_POINT,WorldPackets.ItemMakingPoints(loaded.State));
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACHIEVEMENT_LIST,NativeAchievement.List(loaded.State));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_DICTIONARY_TOTAL,
                        WorldPackets.ItemDictionary(loaded.State));
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE,settings.Acceleration.Packet(loaded.State));
                    foreach (var refund in selectionRefunds)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_SP_RETURN_INFO, SkillPackets.PointReturn(refund));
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
                    var currentBox = loaded.State.CollectionBoxes.GetValueOrDefault(settings.CollectionBox.Id) ?? settings.CollectionBox.Default;
                    if(settings.CollectionBox.AcceptsExpiry(currentBox.Expiry))
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_COLLECT_BOX,
                            settings.CollectionBox.Packet(currentBox,_time.GetUtcNow().ToUnixTimeSeconds()));
                    else
                        Log($"COLLECT_BOX unavailable box={currentBox.Id} saved={currentBox.Expiry} expected={settings.CollectionBox.BaseExpiry}..{settings.CollectionBox.MaximumExpiry}");
                    if (_store.RestoreStriker(loaded.Character,settings) is { } savedStriker)
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TAG_CHARACTER_INFO,
                            WorldPackets.Strikers([(worldUid,savedStriker)],CharacterDisplay(),settings));
                    await RefreshChatEmoticons();
                    Log($"SELECT_CHARACTER account={account.Id} worldUid={worldUid} slot={selectSlot} character={selected.Id} entry=sent village={loaded.State.Village} area={loaded.State.Area}");
                    break;
                case CommandType.ENUM_CMDPACKET_DISJOINT_AVATAR:
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp ||
                        selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore || selectedAuthority.InWarRoom)
                    {await Reply(command,[0,19]);break;}
                    if(requestSequence<=lastEmblemCompound) {await Reply(command,[0,17]);break;}
                    if(!TryReadTutorialRequest(command,body,bytes=>{
                        var r=new PacketReader(bytes);var value=(Slot:r.U16(),Item:r.I32());r.EndWithCipherTail();return value;
                    },out var splitAvatar)) break;
                    try
                    {
                        var split=_store.DisassembleAvatar(activeCharacter.Character,settings,splitAvatar.Slot,splitAvatar.Item);
                        if(split.Owner==null) {await Reply(command,[0,split.Error]);break;}
                        activeCharacter=split.Owner;lastEmblemCompound=requestSequence;
                        await Reply(command,split.Reply!);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.AvatarList(activeCharacter.State));
                        foreach(int slot in split.Slots!) await SendInventorySource(activeCharacter.State,0,checked((short)slot));
                    }
                    catch(Exception e) when(e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    {Log($"DISJOINT_AVATAR reason={e.Message}");await Reply(command,[0,22]);}
                    break;
                case CommandType.ENUM_CMDPACKET_COMPOUND_EMBLEM:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen ||
                        selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore || channel.IsPvp)
                    { await Reply(command,[0,19]); break; }
                    if (requestSequence <= lastEmblemCompound ||
                        !TryReadTutorialRequest(command,body,EmblemPair.Read,out var emblemPair))
                    { await Reply(command,[0,17]); break; }
                    try
                    {
                        var combined=_store.CombineEmblems(activeCharacter.Character,settings,emblemPair);
                        if (combined.Owner==null) { await Reply(command,[0,combined.Error]); break; }
                        activeCharacter=combined.Owner; lastEmblemCompound=requestSequence;
                        await Reply(command,combined.Reply!);
                        foreach(int slot in combined.Slots!) await SendInventorySource(activeCharacter.State,0,checked((short)slot));
                        if(combined.Mail) _worldSessions.PublishMail(account.Id,activeCharacter.Character.Id);
                    }
                    catch(Exception ex) when(ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"COMPOUND_EMBLEM reason={ex.Message}"); await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_AVATAR_RECHARGE_JPN:
                    if (activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade ||
                        selectedAuthority.BusyPrivateStore || channel.IsPvp) { await Reply(command,[0,7]); break; }
                    if (requestSequence<=lastAvatarEmblems || !TryReadTutorialRequest(command,body,bytes=>{
                        var reader=new PacketReader(bytes);
                        var slots=(Stone:reader.U16(),Avatar:reader.U16());
                        reader.EndWithCipherTail(); return slots;
                    },out var rechargeSlots)) { await Reply(command,[0,17]); break; }
                    try
                    {
                        var charge=_store.RechargeAvatar(activeCharacter.Character,settings,rechargeSlots.Stone,rechargeSlots.Avatar);
                        if (charge.Owner==null) { await Reply(command,[0,charge.Error]); break; }
                        lastAvatarEmblems=requestSequence;
                        activeCharacter=charge.Owner;
                        await SendInventorySource(activeCharacter.State,0,checked((short)rechargeSlots.Stone));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            WorldPackets.AvatarList(activeCharacter.State,rechargeSlots.Avatar));
                        using var answer=new PacketWriter();
                        answer.Byte(1); answer.I32(charge.Value); answer.I32(charge.Added); answer.U16(rechargeSlots.Avatar);
                        await Reply(command,answer.ToArray());
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"AVATAR_RECHARGE slot={rechargeSlots.Avatar} reason={ex.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_EMBLEM:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen ||
                        selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore || channel.IsPvp)
                    { await Reply(command,[0,19]); break; }
                    if (requestSequence <= lastAvatarEmblems ||
                        !TryReadTutorialRequest(command,body,AvatarEmblemRequest.Read,out var emblemRequest))
                    { await Reply(command,[0,17]); break; }
                    try
                    {
                        var inlaid = _store.InlayEmblems(activeCharacter.Character,settings,emblemRequest);
                        if (inlaid.Owner == null) { await Reply(command,[0,inlaid.Error]); break; }
                        activeCharacter = inlaid.Owner;
                        lastAvatarEmblems = requestSequence;
                        foreach (var material in inlaid.Materials)
                            await SendInventorySource(activeCharacter.State,0,checked((short)material.Slot));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            WorldPackets.AvatarList(activeCharacter.State,emblemRequest.AvatarSlot));
                        using var response = new PacketWriter();
                        response.Byte(1); response.Byte((byte)inlaid.Materials.Count);
                        foreach (var material in inlaid.Materials)
                        {
                            response.U16(material.Slot);
                            response.I32(material.Left);
                        }
                        await Reply(command,response.ToArray());
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"USE_EMBLEM character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_AVATAR_HIDDEN_OPTION_CHANGE:
                    if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen || channel.IsPvp ||
                        selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore || requestSequence<=lastHiddenOption)
                    { await Reply(command,[0,7]);break; }
                    if(!TryReadTutorialRequest(command,body,HiddenOptionRequest.Read,out var changeHidden)) break;
                    try
                    {
                        var changed=_store.ChangeHiddenOption(activeCharacter.Character,settings,changeHidden);
                        if(changed.Owner==null) { await Reply(command,[0,changed.Error]);break; }
                        activeCharacter=changed.Owner;
                        lastHiddenOption=requestSequence;
                        await SendInventorySource(activeCharacter.State,0,(short)changeHidden.Material);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            WorldPackets.AvatarList(activeCharacter.State,changeHidden.Avatar));
                        using var response=new PacketWriter();
                        response.Byte(1);response.U16(changeHidden.Avatar);response.U16(changed.Option);
                        await Reply(command,response.ToArray());
                    }
                    catch(Exception e) when(e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    {Log($"AVATAR_HIDDEN slot={changeHidden.Avatar} reason={e.Message}");await Reply(command,[0,19]);}
                    break;
                case CommandType.ENUM_CMDPACKET_ADD_AVATAR_SOCKET:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen)
                    { await Reply(command,[0,17]); break; }
                    if (selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore || channel.IsPvp ||
                        requestSequence <= lastAvatarSocket)
                    { await Reply(command,[0,19]); break; }
                    if (!TryReadTutorialRequest(command,body,AvatarSocketRequest.Read,out var socketRequest)) break;
                    try
                    {
                        var opened = _store.OpenAvatarSockets(activeCharacter.Character,settings,socketRequest);
                        if (opened.Owner == null) { await Reply(command,[0,opened.Error]); break; }
                        activeCharacter = opened.Owner;
                        lastAvatarSocket = requestSequence;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            WorldPackets.AvatarList(activeCharacter.State,socketRequest.AvatarSlot));
                        using var socketReply = new PacketWriter();
                        socketReply.Byte(1); socketReply.U16(socketRequest.AvatarSlot); socketReply.U16(socketRequest.MaterialSlot);
                        await Reply(command,socketReply.ToArray());
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"AVATAR_SOCKET character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command,[0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_CARGO_TRANSPORT_ITEM:
                    if (activeCharacter == null || selectedAuthority.InTrade || selectedAuthority.BusyPrivateStore)
                    { await Reply(command,[0,7]); break; }
                    if (requestSequence <= lastCargoTransport || !TryReadTutorialRequest(command,body,CargoTransportRequest.Read,out var transport))
                    { await Reply(command,[0,19]); break; }
                    int stonePlace = channel.IsPvp ? 3 : tutorialDungeonStarted ? 2 :
                        dungeonSelectionOpen ? 0 : IsSeriaRoom(activeCharacter.State.Village,activeCharacter.State.Area) ? 4 : 1;
                    try
                    {
                        var result = _store.TransportEquipment(activeCharacter.Character,settings,transport,stonePlace);
                        if (result.Owner != null) { activeCharacter = result.Owner; lastCargoTransport = requestSequence; }
                        await Reply(command,result.Reply);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"CARGO_TRANSPORT character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command,[0,7]); }
                    break;
                case CommandType.ENUM_CMDPACKET_UPGRADE_CARGO:
                case CommandType.ENUM_CMDPACKET_UPGRADE_INVENTORY:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || requestSequence <= lastCapacityTicket)
                    { await Reply(command, [0, 19]); break; }
                    if (!TryReadTutorialRequest(command, body, bytes =>
                    {
                        var reader = new PacketReader(bytes);
                        short slot = unchecked((short)reader.U16());
                        reader.EndWithCipherTail();
                        return slot;
                    }, out short capacitySlot)) break;
                    bool isCargo = command == CommandType.ENUM_CMDPACKET_UPGRADE_CARGO;
                    int capacityPlace = channel.IsPvp ? 3 : IsSeriaRoom(activeCharacter.State.Village, activeCharacter.State.Area) ? 4 : 1;
                    try
                    {
                        var expansion = _store.UseCapacityTicket(activeCharacter.Character, settings, capacitySlot, isCargo, capacityPlace);
                        if (expansion.Updated == null) { await Reply(command, [0, expansion.Error]); break; }
                        activeCharacter = expansion.Updated;
                        lastCapacityTicket = requestSequence;
                        await SendInventorySource(activeCharacter.State, 0, capacitySlot);
                        using var changedCapacity = new PacketWriter();
                        changedCapacity.U16(isCargo ? (ushort)1 : (ushort)11);
                        changedCapacity.U16(isCargo ? activeCharacter.State.CargoCapacity : activeCharacter.State.InventoryCapacity);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CERA_SPECIALITEM, changedCapacity.ToArray());
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"CAPACITY_TICKET character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command, [0, 17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_CREATE_ACCOUNT_CARGO:
                case CommandType.ENUM_CMDPACKET_UPGRADE_ACCOUNT_CARGO:
                case CommandType.ENUM_CMDPACKET_DEPOSIT_MONEY:
                case CommandType.ENUM_CMDPACKET_WITHDRAW_MONEY:
                    if (activeCharacter == null || requestSequence <= lastCargoSequence) break;
                    bool transfer = command is CommandType.ENUM_CMDPACKET_DEPOSIT_MONEY or CommandType.ENUM_CMDPACKET_WITHDRAW_MONEY;
                    int cargoAmount = 0;
                    if (transfer && !TryReadTutorialRequest(command, body, InventoryPackets.ReadCargoMoney, out cargoAmount)) break;
                    NativeCargoAction? cargoAction;
                    try
                    {
                        cargoAction = _store.ChangeAccountCargo(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings, command, cargoAmount);
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        Log($"ACCOUNT_CARGO unavailable character={activeCharacter.Character.Id} reason={e.Message}");
                        await Reply(command, [0, 1]);
                        break;
                    }
                    if (cargoAction == null) break;
                    if (cargoAction.Error != 0) { await Reply(cargoAction.Reply, [0, cargoAction.Error]); break; }
                    activeCharacter = cargoAction.Loaded;
                    lastCargoSequence = requestSequence;
                    if (!transfer)
                    {
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                            InventoryPackets.CargoCost(activeCharacter.State, cargoAction.Material));
                        await Reply(command, [1]);
                    }
                    else
                    {
                        using var balance = new PacketWriter();
                        balance.Byte(1); balance.I32(cargoAction.Cargo!.Money);
                        await Reply(command, balance.ToArray());
                    }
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
                    bool gmTurnIn = gmReadyQuests.Contains(finishRequest.QuestId) && gameMasterMode && _store.GameMasterLevel(account.Id) is > 0;
                    // The repeatable-material dialog computes zero affordable runs even after GM readiness.
                    if (gmTurnIn && finishRequest.Multiplier == 0 && finishDefinition.Grade == 4 &&
                        finishDefinition.TriggerType is "[seeking]" or "[seek n meet npc]")
                        finishRequest = finishRequest with { Multiplier = 1 };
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
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, settings.Quests, settings.QuestRewards, finishRequest, gmTurnIn);
                        if (finished.Error == 0)
                        {
                            gmReadyQuests.Remove(finishRequest.QuestId);
                            if (finished.Definition?.RewardType == "[expert job]")
                            {
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXPERT_JOB_INFO,WorldPackets.Profession(finished.Loaded.State,settings.ExpertJobs));
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Minimum(finished.Loaded,worldUid,channel,account,visibleValues,CharacterDisplay()));
                                selectedAuthority.PublishCharacterAppearance(finished.Loaded,account,channel,visibleValues,CharacterDisplay());
                            }
                            if (finished.Definition?.RewardType == "[creature evolution]")
                            {
                                await NotifyCreatureEvolution(finished.Definition.RewardData[0],finished.Loaded.State);
                            }
                            if (finished.Definition?.RewardType == "[title]")
                                foreach (var page in NativeTitleBookPackets.List(finished.Loaded.State,settings.TitleBook))
                                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TITLE_BOOK_LIST,page);
                            if (finished.Definition?.RewardType is "[grow type]" or "[awakening type]")
                            {
                                var changed = finished.Loaded;
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO,WorldPackets.Skills(changed,settings.Skills));
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Detail(changed,worldUid,visibleValues,CurrentManage().Level,CharacterDisplay(),settings.Archive));
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Minimum(changed,worldUid,channel,account,visibleValues,CharacterDisplay()));
                                selectedAuthority.PublishCharacterAppearance(changed,account,channel,visibleValues,CharacterDisplay());
                            }
                            if (finished.Definition?.QuestPoint > 0)
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CHARAC_QP_POINT,
                                    QuestPackets.QuestPoints(finished.Loaded.State));
                            bool leveled = finished.Loaded.Character.Level != activeCharacter.Character.Level;
                            if (leveled) await SendProgressionChanges(activeCharacter, finished.Loaded);
                            activeCharacter = finished.Loaded;
                            if (leveled)
                            {
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, WorldPackets.Minimum(activeCharacter, worldUid, channel, account, visibleValues, CharacterDisplay()));
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay(), settings.Archive));
                            }
                            if (finished.Experience > 0)
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_EXP,
                                    WorldPackets.Experience(activeCharacter,new NativeHuntingExperience(0,0,0,PremiumBonus:finished.PremiumExperience)));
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
                                QuestPackets.AcceptableList(finished.Loaded, settings.Quests));
                        }
                        Log($"QUEST_FINISH account={account.Id} character={activeCharacter.Character.Id} quest={finishRequest.QuestId} error={finished.Error} exp={finished.Experience} inserted={finished.Granted.Count}");
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        await Reply(command, [0, 1]);
                        Log($"QUEST_FINISH unavailable account={account.Id} quest={finishRequest.QuestId} reason={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_USE_RENAME_CARD:
                    if (activeCharacter == null || requestSequence <= lastRenameCard || tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.InTrade ||
                        selectedAuthority.InPvpRoom || channel.Environment is 15 or 16)
                    { await Reply(command, [0, 19]); break; }
                    if (!TryReadTutorialRequest(command, body, bytes =>
                    {
                        var reader = new PacketReader(bytes);
                        short slot = unchecked((short)reader.U16());
                        reader.EndWithCipherTail();
                        return slot;
                    }, out short cardSlot)) break;
                    (byte Error, WorldState? Updated) useCard;
                    try { useCard = _store.UseCharacterRenameCard(activeCharacter.Character, cardSlot, settings); }
                    catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
                    { Log($"USE_RENAME_CARD character={activeCharacter.Character.Id} reason={ex.Message}"); await Reply(command, [0, 17]); break; }
                    if (useCard.Updated == null) { await Reply(command, [0, useCard.Error]); break; }
                    lastRenameCard = requestSequence;
                    await SendInventorySource(useCard.Updated, 0, cardSlot);
                    await Reply(command, [1]);
                    goto case CommandType.ENUM_CMDPACKET_RETURN_SELECT_CHARACTER;
                case CommandType.ENUM_CMDPACKET_RETURN_SELECT_CHARACTER:
                    // Native DisPatcher_ReturnToSelectCharacter ignores the
                    // request body, requires gameplay state >2 and rejects
                    // village 7 with error 19. The local gameplay state is
                    // represented by the actually loaded character/session.
                    if (activeCharacter == null || (command == CommandType.ENUM_CMDPACKET_RETURN_SELECT_CHARACTER && activeCharacter.State.Village == 7))
                    {
                        await Reply(command, [0, 19]);
                        Log($"RETURN_SELECT_CHARACTER rejected account={account.Id} active={activeCharacter != null}");
                        break;
                    }
                    int leavingCharacterId = activeCharacter.Character.Id;
                    inspectedStrikerSkills.Clear();
                    // All supported tutorial progress/level changes are
                    // already committed through LocalStore transactions.
                    // Discard only the per-session dungeon and selected-user
                    // authority; preserve the authenticated account and DB.
                    craneRound.Dispose();
                    fairSkillSession.Role=0;
                    activeCharacter = null;
                    channelPosition=null;
                    nextStaminaTimer = null;
                    awaitingTownActor=false;
                    nextCoinReset=null;
                    revivalBlessingUntil=null; lastTimedItemUse=null;
                    gameMasterMode = false; gmReadyQuests.Clear(); gmAutoPass=false; gmChronicle=null; gmNextUpgrade = null; gmResultRank = null; gmBlockNextDungeon = false;
                    sessionOnlyCoolTimes.Clear();
                    contractEnds.Clear();
                    pendingEffectExpiries.Clear();
                    selectedAuthority.Clear(); nextClearRecovery = null;
                    accelerationBuffSent = false;
                    championBuffSent=0;
                    guildName = null;
                    guildAddress = [];
                    partyVisit = null;
                    partyLoadDue = null;
                    partyRewardRun = null;
                    returnTownDeadline = null;
                    tutorialDungeonStarted = false;
                    dungeonSelectionOpen = false;
                    tutorialRun = null;
                    tournamentRun = null;
                    bloodRun = null;
                    deathTowerRun = null;
                    bossTowerRun=null;
                    altarOpen = false;
                    altarRun = null;
                    initialSelectionDungeon = null;
                    globalTutorialSelected = false;
                    sessionResources.LeaveDungeon();
                    characterStatistics = null; playResult = null;
                    roster = _store.Characters(account.Id);
                    await Reply(CommandType.ENUM_CMDPACKET_RETURN_SELECT_CHARACTER, [1]);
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
                case CommandType.ENUM_CMDPACKET_PARTY_TELEPORT:
                    if(activeCharacter!=null && TryReadTutorialRequest(command,body,bytes=>
                    {
                        var r=new PacketReader(bytes); var destination=new TownAreaRequest(r.Byte(),r.Byte(),r.U16(),r.U16(),r.Byte(),0,0);
                        r.EndWithCipherTail(); return destination;
                    },out var partyDestination))
                        await Reply(command,channelPosition.HasValue ? [0,19,partyDestination.Village,0,0,0,0] :
                            selectedAuthority.BeginTravel(partyDestination,settings,gameMasterMode,_time.GetUtcNow().ToUnixTimeSeconds()));
                    break;
                case CommandType.ENUM_CMDPACKET_PARTY_TELEPORT_CONFIRM:
                    if(activeCharacter!=null && TryReadTutorialRequest(command,body,bytes=>
                    { var r=new PacketReader(bytes); byte answer=r.Byte(); r.EndWithCipherTail(); return answer; },out var partyAnswer))
                        await Reply(command,selectedAuthority.ConfirmTravel(partyAnswer,settings,_time.GetUtcNow().ToUnixTimeSeconds()));
                    break;
                case CommandType.ENUM_CMDPACKET_TELEPORT:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body, NativeTeleportPackets.Read, out var teleport)) break;
                    if (tutorialDungeonStarted || channel.IsPvp || dungeonSelectionOpen || channelPosition.HasValue)
                    { await Reply(command, [0, 19]); break; }
                    if (requestSequence <= lastTeleportSequence) break;
                    TownTeleportResult? travel;
                    try
                    {
                        travel = _store.TeleportWithPotion(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings, teleport,
                            IsSeriaRoom(activeCharacter.State.Village, activeCharacter.State.Area) ? 4 : 1, _time.GetUtcNow(),
                            sessionOnlyCoolTimes.Select(entry => new WorldCoolTimeItem(entry.Key, entry.Value)).ToArray());
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException or OverflowException)
                    {
                        Log($"TELEPORT unavailable character={activeCharacter.Character.Id} reason={e.Message}");
                        await Reply(command, [0, 17]);
                        break;
                    }
                    if (travel == null) break;
                    if (travel.Use.Error != 0)
                    {
                        await Reply(CommandType.ENUM_CMDPACKET_USE_STACKABLE, StackableUsePackets.Result(teleport.StackableUse, travel.Use.Error));
                        await Reply(command, [0, 17]);
                        break;
                    }
                    lastTeleportSequence = requestSequence;
                    activeCharacter = travel.Use.Loaded;
                    if (travel.Use.SessionCooldown is { } cooldown) sessionOnlyCoolTimes[cooldown.ItemId] = cooldown.ExpireUtcSecond;
                    await Reply(CommandType.ENUM_CMDPACKET_USE_STACKABLE, StackableUsePackets.Result(teleport.StackableUse, 0));
                    var arrived = activeCharacter.State;
                    bool privateGate = IsGateArea(arrived.Village, arrived.Area);
                    if (travel.AreaChanged)
                    {
                        selectedAuthority.UpdateLocation(arrived.Village, arrived.Area, false, privateGate);
                        foreach (var packet in WorldPackets.TownAreaEntry(activeCharacter, worldUid, settings.Towns.Towns[arrived.Village], visibleValues))
                            await Send(packet.Class, packet.Id, packet.Body);
                    }
                    if (!privateGate)
                    {
                        var arrival = NativeTeleportPackets.Position(worldUid, checked((ushort)arrived.X), checked((ushort)arrived.Y));
                        selectedAuthority.PublishTownPosition(arrival, NotificationType.ENUM_NOTIPACKET_TELEPORT);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_TELEPORT, arrival);
                    }
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                        InventoryPackets.UpdatedSlot(arrived, new(0, teleport.Slot, 0)));
                    await Reply(command, NativeTeleportPackets.Success(teleport.Slot, travel.ItemId));
                    break;
                case CommandType.ENUM_CMDPACKET_SET_USER_AREA:
                    if (selectedAuthority.InWarRoom) break;
                    if (!TryReadTutorialRequest(command, body, SessionReports.TownArea, out var areaRequest)) break;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen) break;
                    try
                    {
                        if(channelPosition is { } local)
                        {
                            var town=settings.Towns.ChannelTown(channel)!;
                            if(areaRequest.Village!=town.Id || !town.Areas.ContainsKey(areaRequest.Area))
                            { await Reply(command,[0,21,0]);break; }
                            if(local.Area==areaRequest.Area) break;
                            channelPosition=areaRequest;
                            selectedAuthority.UpdateLocation(town.Id,areaRequest.Area,false,IsGateArea(town.Id,areaRequest.Area));
                            foreach(var packet in WorldPackets.TownAreaEntry(ChannelView(activeCharacter),worldUid,town,visibleValues))
                                await Send(packet.Class,packet.Id,packet.Body);
                            break;
                        }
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
                        await PublishTownMissions(activeCharacter);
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
                    if (selectedAuthority.InWarRoom) break;
                    if (!TryReadTutorialRequest(command, body, SessionReports.TownPosition, out var position)) break;
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen) break;
                    try
                    {
                        if(channelPosition is { } local)
                            channelPosition=local with {X=position.X,Y=position.Y,Direction=position.Direction};
                        else activeCharacter = _store.MoveTownPosition(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, position);
                        await PublishTownMissions(activeCharacter);
                        bool visible = (visibleValues & NativeGameOptionPackets.CharacterBaseVisible) != 0;
                        // Area::insert_user sends the gate roster privately and returns before adding a member.
                        var positioned=ChannelView(activeCharacter).State;
                        if (visible && IsGateArea(positioned.Village, positioned.Area)) break;
                        byte[] positionBody = WorldPackets.TownPosition(worldUid, position);
                        if (visible) selectedAuthority.PublishTownPosition(positionBody);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_POSITION, positionBody);
                    }
                    catch (InvalidDataException e) { Log($"TOWN_POSITION rejected account={account.Id} reason={e.Message}"); }
                    break;
                case CommandType.ENUM_CMDPACKET_REQUEST_PEER:
                case CommandType.ENUM_CMDPACKET_RESPONSE_PEER:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || requestSequence <= lastPartySequence) break;
                    bool responding = command == CommandType.ENUM_CMDPACKET_RESPONSE_PEER;
                    if (!TryReadTutorialRequest(command, body, bytes => NativePartyPeer.Read(bytes, !responding), out var peer)) break;
                    if (peer.Type is >= 5 and <= 8)
                    {
                        byte err = selectedAuthority.EnchantPeer(peer,responding);
                        if (err != 0) await Reply(command,[0,err,peer.Type]);
                        else
                        {
                            lastPartySequence = requestSequence;
                            if (responding) await Reply(command,[1,(byte)peer.Target,(byte)(peer.Target >> 8),peer.Type]);
                        }
                        break;
                    }
                    if (peer.Type == 1)
                    {
                        byte tradeError = channel.IsPvp ? (byte)19 : selectedAuthority.TradePeer(peer.Target, peer.Input, responding, settingsLease);
                        if (tradeError == 255) break;
                        if (tradeError != 0) await Reply(command, [0, tradeError, 1]);
                        else
                        {
                            lastPartySequence = requestSequence;
                            if (responding) await Reply(command, [1, (byte)peer.Target, (byte)(peer.Target >> 8), 1, 0]);
                        }
                        break;
                    }
                    if (peer.Type != 0) { Log($"PEER unsupported type={peer.Type}"); break; }
                    byte peerError = channel.IsPvp ? (byte)19 : selectedAuthority.PartyPeer(peer.Target, peer.Input, peer.Extension, responding);
                    if (peerError != 0) await Reply(command, [0, peerError, peer.Type]);
                    else lastPartySequence = requestSequence;
                    break;
                case CommandType.ENUM_CMDPACKET_CHANGE_PARTY_MEMBER_POSITION:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || requestSequence <= lastPartySequence) break;
                    if (!TryReadTutorialRequest(command, body, bytes =>
                    {
                        var r = new PacketReader(bytes);
                        var move = (Origin: r.Byte(), Direction: r.Byte());
                        r.EndWithCipherTail();
                        return move;
                    }, out var seatMove)) break;
                    var seatReply = selectedAuthority.MovePartySeat(seatMove.Origin, seatMove.Direction);
                    if (seatReply == null) break;
                    if (seatReply[0] == 1) lastPartySequence = requestSequence;
                    await Reply(command, seatReply);
                    break;
                case CommandType.ENUM_CMDPACKET_WALKOUT_PARTY_MEMBER:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || requestSequence <= lastPartySequence) break;
                    if (!TryReadTutorialRequest(command, body, bytes =>
                    {
                        var r = new PacketReader(bytes);
                        byte seat = r.Byte();
                        r.EndWithCipherTail();
                        return seat;
                    }, out byte removeSeat)) break;
                    byte removeError = selectedAuthority.RemovePartyMember(removeSeat);
                    if (removeError == 0) lastPartySequence = requestSequence;
                    else await Reply(command, [0, removeError]);
                    break;
                case CommandType.ENUM_CMDPACKET_SET_PARTY_INFO:
                case CommandType.ENUM_CMDPACKET_LEAVE_PARTY:
                    if (activeCharacter == null || tutorialDungeonStarted || dungeonSelectionOpen || requestSequence <= lastPartySequence) break;
                    byte partyError;
                    if (command == CommandType.ENUM_CMDPACKET_LEAVE_PARTY) partyError = selectedAuthority.LeaveParty();
                    else
                    {
                        if (!TryReadTutorialRequest(command, body, NativePartySettings.Read, out var partySettings)) break;
                        partyError = _store.HasRestrictedPartyTitle(partySettings.Title) ? (byte)159 : selectedAuthority.SetPartyInfo(partySettings);
                    }
                    if (partyError == 0) lastPartySequence = requestSequence;
                    else await Reply(command, [0, partyError]);
                    break;
                case CommandType.ENUM_CMDPACKET_ENTER_SELECT_DUNGEON:
                    if (selectedAuthority.InTrade || selectedAuthority.InWarRoom) break;
                    if(selectedAuthority.InMarble)
                    {
                        if(activeCharacter==null || tutorialDungeonStarted || dungeonSelectionOpen) break;
                        using var boardLease=selectedAuthority.MarbleDungeonResources();
                        if(boardLease==null) { await Reply(command,[0,19]);break; }
                        sessionResources.SelectDungeon(boardLease);
                        initialSelectionDungeon=null; globalTutorialSelected=false; dungeonSelectionOpen=true;
                        foreach(var notice in WorldPackets.EnterDungeonSelection(activeCharacter,worldUid,visibleValues,
                            CurrentManage().Level,CharacterDisplay(),boardLease.Resources.Archive)) await Send(notice.Class,notice.Id,notice.Body);
                        break;
                    }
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
                    if (selectedAuthority.OpenPartyDungeon(settingsLease, CharacterDisplay()) is byte selectorError)
                    {
                        if (selectorError != 0) await Reply(command, [0, selectorError]);
                        break;
                    }
                    initialSelectionDungeon = LocalStore.HasLeftIntroduction(activeCharacter.State)
                        ? null : NativeTutorial.DungeonIdFor(activeCharacter.Character.Job);
                    globalTutorialSelected = false;
                    sessionResources.SelectDungeon(settingsLease);
                    var selecting=ChannelView(activeCharacter);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_AREA,
                        WorldPackets.TutorialEntryVanished(selecting, worldUid, visibleValues));
                    selectedAuthority.UpdateLocation(selecting.State.Village, selecting.State.Area, true, false);
                    foreach (var packet in WorldPackets.EnterDungeonSelection(selecting, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay(), settings.Archive,_store.BloodJackpot()))
                        await Send(packet.Class, packet.Id, packet.Body);
                    dungeonSelectionOpen = true;
                    Log(initialSelectionDungeon == null ? $"DUNGEON_SELECT ready uid={account.Id} introductionComplete=True"
                        : $"TUTORIAL_SELECT ready uid={account.Id} dungeon={initialSelectionDungeon}");
                    break;
                case CommandType.ENUM_CMDPACKET_REGISTER_QUICK_PARTY:
                case CommandType.ENUM_CMDPACKET_CANCEL_QUICK_PARTY:
                case CommandType.ENUM_CMDPACKET_DIRECT_ENTRANCE_DUNGEON_QUICK_PARTY:
                    if (activeCharacter == null || !dungeonSelectionOpen || tutorialDungeonStarted) break;
                    try
                    {
                        byte matchError;
                        if (command == CommandType.ENUM_CMDPACKET_REGISTER_QUICK_PARTY)
                        {
                            var match = new PacketReader(body);
                            ushort map = match.U16(); byte mode = match.Byte(); match.EndWithCipherTail();
                            matchError = selectedAuthority.RegisterQuickParty(map,mode,settingsLease);
                        }
                        else matchError = command == CommandType.ENUM_CMDPACKET_CANCEL_QUICK_PARTY
                            ? selectedAuthority.CancelQuickParty() : selectedAuthority.StartQuickParty();
                        await Reply(command, matchError == 0 ? [1] : command == CommandType.ENUM_CMDPACKET_REGISTER_QUICK_PARTY
                            ? [0,matchError,0,0,0] : [0,matchError]);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or IOException or OverflowException or Microsoft.Data.Sqlite.SqliteException)
                    { Log($"QUICK_PARTY session={id} reason={ex.Message}"); await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_FIGHT_VILLAGE_MONSTER:
                    if(activeCharacter==null || channel.IsPvp || tutorialDungeonStarted || dungeonSelectionOpen ||
                        selectedAuthority.HasTownParty || selectedAuthority.InTrade || selectedAuthority.InWarRoom || selectedAuthority.InMarble ||
                        selectedAuthority.BusyPrivateStore || selectedAuthority.HasDisjointStore) {await Reply(command,[0,19]);break;}
                    if(!TryReadTutorialRequest(command,body,b=>{var r=new PacketReader(b);ushort uid=r.U16();r.EndWithCipherTail();return uid;},out ushort villageUid)) break;
                    var fightRequest=selectedAuthority.FightVillageMob(villageUid,activeCharacter.State);
                    if(fightRequest.Fight is not { } fight) {await Reply(command,[0,fightRequest.Error]);break;}
                    try
                    {
                        var definition=settings.Dungeons.Get(fight.Rule.Dungeon);
                        var maze=definition.Mazes.Single();
                        var fightScene=NativeDungeonSceneLoader.Load(settings.Archive,activeCharacter.Character.Job,definition,maze,
                            maze.Starts.Single(),maze.Bosses.Single(),settings.Maps) with {VillageFight=true};
                        var fightRun=new TutorialRun(fightScene,checked((ushort)Random.Shared.Next(1000,50000)),_time,
                            monsterDrops:_tutorialDropGenerator(settings.Archive));
                        var fightPackets=WorldPackets.StartTutorialDungeon(fightScene,fightRun.Current);
                        sessionResources.SelectDungeon(settingsLease);
                        tutorialRun=fightRun; tutorialDungeonStarted=true; globalTutorialSelected=false;
                        characterStatistics=null; playResult=null; returnTownDeadline=null;
                        selectedAuthority.UpdateLocation(activeCharacter.State.Village,activeCharacter.State.Area,true,false);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FIGHT_VILLAGE_MONSTER,[]);
                        foreach(var pkt in fightPackets) await Send(pkt.Class,pkt.Id,pkt.Body);
                        fightRun.AwaitRoomLoad(_time.GetUtcNow().ToUnixTimeMilliseconds(),requestSequence);
                        await Reply(command,[1]);
                    }
                    catch(InvalidDataException invasionError)
                    {
                        selectedAuthority.FinishVillageFight(fight,false);
                        Log($"VILLAGE_FIGHT dungeon={fight.Rule.Dungeon} reason={invasionError.Message}");await Reply(command,[0,21]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_FINISH_VILLAGE_MONSTER_FIGHTING:
                    if(selectedAuthority.CurrentInvasionFight is not { } finishedFight || tutorialRun?.Current.Loaded!=true)
                    { await Reply(command,[0,19]);break; }
                    bool villageCleared=tutorialRun.Current.Cleared;
                    if(villageCleared) selectedAuthority.FinishVillageFight(finishedFight,true);
                    await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FINISH_VILLAGE_MONSTER_FIGHTING,[villageCleared?(byte)1:(byte)0]);
                    await ReturnToTown("village-fight-finish");
                    await Reply(command,[1]);
                    break;
                case CommandType.ENUM_CMDPACKET_SELECT_DUNGEON:
                    if (gmBlockNextDungeon && gameMasterMode && activeCharacter != null && _store.GameMasterLevel(account.Id) is > 0)
                    {
                        gmBlockNextDungeon = false; await Reply(command,[0,19]); break;
                    }
                    selectedAuthority.SetDisguise(null);
                    if (selectedAuthority.QuickPartyPending) { await Reply(command,[0,19]); break; }
                    if (activeCharacter == null || tutorialDungeonStarted)
                    {
                        Log($"TUTORIAL_DUNGEON rejected uid={account.Id} selectionOpen={dungeonSelectionOpen}");
                        break;
                    }
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadSelectDungeon, out var dungeonRequest)) break;
                    ushort dungeonId = dungeonRequest.DungeonId; byte difficulty = dungeonRequest.Difficulty;
                    byte dungeonMode = dungeonRequest.Mode; byte requestFlag = dungeonRequest.Flag;
                    if (altarOpen)
                    {
                        int errorCode = 8;
                        var ridable = activeCharacter.State.Altar;
                        if (ridable is { FreeTickets: <= 0 }) errorCode = 245;
                        else if (ridable != null && dungeonMode == 4 && requestFlag == 0 && difficulty <= 2 &&
                            ridable.StageStars.ContainsKey(dungeonId) && settings.AltarStages.Stages.TryGetValue(dungeonId,out var stage) && !stage.Survival)
                        {
                            try
                            {
                                altarRun = new(settings,ridable,stage,difficulty,requestSequence);
                                sessionResources.SelectDungeon(settingsLease);
                                tutorialDungeonStarted = true;
                                using var selectedStage = new PacketWriter();
                                selectedStage.I32(stage.Id); selectedStage.I32(difficulty);
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ADVANCE_ALTAR_STAGE_INFO,selectedStage.ToArray());
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ADVANCE_ALTAR_START_MAP,altarRun.MapInfo);
                                break;
                            }
                            catch (InvalidDataException e) { errorCode = 21; Log($"ALTAR_MAP rejected map={dungeonId} reason={e.Message}"); }
                        }
                        using var rejection = new PacketWriter(); rejection.Byte(0); rejection.I32(errorCode);
                        await Reply(command,rejection.ToArray());
                        break;
                    }
                    if (partyVisit is Guid visit)
                    {
                        if (dungeonMode > 1 || requestFlag != 0) { await Reply(command, [0, 21]); break; }
                        try
                        {
                            List<byte>? missingSeats=dungeonMode==1 ? [] : null;
                            var entry = selectedAuthority.StartPartyDungeon(visit, dungeonId, difficulty, scene =>
                                new TutorialRun(scene, checked((ushort)Random.Shared.Next(1000, 50000)), _time,
                                    _tutorialDropGenerator(settings.Archive), _tutorialStartMapForTest),missingSeats);
                            if (entry.Error==27 && missingSeats!=null)
                            {
                                using var failure=new PacketWriter();failure.Byte(0);failure.Byte(27);failure.Byte((byte)missingSeats.Count);
                                foreach(byte seat in missingSeats) failure.U16(seat);
                                await Reply(command,failure.ToArray());
                            }
                            else if (entry.Error != 0)
                                await Reply(command, entry.Error is 17 or 22 or 172 or 173 or 245 ? [0, entry.Error, entry.Seat] : [0, entry.Error]);
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException or OverflowException or Microsoft.Data.Sqlite.SqliteException)
                        {
                            Log($"PARTY_DUNGEON entry failed visit={visit:N} dungeon={dungeonId} reason={ex.Message}");
                            await Reply(command, [0, 21]);
                        }
                        break;
                    }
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
                    bool marbleDungeon=selectedAuthority.InMarble && selectedAuthority.CanEnterMarbleDungeon(dungeonId,difficulty);
                    if(selectedAuthority.InMarble && !marbleDungeon) { await Reply(command,[0,21]);break; }
                    if(marbleDungeon) ordinary=true;
                    bool practice=ordinary && requestFlag==1 && dungeonMode==0 && !marbleDungeon;
                    if ((initialSelectionDungeon != dungeonId && !isGlobalTutorial && !ordinary)
                        || (!ordinary && difficulty != 0) || dungeonMode != 0 && !(ordinary && dungeonMode==1 && !marbleDungeon) || requestFlag != 0 && !practice)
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
                        var selectedTower=settings.Aincrad.IsFloor(dungeonId) ? settings.Aincrad : settings.Tower;
                        if(practice && selectedTower.IsFloor(dungeonId)) { await Reply(command,[0,19]);break; }
                        if (ordinary && selectedTower.IsFloor(dungeonId))
                        {
                            if (selectedTower==settings.Tower && dungeonId!=selectedTower.BaseDungeon || difficulty!=0 || dungeonMode!=0)
                            { await Reply(command,[0,19]); break; }
                            int floor = selectedTower==settings.Aincrad ? _store.CurrentAincradFloor(selectedTower) :
                                selectedTower.Next(selectedTower.Progress(activeCharacter.State));
                            var towerApc = _store.ReadTowerApc(selectedTower,floor,_time.GetUtcNow().ToUnixTimeSeconds());
                            byte towerError = selectedTower.Admission(activeCharacter,settings,floor,
                                _channelSchedule.DayStart(_time.GetUtcNow()),gameMasterMode,towerApc,out var missingTicket);
                            if(missingTicket is {} ticket)
                            {
                                string ticketName=LocalStore.PrizeName(settings.Archive,NativeItemCatalog.For(settings.Archive).Get(ticket.Id).Resource);
                                if(towerError==17) await Reply(command,[0,17,0]);
                                using var shortage=new PacketWriter();shortage.U32(0);
                                shortage.Dstr(System.Text.Encoding.UTF8.GetBytes($"入场券不足，进入第 {floor} 层需要 {ticketName} ×{ticket.Count}，现有 {ticket.Have} 张。"));
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_MESSAGE,shortage.ToArray());
                                if(towerError!=17) await Reply(command,[0,towerError]);
                                break;
                            }
                            if (towerError != 0) { await Reply(command,[0,towerError]); break; }
                            dungeonId = checked((ushort)selectedTower.Dungeon(floor));
                            scene = NativeSoloDungeon.Load(settings,activeCharacter,settings.Dungeons.Get(dungeonId),difficulty)
                                with { OrdinaryDungeon=false,TowerFloor=floor,TowerApc=towerApc,Aincrad=selectedTower==settings.Aincrad };
                            ordinary = false;
                        }
                        else if (ordinary)
                        {
                            var dungeon = settings.Dungeons.Get(dungeonId);
                            if(practice && (dungeon.IsBossTower || dungeon.DeathTowerMaps.Count!=0 ||
                                dungeon.BloodDungeonType!=0 || dungeon.Tournament!=null))
                            {await Reply(command,[0,19]);break;}
                            if(!_store.EventDungeonOpen(dungeon,settings,_time.GetUtcNow())) {await Reply(command,[0,21]);break;}
                            if(dungeon.IsBossTower)
                            {
                                var now=_time.GetUtcNow();
                                var open=settings.Schedules.Active(now,id=>_store.IsScheduleEventActive(id,now.ToUnixTimeSeconds()));
                                if(!open.ContainsKey(new(0,dungeon.Id))) { await Reply(command,[0,21,0,0,0]);break; }
                                if(dungeonMode!=0 || difficulty>4)
                                { await Reply(command,[0,19]);break; }
                                // CBossTowerFunc::SelectDungeon receives mode only. Use the DGN's designated difficulty for rewards.
                                byte bossDifficulty=dungeon.FixedDifficulty is int designated ? (byte)designated : difficulty;
                                var candidate=new NativeBossTowerRun(settings.DeathTowerStages,dungeon,bossDifficulty,requestSequence,now.ToUnixTimeMilliseconds());
                                byte[] map=candidate.Floor.Packet(bossTower:true);
                                using var towerInfo=new PacketWriter();
                                towerInfo.I32(dungeon.Id);towerInfo.U16(checked((ushort)dungeon.BossTowerStages.Count));towerInfo.Byte(0);towerInfo.Byte(0);
                                var admitted=_store.EnterTower(activeCharacter.Character,settings,dungeon);
                                if(admitted.Error!=0)
                                {
                                    using var denial=new PacketWriter();denial.Byte(0);denial.I32(admitted.Error);
                                    if(admitted.Error==17) denial.Byte(0);
                                    await Reply(command,denial.ToArray());break;
                                }
                                activeCharacter=admitted.Owner;
                                dungeonSelectionOpen=false;tutorialDungeonStarted=true;
                                bossTowerRun=candidate;
                                selectedAuthority.UpdateLocation(activeCharacter.State.Village,activeCharacter.State.Area,true,false);
                                if(admitted.Slot is short spent) await SendInventorySource(activeCharacter.State,0,spent);
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_BOSS_TOWER_INFO,towerInfo.ToArray());
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_START_BOSS_TOWER_MAP,map);
                                break;
                            }
                            if(dungeonMode==1 && NativeHellParty.EntryItems(settings.Archive,activeCharacter,dungeon)==null)
                            { await Reply(command,[0,27,1,0,0]);break; }
                            if (dungeon.BloodDungeonType is 1 or 2)
                            {
                                var gate=_store.BloodEntry(activeCharacter.Character,settings,dungeon,difficulty,false,gameMasterMode);
                                if (gate.Error!=0)
                                {
                                    await Reply(command,gate.Error is 10 or 95 or 245 or 248 ? [0,gate.Error,0] : [0,gate.Error]);
                                    break;
                                }
                                bloodRun=new(settings,dungeon,gate.Owner,difficulty,_time.GetUtcNow().ToUnixTimeMilliseconds());
                                activeCharacter=gate.Owner;
                                dungeonSelectionOpen=false; tutorialDungeonStarted=true;
                                selectedAuthority.UpdateLocation(activeCharacter.State.Village,activeCharacter.State.Area,true,false);
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_BLOOD_INFO,bloodRun.Information());
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_START_BLOOD_MAP,bloodRun.StartMap());
                                break;
                            }
                            if (dungeon.Tournament != null)
                            {
                                var candidate=NativeTournamentRun.Prepare(settings,dungeon,activeCharacter,difficulty,NativeLibcRandom.Shared);
                                var gate=_store.EnterTournament(activeCharacter.Character,settings,dungeon,difficulty,gameMasterMode);
                                if (gate.Error!=0) { await Reply(command,gate.Error is 17 or 22 or 245 ? [0,gate.Error,0] : [0,gate.Error]); break; }
                                activeCharacter=gate.Owner;
                                tournamentRun=candidate;
                                dungeonSelectionOpen=false;
                                tutorialDungeonStarted=true;
                                selectedAuthority.UpdateLocation(activeCharacter.State.Village,activeCharacter.State.Area,true,false);
                                if(gate.Slot is short usedSlot) await SendInventorySource(activeCharacter.State,0,usedSlot);
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TOURNAMENT_INFO,candidate.Information());
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TOURNAMENT_MAP_INFO,candidate.MapInfo());
                                break;
                            }
                            if (dungeon.DeathTowerMaps.Count > 0)
                            {
                                var candidate = new NativeDeathTowerRun(settings, dungeon, difficulty, requestSequence,
                                    _time.GetUtcNow().ToUnixTimeMilliseconds());
                                var admitted = _store.EnterTower(activeCharacter.Character, settings, dungeon);
                                if (admitted.Error != 0)
                                {
                                    await Reply(command, admitted.Error == 17 ? [0,17,0] : [0,admitted.Error]);
                                    break;
                                }
                                activeCharacter = admitted.Owner;
                                deathTowerRun = candidate;
                                dungeonSelectionOpen = false;
                                tutorialDungeonStarted = true;
                                selectedAuthority.UpdateLocation(activeCharacter.State.Village, activeCharacter.State.Area, true, false);
                                if (admitted.Slot.HasValue) await SendInventorySource(activeCharacter.State, 0, admitted.Slot.Value);
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_DEATH_TOWER_INFO, candidate.Information());
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_DEATH_TOWER_MAP, candidate.Floor.Packet());
                                break;
                            }
                            byte entryError = marbleDungeon ? (byte)0 : NativeSoloDungeon.CheckEntry(settings.Archive,activeCharacter,dungeon,difficulty,practice:practice);
                            if (entryError != 0)
                            {
                                await Reply(command, entryError is 17 or 22 or 172 or 173 or 245 ? [0, entryError, 0] : [0, entryError]);
                                break;
                            }
                            scene = NativeSoloDungeon.Load(settings, activeCharacter, dungeon, difficulty, _store.DungeonMonsterEvent,hell:dungeonMode==1);
                            if(marbleDungeon) scene=scene with {MarbleDungeon=true,NoFatigue=true};
                            if(practice) scene=scene with {Practice=true,NoFatigue=true,ChampionBreak=null,ChampionBuffs=[]};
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
                        if (scene.EscortCart!=null)
                        {
                            run.Escort=new(settings,run);
                            run.Escort.AddMember(activeCharacter.Character.Id,worldUid);
                        }
                        if (scene.TowerFloor != 0)
                        {
                            if(selectedTower==settings.Aincrad)
                            {
                                using var currentFloor=new PacketWriter();
                                currentFloor.I32(activeCharacter.State.Despair.Entries);currentFloor.I32(scene.TowerFloor);
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SAO_CURRENT_FLOOR,currentFloor.ToArray());
                            }
                            startPackets = [new(0,(ushort)NotificationType.ENUM_NOTIPACKET_USER_APC_INFO_TOD,NativeDespairTower.EmptyApc()),..startPackets];
                            if (scene.TowerApc != null)
                                startPackets = [startPackets[0],new(0,(ushort)NotificationType.ENUM_NOTIPACKET_USER_APC_INFO_TOD,
                                    scene.TowerApc.Packet()),..startPackets.Skip(1)];
                        }
                        if (ordinary && !practice)
                        {
                            run.Merchant = new(settings, settings.Dungeons.Get(dungeonId));
                        }
                        var entered = _store.TryEnterDungeon(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, scene, settings.Luck, settings.Fatigue);
                        if (entered == null) { await Reply(command, [0, 19]); break; }
                        if (ordinary && !practice)
                        {
                            run.Mission = _store.PrepareMission(settings, scene, activeCharacter.Character.Id);
                            startPackets = [run.Merchant!.Spawn(), ..WorldPackets.StartTutorialDungeon(scene, run.Current, run.Mission)];
                            if (_store.RestoreStriker(activeCharacter.Character,settings) is { } companion)
                                startPackets = [..startPackets,new(0,(ushort)NotificationType.ENUM_NOTIPACKET_TAG_CHARACTER_INFO,
                                    WorldPackets.Strikers([(worldUid,companion)],CharacterDisplay(),settings))];
                        }
                        activeCharacter = entered.Value.Owner;
                        if(scene.ChampionBuffs.TryGetValue(activeCharacter.Character.Id,out var championBuff))
                            startPackets=[championBuff.Notice(),..startPackets];
                        if(scene.HellDifficulty!=0)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.Inventory(activeCharacter.State));
                        if (entered.Value.Refilled)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE, WorldPackets.Fatigue(activeCharacter.State));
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
                        await SendDungeonPacket(packet,dungeonId,ordinary && !tutorialRun.Scene.NoFatigue);
                    tutorialRun.AwaitRoomLoad(_time.GetUtcNow().ToUnixTimeMilliseconds(), requestSequence);
                    tutorialDungeonStarted = true;
                    selectedAuthority.UpdateLocation(activeCharacter.State.Village, activeCharacter.State.Area, true, false);
                    dungeonSelectionOpen = false;
                    Log($"{(ordinary ? "SOLO_DUNGEON" : "TUTORIAL_DUNGEON")} started uid={account.Id} run={tutorialRun.InstanceId:N} dungeon={dungeonId} global={globalTutorialSelected} map={tutorialRun.Current.MapId} monsters={tutorialRun.Current.Monsters.Count} enemyCount={tutorialRun.Current.EnemiesRemaining}");
                    break;
                case CommandType.ENUM_CMDPACKET_GOLDEN_COMMERCE_REWARD:
                    if (activeCharacter==null || !TryReadTutorialRequest(command,body,bytes=>{
                        var r=new PacketReader(bytes); byte percent=r.Byte(); r.EndWithCipherTail(); return percent;
                    },out byte cartPercent)) break;
                    if (partyVisit is Guid reportVisit) selectedAuthority.ReportEscort(reportVisit,cartPercent);
                    else tutorialRun?.Escort?.Report(activeCharacter.Character.Id,cartPercent);
                    break;
                case CommandType.ENUM_CMDPACKET_MONSTER_MOVE_SYSTEM:
                    if (!TryReadTutorialRequest(command,body,EscortMovement.Read,out var escortMove)) break;
                    if (partyVisit is Guid movementVisit) selectedAuthority.MoveEscort(movementVisit,escortMove);
                    else if (tutorialRun?.Escort?.Move(escortMove,true) is { } movementPacket)
                        await Send(movementPacket.Class,movementPacket.Id,movementPacket.Body);
                    break;
                case CommandType.ENUM_CMDPACKET_LOADING_CART:
                case CommandType.ENUM_CMDPACKET_GOLDEN_COMMERCE_START:
                    bool loadingCargo=command==CommandType.ENUM_CMDPACKET_LOADING_CART;
                    if (activeCharacter==null || !TryReadTutorialRequest(command,body,bytes=>{
                        var r=new PacketReader(bytes); int? item=loadingCargo ? r.I32() : null;
                        r.EndWithCipherTail(); return item;
                    },out int? selectedCargo)) break;
                    try
                    {
                        byte cargoError=23;
                        LoadedCharacter? updated=null;
                        int slot=-1;
                        NativePacket[] notices=[];
                        if (partyVisit is Guid cargoVisit)
                            (cargoError,updated,slot,notices)=selectedAuthority.PartyEscort(cargoVisit,selectedCargo);
                        else if (tutorialRun?.Escort is { } escort)
                        {
                            if (selectedCargo.HasValue)
                                (cargoError,updated,slot,notices)=escort.Select(activeCharacter.Character,selectedCargo.Value,_store);
                            else
                            {
                                notices=escort.Start(true);
                                if (notices.Length!=0) cargoError=0;
                            }
                        }
                        if (updated!=null) activeCharacter=updated;
                        if (slot>=0)
                        {
                            await SendInventorySource(activeCharacter.State,0,checked((short)slot));
                            await SendInventorySource(activeCharacter.State,0,0);
                        }
                        if(cargoError==0) await Reply(command,[1]);
                        foreach(var packet in notices) await Send(packet.Class,packet.Id,packet.Body);
                        if(cargoError!=0) await Reply(command,[0,cargoError]);
                    }
                    catch(Exception ex) when(ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    { Log($"ESCORT_CARGO reason={ex.Message}"); await Reply(command,[0,23]); }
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
                    if(tutorialRun?.Scene.Practice==true)
                    {
                        // DisPatcher_DeleteItem::exercise_mode returns zero consumed slots.
                        if(consumption.Space!=0 || consumption.Items.Any(i=>i.DeleteType is <0 or >4 || i.Count<=0))
                            await Reply(command,InventoryPackets.ConsumeResult(consumption,21));
                        else await Reply(command,InventoryPackets.ConsumeResult(consumption with {Items=[]},0));
                        break;
                    }
                    bool townDiscard = consumption.Items.Any(i=>i.DeleteType==1);
                    byte[]? cubeTitleComplete=null;
                    var consumed = activeCharacter == null || requestSequence <= lastConsumption || selectedAuthority.InTrade ||
                        townDiscard && (tutorialDungeonStarted || dungeonSelectionOpen || selectedAuthority.BusyPrivateStore)
                        ? null : _store.ConsumeItems(account.Id,
                        activeCharacter.Character.Id, settings.Templates[activeCharacter.Character.Job], settings.Archive, consumption,out cubeTitleComplete);
                    await Reply(command, InventoryPackets.ConsumeResult(consumption, consumed == null ? (byte)21 : (byte)0));
                    if (consumed != null)
                    {
                        lastConsumption = requestSequence;
                        if(settings.Quests.ClearCubeTitle is { } cubeTitle &&
                            activeCharacter!.State.Achievements.GetValueOrDefault(cubeTitle.Id)!=consumed.State.Achievements.GetValueOrDefault(cubeTitle.Id))
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACHIEVEMENT_LIST,NativeAchievement.List(consumed.State));
                        if(cubeTitleComplete!=null)
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACHIEVEMENT_COMPLETE,cubeTitleComplete);
                        activeCharacter = consumed;
                        if (townDiscard)
                        {
                            displayedRedeemItems=consumed.State.RedeemItems;
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_REDEEM_LIST,
                                NativeTownEconomyPackets.RedeemList(displayedRedeemItems));
                        }
                        else if (!globalTutorialSelected)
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
                        var beforeSort=activeCharacter.State;
                        activeCharacter = sorted.Loaded;
                        await Reply(command, [1, sortSpace]);
                        if(sortSpace==0)
                        {
                            var vacated=beforeSort.Items.Where(i=>i.Location=="main").Select(i=>i.Slot)
                                .Except(activeCharacter.State.Items.Where(i=>i.Location=="main").Select(i=>i.Slot));
                            await RefreshMainSlots(activeCharacter.State,vacated);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LOCK_LIST,
                                InventoryPackets.LockList(activeCharacter.State,_time.GetUtcNow().ToUnixTimeSeconds(),0));
                            break;
                        }
                        if (sortSpace == 7) await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CREATURE_ITEM_LIST,
                            WorldPackets.CreatureDetails(activeCharacter.State, settings.Archive));
                        byte[] sortedList = sortSpace switch
                        {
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
                case CommandType.ENUM_CMDPACKET_SET_ITEMTRADE_STATE:
                    if (activeCharacter == null || tutorialDungeonStarted || requestSequence <= lastTradeSequence ||
                        !TryReadTutorialRequest(command, body, InventoryPackets.ReadSortSpace, out var tradeState)) break;
                    try
                    {
                        byte tradeError = selectedAuthority.ChangeTradeState(tradeState, _channelSchedule.DayStart(_time.GetUtcNow()));
                        if (tradeError == 0) lastTradeSequence = requestSequence;
                        else await Reply(command, [0, tradeError]);
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    {
                        Log($"TRADE deferred character={activeCharacter.Character.Id} reason={e.Message}");
                        await Reply(command, [0, 1]);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_EQUIPSLOT_SWITCH:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body, bytes =>
                        {
                            var reader = new PacketReader(bytes);
                            var request = (Channel: reader.Byte(), Expansion: reader.Byte(), Switch: reader.Byte());
                            reader.EndWithCipherTail();
                            return request;
                        }, out var equipmentSet)) break;
                    var switchedSet = _store.SwitchEquipmentSet(activeCharacter.Character, settings,
                        equipmentSet.Channel, equipmentSet.Expansion, equipmentSet.Switch);
                    if (switchedSet.Error != 0) { await Reply(command, [0, switchedSet.Error]); break; }
                    activeCharacter = switchedSet.Owner;
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                        WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay(), settings.Archive));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_EXPAND_EQUIPSLOT_INFO,
                        WorldPackets.ExpandedEquip(worldUid, activeCharacter.State, CharacterDisplay(), settings.Archive));
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LOCK_LIST,
                        InventoryPackets.LockList(activeCharacter.State, _time.GetUtcNow().ToUnixTimeSeconds()));
                    selectedAuthority.PublishCharacterAppearance(activeCharacter, account, channel, visibleValues, CharacterDisplay());
                    await Reply(command, [1]);
                    break;
                case CommandType.ENUM_CMDPACKET_EXPAND_EQUIPSLOT_FLAG_UPDATE:
                    if (activeCharacter == null || !TryReadTutorialRequest(command, body, InventoryPackets.ReadSortSpace, out var setFlag)) break;
                    var equipmentFlag = _store.UpdateEquipmentSetFlag(activeCharacter.Character, settings, setFlag);
                    activeCharacter = equipmentFlag.Owner;
                    if (equipmentFlag.Result != 19) await Reply(command, [1, equipmentFlag.Result]);
                    break;
                case CommandType.ENUM_CMDPACKET_MOVE_ITEMSPACE:
                    if (!TryReadTutorialRequest(command, body, InventoryPackets.ReadMove, out var itemMove)) break;
                    bool sharedCargoMove = itemMove.SourceSpace == 12 || itemMove.DestinationSpace == 12;
                    if (sharedCargoMove && requestSequence <= lastCargoMoveSequence) break;
                    if (activeCharacter != null && (itemMove.SourceSpace == 4 || itemMove.DestinationSpace == 4))
                    {
                        if (requestSequence <= lastTradeSequence) break;
                        var tradeMove = selectedAuthority.MoveTradeItem(activeCharacter, itemMove);
                        if (tradeMove.Error == 0) lastTradeSequence = requestSequence;
                        await Reply(command, InventoryPackets.MoveResult(itemMove, tradeMove.Error, tradeMove.Slot));
                        break;
                    }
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
                            if (sharedCargoMove) lastCargoMoveSequence = requestSequence;
                            if (itemMove.DestinationSpace == 18)
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_EXPAND_EQUIPSLOT_INFO,
                                    WorldPackets.ExpandedEquip(worldUid, activeCharacter.State, CharacterDisplay(), settings.Archive));
                            // Native move/delete/skill ACKs apply the local
                            // change themselves. Preserve GlobalTutorial's
                            // temporary preview rather than replacing it
                            // with the owner's real low-level loadout.
                            if (!tutorialDungeonStarted && !dungeonSelectionOpen
                                && (itemMove.SourceSpace == 3 || itemMove.DestinationSpace == 3))
                            {
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                                    WorldPackets.Minimum(activeCharacter, worldUid, channel, account, visibleValues, CharacterDisplay()));
                                if (itemMove.SourceSpace == 1 || itemMove.DestinationSpace == 1)
                                    selectedAuthority.PublishCharacterAppearance(activeCharacter,account,channel,visibleValues,CharacterDisplay());
                            }
                        }
                        await Reply(command, InventoryPackets.MoveResult(itemMove, moved.Error, moved.DestinationSlot));
                        Log($"MOVE_ITEM uid={account.Id} character={activeCharacter.Character.Id} source={itemMove.SourceSpace}/{itemMove.SourceSlot} destination={itemMove.DestinationSpace}/{moved.DestinationSlot} error={moved.Error}");
                    }
                    catch (Exception e) when (e is InvalidDataException || sharedCargoMove && e is Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
                    {
                        await Reply(command, InventoryPackets.MoveResult(itemMove, 21, itemMove.DestinationSlot));
                        Log($"MOVE_ITEM rejected uid={account.Id} error={e.Message}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_BLOOD_ROUND_UI_PREPARE_FINISH_:
                    if (bloodRun!=null)
                        foreach(var packet in bloodRun.Ready(_time.GetUtcNow().ToUnixTimeMilliseconds()))
                            await Send(packet.Class,packet.Id,packet.Body);
                    break;
                case CommandType.ENUM_CMDPACKET_DIE_MONSTER when bloodRun!=null:
                case CommandType.ENUM_CMDPACKET_DIE_BLOOD_MONSTER:
                    if(bloodRun==null || activeCharacter==null) break;
                    ushort[] fallen;
                    if(command==CommandType.ENUM_CMDPACKET_DIE_MONSTER)
                    {
                        if(!TryReadTutorialRequest(command,body,TutorialCombatPackets.ReadDieMonster,out var bloodDeath)) break;
                        ushort uid=bloodDeath.MonsterUniqueId;
                        if(bloodDeath.PassiveObject!=0 || !bloodRun.CanKill(uid))
                        { await Reply(command,TutorialCombatPackets.RejectedDieMonster(uid)); break; }
                        fallen=[uid];
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER,TutorialCombatPackets.DieMonsterNotification(uid,0));
                    }
                    else if (!TryReadTutorialRequest(command,body,bytes=>{
                        var r=new PacketReader(bytes); var ids=new ushort[r.Byte()];
                        for(int i=0;i<ids.Length;i++) ids[i]=r.U16();
                        r.EndWithCipherTail(); return ids;
                    },out fallen)) break;
                    foreach(var packet in bloodRun.Killed(fallen,_time.GetUtcNow().ToUnixTimeMilliseconds()))
                        await Send(packet.Class,packet.Id,packet.Body);
                    if(bloodRun.Victory && bloodRun.ResultStep==0 && activeCharacter.State.PendingBlood==null)
                    {
                        try {activeCharacter=_store.PrepareBloodResult(activeCharacter.Character,settings,channel,CurrentManage(),bloodRun);}
                        catch(Microsoft.Data.Sqlite.SqliteException e) {Log($"BLOOD_RESULT deferred run={bloodRun.Id} reason={e.Message}");}
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SELECT_ULTIMATE_DIFFICULTY:
                    if (bloodRun!=null && TryReadTutorialRequest(command,body,NativePvpRoomPackets.ReadChoice,out var nextDifficulty))
                        foreach(var packet in bloodRun.Choose(nextDifficulty,_time.GetUtcNow().ToUnixTimeMilliseconds()))
                            await Send(packet.Class,packet.Id,packet.Body);
                    break;
                case CommandType.ENUM_CMDPACKET_FINISH_LOADING:
                    if (bloodRun is { } loadingBlood && activeCharacter!=null)
                    {
                        if (loadingBlood.LoadingDue==null || !TryReadTutorialRequest(command,body,TutorialRequests.ReadFinishLoading,out _)) break;
                        if (loadingBlood.EntryCommitted)
                        {
                            loadingBlood.Loaded();
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING,[0,0,0,0,0]);
                            break;
                        }
                        var entry=_store.BloodEntry(activeCharacter.Character,settings,loadingBlood.Dungeon,loadingBlood.Difficulty,true,gameMasterMode);
                        if(entry.Error!=0) { await ReturnToTown("blood-entry"); break; }
                        activeCharacter=entry.Owner;
                        loadingBlood.Loaded();
                        if(loadingBlood.Dungeon.BloodDungeonType==1)
                        {
                            await SendInventorySource(activeCharacter.State,0,0);
                            var format=NativeScriptStrings.For(settings.Archive).Lookup(4,"game_server_msg_110"u8,true);
                            var message=System.Text.Encoding.GetEncoding(950).GetString(format.Span).Replace("%d",entry.Fee.ToString(System.Globalization.CultureInfo.InvariantCulture));
                            using var notice=new PacketWriter(); notice.Byte(0); notice.U16(0); notice.Byte(0);
                            notice.Dstr(System.Text.Encoding.UTF8.GetBytes(message));
                            await Send(0,12,notice.ToArray());
                        }
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(1,settings,channel));
                        await Reply(command,[1]);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING,[0,0,0,0,0]);
                        break;
                    }
                    if (tournamentRun is { } loadingTournament)
                    {
                        if(!loadingTournament.Loaded && TryReadTutorialRequest(command,body,TutorialRequests.ReadFinishLoading,out _))
                        {
                            loadingTournament.FinishLoading();
                            await Reply(command,[1]);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING,[0,0,0,0,0]);
                        }
                        break;
                    }
                    if (altarRun != null)
                    {
                        if (TryReadTutorialRequest(command,body,TutorialRequests.ReadFinishLoading,out _) && altarRun.FinishLoading(requestSequence))
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING,[0,0,0,0,0]);
                        break;
                    }
                    if (deathTowerRun is { } loadingTower)
                    {
                        if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadFinishLoading, out _) ||
                            !loadingTower.Load(requestSequence)) break;
                        if (loadingTower.Floor.Stage == 1) await Reply(command, [1]);
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING, [0,0,0,0,0]);
                        break;
                    }
                    if(bossTowerRun!=null)
                    {
                        if(!TryReadTutorialRequest(command,body,TutorialRequests.ReadFinishLoading,out _) || !bossTowerRun.Load(requestSequence)) break;
                        await Reply(command,[1]);
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING,[0,0,0,0,0]);break;
                    }
                    if (partyVisit is Guid loadingVisit)
                    {
                        if (!tutorialDungeonStarted || requestSequence <= partyRoomSequence ||
                            !TryReadTutorialRequest(command, body, TutorialRequests.ReadFinishLoading, out var _)) break;
                        try
                        {
                            var partyLoad = selectedAuthority.LoadPartyRoom(loadingVisit);
                            if (partyLoad.Owner != null) activeCharacter = partyLoad.Owner;
                            if (partyLoad.MissingTicket) { await ReturnToTown("missing-party-ticket"); break; }
                            if (!partyLoad.Accepted) break;
                            if (partyLoad.Slot is int slot) await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter!.State, new(0, slot, 0)));
                            if(partyLoad.CountChanged) await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(1,settings,channel));
                            if (partyFirstRoom) await Reply(command, [1]);
                        }
                        catch (Microsoft.Data.Sqlite.SqliteException ex)
                        { Log($"PARTY_DUNGEON load deferred visit={loadingVisit:N} reason={ex.Message}"); }
                        break;
                    }
                    if (!tutorialDungeonStarted || activeCharacter == null || tutorialRun == null)
                    {
                        Log($"FINISH_LOADING rejected uid={account.Id} tutorialStarted={tutorialDungeonStarted}");
                        break;
                    }
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadFinishLoading, out var checksums)) break;
                    uint inventoryChecksum = checksums.InventoryChecksum; uint skillChecksum = checksums.SkillChecksum;
                    if (!tutorialRun.AwaitingLoadReport(requestSequence)) break;
                    bool firstLoad = !tutorialRun.HasEnteredDungeon;
                    if (firstLoad && tutorialRun.Scene.TowerFloor > 0)
                    {
                        var time = _time.GetUtcNow();
                        (byte Error,LoadedCharacter Owner,int Slot) entered;
                        try
                        {
                            entered = _store.EnterTowerFloor(activeCharacter.Character,settings,tutorialRun,time.ToUnixTimeSeconds(),
                                _channelSchedule.DayStart(time),gameMasterMode);
                        }
                        catch (Microsoft.Data.Sqlite.SqliteException ex)
                        {
                            Log($"TOWER_ENTRY rollback dungeon={tutorialRun.Scene.DungeonId} floor={tutorialRun.Scene.TowerFloor} code={ex.SqliteExtendedErrorCode}");
                            await ReturnToTown("tower-entry-storage-error");
                            break;
                        }
                        activeCharacter = entered.Owner;
                        if (entered.Error != 0) { await ReturnToTown("tower-entry-changed"); break; }
                        if (entered.Slot >= 0) await SendInventorySource(activeCharacter.State,0,checked((short)entered.Slot));
                    }
                    if (firstLoad && tutorialRun.Scene.OrdinaryDungeon && !tutorialRun.Scene.Practice && settings.Dungeons.Get(tutorialRun.Scene.DungeonId) is {} entryDungeon &&
                        (entryDungeon.RequiredItem is { Consume:true } || entryDungeon.DeclaredTags.Contains("[dimension dungeon]")))
                    {
                        try
                        {
                            var charge = _store.FinishDungeonAdmission(account.Id, activeCharacter.Character.Id,
                                settings.Templates[activeCharacter.Character.Job], settings.Archive,entryDungeon);
                            activeCharacter = charge.Owner;
                            if (!charge.Accepted)
                            {
                                await ReturnToTown("missing-entry-ticket");
                                break;
                            }
                            if(charge.Slot is int ticketSlot)
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                    InventoryPackets.UpdatedSlot(activeCharacter.State, new(0, ticketSlot, 0)));
                            if(entryDungeon.DeclaredTags.Contains("[dimension dungeon]"))
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(1,settings,channel));
                        }
                        catch (Microsoft.Data.Sqlite.SqliteException e)
                        {
                            Log($"DUNGEON_TICKET storage-error run={tutorialRun.InstanceId:N} code={e.SqliteErrorCode}");
                            break;
                        }
                    }
                    tutorialRun.FinishLoading();
                    tutorialRun.Escort?.Open(_time.GetUtcNow().ToUnixTimeMilliseconds());
                    if (firstLoad) await Reply(command, [1]);
                    foreach (var loadedPacket in tutorialRun.RoomLoadedPackets())
                        await Send(loadedPacket.Class,loadedPacket.Id,loadedPacket.Body);
                    if (gmAutoKillRun == tutorialRun.InstanceId && gameMasterMode && _store.GameMasterLevel(account.Id) is > 0)
                        await GmClearRoom(tutorialRun);
                    Log($"TUTORIAL_LOADING complete uid={account.Id} map={tutorialRun.Current.MapId} clientInventoryChecksum={inventoryChecksum:X8} clientSkillChecksum={skillChecksum:X8}");
                    break;
                case CommandType.ENUM_CMDPACKET_OPERATE_RIDABLE_OBJECT:
                    if(!TryReadTutorialRequest(command,body,bytes=>{
                        var r=new PacketReader(bytes);var operation=(State:r.Byte(),Id:r.I32());r.EndWithCipherTail();return operation;
                    },out var ride)) break;
                    bool operated=ride.State is >=1 and <=3 && (partyVisit is Guid rideVisit
                        ? selectedAuthority.OperateRidable(rideVisit,ride.Id,ride.State)
                        : tutorialRun is {Current.Loaded:true,ClearNotificationSent:false} && tutorialRun.Current.ChangeRidable(ride.Id,ride.State));
                    await Reply(command,operated ? [1] : [0,19]);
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
                        Log($"TUTORIAL_SKILL uid={account.Id} dungeon={tutorialRun?.Scene.DungeonId} job={activeCharacter.Character.Job} kind={skillUse.Kind} skill={skillUse.SkillId} skillValue={skillUse.SkillValue} roll={skillUse.Roll}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_DIE_CHARACTER:
                    if (altarRun != null)
                    {
                        if (TryReadTutorialRequest(command,body,TutorialRequests.ReadCharacterDeath,out _))
                            altarRun.RiderDied(requestSequence,_time.GetUtcNow().ToUnixTimeMilliseconds());
                        break;
                    }
                    // BloodHandleDieUser only marks the death. Blessing and APC reset belong to CParty::die_user.
                    bool blessed=bloodRun==null && revivalBlessingUntil>_time.GetUtcNow().ToUnixTimeSeconds();
                    if(partyVisit is Guid dyingParty && tutorialDungeonStarted)
                    {
                        if (!TryReadTutorialRequest(command,body,TutorialRequests.ReadCharacterDeath,out _)) break;
                        byte deathError=selectedAuthority.PartyDeath(dyingParty,requestSequence,blessed);
                        if(deathError!=0) await Reply(command,[0,deathError]);
                        else if(blessed) revivalBlessingUntil=null;
                        break;
                    }
                    if(bossTowerRun!=null && activeCharacter!=null)
                    {
                        if(!TryReadTutorialRequest(command,body,TutorialRequests.ReadCharacterDeath,out _)) break;
                        if(bossTowerRun.Defeat(requestSequence) is not { } defeat) { await Reply(command,[0,18]);break; }
                        if(blessed)
                        {
                            // CBossPlay restores the live flag before the tower checks for a wipe.
                            bossTowerRun.CommitBlessedRevival(requestSequence);
                            revivalBlessingUntil=null;
                            selectedAuthority.ClearApcPotion();
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DIE_STATE,[(byte)worldUid,(byte)(worldUid>>8),0]);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DIE_STATE,[(byte)worldUid,(byte)(worldUid>>8),2]);
                            break;
                        }
                        try
                        {
                            activeCharacter=_store.RecordTowerDefeat(activeCharacter.Character,settings,channel,CurrentManage(),defeat);
                            bossTowerRun.Finish(_time.GetUtcNow().ToUnixTimeMilliseconds());
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DIE_STATE,[(byte)worldUid,(byte)(worldUid>>8),0]);
                        }
                        catch(Microsoft.Data.Sqlite.SqliteException e)
                        { Log($"BOSS_TOWER_DEFEAT error={e.SqliteErrorCode}");await Reply(command,[0,18]); }
                        break;
                    }
                    if (deathTowerRun is { } dyingTower && activeCharacter != null)
                    {
                        if (!TryReadTutorialRequest(command,body,TutorialRequests.ReadCharacterDeath,out _)) break;
                        if (dyingTower.Defeat(requestSequence) is not { } lost) { await Reply(command,[0,18]); break; }
                        try
                        {
                            activeCharacter = _store.RecordTowerDefeat(activeCharacter.Character,settings,channel,CurrentManage(),lost);
                            dyingTower.Finish(activeCharacter.State.PendingDeathTower!,true,_time.GetUtcNow().ToUnixTimeMilliseconds());
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DIE_STATE,[(byte)worldUid,(byte)(worldUid>>8),0]);
                        }
                        catch (Exception e) when (e is InvalidDataException or IOException or OverflowException or Microsoft.Data.Sqlite.SqliteException)
                        { Log($"DEATH_TOWER_DEFEAT error={e.Message}"); await Reply(command,[0,18]); }
                        break;
                    }
                    if (activeCharacter == null || tournamentRun==null && bloodRun==null && tutorialRun==null ||
                        !TryReadTutorialRequest(command, body, TutorialRequests.ReadCharacterDeath, out var cause)) break;
                    long deathTime=_time.GetUtcNow().ToUnixTimeMilliseconds();
                    bool died=tournamentRun!=null
                        ? tournamentRun.Loaded && tournamentRun.SettlementPhase==0 && tournamentRun.Life.Die(requestSequence,deathTime,blessed)
                        : bloodRun!=null
                        ? bloodRun.EntryCommitted && bloodRun.LoadingDue==null && !bloodRun.Victory && bloodRun.Life.Die(requestSequence,deathTime,blessed)
                        : tutorialRun!.RecordDeath(requestSequence,deathTime,blessed);
                    if (!died)
                    { await Reply(command, [0, 18]); break; }
                    if(bloodRun==null) selectedAuthority.ClearApcPotion();
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_DIE_STATE,
                        [(byte)worldUid, (byte)(worldUid >> 8), 0]);
                    if(blessed)
                    {
                        revivalBlessingUntil=null;
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DIE_STATE,[(byte)worldUid,(byte)(worldUid>>8),2]);
                    }
                    else if(tutorialRun is {Scene.TowerFloor:>0,Scene.Aincrad:false,DefeatDue:long dueAt} towerDeath)
                    {
                        var floorRule=settings.Dungeons.Get(towerDeath.Scene.DungeonId);
                        var revivalRules=towerDeath.Life.Rules(floorRule,towerDeath.Scene.Difficulty,1,settings,_store,deathTime/1000);
                        string hint=revivalRules.Remaining switch
                        {
                            0=>"复活次数已用尽",
                            int left=>$"剩余复活次数 {left}",
                            null=>revivalRules.Free ? "本层可免费复活" : "可使用复活币"
                        };
                        using var notice=new PacketWriter();notice.U32(0);
                        notice.Dstr(System.Text.Encoding.UTF8.GetBytes($"绝望之塔第 {towerDeath.Scene.TowerFloor} 层，{hint}。{(dueAt-deathTime)/1000} 秒内未复活将返回城镇。"));
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_MESSAGE,notice.ToArray());
                    }
                    Log($"SOLO_DEATH run={tournamentRun?.Id ?? bloodRun?.Id ?? tutorialRun!.InstanceId:N} reason={cause.Reason} value={cause.Value}");
                    break;
                case CommandType.ENUM_CMDPACKET_SHOP_COIN_EVENT:
                    if(activeCharacter==null) break;
                    if(requestSequence<=lastDailyCoinClaim){await Reply(command,[1,0]);break;}
                    try
                    {
                        var coins=_store.DailyCoins(activeCharacter.Character,settings,DailyCoinAction.Claim);
                        activeCharacter=coins.Owner;lastDailyCoinClaim=requestSequence;nextCoinReset=coins.NextReset;
                        await Reply(command,[1,unchecked((byte)coins.Granted)]);
                        if(coins.Granted>0) await SendInventorySource(coins.Owner.State,0,1);
                    }
                    catch(Exception e) when(e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    {Log($"DAILY_COIN claim failed character={activeCharacter.Character.Id} reason={e.Message}");await Reply(command,[0,1]);}
                    break;
                case CommandType.ENUM_CMDPACKET_USE_COIN:
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadRevivalTarget, out var reviveUid)) break;
                    if(selectedAuthority.InWarRoom)
                    {
                        try
                        {
                            var raised=selectedAuthority.ReviveWarMember(reviveUid,requestSequence);
                            if(raised.Error!=0) {await Reply(command,[0,raised.Error]);break;}
                            activeCharacter=raised.Owner!;
                            await Reply(command,[1,(byte)reviveUid,(byte)(reviveUid>>8),0]);
                        }
                        catch(Microsoft.Data.Sqlite.SqliteException e)
                        {Log($"WAR_REVIVAL target={reviveUid} sqlite={e.SqliteErrorCode}");await Reply(command,[0,17]);}
                        break;
                    }
                    if(partyVisit is Guid reviveParty && tutorialDungeonStarted)
                    {
                        try
                        {
                            var paid=selectedAuthority.RevivePartyMember(reviveParty,reviveUid,requestSequence);
                            if(paid.Error!=0) { await Reply(command,[0,paid.Error]); break; }
                            activeCharacter=paid.Payer!;
                            await Reply(command,[1,(byte)reviveUid,(byte)(reviveUid>>8),paid.Free ? (byte)1 : (byte)0]);
                        }
                        catch(Microsoft.Data.Sqlite.SqliteException e)
                        {Log($"PARTY_REVIVAL reason={e.Message}");await Reply(command,[0,17]);}
                        break;
                    }
                    if (activeCharacter == null || tournamentRun is {SettlementPhase:>0} or {Loaded:false} || bloodRun is {Victory:true} ||
                        tutorialRun?.Escort?.Complete==true || tournamentRun==null && bloodRun==null && tutorialRun==null)
                    { await Reply(command, [0, 19]); break; }
                    bool saoRevival=tutorialRun?.Scene.Aincrad==true;
                    var revivalRun=tournamentRun?.Id ?? bloodRun?.Id ?? tutorialRun!.InstanceId;
                    var life=tournamentRun?.Life ?? bloodRun?.Life ?? tutorialRun!.Life;
                    var (freeRevival,remainingRevivals)=saoRevival || tutorialRun?.Scene.Practice==true ? (true,(int?)null) :
                        life.Rules(tournamentRun?.Dungeon ?? bloodRun?.Dungeon ?? settings.Dungeons.Get(tutorialRun!.Scene.DungeonId),
                            tournamentRun?.Difficulty ?? bloodRun?.Difficulty ?? tutorialRun!.Scene.Difficulty,1,
                            settings,_store,_time.GetUtcNow().ToUnixTimeSeconds());
                    byte revivalError = 0;
                    if (remainingRevivals==0)
                        revivalError = 22;
                    else if (reviveUid != worldUid) revivalError = 21;
                    else if (!life.CanRevive(requestSequence)) revivalError = 18;
                    try
                    {
                        var revival = _store.ReviveSoloCharacter(account.Id, activeCharacter.Character.Id,
                            settings.Templates[activeCharacter.Character.Job], settings.Archive, freeRevival, revivalError,
                            saoRevival ? settings.Aincrad.RevivalStone : null);
                        if (revival.Error != 0) { await Reply(command, [0, revival.Error]); break; }
                        activeCharacter = revival.Owner;
                        if(revival.StoneSlot is int slot) await SendInventorySource(activeCharacter.State,0,checked((short)slot));
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException e)
                    {
                        Log($"SOLO_REVIVAL write-failed run={revivalRun:N} code={e.SqliteErrorCode}");
                        await Reply(command, [0, 17]); break;
                    }
                    life.Revive(requestSequence, !freeRevival,worldUid);
                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_DIE_STATE,
                        [(byte)worldUid, (byte)(worldUid >> 8), 1]);
                    await Reply(command, [1, (byte)worldUid, (byte)(worldUid >> 8), freeRevival ? (byte)1 : (byte)0]);
                    Log($"SOLO_REVIVAL run={revivalRun:N} charged={!freeRevival} balance={activeCharacter.State.Coins}");
                    break;
                case CommandType.ENUM_CMDPACKET_DIE_MONSTER:
                    if(selectedAuthority.InWarRoom)
                    {
                        if(!TryReadTutorialRequest(command,body,TutorialCombatPackets.ReadDieMonster,out var deathReport)) break;
                        bool accepted=false;
                        try {accepted=selectedAuthority.KillWarMonster(deathReport.MonsterUniqueId,deathReport.ReportedMonsterType);}
                        catch(Exception e) when(e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                        { Log($"WARROOM death deferred reason={e.Message}"); }
                        if(!accepted) await Reply(command,[0,5,(byte)deathReport.MonsterUniqueId,(byte)(deathReport.MonsterUniqueId>>8)]);
                        break;
                    }
                    if (tournamentRun is { } tournamentBattle && activeCharacter!=null)
                    {
                        if (!TryReadTutorialRequest(command,body,TutorialCombatPackets.ReadDieMonster,out var tournamentDeath)) break;
                        if (tournamentDeath.PassiveObject!=0 || tournamentBattle.SettlementPhase!=0 || !tournamentBattle.CanDefeat(tournamentDeath.MonsterUniqueId))
                        { await Reply(command,[0,19]); break; }
                        try { await FinishTournamentRound(tournamentBattle,tournamentDeath); }
                        catch(Exception e) when(e is IOException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                        { Log($"TOURNAMENT_KILL deferred reason={e.Message}"); await Reply(command,[0,19]); }
                        break;
                    }
                    if (altarRun != null)
                    {
                        if (activeCharacter != null && TryReadTutorialRequest(command,body,TutorialCombatPackets.ReadDieMonster,out var altarDeath) &&
                            altarRun.CanKill(altarDeath.MonsterUniqueId))
                        {
                            int altarOutcome = altarRun.EndAfterKill(altarDeath.MonsterUniqueId);
                            byte[]? clearance = null;
                            bool rewardMail = false;
                            if (altarOutcome == 3)
                            {
                                try
                                {
                                    var settlement = _store.ClearNormalAltar(activeCharacter.Character,altarRun,settings);
                                    activeCharacter = settlement.Owner; clearance = settlement.Notice; rewardMail = settlement.Mail;
                                }
                                catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                                { Log($"ALTAR_CLEAR deferred character={activeCharacter.Character.Id} reason={e.Message}"); await Reply(command,[0,19]); break; }
                            }
                            altarRun.CommitKill(altarDeath.MonsterUniqueId,altarOutcome,_time.GetUtcNow().ToUnixTimeMilliseconds());
                            using var notice = new PacketWriter();
                            notice.U16(altarDeath.MonsterUniqueId); notice.Zeros(4);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER,notice.ToArray());
                            if (clearance != null) await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ADVANCE_ALTAR_CLEAR_STAGE,clearance);
                            if (rewardMail) _worldSessions.PublishMail(account.Id,activeCharacter.Character.Id);
                        }
                        break;
                    }
                    if ((deathTowerRun!=null || bossTowerRun!=null) && activeCharacter != null)
                    {
                        if (!TryReadTutorialRequest(command,body,TutorialCombatPackets.ReadDieMonster,out var report)) break;
                        var monster=bossTowerRun!=null ? bossTowerRun.KillTarget(report.MonsterUniqueId,requestSequence) :
                            deathTowerRun!.KillTarget(report.MonsterUniqueId,requestSequence);
                        if (report.PassiveObject != 0 || monster==null)
                        { await Reply(command,[0,19]); break; }
                        try
                        {
                            var role = activeCharacter.Character;
                            var dungeon=bossTowerRun?.Dungeon ?? settings.Dungeons.Get(deathTowerRun!.DungeonId);
                            var ground=bossTowerRun?.Ground ?? deathTowerRun!.Ground;
                            byte towerDifficulty=bossTowerRun?.Difficulty ?? deathTowerRun!.Difficulty;
                            int basis = settings.Economy.TowerBaseExperience(_store.MonsterRewards.AtLevel(role.Level),bossTowerRun!=null ? monster.Kind : (byte)0);
                            var award = settings.DeathTowerStages.KillReward(dungeon,monster,basis);
                            var drops = ground.Prepare(award.Items,report.ReportedMonsterType,true);
                            using var notice = new PacketWriter();
                            notice.U16(report.MonsterUniqueId);
                            notice.Bytes(MonsterDropPackets.DropList(drops,NativeItemCatalog.For(settings.Archive)));
                            notice.Byte(0); notice.Byte(0); notice.Byte(0);
                            long killTime = _time.GetUtcNow().ToUnixTimeMilliseconds();
                            var finish = bossTowerRun?.FinalKill ?? deathTowerRun?.FinalKill(report.MonsterUniqueId,killTime);
                            var credited = _store.AwardDeathTowerKill(role,settings,dungeon.Id,towerDifficulty,monster,
                                award.Experience,award.WinPoints,channel,CurrentManage(),finish);
                            if(bossTowerRun!=null) bossTowerRun.CommitKill(report.MonsterUniqueId,requestSequence);
                            else deathTowerRun!.CommitKill(report.MonsterUniqueId,requestSequence,killTime);
                            if (finish != null)
                            {
                                if(bossTowerRun!=null) bossTowerRun.Finish(killTime);
                                else deathTowerRun!.Finish(credited.Owner.State.PendingDeathTower!,false,killTime);
                            }
                            if (!ground.CommitPrepared(drops)) throw new InvalidOperationException("塔地面物品序号发生变化。");
                            var oldOwner = activeCharacter;
                            activeCharacter = credited.Owner;
                            foreach (var item in credited.QuestItems)
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,InventoryPackets.UpdatedQuestMaterial(item));
                            // The client derives the gain from EXP minus the previous slot 2 balance.
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXP,WorldPackets.Experience(activeCharacter));
                            if (credited.Points>0)
                            {
                                await SendInventorySource(activeCharacter.State,0,2);
                                using var earned=new PacketWriter();earned.U32(0);
                                earned.Dstr(System.Text.Encoding.UTF8.GetBytes($"击败 APC，胜点 +{credited.Points}，当前胜点 {activeCharacter.State.WinPoints}。"));
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_MESSAGE,earned.ToArray());
                            }
                            if (activeCharacter.Character.Level != role.Level)
                            {
                                await SendProgressionChanges(oldOwner,activeCharacter);
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,QuestPackets.AcceptableList(activeCharacter,settings.Quests));
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,WorldPackets.Detail(activeCharacter,worldUid,visibleValues,CurrentManage().Level,CharacterDisplay(),settings.Archive));
                            }
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER,notice.ToArray());
                        }
                        catch (Exception e) when (e is InvalidDataException or OverflowException or Microsoft.Data.Sqlite.SqliteException)
                        { Log($"TOWER_KILL floor={bossTowerRun?.Floor.Stage ?? deathTowerRun!.Floor.Stage} reason={e.Message}"); await Reply(command,[0,19]); }
                        break;
                    }
                    if (partyVisit is Guid killVisit && tutorialDungeonStarted)
                    {
                        if (!TryReadTutorialRequest(command, body, TutorialCombatPackets.ReadDieMonster, out var partyDeath)) break;
                        if(partyDeath.PassiveObject==1 && partyDeath.MonsterUniqueId==NativeTimeSpiral.TrapObject &&
                            requestSequence<=partyRoomSequence) break;
                        try
                        {
                            if (!selectedAuthority.ReportPartyKill(killVisit, partyDeath,requestSequence))
                                await Reply(command, TutorialCombatPackets.RejectedDieMonster(partyDeath.MonsterUniqueId));
                        }
                        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException or NotSupportedException)
                        {
                            Log($"PARTY_KILL deferred visit={killVisit:N} reason={e.Message}");
                            await Reply(command, TutorialCombatPackets.RejectedDieMonster(partyDeath.MonsterUniqueId));
                        }
                        break;
                    }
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
                    if (death.PassiveObject == 1 && !tutorialRun.ClearNotificationSent)
                    {
                        if (tutorialRun.TryDestroyObject(death.MonsterUniqueId, requestSequence) && tutorialRun.TryComplete())
                            await PublishDungeonClear(tutorialRun);
                        break;
                    }
                    if (!await KillDungeonMonster(tutorialRun, death))
                        await Reply(command, TutorialCombatPackets.RejectedDieMonster(death.MonsterUniqueId));
                    break;
                case CommandType.ENUM_CMDPACKET_BOSS_DIE_CHECK:
                    // The native dispatcher's minimum character state is 5. A
                    // delayed check from a previous run is silent in normal town.
                    if (activeCharacter == null || (!tutorialDungeonStarted && !dungeonSelectionOpen && !selectedAuthority.InPvpRoom)) break;
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadBossCheck, out var bossCheck)) break;
                    if (!tutorialDungeonStarted && !dungeonSelectionOpen)
                    {
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_BOSS_DIE_CHECK, [0, 8]);
                        break;
                    }
                    var bossResult = partyVisit is Guid bossVisit ? selectedAuthority.PartyBossCheck(bossVisit,bossCheck)
                        : tutorialDungeonStarted && tutorialRun != null
                        ? tutorialRun.CheckBossDeath(bossCheck) : new TutorialBossCheckResult(false, false);
                    byte[] confirmationBody = WorldPackets.BossDeathChecked(bossCheck, bossResult);
                    // The 0828 final confirmation marks all live enemies before their normal death reader runs.
                    if (partyVisit == null && tutorialRun is { Scene.OrdinaryDungeon: true, Scene.TowerFloor: 0, ClearNotificationSent: false }
                        && bossResult.Depleted && bossResult.Accepted && tutorialRun.HasBossCleanupTargets)
                        tutorialRun.DeferredBossConfirmation = confirmationBody;
                    else await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_BOSS_DIE_CHECK, confirmationBody);
                    Log($"TUTORIAL_BOSS_CHECK uid={account.Id} reported={bossCheck.ClientReportedMonsterId} monsterUid={bossCheck.MonsterUid} accepted={bossResult.Accepted} depleted={bossResult.Depleted} malformedReport={bossCheck.ClientReportedMonsterId == ushort.MaxValue}");
                    break;
                case CommandType.ENUM_CMDPACKET_DROP_ITEM:
                    if (!TryReadTutorialRequest(command, body, PlayerDropRequest.Read, out var dropRequest)) break;
                    if (activeCharacter == null || !tutorialDungeonStarted || selectedAuthority.InTrade ||
                        channel.IsPvp || requestSequence <= lastPlayerDrop)
                    {
                        await Reply(command, dropRequest.Reply(19));
                        break;
                    }
                    try
                    {
                        var result = partyVisit is Guid dropVisit ? selectedAuthority.DropPartyItem(dropVisit, dropRequest)
                            : tutorialRun == null ? new PlayerDropResult(19)
                            : _store.DropDungeonItem(activeCharacter.Character, settings, tutorialRun, worldUid, dropRequest);
                        if (result.Owner != null)
                        {
                            activeCharacter = result.Owner;
                            lastPlayerDrop = requestSequence;
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_DROP_ITEM, result.Notification!);
                        }
                        await Reply(command, dropRequest.Reply(result.Error));
                    }
                    catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    {
                        Log($"PLAYER_DROP rejected account={account.Id} reason={e.Message}");
                        await Reply(command, dropRequest.Reply(17));
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_BIDDING_ROUTING_ITEM:
                    if (!TryReadTutorialRequest(command,body,InventoryPackets.ReadSortSpace,out var voteChoice)) break;
                    byte voteError = partyVisit is Guid ballot ? selectedAuthority.SubmitRoute(ballot,voteChoice,requestSequence) : (byte)19;
                    await Reply(command,voteError==0 ? [1] : [0,voteError]);
                    break;
                case CommandType.ENUM_CMDPACKET_GET_ITEM:
                    if (!TryReadTutorialRequest(command, body, MonsterItemPickupPackets.Read, out var pickupRequest)) break;
                    if(selectedAuthority.InWarRoom)
                    {
                        try
                        {
                            byte errorPicking=selectedAuthority.PickupWarDrop(pickupRequest.DropUniqueId);
                            await Reply(command,errorPicking==0 ? [1] : [0,errorPicking]);
                        }
                        catch(Exception ex) when(ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                        { Log($"WARROOM pickup deferred reason={ex.Message}"); await Reply(command,[0,21]); }
                        break;
                    }
                    if (partyVisit is Guid pickupVisit && tutorialDungeonStarted)
                    {
                        try
                        {
                            byte pickupError = selectedAuthority.PickUpPartyItem(pickupVisit, pickupRequest);
                            if (pickupError == 0) await Reply(command, [1]);
                            else await Reply(command, MonsterItemPickupPackets.Error(pickupError));
                        }
                        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                        { Log($"PARTY_PICKUP deferred visit={pickupVisit:N} reason={e.Message}"); await Reply(command,[0,1]); }
                        break;
                    }
                    var groundRegistry = tournamentRun is { Loaded:true } arena ? arena.Ground :
                        bossTowerRun is { LoadingDue:null } bossPickup ? bossPickup.Ground :
                        deathTowerRun is { LoadingDue: null, Defeated: false } pickupTower ? pickupTower.Ground :
                        tutorialRun?.Current.Loaded == true ? tutorialRun.Current.GroundItems : null;
                    int? pickupMap = tournamentRun?.Map ?? bossTowerRun?.Floor.Map ?? deathTowerRun?.Floor.Map ?? (int?)tutorialRun?.Current.MapId;
                    if (!tutorialDungeonStarted || activeCharacter == null || groundRegistry == null)
                    {
                        await Reply(command, MonsterItemPickupPackets.Error(19));
                        break;
                    }
                    if (!MonsterItemPickupPackets.IsEncodedCheckValid(pickupRequest.EncodedCheck))
                        Log($"MONSTER_ITEM_PICKUP checksum-invalid account={account.Id} uid={pickupRequest.DropUniqueId} x={pickupRequest.ValidationX} y={pickupRequest.ValidationY}");
                    if (!groundRegistry.TryGet(pickupRequest.DropUniqueId, out var groundDrop)
                        || groundDrop == null)
                    {
                        byte missingError = pickupRequest.ClientRarity <= 3 ? (byte)21 : (byte)81;
                        await Reply(command, MonsterItemPickupPackets.Error(missingError));
                        Log($"MONSTER_ITEM_PICKUP missing account={account.Id} map={pickupMap} uid={pickupRequest.DropUniqueId} error={missingError}");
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
                        if (!groundRegistry.RemoveAfterCommit(pickupRequest.DropUniqueId, groundDrop))
                            throw new InvalidDataException("Committed monster-gold pickup no longer matches the room UID registry.");
                        activeCharacter = goldPickup.Loaded;
                        if (goldPickup.Gained < goldPickup.Requested)
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_MONEY_FULL,
                                MonsterItemPickupPackets.MoneyFullNotification(goldPickup.Requested, goldPickup.Gained));
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_GET_ITEM,
                            MonsterItemPickupPackets.GoldSuccessNotification(groundDrop, worldUid, goldPickup.Gained));
                        await Reply(command, [1]);
                        Log($"MONSTER_GOLD_PICKUP committed account={account.Id} character={activeCharacter.Character.Id} map={pickupMap} uid={groundDrop.UniqueId} requested={goldPickup.Requested} gained={goldPickup.Gained}");
                        break;
                    }
                    if (groundDrop.PlayerDropped)
                    {
                        try
                        {
                            var acquired = _store.PickupPlayerItem(activeCharacter.Character, settings, groundDrop.Item);
                            if (acquired.Error != 0) { await Reply(command, MonsterItemPickupPackets.Error(acquired.Error)); break; }
                            if (!groundRegistry.RemoveAfterCommit(pickupRequest.DropUniqueId, groundDrop))
                                throw new InvalidOperationException("Committed player item no longer matches the room UID.");
                            activeCharacter = acquired.Loaded;
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_GET_ITEM,
                                MonsterItemPickupPackets.SuccessNotification(groundDrop, worldUid, acquired.DestinationSlot, acquired.NotificationCategory));
                            await Reply(command, [1]);
                        }
                        catch (Microsoft.Data.Sqlite.SqliteException e)
                        {
                            Log($"PLAYER_ITEM_PICKUP deferred account={account.Id} reason={e.Message}");
                            await Reply(command, MonsterItemPickupPackets.Error(1));
                        }
                        break;
                    }
                    if (!groundDrop.Item.Stackable)
                    {
                        MonsterEquipmentPickupResult equipmentPickup;
                        try
                        {
                            equipmentPickup = _store.PickupMonsterEquipment(account.Id, activeCharacter.Character.Id,
                                settings.Templates[activeCharacter.Character.Job], settings.Archive, groundDrop.Item);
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
                        if (!groundRegistry.RemoveAfterCommit(pickupRequest.DropUniqueId, groundDrop))
                        {
                            Log($"MONSTER_EQUIPMENT_PICKUP registry-invariant-failed account={account.Id} uid={groundDrop.UniqueId} inventory-committed=1");
                            await Reply(command, MonsterItemPickupPackets.Error(1));
                            break;
                        }
                        activeCharacter = equipmentPickup.Loaded;
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_GET_ITEM,
                            MonsterItemPickupPackets.SuccessNotification(groundDrop, worldUid,
                                equipmentPickup.DestinationSlot, equipmentPickup.NotificationCategory));
                        await Reply(command, [1]);
                        Log($"MONSTER_EQUIPMENT_PICKUP committed account={account.Id} character={activeCharacter.Character.Id} map={pickupMap} uid={groundDrop.UniqueId} item={groundDrop.Item.ItemId} addInfo={groundDrop.Item.AdditionalInfo} upgrade={groundDrop.Item.Attributes & 0x1f} durability={groundDrop.Item.Durability} slot={equipmentPickup.DestinationSlot}");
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
                    if (!groundRegistry.RemoveAfterCommit(pickupRequest.DropUniqueId, groundDrop))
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
                    Log($"MONSTER_ITEM_PICKUP committed account={account.Id} character={activeCharacter.Character.Id} map={pickupMap} uid={groundDrop.UniqueId} item={groundDrop.Item.ItemId} count={groundDrop.Item.Count} slot={pickup.DestinationSlot}");
                    break;
                case CommandType.ENUM_CMDPACKET_GIVEUP_GAME:
                    if (activeCharacter == null || (!tutorialDungeonStarted && !dungeonSelectionOpen))
                    { Log($"GIVEUP rejected account={account.Id} state=19"); break; }
                    await ReturnToTown("giveup42", giveup: true);
                    // IPacketDispatcher's base send() is empty. This command
                    // completes through the world transition, without an ACK.
                    break;
                case CommandType.ENUM_CMDPACKET_BACK_2_VILLAGE:
                    if (!TryReadTutorialRequest(command, body, requestBody =>
                        { new PacketReader(requestBody).EndWithCipherTail(); return true; }, out _)) break;
                    if (altarOpen) { await ReturnToTown("altar-back-to-village"); break; }
                    // Dispatcher_Back2Village accepts state5/EPLP0 only.
                    // A live dungeon has EPLP1 and must use CMD42/CMD72.
                    // There is no command ACK, including on ignored replays.
                    if (activeCharacter == null || !dungeonSelectionOpen || tutorialDungeonStarted)
                    { Log($"BACK2_VILLAGE ignored account={account.Id} selectionOpen={dungeonSelectionOpen} dungeonStarted={tutorialDungeonStarted}"); break; }
                    await ReturnToTown("back2-village132");
                    break;
                case CommandType.ENUM_CMDPACKET_DECREASE_DURABILITY:
                    if (!TryReadTutorialRequest(command, body, SessionReports.EquipmentUse, out var equipmentSlot)) break;
                    if (!tutorialDungeonStarted || activeCharacter == null || tutorialRun?.Scene.Practice==true)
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
                    if (partyVisit is Guid scoring && tutorialDungeonStarted)
                    {
                        if (!TryReadTutorialRequest(command,body,SessionReports.PlayResult,out var partyReport)) break;
                        if (gameMasterMode && gmResultRank is byte partyRank && _store.GameMasterLevel(account.Id) is > 0)
                            partyReport = partyReport with { RankPoint = partyRank };
                        try { selectedAuthority.ScorePartyDungeon(scoring,partyReport,channel); }
                        catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                        { Log($"PARTY_RESULT deferred visit={scoring:N} reason={e.Message}"); }
                        break;
                    }
                    if (tutorialDungeonStarted && tutorialRun?.CanReportResult == true
                        && TryReadTutorialRequest(command, body, SessionReports.PlayResult, out var resultReport))
                    {
                        if (gameMasterMode && gmResultRank is byte soloRank && _store.GameMasterLevel(account.Id) is > 0)
                            resultReport = resultReport with { RankPoint = soloRank };
                        if ((tutorialRun.Scene.OrdinaryDungeon || tutorialRun.Scene.Aincrad) && activeCharacter != null && playResult == null)
                        {
                            var plan = tutorialRun.SoloClear ??= new(resultReport,
                                checked(_time.GetUtcNow().ToUnixTimeMilliseconds() + 15000));
                            await FinishSoloResult(tutorialRun, plan, activeCharacter, account);
                            if (playResult == null) break;
                        }
                        playResult ??= resultReport;
                        Log($"TUTORIAL_PLAY_RESULT account={account.Id} members={playResult.Members.Length} rankPoint={playResult.RankPoint} statisticsReceived={characterStatistics != null}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_DRAGON_DUNGEON_TIMEATTACK_RANKER_BOARD:
                    if(activeCharacter==null || !TryReadTutorialRequest(command,body,bytes=>
                    {
                        var reader=new PacketReader(bytes);var query=(Action:reader.Byte(),Job:reader.Byte());
                        reader.EndWithCipherTail();return query;
                    },out var rankingQuery) || rankingQuery.Action!=1 || rankingQuery.Job>=NativeJobIds.Count)
                    { await Reply(command,[0,1]);break; }
                    try {await Reply(command,_store.DragonRanking(activeCharacter.Character.Id,rankingQuery.Job));}
                    catch(Exception ex) when(ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or System.Text.Json.JsonException)
                    { Log($"DRAGON_RANK query failed job={rankingQuery.Job} reason={ex.Message}");await Reply(command,[0,1]); }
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
                    var cardRun = partyRewardRun ?? (tutorialRun?.ClearNotificationSent == true ? tutorialRun.InstanceId : (Guid?)null);
                    if (!tutorialDungeonStarted || activeCharacter == null || !cardRun.HasValue)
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
                            var committed = _store.AdvanceDungeonCards(cardRun.Value, settings.Archive, settings.Templates,
                                operation, account.Id, activeCharacter.Character.Id, _time.GetUtcNow().ToUnixTimeMilliseconds(), cardSelection);
                            _worldSessions.Publish(committed);
                            if (committed.Change.Settle)
                                _worldSessions.Publish(_store.PayDungeonClear(cardRun.Value, settings.Archive, settings.Templates));
                            PlanPendingClears();
                            Log($"CLEAR_CARDS committed account={account.Id} run={cardRun:N} command={(ushort)command} phase={committed.Stored.Document.Cards.Phase} revision={committed.Stored.Revision} charged={committed.Change.ChargedGold}");
                        }
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        Log($"CLEAR_CARDS unavailable account={account.Id} run={cardRun:N} command={(ushort)command} reason={e.Message}");
                        // A failed payout may leave a committed phase5. Its
                        // existing deadline/receipt recovery must still run.
                        PlanPendingClears();
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_DUNGEON_MISSION_START:
                case CommandType.ENUM_CMDPACKET_DUNGEON_MISSION_UPDATE:
                case CommandType.ENUM_CMDPACKET_DUNGEON_MISSION_CHECK_SUCCESS:
                    if (!tutorialDungeonStarted || activeCharacter == null) { await Reply(command,[0,1]); break; }
                    try
                    {
                        var response = partyVisit is Guid missionVisit ? selectedAuthority.PartyMission(missionVisit,command,body)
                            : tutorialRun?.Mission?.Handle(command,body,_store,activeCharacter.Character,settings,
                                tutorialRun.Current,_time.GetUtcNow().ToUnixTimeSeconds()) ?? (new byte[] {0,1},null,-1);
                        if (response.Item2 != null)
                        {
                            activeCharacter = response.Item2;
                            await SendInventorySource(activeCharacter.State,0,checked((short)response.Item3));
                        }
                        await Reply(command,response.Item1);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or OverflowException)
                    { Log($"DUNGEON_MISSION account={account.Id} reason={ex.Message}"); await Reply(command,[0,1]); }
                    break;
                case CommandType.ENUM_CMDPACKET_SECRET_SHOP_OPEN_CLOSE:
                    if (activeCharacter != null && tutorialDungeonStarted && CurrentMerchant() is { } merchant)
                    {
                        var r = new PacketReader(body);
                        bool open = r.Byte() != 0; r.EndWithCipherTail();
                        merchant.SetShopping(activeCharacter.Character.Id, open);
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_SECRET_SHOP_BUY_ITEM:
                    if (activeCharacter == null || !tutorialDungeonStarted || CurrentMerchant() is not { } seller) break;
                    if (requestSequence <= lastSecretShopPurchase) { await Reply(command, [0,95]); break; }
                    if (!TryReadTutorialRequest(command, body, bytes =>
                    {
                        var r = new PacketReader(bytes); var order = (Item:r.I32(), Count:r.I32());
                        r.EndWithCipherTail(); return order;
                    }, out var secretOrder) || secretOrder.Count <= 0) break;
                    try
                    {
                        var result = seller.Buy(_store, activeCharacter.Character, secretOrder.Item, secretOrder.Count);
                        if (result.Owner != null) { lastSecretShopPurchase = requestSequence; activeCharacter = result.Owner; }
                        await Reply(command, result.Reply);
                    }
                    catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or OverflowException)
                    { Log($"SECRET_SHOP order failed account={account.Id} reason={ex.Message}"); await Reply(command, [0,17]); }
                    break;
                case CommandType.ENUM_CMDPACKET_TOURNAMENT_REWARD_SELECT_STATE:
                    if(tournamentRun is {SettlementPhase:1} openingTournament &&
                        TryReadTutorialRequest(command,body,bytes=>{new PacketReader(bytes).EndWithCipherTail(); return true;},out _))
                        await OpenTournamentCards(openingTournament);
                    break;
                case CommandType.ENUM_CMDPACKET_TOURNAMENT_REWARD_SELECT:
                    if(tournamentRun is {SettlementPhase:2} choosingTournament &&
                        TryReadTutorialRequest(command,body,bytes=>
                        {
                            var reader=new PacketReader(bytes); var card=(Group:reader.Byte(),Option:reader.Byte());
                            reader.EndWithCipherTail(); return card;
                        },out var choice)) await SelectTournamentCard(choosingTournament,choice.Group,choice.Option,false);
                    break;
                case CommandType.ENUM_CMDPACKET_EPLP_COMMAND:
                    if (!TryReadTutorialRequest(command, body, TutorialRequests.ReadEplp, out var eplpRequest)) break;
                    if(partyVisit is Guid menuVisit && selectedAuthority.HandleEscortMenu(menuVisit,eplpRequest)) break;
                    if(tutorialRun?.Escort is { } escortMenu)
                    {
                        foreach(var reply in escortMenu.Menu(eplpRequest,true,_time.GetUtcNow().ToUnixTimeMilliseconds()))
                            await Reply(command,reply);
                        returnTownDeadline=escortMenu.ReturnDue;
                        break;
                    }
                    if (altarRun is { EndType: >= 0, ResultDue:null })
                    {
                        var now = _time.GetUtcNow();
                        bool open = settings.Schedules.Active(now, eventId => _store.IsScheduleEventActive(eventId,now.ToUnixTimeSeconds()))
                            .ContainsKey(new(4,10));
                        await Reply(command,[open ? (byte)1 : (byte)0,eplpRequest.Request,eplpRequest.Command]);
                        if (eplpRequest.Request == 1 && eplpRequest.Command <= 2) await ReturnToTown("altar-eplp");
                        break;
                    }
                    if (tutorialRun is {TowerRewardSent:true,Scene.Aincrad:false} || deathTowerRun?.ResultStep == 3 || bossTowerRun?.Paid==true ||
                        tournamentRun?.SettlementPhase == 3 || bloodRun?.ResultStep==3)
                    {
                        await Reply(command,[1,eplpRequest.Request,eplpRequest.Command]);
                        if (eplpRequest.Request == 1 && eplpRequest.Command < 3)
                            returnTownDeadline = _time.GetUtcNow().ToUnixTimeMilliseconds() + (eplpRequest.Command == 2 ? 1000 : 3000);
                        break;
                    }
                    if (tutorialDungeonStarted && tutorialRun is {Scene.Practice:true,ClearNotificationSent:true})
                    {
                        await Reply(command,[1,eplpRequest.Request,eplpRequest.Command]);
                        if(eplpRequest.Request==1 && eplpRequest.Command<3) await ReturnToTown("practice-eplp72");
                        break;
                    }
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
                    var eplpRun = partyRewardRun ?? (tutorialRun?.ClearNotificationSent == true ? tutorialRun.InstanceId : (Guid?)null);
                    if (!tutorialDungeonStarted || activeCharacter == null || !eplpRun.HasValue
                        || returnTownDeadline.HasValue)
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
                            var committed = _store.LoadDungeonRound(eplpRun.Value, settings.Archive);
                            if (!committed.Settled || committed.Document.Cards.Phase != 5)
                                throw new InvalidDataException("原生翻牌阶段尚未完成，不能接受CMD72。");
                        }
                    }
                    catch (Exception e) when (e is InvalidDataException or Microsoft.Data.Sqlite.SqliteException or IOException)
                    {
                        Log($"EPLP_COMMAND ignored account={account.Id} run={eplpRun:N} request={eplpRequest.Request} command={eplpRequest.Command} reason={e.Message}");
                        break;
                    }
                    // The client sends a selection update (including request 2) before
                    // committing its choice. Only request 1 enters the transition.
                    await Reply(command, [1, eplpRequest.Request, eplpRequest.Command]);
                    if (eplpRequest.Request != 1) break;
                    if (CurrentMerchant()?.Shopping == true)
                    { await Reply(command, [0, 0x85, eplpRequest.Command]); break; }
                    if (eplpRequest.Command > 3) await Reply(command, [0, 1, eplpRequest.Command]);
                    if (eplpRequest.Command == 3)
                    {
                        Log($"EPLP_COMMAND selected account={account.Id} run={eplpRun:N} command=3");
                        break;
                    }
                    int delaySeconds = eplpRequest.Command == 2 ? 1 : 3;
                    if (tutorialRun != null) tutorialRun.ClearMenuDeadline = null;
                    returnTownDeadline = checked(_time.GetUtcNow().ToUnixTimeMilliseconds() + delaySeconds * 1000L);
                    Log($"EPLP_COMMAND accepted account={account.Id} run={eplpRun:N} command={eplpRequest.Command} delay={delaySeconds}");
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
                            WorldPackets.Detail(activeCharacter, worldUid, visibleValues, CurrentManage().Level, CharacterDisplay(), settings.Archive));
                    await RefreshChatEmoticons();
                    await Reply(command, [1]);
                    Log($"TUTORIAL_LEVEL_UP committed uid={account.Id} character={activeCharacter.Character.Id} level={activeCharacter.Character.Level} exp={activeCharacter.State.Experience} sp={activeCharacter.State.Sp}");
                    break;
                case CommandType.ENUM_CMDPACKET_DEATH_TOWER_STAGE_CMD:
                    if (deathTowerRun != null && TryReadTutorialRequest(command, body, bytes =>
                    {
                        var r = new PacketReader(bytes);
                        byte phase = r.Byte();
                        if (phase == 2)
                            for (int seat = 0; seat < 8; seat++) _ = r.U16();
                        r.EndWithCipherTail();
                        return phase;
                    }, out byte phase)) deathTowerRun.ChangePhase(phase, requestSequence,_time.GetUtcNow().ToUnixTimeMilliseconds());
                    break;
                case CommandType.ENUM_CMDPACKET_BREAK_TRAP_RESULT:
                    if(body.Length!=0) {Log($"BREAK_TRAP malformed length={body.Length}");break;}
                    if(partyVisit.HasValue && requestSequence<=partyRoomSequence){await Reply(command,[0,19]);break;}
                    var trapResult=partyVisit is Guid trapVisit ? selectedAuthority.SelectPartyTrap(trapVisit,requestSequence,_trapRandom) :
                        tutorialRun?.SelectTrap(requestSequence,_trapRandom) ?? [0,19];
                    await Reply(command,trapResult);break;
                case CommandType.ENUM_CMDPACKET_MOVE_MAP:
                    if(bossTowerRun!=null)
                    {
                        if(!TryReadTutorialRequest(command,body,TutorialCombatPackets.ReadMoveMap,out _)) break;
                        if(!bossTowerRun.Advance(requestSequence,_time.GetUtcNow().ToUnixTimeMilliseconds())) { await Reply(command,[0,22]);break; }
                        await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_START_BOSS_TOWER_MAP,bossTowerRun.Floor.Packet(bossTower:true));
                        break;
                    }
                    if(bloodRun!=null)
                    {
                        if(!TryReadTutorialRequest(command,body,TutorialCombatPackets.ReadMoveMap,out var step)) break;
                        byte errorMoving=bloodRun.Move(step,_time.GetUtcNow().ToUnixTimeMilliseconds());
                        if(errorMoving==0) await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_START_BLOOD_MAP,bloodRun.StartMap());
                        else await Reply(command,[0,errorMoving]);
                        break;
                    }
                    if (deathTowerRun != null)
                    {
                        if (!TryReadTutorialRequest(command, body, TutorialCombatPackets.ReadMoveMap, out _)) break;
                        byte towerMoveError = deathTowerRun.Advance(requestSequence, _time.GetUtcNow().ToUnixTimeMilliseconds());
                        if (towerMoveError != 0) await Reply(command, [0,towerMoveError]);
                        else await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_DEATH_TOWER_MAP, deathTowerRun.Floor.Packet());
                        break;
                    }
                    if (partyVisit is Guid moveVisit && tutorialDungeonStarted)
                    {
                        if (!TryReadTutorialRequest(command, body, TutorialCombatPackets.ReadMoveMap, out var partyMove)) break;
                        try
                        {
                            byte partyMoveError = selectedAuthority.MovePartyRoom(moveVisit, partyMove);
                            if (partyMoveError != 0) await Reply(command, [0,partyMoveError]);
                        }
                        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or IOException or OverflowException)
                        {
                            Log($"PARTY_MOVE deferred visit={moveVisit:N} reason={e.Message}");
                            await Reply(command, [0,21]);
                        }
                        break;
                    }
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
                    byte moveError;
                    bool roomFatigueRefilled = false;
                    NativePacket? preparedRoom = null;
                    try
                    {
                        moveError = tutorialRun.Move(move, room =>
                        {
                            preparedRoom = WorldPackets.MoveTutorialDungeon(tutorialRun.Scene, room, tutorialRun.Mission);
                            if (room.Layer==0 && !tutorialRun.Scene.NoFatigue)
                                (activeCharacter, roomFatigueRefilled) = _store.EnterNewRoom(account.Id, activeCharacter.Character.Id,
                                    settings.Templates[activeCharacter.Character.Job], settings.Archive, settings.Luck, settings.Fatigue,
                                    tutorialRun.Scene.OrdinaryDungeon ? tutorialRun.Scene.DungeonId : 0);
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
                    if (roomFatigueRefilled)
                        await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE, WorldPackets.Fatigue(activeCharacter.State));
                    // Native CParty::move_map emits START_MAP directly.  The
                    // loading timer and finish-loading reset are server-side
                    // state; NOTI487 is only emitted by dungeon_start during
                    // the initial CMD16 admission.
                    var roomPacket = preparedRoom ?? WorldPackets.RevisitDungeonRoom(tutorialRun.Scene, nextRoom, tutorialRun.Mission);
                    await Send(roomPacket.Class, roomPacket.Id, roomPacket.Body);
                    tutorialRun.AwaitRoomLoad(_time.GetUtcNow().ToUnixTimeMilliseconds(), requestSequence);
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
                    if (_store.GameMasterLevel(account.Id) is > 0 && !(requestSequence <= lastGmRequest))
                    {
                        lastGmRequest = requestSequence;
                        gameMasterMode = !gameMasterMode;
                        gmAutoKillRun = null; gmReadyQuests.Clear(); gmAutoPass=false; gmChronicle=null; gmNextUpgrade = null; gmResultRank = null; gmBlockNextDungeon = false;
                        Log($"GM_MODE account={account.Id} character={activeCharacter.Character.Id} enabled={gameMasterMode}");
                    }
                    break;
                case CommandType.ENUM_CMDPACKET_GMDEBUG_COMMAND:
                    if (activeCharacter == null || _store.GameMasterLevel(account.Id) is not > 0
                        || !TryReadTutorialRequest(command, body, GameMasterPackets.ReadDebugCommand, out var gmCommand))
                        break;
                    if (!settings.GameMasterCommands.TryParse(gmCommand,out var gmOperation,out int gmAmount,out int gmSecond,out int gmThird,out var gmOptions) &&
                        !(gmOperation==NativeGmOperation.Super && gameMasterMode && settings.GameMasterCommands.TrySuper(gmCommand,
                            activeCharacter.Character.Job,settings.Archive,out gmAmount,out gmSecond,out gmThird)))
                    {
                        if (gameMasterMode && NativeGameMasterCommands.MissingNativeHandler(gmCommand) is int missingHandler)
                            Log($"GM_COMMAND native-unregistered handler={missingHandler} session={id} seq={transportSequence}");
                        else Log($"GM_COMMAND unhandled-or-invalid session={id} seq={transportSequence}");
                        break;
                    }
                    if (requestSequence <= lastGmRequest) break;
                    if (gmOperation == NativeGmOperation.StartMode)
                    {
                        gameMasterMode = true;
                        lastGmRequest = requestSequence;
                        Log($"GM_MODE account={account.Id} character={activeCharacter.Character.Id} enabled=True source=debug-command");
                        break;
                    }
                    if (!gameMasterMode) break;
                    switch (gmOperation)
                    {
                        case NativeGmOperation.KillRoom or NativeGmOperation.KillEnemies or NativeGmOperation.KillAllActors when tutorialRun?.Current.Loaded == true:
                            await GmClearRoom(tutorialRun,gmOperation);
                            break;
                        case NativeGmOperation.AllKill when tutorialDungeonStarted && tutorialRun != null:
                            gmAutoKillRun = tutorialRun.InstanceId;
                            break;
                        case NativeGmOperation.ChronicleSuccess or NativeGmOperation.ChronicleFail or NativeGmOperation.ChronicleReset:
                            gmChronicle=gmOperation==NativeGmOperation.ChronicleReset ? null : gmOperation==NativeGmOperation.ChronicleSuccess;
                            await GmMessage(gmChronicle.HasValue ? $"Chronicle enchant success: {gmChronicle}" : "Chronicle enchant uses PVF probability");
                            break;
                        case NativeGmOperation.UpgradeSuccess or NativeGmOperation.UpgradeFail:
                            gmNextUpgrade = gmOperation == NativeGmOperation.UpgradeSuccess;
                            await GmMessage(gmNextUpgrade.Value ? "Next upgrade: success" : "Next upgrade: failure");
                            break;
                        case NativeGmOperation.SetRank:
                            gmResultRank = gmAmount < 0 ? null : (byte)gmAmount;
                            await GmMessage(gmResultRank.HasValue ? $"Clear rank points: {gmResultRank}" : "Clear rank override off");
                            break;
                        case NativeGmOperation.SetHp:
                            if (!(tutorialRun is {Current.Loaded:true,ClearNotificationSent:false} ||
                                deathTowerRun is {LoadingDue:null,Defeated:false,Settlement:null} ||
                                bossTowerRun is {LoadingDue:null,ResultDue:null,Paid:false} ||
                                bloodRun is {EntryCommitted:true,LoadingDue:null,Victory:false} ||
                                altarRun is {Loaded:true,EndType:<0} ||
                                tournamentRun is {Loaded:true,SettlementPhase:0} ||
                                partyVisit is Guid hpVisit && selectedAuthority.InLoadedPartyRoom(hpVisit)))
                            {
                                await GmMessage("sethp requires a loaded dungeon room.");
                                break;
                            }
                            // NOTI136 updates the HP value associated with the requesting world UID.
                            using(var hpNotice=new PacketWriter())
                            {
                                hpNotice.U16(worldUid); hpNotice.I32(gmAmount);
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_CHANGE_HP,hpNotice.ToArray());
                            }
                            break;
                        case NativeGmOperation.StartEvent or NativeGmOperation.EndEvent when gmAmount > 0:
                            bool opening = gmOperation == NativeGmOperation.StartEvent;
                            if(_store.GmSetEvent(gmAmount,opening,gmSecond,gmThird))
                            {
                                selectedAuthority.RefreshPeerSchedules();
                                await RefreshSchedules();
                            }
                            await GmMessage($"Event {gmAmount}: {(opening ? "active" : "ended")}");
                            break;
                        case NativeGmOperation.AltarOpen when gmAmount is 0 or 1:
                            _store.GmUltimateAltarOpen = gmAmount == 1;
                            await GmMessage($"Ultimate altar: {(gmAmount == 1 ? "open" : "closed")}");
                            break;
                        case NativeGmOperation.Move when !tutorialDungeonStarted && !dungeonSelectionOpen && !selectedAuthority.InTrade
                            && gmAmount <= byte.MaxValue && gmSecond <= ushort.MaxValue && gmThird <= ushort.MaxValue:
                            var positionState = activeCharacter.State;
                            if (!settings.TownTravel.TryGetArea(positionState.Village, gmAmount, out _)) break;
                            if (positionState.Area != gmAmount)
                            {
                                var moved = _store.MoveTownArea(account.Id,activeCharacter.Character.Id,settings.Templates[activeCharacter.Character.Job],
                                    settings.Archive, new((byte)positionState.Village,(byte)gmAmount,(ushort)gmSecond,(ushort)gmThird,
                                    positionState.Direction,0,0),channel.IsPvp);
                                if (moved.Error != 0) { await GmMessage($"Move refused: {moved.Error}"); break; }
                                activeCharacter = moved.Loaded;
                            }
                            var gmPosition = new TownPositionRequest((ushort)gmSecond,(ushort)gmThird,positionState.Direction,0);
                            activeCharacter = _store.MoveTownPosition(account.Id,activeCharacter.Character.Id,settings.Templates[activeCharacter.Character.Job],settings.Archive,gmPosition);
                            selectedAuthority.UpdateLocation(positionState.Village,gmAmount,false,IsGateArea(positionState.Village,gmAmount));
                            foreach (var packet in WorldPackets.TownAreaEntry(activeCharacter,worldUid,settings.Towns.Towns[positionState.Village],visibleValues))
                                await Send(packet.Class,packet.Id,packet.Body);
                            var gmTownPosition = WorldPackets.TownPosition(worldUid,gmPosition);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USER_POSITION,gmTownPosition);
                            selectedAuthority.PublishTownPosition(gmTownPosition);
                            break;
                        case NativeGmOperation.ClearCooldowns:
                            activeCharacter = _store.GmClearItemCooldowns(activeCharacter.Character, settings);
                            sessionOnlyCoolTimes.Clear();
                            selectedAuthority.ClearApcPotion();
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_LOAD_COOLTIME_ITEM_INFO,
                                StackableUsePackets.ContinuousItemNotification(activeCharacter.State.CoolTimeItems,_time.GetUtcNow().ToUnixTimeSeconds()));
                            break;
                        case NativeGmOperation.LotteryPreview or NativeGmOperation.LotteryTrials:
                            int trials = gmOperation == NativeGmOperation.LotteryPreview ? 1 : gmSecond;
                            // Bound each synchronous diagnostic so a large request cannot monopolize the session loop.
                            if (trials is < 1 or > 10000) { await GmMessage("Trials must be 1..10000"); break; }
                            var lootCatalog = NativeItemCatalog.For(settings.Archive);
                            if (!lootCatalog.Contains(gmAmount) || lootCatalog.Get(gmAmount) is not
                                { StackableType: "[legacy]" or "[stackable legacy]" or "[upgradable legacy]" } pot) break;
                            var table = new NativeLotteryPot(settings.Archive, pot);
                            var random = new NativeMt19937(unchecked((uint)Random.Shared.NextInt64()));
                            var counts = new Dictionary<NativeCeraOutput,int>();
                            for (int i=0; i<trials; i++)
                            {
                                var result = table.Draw(random);
                                counts[result] = counts.GetValueOrDefault(result) + 1;
                            }
                            foreach (var previewRows in counts.OrderBy(row => row.Key.ItemId).Chunk(6))
                                await GmMessage($"Pot {gmAmount}, {trials} draws: " + string.Join(", ",
                                    previewRows.Select(row => $"{row.Key.ItemId}x{row.Key.Count}={row.Value}")));
                            break;
                        case NativeGmOperation.Merchant when tutorialDungeonStarted:
                            if (partyVisit is Guid merchantVisit)
                            {
                                if(!selectedAuthority.GmPartyMerchant(merchantVisit,gmAmount))
                                    await GmMessage("shopnpc requires a merchant dungeon and NPC 1000, 1002, 1003 or 1004.");
                            }
                            else if (tutorialRun?.Merchant?.GmChangeNpc(gmAmount) is { } npcPacket)
                            {
                                var change=tutorialRun.Merchant.GmStock(activeCharacter.Character.Id,_store.SecretShopEvent);
                                await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_MESSAGE,change.Message);
                                await Send(npcPacket.Class,npcPacket.Id,npcPacket.Body);
                                if (change.Menu is { } menu)
                                    await Send(menu.Class,menu.Id,menu.Body);
                            }
                            else await GmMessage("shopnpc requires a merchant dungeon and NPC 1000, 1002, 1003 or 1004.");
                            break;
                        case NativeGmOperation.DropGear when tutorialDungeonStarted && !selectedAuthority.InTrade:
                            if (partyVisit is Guid dropVisit) selectedAuthority.GmPartyDrop(dropVisit, gmAmount, worldUid);
                            else if (tutorialRun?.GmDropGear(settings, gmAmount, worldUid) is { } gmDrop)
                                await Send(gmDrop.Class,gmDrop.Id,gmDrop.Body);
                            break;
                        case NativeGmOperation.Mission when gmAmount is > 0 and <= 35 && gmSecond <= ushort.MaxValue:
                        case NativeGmOperation.DailyMissions or NativeGmOperation.ClearMission or NativeGmOperation.ClearMissionKind
                            or NativeGmOperation.ResetMissionList or NativeGmOperation.ClearCombo:
                            var gmMissions = _store.GmPvpMission(activeCharacter.Character,settings,gmOperation,gmAmount,gmSecond);
                            activeCharacter = gmMissions.Owner;
                            if(gmMissions.Error==4) await GmMessage("Inventory full. Free space and claim the mission again.");
                            foreach (int slot in gmMissions.Slots) await SendInventorySource(activeCharacter.State,0,(short)slot);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_PVP_MISSION_LIST,settings.PvpMissions.Packet(gmMissions.Missions));
                            if(gmMissions.Cleared) await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_PVP_RECORD,
                                activeCharacter.Character.PvpRecord.Packet(settings.PvpGrades));
                            break;
                        case NativeGmOperation.AddSkill when gmSecond is > 0 and <= sbyte.MaxValue && !channel.IsPvpSkillTreeChannel:
                            activeCharacter = _store.GmSkills(activeCharacter.Character,settings,gmAmount,gmSecond);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO,WorldPackets.Skills(activeCharacter,settings.Skills));
                            break;
                        case NativeGmOperation.RandomGear when !selectedAuthority.InTrade:
                            var randomGear = _store.GmRandomGear(activeCharacter.Character,settings,gmAmount,gmOptions);
                            activeCharacter=randomGear.Owner;
                            foreach(int slot in randomGear.Slots) await SendInventorySource(activeCharacter.State,0,(short)slot);
                            if(randomGear.Slots.Length==0) await GmMessage("Random gear refused: check item, option pool and inventory space");
                            break;
                        case NativeGmOperation.ItemSet when !selectedAuthority.InTrade:
                            var setGrant=_store.GmGiveSet(activeCharacter.Character,settings,gmAmount);
                            if(setGrant.Parts==0) { await GmMessage("Set unavailable: check top, class, compatible parts and bag space"); break; }
                            activeCharacter=setGrant.Owner;
                            if(setGrant.AvatarSlots.Length!=0)
                                await AnnounceAvatarGrant(activeCharacter.State,setGrant.AvatarSlots);
                            else await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST,WorldPackets.Inventory(activeCharacter.State));
                            await GmMessage($"Set delivered: {setGrant.Parts} pieces");
                            break;
                        case NativeGmOperation.AutoPass:
                            gmAutoPass=!gmAutoPass;
                            await GmMessage(gmAutoPass ? "Auto quest readiness on" : "Auto quest readiness off");
                            break;
                        case NativeGmOperation.EpicLevels when !selectedAuthority.InTrade:
                            int low=gmAmount<0 ? activeCharacter.Character.Level : gmAmount;
                            int high=gmSecond<0 ? low : gmSecond;
                            if(low<1 || high<low || high>NativeExperience.MaximumLevel) break;
                            var questPass=_store.GmClearEpicLevels(activeCharacter.Character,settings,low,high);
                            activeCharacter=questPass.Owner;
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,QuestPackets.AcceptableList(activeCharacter,settings.Quests));
                            await GmMessage($"Cleared epic quests: {questPass.Changed}");
                            break;
                        case NativeGmOperation.CardPreview:
                            var cardCatalog=NativeItemCatalog.For(settings.Archive);
                            if(!cardCatalog.Contains(gmAmount) || !cardCatalog.Contains(gmSecond)) break;
                            var cardA=cardCatalog.Get(gmAmount); var cardB=cardCatalog.Get(gmSecond);
                            if(!cardA.BindableMonsterCard || !cardB.BindableMonsterCard || cardA.Rarity!=cardB.Rarity
                                || settings.ExpertJobs.CardBinding is not { } bindingRules) break;
                            // The GM preview has two cards but no tool slot: report each configured tool rate separately.
                            foreach(int index in bindingRules.RateIndices)
                                await GmMessage($"Card bind rate {index}, result item {bindingRules.Draw(index,cardA.Rarity)}");
                            break;
                        case NativeGmOperation.BindPreview:
                            foreach(var sample in _store.PreviewAvatarCompounds(activeCharacter.Character.Job,settings))
                                await GmMessage($"Avatar grade {sample.Grade}, part {sample.Part}, draw {sample.Item}");
                            break;
                        case NativeGmOperation.Location:
                            var location=activeCharacter.State;
                            await GmMessage(tutorialRun!=null
                                ? $"Dungeon {tutorialRun.Scene.DungeonId}, map {tutorialRun.Current.MapId}, cell ({tutorialRun.Current.X},{tutorialRun.Current.Y}), live enemies {tutorialRun.Current.EnemiesRemaining}"
                                : $"Town {location.Village}, area {location.Area}, position ({location.X},{location.Y})");
                            break;
                        case NativeGmOperation.HelpList:
                            foreach(var commandGroup in settings.GameMasterCommands.AvailableNames.Chunk(8))
                                await GmMessage(string.Join("  ",commandGroup.Select(name=>"//"+name)));
                            break;
                        case NativeGmOperation.ItemSeed:
                            var seeds=NativeItemCatalog.For(settings.Archive);
                            if (!seeds.Contains(gmAmount)) { await GmMessage("Unknown item ID"); break; }
                            var seedDefinition = seeds.Get(gmAmount);
                            if (seedDefinition.Stackable)
                            {
                                if (seedDefinition.InventoryCategory != 3 && gmAmount!=2 || selectedAuthority.InTrade)
                                { await GmMessage("Select a material outside trade"); break; }
                                var refill = _store.GmTopUpMaterial(activeCharacter.Character, settings, seedDefinition, gmSecond);
                                activeCharacter = refill.Owner;
                                if (refill.Slot >= 0) await SendInventorySource(activeCharacter.State, 0, checked((short)refill.Slot));
                                else if(gmAmount==2) await GmMessage($"Win points already at {activeCharacter.State.WinPoints}");
                                else await GmMessage($"Need one unlocked stack and a higher total up to {seedDefinition.StackLimit}");
                                break;
                            }
                            var sampledGrades=settings.EquipmentGradeSamples.GradesForSeed(gmSecond);
                            await GmMessage(sampledGrades.Length==1 ? $"Equipment {gmAmount}, seed {gmSecond}: grade {sampledGrades[0]+1}/5"
                                : $"Seed {gmSecond} has no unique grade in the active PVF sample table");
                            break;
                        case NativeGmOperation.InspectItem:
                            if (gmAmount<=0) { await GmMessage("Use //eit ITEM_ID to inspect its PVF definition"); break; }
                            var itemCatalog=NativeItemCatalog.For(settings.Archive);
                            if(!itemCatalog.Contains(gmAmount)) break;
                            var inspected=itemCatalog.Get(gmAmount);
                            await GmMessage($"Item {gmAmount}: {inspected.Resource}");
                            await GmMessage($"Level {inspected.MinimumLevel}, grade {inspected.Grade}, rarity {inspected.Rarity}, slot {inspected.EquipmentSlot}, stack {inspected.StackLimit}");
                            break;
                        case NativeGmOperation.ItemSkill when gmAmount is >=0 and <=10 && gmSecond is >0 and <=1000:
                            var maker=_store.GmSetItemSkill(activeCharacter.Character,settings,gmAmount,gmSecond);
                            if (maker==null) { await GmMessage("Points exceed the PVF item-making limit"); break; }
                            activeCharacter=maker;
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_TOTAL_ITEM_MAKING_SKILL_POINT,WorldPackets.ItemMakingPoints(maker.State));
                            break;
                        case NativeGmOperation.BlockLoading:
                            gmBlockNextDungeon = true;
                            await GmMessage("Next dungeon admission will be refused");
                            break;
                        case NativeGmOperation.Hide or NativeGmOperation.Show:
                            if(gmOperation==NativeGmOperation.Hide) visibleValues=(byte)(visibleValues & ~NativeGameOptionPackets.CharacterBaseVisible);
                            else visibleValues|=NativeGameOptionPackets.CharacterBaseVisible;
                            await SendCharacterVisibility();
                            selectedAuthority.UpdateWorldView(activeCharacter,visibleValues,peerNetwork);
                            selectedAuthority.PublishCharacterAppearance(activeCharacter,account,channel,visibleValues,CharacterDisplay());
                            break;
                        case NativeGmOperation.Disband when !tutorialDungeonStarted:
                            var departed=_store.GmDisbandGuild(activeCharacter.Character,settings);
                            foreach(var departure in departed)
                            {
                                if(departure.Departed!.Character.Id==activeCharacter.Character.Id) activeCharacter=departure.Departed;
                                selectedAuthority.PublishGuildDeparture(departure);
                            }
                            await GmMessage($"Guild members released: {departed.Count}");
                            break;
                        case NativeGmOperation.ShowIndex:
                            foreach(var page in activeCharacter.State.Items.OrderBy(i=>i.Location).ThenBy(i=>i.Slot).Chunk(5))
                                await GmMessage(string.Join(", ",page.Select(i=>$"{i.Location}[{i.Slot}]={i.ItemId}")));
                            break;
                        case NativeGmOperation.CharacterUnstuck when !tutorialDungeonStarted && !selectedAuthority.InTrade:
                            var oldTown=activeCharacter.State;
                            if(!settings.TownTravel.TryGetArea(oldTown.Village,oldTown.Area,out var safeArea) ||
                                safeArea.ServerMap.VirtualAreas.Count==0) break;
                            var center=safeArea.GateCenter();
                            var safePosition=new TownPositionRequest(checked((ushort)center.X),checked((ushort)center.Y),oldTown.Direction,0);
                            activeCharacter=_store.MoveTownPosition(account.Id,activeCharacter.Character.Id,settings.Templates[activeCharacter.Character.Job],
                                settings.Archive,safePosition);
                            var safeMove=WorldPackets.TownPosition(worldUid,safePosition);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USER_POSITION,safeMove);
                            selectedAuthority.PublishTownPosition(safeMove);
                            break;
                        case NativeGmOperation.UseItems when gmAmount is >=1 and <=6 && gmSecond is >=1 and <=1000 && !selectedAuthority.InTrade:
                            short quickSlot=(short)(gmAmount+2);
                            int usedCount=0;
                            for(;usedCount<gmSecond;usedCount++)
                            {
                                var usedStatus=_store.UseStatusItem(account.Id,activeCharacter.Character.Id,settings,
                                    activeCharacter.Character.Job,quickSlot,channel.IsPvpSkillTreeChannel);
                                if(usedStatus.Status==null || usedStatus.Error!=0)
                                {
                                    if(usedStatus.Error!=17 || !await UseSelectedStackable(activeCharacter,new((ushort)quickSlot,0,0,0,0),requestSequence)) break;
                                    continue;
                                }
                                var beforeStatus=activeCharacter;
                                activeCharacter=usedStatus.Owner;
                                await SendProgressionChanges(beforeStatus,activeCharacter);
                                if(usedStatus.AvatarCoins is uint avatarBalance)
                                    await Reply(CommandType.ENUM_CMDPACKET_AVATAR_COIN_COUNT,LobbyPackets.AvatarCoinResult(avatarBalance));
                            }
                            await SendInventorySource(activeCharacter.State,0,quickSlot);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_EXP,WorldPackets.Experience(activeCharacter));
                            await GmMessage($"Used {usedCount} items from shortcut {gmAmount}");
                            break;
                        case NativeGmOperation.NpcFavor:
                        case NativeGmOperation.FavorTerm:
                            var relation = _store.GmSetNpcRelation(activeCharacter.Character, settings, gmAmount, gmSecond,
                                gmOperation == NativeGmOperation.FavorTerm, _channelSchedule.DayStart(_time.GetUtcNow()));
                            activeCharacter = relation.Owner;
                            if (relation.Changed)
                            {
                                var saved = activeCharacter.State.NpcRelationships[gmAmount];
                                using var notice = new PacketWriter();
                                notice.U32(0);
                                notice.Ascii(FormattableString.Invariant($"NPC {gmAmount}: favor={saved.Favor} trust_until={saved.TrustUntilUtc}"));
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_MESSAGE, notice.ToArray());
                            }
                            break;
                        case NativeGmOperation.AcceptQuest or NativeGmOperation.ReadyQuest
                            when gmAmount is > 0 and < 30000 && !channel.IsPvpSkillTreeChannel:
                            bool acceptQuest = gmOperation == NativeGmOperation.AcceptQuest;
                            var action = acceptQuest ? CommandType.ENUM_CMDPACKET_ACCEPT_QUEST : CommandType.ENUM_CMDPACKET_SET_QUEST_TRIGGER;
                            var gmQuest = new QuestActionRequest((ushort)action, (ushort)gmAmount);
                            if (settings.Quests.Find(gmAmount) is not { Grade: not 7 }) break;
                            var gmResult = acceptQuest
                                ? _store.ChangeQuest(account.Id, activeCharacter.Character.Id, settings.Templates[activeCharacter.Character.Job],
                                    settings.Archive, settings.Quests, gmQuest, gmAccept:true)
                                : _store.UpdateQuestTrigger(account.Id, activeCharacter.Character.Id, settings.Templates[activeCharacter.Character.Job],
                                    settings.Archive, settings.Quests, gmQuest, gmReady: true);
                            activeCharacter = gmResult.Loaded;
                            await Reply(action, QuestPackets.ActionResult((ushort)action, gmQuest.QuestId, gmResult.Trigger,
                                gmResult.Error, gmResult.Granted, activeCharacter.State));
                            if(acceptQuest && gmAutoPass && gmResult.Error==0) await MarkGmQuestReady(account,activeCharacter,gmQuest.QuestId);
                            if (!acceptQuest && gmResult.Error == 0)
                            {
                                gmReadyQuests.Add(gmQuest.QuestId);
                                await Reply(command, [1, 102]);
                            }
                            break;
                        case NativeGmOperation.Grow when gmAmount is 1 or 2:
                            activeCharacter = _store.GmChangeGrowth(activeCharacter.Character, settings, gmAmount, gmSecond);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_SKILLINFO, WorldPackets.Skills(activeCharacter, settings.Skills));
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, SelectedUserInfo(0, settings, channel));
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, SelectedUserInfo(1, settings, channel));
                            break;
                        case NativeGmOperation.ResetAchievements or NativeGmOperation.ResetBook or NativeGmOperation.CompleteAchievements
                            or NativeGmOperation.CompleteAchievement:
                        case NativeGmOperation.BookProgress when gmSecond <= 100:
                            activeCharacter = _store.GmAchievement(activeCharacter.Character, settings, gmOperation, gmAmount, gmSecond);
                            foreach (var page in NativeTitleBookPackets.List(activeCharacter.State, settings.TitleBook))
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_TITLE_BOOK_LIST, page);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACHIEVEMENT_LIST, NativeAchievement.List(activeCharacter.State));
                            break;
                        case NativeGmOperation.GuildLevel:
                            byte guildError = _store.LevelUpGuild(activeCharacter.Character.Id, settings.GuildGrowth);
                            if (guildError == 0)
                            {
                                activeCharacter = _store.LoadCharacter(account.Id, activeCharacter.Character.Id,
                                    settings.Templates[activeCharacter.Character.Job], settings.Archive);
                                await SendGuildInfo(activeCharacter);
                                selectedAuthority.PublishGuildInfo(activeCharacter.State.GuildId);
                            }
                            break;
                        case NativeGmOperation.Level:
                        case NativeGmOperation.Super when !selectedAuthority.InTrade && !tutorialDungeonStarted:
                            var previousLevel = activeCharacter;
                            activeCharacter = _store.GmSetLevel(activeCharacter.Character,gmAmount,settings,
                                gmOperation==NativeGmOperation.Super?(gmSecond,gmThird):null);
                            if (previousLevel.Character.Level == activeCharacter.Character.Level &&
                                previousLevel.Character.GrowType==activeCharacter.Character.GrowType) break;
                            await Reply(CommandType.ENUM_CMDPACKET_MERCENARY_INFO, LobbyPackets.Mercenary(CurrentManage(),
                                _store.MercenaryRoster(account.Id,settings.PvpChannels.MinimumMercenaryLevel),_time.GetUtcNow().ToUnixTimeSeconds()));
                            if (activeCharacter.State.Money != previousLevel.State.Money) await SendInventorySource(activeCharacter.State, 0, 0);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_EXP, WorldPackets.Experience(activeCharacter));
                            if (!tutorialDungeonStarted)
                            {
                                var minimum = SelectedUserInfo(0, settings, channel);
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, minimum);
                                selectedAuthority.PublishTownPosition(minimum, NotificationType.ENUM_NOTIPACKET_USERINFO);
                            }
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, SelectedUserInfo(1, settings, channel));
                            await SendProgressionChanges(previousLevel, activeCharacter, settings);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST,
                                QuestPackets.AcceptableList(activeCharacter, settings.Quests));
                            break;
                        case NativeGmOperation.Item or NativeGmOperation.DirtyItem when !selectedAuthority.InTrade:
                            var grant = _store.GmAddItem(activeCharacter.Character, settings, gmAmount, gmOperation == NativeGmOperation.DirtyItem);
                            activeCharacter = grant.Owner;
                            foreach (int slot in grant.Slots)
                            {
                                if (grant.Space != 7)
                                {
                                    await SendInventorySource(activeCharacter.State, grant.Space, checked((short)slot));
                                    continue;
                                }
                                var grantedPet = activeCharacter.State.Items.Single(i => i.Location == "creature" && i.Slot == slot);
                                if (grantedPet.Creature is { Egg: false })
                                    await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CREATURE_ITEM_LIST,
                                        WorldPackets.CreatureDetails(activeCharacter.State, settings.Archive, slot));
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                    WorldPackets.CreatureFeedList(activeCharacter.State, slot));
                            }
                            if(grant.Contract is {} term) await SendActivatedContracts([term],grant.Owner);
                            else if(grant.Mailed) _worldSessions.PublishMail(account.Id,activeCharacter.Character.Id);
                            else if (grant.Slots.Length == 0) Log($"GM_ITEM rejected account={account.Id} item={gmAmount}");
                            break;
                        case NativeGmOperation.ShowSpeeds:
                            var stats = activeCharacter.State.Stats;
                            int moveSpeed = BinaryPrimitives.ReadInt32LittleEndian(stats.AsSpan(66));
                            int attackSpeed = BinaryPrimitives.ReadUInt16LittleEndian(stats.AsSpan(70));
                            int castSpeed = BinaryPrimitives.ReadUInt16LittleEndian(stats.AsSpan(72));
                            using (var message = new PacketWriter())
                            {
                                message.Byte(0); message.U16(0); message.Byte(0);
                                message.Ascii(FormattableString.Invariant($"charac_stat move_speed={moveSpeed},attack_speed={attackSpeed},cast_speed={castSpeed}"));
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_MESSAGE, message.ToArray());
                            }
                            break;
                        case NativeGmOperation.MailItem:
                            if (_store.GmMailItem(activeCharacter.Character, settings, gmAmount))
                                _worldSessions.PublishMail(account.Id, activeCharacter.Character.Id);
                            else Log($"GM_MAIL_ITEM rejected account={account.Id} item={gmAmount}");
                            break;
                        case NativeGmOperation.TroublemakerOn or NativeGmOperation.TroublemakerOff:
                            activeCharacter = _store.GmSetTroublemaker(activeCharacter.Character, settings,
                                gmOperation == NativeGmOperation.TroublemakerOn);
                            var troubleInfo = SelectedUserInfo(0, settings, channel);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, troubleInfo);
                            if (!tutorialDungeonStarted) selectedAuthority.PublishTownPosition(troubleInfo, NotificationType.ENUM_NOTIPACKET_USERINFO);
                            await Reply(command, [1, 104]);
                            break;
                        case NativeGmOperation.GuildFund or NativeGmOperation.GuildExp or NativeGmOperation.GuildWarPoints:
                            if (_store.GmChangeGuildBalance(activeCharacter.Character, gmOperation, gmAmount))
                            {
                                await SendGuildInfo(activeCharacter);
                                selectedAuthority.PublishGuildInfo(activeCharacter.State.GuildId);
                            }
                            break;
                        case NativeGmOperation.WearEquipment when gmAmount is >= 10 and <= 22 && gmSecond > 0:
                            short wearSlot=checked((short)(gmAmount==10 ? 11 : gmAmount));
                            activeCharacter = _store.GmWearEquipment(activeCharacter.Character, settings, wearSlot, gmSecond);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST,
                                InventoryPackets.UpdatedSlot(activeCharacter.State, new(3, wearSlot, 0)));
                            break;
                        case NativeGmOperation.Avatar when !selectedAuthority.InTrade:
                            var outfit = _store.GmGiveAvatar(activeCharacter.Character, settings, gmAmount, gmSecond, gmThird);
                            activeCharacter = outfit.Owner;
                            if (outfit.Slot >= 0)
                                await AnnounceAvatarGrant(activeCharacter.State,[outfit.Slot]);
                            break;
                        case NativeGmOperation.WarRoomList:
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_WARROOM_INFO, selectedAuthority.WarRoomList(settings.WarRooms));
                            break;
                        case NativeGmOperation.StartWarRoom:
                            if(!selectedAuthority.GmStartWarRoom()) await GmMessage("Enter a waiting war room first");
                            break;
                        case NativeGmOperation.SummonHell:
                            await GmMessage(tutorialRun?.GmSelectHellGroup(settings,gmAmount)==true
                                ? $"Hell group {gmAmount} selected" : "Enter an active solo hell dungeon before its seal room and specify a PVF group");
                            break;
                        case NativeGmOperation.SummonMonster or NativeGmOperation.SummonApc:
                            bool summonQueued=tutorialRun?.QueueGmSummon(settings,gmAmount,gmSecond,gmOperation==NativeGmOperation.SummonApc)==true;
                            await GmMessage(summonQueued ? "Summon queued for the next new room with a matching spawn point" : "Summon refused: check room, ID, level and pending summon");
                            break;
                        case NativeGmOperation.ResetGuildAttendance:
                            _store.GmClearGuildAttendance(activeCharacter.Character.Id);
                            if (activeCharacter.State.GuildId > 0) selectedAuthority.PublishGuildInfo(activeCharacter.State.GuildId);
                            break;
                        case NativeGmOperation.GuildFeatured when activeCharacter.State.GuildId>0:
                            selectedAuthority.PublishFeaturedMember(activeCharacter.State.GuildId,_store.GuildFeaturedMember(activeCharacter.State.GuildId,true));
                            break;
                        case NativeGmOperation.TowerFloor:
                            deathTowerRun?.GmNextFloor(gmAmount);
                            break;
                        case NativeGmOperation.DespairFloor or NativeGmOperation.ResetOtherverse or NativeGmOperation.ResetAltar when !tutorialDungeonStarted:
                            activeCharacter = _store.GmDungeonEntries(activeCharacter.Character, settings, gmOperation, gmAmount);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, SelectedUserInfo(1, settings, channel));
                            break;
                        case NativeGmOperation.EquipPet or NativeGmOperation.EvolvePet when !selectedAuthority.InTrade:
                            var petChange = _store.GmSelectPet(activeCharacter.Character, settings, gmOperation, gmAmount, gmSecond);
                            activeCharacter = petChange.Owner;
                            if (gmOperation==NativeGmOperation.EvolvePet)
                            {
                                if (petChange.EvolvedSpecies==0)
                                {
                                    await GmMessage("Check equipped pet, level and path. //creature evolution <species> <level>");
                                    break;
                                }
                                await NotifyCreatureEvolution(petChange.EvolvedSpecies,activeCharacter.State);
                            }
                            await SendInventorySource(activeCharacter.State,7,0);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CREATURE_ITEM_LIST, WorldPackets.CreatureDetails(activeCharacter.State, settings.Archive));
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, SelectedUserInfo(1, settings, channel));
                            break;
                        case NativeGmOperation.Recipe when !selectedAuthority.InTrade:
                            var materials = _store.GmRecipeMaterials(activeCharacter.Character, settings, gmAmount);
                            activeCharacter = materials.Owner;
                            foreach (int slot in materials.Slots) await SendInventorySource(activeCharacter.State, 0, (short)slot);
                            break;
                        case NativeGmOperation.Age when gmAmount is >= 1 and <= 100:
                            _store.GmSetAge(account.Id, gmAmount);
                            account = account with { Age = (byte)gmAmount };
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, SelectedUserInfo(0, settings, channel));
                            break;
                        case NativeGmOperation.PvpGrade:
                            if(gmAmount is <0 or >NativePvpGrades.MaximumDisplayGrade ||
                                gmAmount!=0 && settings.PvpGrades.Range(gmAmount).Next==0)
                            {
                                await GmMessage($"PvP rank {gmAmount} unavailable (0-{NativePvpGrades.MaximumDisplayGrade}).");
                                break;
                            }
                            activeCharacter = _store.GmSetPvpGrade(activeCharacter.Character, settings, (byte)gmAmount);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_PVP_RECORD, activeCharacter.Character.PvpRecord.Packet(settings.PvpGrades));
                            await OfferFairEquipment(activeCharacter,requestSequence);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, SelectedUserInfo(0, settings, channel));
                            break;
                        case NativeGmOperation.PetExp or NativeGmOperation.PetFill:
                            activeCharacter = _store.GmChangePet(activeCharacter.Character, settings, gmOperation, gmAmount);
                            if (activeCharacter.State.EquippedCreature is { Creature:{ Egg:false } companion } pet)
                            {
                                using var hunger = new PacketWriter(); hunger.I32(pet.AdditionalInfo); hunger.I32(companion.Stomach);
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CREATURE_STATE, hunger.ToArray());
                                await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_CREATURE_ITEM_LIST,
                                    WorldPackets.CreatureDetails(activeCharacter.State, settings.Archive));
                            }
                            break;
                        case NativeGmOperation.Luck when gmAmount <= 100000:
                            activeCharacter = _store.GmChangeBalance(activeCharacter.Character, settings, gmOperation, gmAmount);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, SelectedUserInfo(1, settings, channel));
                            break;
                        case NativeGmOperation.ExpertExp:
                            var expert = _store.GmExpertExperience(activeCharacter.Character, settings, gmAmount);
                            activeCharacter = expert.Owner;
                            await SendExpertProgress(NativeExpertProgressNotice.Create(selectedAuthority.SelectionId, activeCharacter, expert.Progress, settings));
                            break;
                        case NativeGmOperation.MileageShop:
                            int mileageGoods=NativeCeraCatalog.For(settings.Archive).Goods.Values.Count(g=>g.Group==11);
                            if(mileageGoods==0)
                            {
                                await GmMessage("No products in etc/newcashshop.etc [mileage item]. Purchase setting unchanged.");
                                break;
                            }
                            gmMileageShop=!gmMileageShop;
                            await GmMessage($"Mileage purchases {(gmMileageShop ? "enabled" : "disabled")} for {mileageGoods} products. Client tab unchanged.");
                            break;
                        case NativeGmOperation.PcDay:
                            activeCharacter=_store.GmPcRoomDay(activeCharacter.Character,settings);
                            selectedAuthority.UpdateWorldView(activeCharacter,visibleValues,peerNetwork);
                            contractEnds[12]=activeCharacter.Character.PcRoomUntil;
                            await SendPcScrolls(activeCharacter);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE,WorldPackets.Fatigue(activeCharacter.State));
                            await SendContractNotice(new(12,checked((int)(contractEnds[12]-_time.GetUtcNow().ToUnixTimeSeconds()))));
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(0,settings,channel));
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(1,settings,channel));
                            await GmMessage("PC room account benefit active for one day");
                            break;
                        case NativeGmOperation.PcRealm:
                            selectedAuthority.GmRealmPcRoom(gmAmount==1,settings);
                            await GmMessage(gmAmount==1?"PC room enabled for all players":"PC room ends on next login");
                            break;
                        case NativeGmOperation.InvasionStart when gmAmount>0 && !channel.IsPvp:
                        case NativeGmOperation.InvasionSuccess or NativeGmOperation.InvasionFail or NativeGmOperation.InvasionReset when !channel.IsPvp:
                            await GmMessage(selectedAuthority.GmVillageInvasion(gmOperation,gmAmount,settings));
                            break;
                        case NativeGmOperation.WarStart or NativeGmOperation.WarEnd or NativeGmOperation.JoinSideA or NativeGmOperation.JoinSideB or NativeGmOperation.PowerUp:
                        case NativeGmOperation.WarWins when gmAmount<=ushort.MaxValue:
                            await GmMessage(selectedAuthority.GmPowerWar(gmOperation,gmAmount,settings));
                            break;
                        case NativeGmOperation.DalePoints or NativeGmOperation.UserWarPoints when gmAmount is >0 and <=short.MaxValue:
                            activeCharacter=_store.GmChangeBalance(activeCharacter.Character,settings,NativeGmOperation.UserWarPoints,gmAmount);
                            await Send(0,(ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,SelectedUserInfo(0,settings,channel));
                            selectedAuthority.PublishCharacterAppearance(activeCharacter,account,channel,visibleValues,CharacterDisplay());
                            await GmMessage($"Personal power war points: {activeCharacter.State.UserWarPoints}");
                            break;
                        case NativeGmOperation.HelpRatio when gmAmount is > 0 and <= 9999:
                            activeCharacter = _store.GmChangeBalance(activeCharacter.Character, settings, gmOperation, gmAmount);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO, SelectedUserInfo(0, settings, channel));
                            await Reply(command, [1, 101]);
                            break;
                        case NativeGmOperation.Coin:
                            activeCharacter = _store.GmChangeBalance(activeCharacter.Character, settings, gmOperation, gmAmount);
                            await SendInventorySource(activeCharacter.State, 0, 1);
                            break;
                        case NativeGmOperation.SetFatigue when gmAmount < 10000 && gmAmount <= activeCharacter.State.MaximumFatigue:
                        case NativeGmOperation.ConsumeFatigue when gmAmount is > 0 and < 10000:
                            activeCharacter = _store.GmChangeBalance(activeCharacter.Character, settings, gmOperation, gmAmount);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE, WorldPackets.Fatigue(activeCharacter.State));
                            if (gmOperation == NativeGmOperation.SetFatigue) await Reply(command, [1, 105]);
                            break;
                        case NativeGmOperation.ClearInventory or NativeGmOperation.ClearAvatars
                            when !selectedAuthority.InTrade && !selectedAuthority.BusyPrivateStore:
                            bool avatars = gmOperation == NativeGmOperation.ClearAvatars;
                            activeCharacter = _store.GmClearInventory(activeCharacter.Character, settings, avatars);
                            await Send(0, (ushort)NotificationType.ENUM_NOTIPACKET_ITEM_LIST, avatars
                                ? WorldPackets.AvatarList(activeCharacter.State) : WorldPackets.Inventory(activeCharacter.State));
                            break;
                        case NativeGmOperation.PremiumDelete:
                            var expires = _store.GmExpireContracts(account.Id, _time.GetUtcNow().ToUnixTimeSeconds());
                            await SendActivatedContracts(expires, activeCharacter);
                            break;
                        case NativeGmOperation.DeleteCargo:
                            _store.GmDeleteAccountCargo(account.Id);
                            break;
                        default:
                            break;
                    }
                    lastGmRequest = requestSequence;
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
            _worldSessions.DisposeEffects();
            _pvf.Dispose();
        }
    }
}
