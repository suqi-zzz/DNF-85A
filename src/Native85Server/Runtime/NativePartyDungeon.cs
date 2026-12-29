using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal enum PartyDungeonPhase { Selector, QuickMatch, FirstRoom, NextRoom, Loaded, Town, Defeat }
internal sealed record PartyEscortMenu(Guid Visit,long? Due,byte[][] Replies) : NativeDungeonPublication;
internal sealed record PartyHuntingAward(Guid Selection, Guid Visit, NativeHuntingExperience Experience,
    IReadOnlyList<WorldItem> Items) : NativeDungeonPublication;
internal sealed record PartyClearNotice(Guid Selection, Guid Visit, Guid Run, byte[] Score, NativeDungeonClearPrepared Prepared,int HellPercent) : NativeDungeonPublication;
internal sealed record PartyDungeonNotice(Guid Selection, Guid Visit, PartyDungeonPhase Phase,
    IReadOnlyList<NativePacket> Packets, bool Refilled = false, long? LoadingDue = null, int? Dungeon = null) : NativeDungeonPublication;

internal sealed partial class NativeWorldSessions
{
    private LocalStore DungeonStore => store!;
    private TimeProvider DungeonTime => clock ?? TimeProvider.System;

    private sealed class PartyDungeon(NativePvfRuntime.Lease lease, IEnumerable<Guid> members)
    {
        internal Guid Visit { get; } = Guid.NewGuid();
        internal NativePvfRuntime.Lease Lease { get; } = lease;
        internal HashSet<Guid> Members { get; } = members.ToHashSet();
        internal HashSet<Guid> Loaded { get; } = [];
        internal TutorialRun? Run { get; set; }
        internal bool ScoreSent { get; set; }
        internal HashSet<Guid> Dead { get; }=[];
        internal Dictionary<Guid,long> LastLifeRequest { get; }=[];
        internal long? DefeatAt { get; set; }
        internal int InitialMembers { get; }=members.Count();
        internal RoutingVote? Vote { get; set; }
        internal IEnumerable<WorldView> Present(Recruitment party) =>
            party.Members.Where(p => Members.Contains(p.Member.SelectionId));
    }

    private static void Post(Binding member, PartyDungeon dungeon, PartyDungeonPhase phase,
        IReadOnlyList<NativePacket> packets, bool refilled = false) =>
        member.Queue.TryWrite(new PartyDungeonNotice(member.SelectionId, dungeon.Visit, phase, packets,
            refilled, dungeon.Run?.LoadingDue, dungeon.Run?.Scene.DungeonId));

    private void CompletePartyLoad(Recruitment party, PartyDungeon dungeon)
    {
        if (dungeon.Run is not { Current.Loaded: false } run || !dungeon.Loaded.SetEquals(dungeon.Members)) return;
        run.FinishLoading();
        run.Escort?.Open(DungeonTime.GetUtcNow().ToUnixTimeMilliseconds());
        var packets = run.RoomLoadedPackets();
        foreach (var peer in party.Members.Where(p => dungeon.Members.Contains(p.Member.SelectionId)))
            Post(peer.Member, dungeon, PartyDungeonPhase.Loaded, packets);
    }

    private void RemoveDungeonMember(Recruitment party, Binding member)
    {
        if (party.Dungeon is not { } dungeon || !dungeon.Members.Remove(member.SelectionId)) return;
        dungeon.Run?.Merchant?.SetShopping(member.CharacterId, false);
        if(dungeon.Run?.Escort is { } escort)
        {
            var previous=escort.ReturnDue;
            escort.Leave(member.CharacterId,DungeonTime.GetUtcNow().ToUnixTimeMilliseconds());
            if(previous!=escort.ReturnDue) PublishEscortMenu(party,dungeon,escort,[]);
        }
        dungeon.Dead.Remove(member.SelectionId);
        if (dungeon.Members.Count>0 && dungeon.Dead.SetEquals(dungeon.Members) && dungeon.DefeatAt==null)
            dungeon.DefeatAt=DungeonTime.GetUtcNow().ToUnixTimeMilliseconds()+10000;
        dungeon.Loaded.Remove(member.SelectionId);
        if (dungeon.Run == null || dungeon.Members.Count == 0)
        {
            foreach (var peer in party.Members.Where(p => dungeon.Members.Contains(p.Member.SelectionId)))
                Post(peer.Member, dungeon, PartyDungeonPhase.Town, []);
            party.Dungeon = null;
            dungeon.Lease.Dispose();
        }
        else
        {
            CompletePartyLoad(party, dungeon);
            if (dungeon.Vote is { } vote && dungeon.Members.All(vote.Choices.ContainsKey))
                ResolveRouting(party,dungeon,vote);
        }
    }

    private static void PublishEscortMenu(Recruitment party,PartyDungeon dungeon,NativeEscortRun escort,byte[][] replies)
    {
        var notice=new PartyEscortMenu(dungeon.Visit,escort.ReturnDue,replies);
        foreach(var peer in dungeon.Present(party)) peer.Member.Queue.TryWrite(notice);
    }

    internal sealed partial class Selection
    {
        private Recruitment? CurrentParty => _binding == null ? null : owner._partyBySelection.GetValueOrDefault(_binding.SelectionId);
        internal bool HasTownParty { get { lock(owner._worldGate) return CurrentParty!=null; } }
        internal StackableUseResult UseStackable(LocalCharacter role,NativePvfResources resources,NativeStackableUseRequest request,
            int userState,int usablePlace,IReadOnlyList<WorldCoolTimeItem> sessionCooldowns,Guid? partyVisit,TutorialRun? soloRun,
            NativeDungeonDefinition? restrictedRoom)
        {
            // Party members may use different inventory connections. Publish the shared cooldown only after the item debit commits.
            lock(owner._worldGate)
            {
                var view=owner._inWorld[SelectionId];
                var now=owner.DungeonTime.GetUtcNow();
                long second=now.ToUnixTimeSeconds();
                bool active=CurrentParty is { } party
                    ? party.Members.Any(m=>owner._inWorld[m.Member.SelectionId].ApcPotionUntil>second)
                    : view.Member.InDungeon && view.ApcPotionUntil>second;
                var result=owner.DungeonStore.UseStackable(role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive,
                    request,userState,usablePlace,userState is 3 or 6,now,sessionCooldowns,active,restrictedRoom);
                if(result.ApcPotionUntil is long end) owner._inWorld[SelectionId]=view with { ApcPotionUntil=end };
                if(result.SummonsDelilah && (partyVisit is Guid visit ? PartyRun(visit) : soloRun) is { } run)
                    run.Current.HasDelilah=true;
                return result;
            }
        }
        internal void ClearApcPotion()
        {
            lock(owner._worldGate)
            {
                var view=owner._inWorld[SelectionId];
                if(view.ApcPotionUntil!=0) owner._inWorld[SelectionId]=view with {ApcPotionUntil=0};
            }
        }
        internal long? PartyDefeatAt(Guid visit)
        {
            lock(owner._worldGate)
                return CurrentParty?.Dungeon is { } d && d.Visit==visit && d.Run?.BattleEnded==false ? d.DefeatAt : null;
        }
        internal void ExpirePartyDefeat(Guid visit,long now)
        {
            lock(owner._worldGate)
            {
                if(CurrentParty is not {Dungeon:{ } d} party || d.Visit!=visit || d.Run?.BattleEnded!=false ||
                    d.DefeatAt is not long due || now<due || !d.Dead.SetEquals(d.Members)) return;
                d.DefeatAt=null;
                foreach(var peer in d.Present(party)) Post(peer.Member,d,PartyDungeonPhase.Defeat,[]);
                party.Dungeon=null;d.Lease.Dispose();
            }
        }
        internal byte PartyDeath(Guid visit,long sequence,bool blessed)
        {
            lock(owner._worldGate)
            {
                if(_binding==null || CurrentParty is not {Dungeon:{Run:{ } run} d} party || d.Visit!=visit ||
                    !d.Members.Contains(_binding.SelectionId) || !run.Current.Loaded || run.BattleEnded) return 19;
                if(sequence<=d.LastLifeRequest.GetValueOrDefault(_binding.SelectionId,-1) || !d.Dead.Add(_binding.SelectionId)) return 18;
                d.LastLifeRequest[_binding.SelectionId]=sequence;
                ClearApcPotion();
                if(blessed) { d.Dead.Remove(_binding.SelectionId); d.DefeatAt=null; }
                else if(d.Dead.SetEquals(d.Members)) d.DefeatAt=owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds()+10000;
                foreach(var member in d.Present(party))
                {
                    Notify(member.Member,NotificationType.ENUM_NOTIPACKET_DIE_STATE,[(byte)worldUid,(byte)(worldUid>>8),0]);
                    if(blessed) Notify(member.Member,NotificationType.ENUM_NOTIPACKET_DIE_STATE,[(byte)worldUid,(byte)(worldUid>>8),2]);
                }
                return 0;
            }
        }
        internal (byte Error,LoadedCharacter? Payer,bool Free) RevivePartyMember(Guid visit,ushort target,long sequence)
        {
            lock(owner._worldGate)
            {
                if(_binding==null || CurrentParty is not {Dungeon:{ Run:{ } run } d} party || d.Visit!=visit ||
                    !d.Members.Contains(_binding.SelectionId) || !run.Current.Loaded || run.Escort?.Complete==true) return (19,null,false);
                var payer=owner._inWorld[_binding.SelectionId].Character.Character;
                var targetPeer=d.Present(party).FirstOrDefault(p=>p.Member.WorldUid==target);
                var settings=d.Lease.Resources;
                var definition=settings.Dungeons.Get(run.Scene.DungeonId);
                var (free,remaining)=run.Life.Rules(definition,run.Scene.Difficulty,d.InitialMembers,
                    settings,owner.DungeonStore,owner.DungeonTime.GetUtcNow().ToUnixTimeSeconds());
                byte stateError=remaining==0 ? (byte)22 : targetPeer==null ? (byte)21 :
                    !d.Dead.Contains(targetPeer.Member.SelectionId) || sequence<=d.LastLifeRequest.GetValueOrDefault(_binding.SelectionId,-1)
                    ? (byte)18 : (byte)0;
                var paid=owner.DungeonStore.ReviveSoloCharacter(payer.AccountId,payer.Id,settings.Templates[payer.Job],settings.Archive,free,stateError);
                if(paid.Error!=0) return (paid.Error,null,free);
                d.LastLifeRequest[_binding.SelectionId]=sequence;
                d.Dead.Remove(targetPeer!.Member.SelectionId); d.DefeatAt=null;
                run.Life.Count(target,!free);
                foreach(var peer in d.Present(party)) Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_DIE_STATE,
                    [(byte)target,(byte)(target>>8),1]);
                return (0,paid.Owner,free);
            }
        }
        internal (byte Error,LoadedCharacter? Owner,int Slot,NativePacket[] Notices) PartyEscort(Guid visit,int? item)
        {
            lock (owner._worldGate)
            {
                var party=CurrentParty;
                if (party?.Dungeon is not { Run.Escort:{ } escort } dungeon || dungeon.Visit!=visit ||
                    _binding==null || !dungeon.Members.Contains(_binding.SelectionId)) return (23,null,-1,[]);
                var role=owner._inWorld[_binding.SelectionId].Character.Character;
                NativePacket[] notices;
                byte error=0;
                LoadedCharacter? updated=null;
                int slot=-1;
                if (item.HasValue)
                {
                    (error,updated,slot,notices)=escort.Select(role,item.Value,owner.DungeonStore);
                }
                else
                {
                    notices=escort.Start(party.Leader.Member.SelectionId==_binding.SelectionId);
                    if (notices.Length==0) return (23,null,-1,[]);
                }
                foreach (var packet in notices)
                    foreach (var peer in dungeon.Present(party))
                        if(peer.Member.SelectionId!=_binding.SelectionId) Notify(peer.Member,(NotificationType)packet.Id,packet.Body);
                return (error,updated,slot,notices);
            }
        }
        internal long? PartyEscortDeadline(Guid visit)
        {
            lock(owner._worldGate)
                return CurrentParty?.Dungeon is { } d && d.Visit==visit ? d.Run?.Escort?.Deadline : null;
        }
        internal void EscortResultShown(Guid visit)
        {
            lock(owner._worldGate)
            {
                if(CurrentParty is not { Dungeon:{ } dungeon } party || PartyRun(visit)?.Escort is not { } escort) return;
                escort.ResultShown(_binding!.CharacterId,owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds());
                if(escort.ReturnDue.HasValue) PublishEscortMenu(party,dungeon,escort,[]);
            }
        }
        internal bool HandleEscortMenu(Guid visit,TutorialEplpRequest request)
        {
            lock(owner._worldGate)
            {
                if(CurrentParty is not { Dungeon:{ } dungeon } party || PartyRun(visit)?.Escort is not { } escort) return false;
                var replies=escort.Menu(request,party.Leader.Member.SelectionId==SelectionId,
                    owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds());
                if(replies.Length!=0) PublishEscortMenu(party,dungeon,escort,replies);
                return true;
            }
        }
        internal long? PartyEscortClaimDue(Guid visit)
        {
            lock(owner._worldGate)
                return CurrentParty?.Dungeon is { Run.Escort:{ } escort } d && d.Visit==visit && _binding!=null
                    ? escort.ClaimDue(_binding.CharacterId) : null;
        }
        internal void ReportEscort(Guid visit,byte percent)
        {
            lock(owner._worldGate)
                if (CurrentParty?.Dungeon is { Run.Escort:{ } escort } d && d.Visit==visit && _binding!=null)
                    escort.Report(_binding.CharacterId,percent);
        }
        private bool HasPcRoom(Binding member,LocalCharacter role,long now) =>
            owner._pcRoomSessions.Contains(member.SelectionId) || owner._pcRoomRealms.Contains(member.ServerGroup) ||
            role.PcRoomUntil>now;

        internal EscortPayout? DeliverEscort(Guid visit,ChannelDefinition channel,long now)
        {
            lock(owner._worldGate)
            {
                if (CurrentParty is not { Dungeon:{ Run.Escort:{ } escort } d } party || d.Visit!=visit || _binding==null)
                    return null;
                var role=owner._inWorld[_binding.SelectionId].Character.Character;
                int seat=Array.FindIndex(party.Seats,s=>s?.Member.SelectionId==_binding.SelectionId);
                if (seat<0) return null;
                bool sharedRoom=HasPcRoom(_binding,role,now/1000) && d.Present(party).Any(p=>
                    p.Member.SelectionId!=_binding.SelectionId &&
                    HasPcRoom(p.Member,owner._inWorld[p.Member.SelectionId].Character.Character,now/1000));
                try { return escort.Deliver(role,owner.DungeonStore,channel,owner.Effects(channel).Value(2),seat,sharedRoom); }
                catch (Microsoft.Data.Sqlite.SqliteException) { escort.Retry(now); throw; }
            }
        }
        internal void MoveEscort(Guid visit,EscortMovement move)
        {
            lock(owner._worldGate)
            {
                if (CurrentParty is not { Dungeon:{ Run.Escort:{ } escort } d } party || d.Visit!=visit ||
                    _binding==null || !d.Members.Contains(_binding.SelectionId)) return;
                if (escort.Move(move,party.Leader.Member.SelectionId==_binding.SelectionId) is { } packet)
                    foreach (var peer in d.Present(party)) Notify(peer.Member,(NotificationType)packet.Id,packet.Body);
            }
        }
        internal void TickPartyEscort(Guid visit,long now)
        {
            lock(owner._worldGate)
            {
                if (CurrentParty is not { Dungeon:{ Run.Escort:{ } escort } d } party || d.Visit!=visit) return;
                foreach (var packet in escort.Tick(now))
                    foreach (var peer in d.Present(party)) Notify(peer.Member,(NotificationType)packet.Id,packet.Body);
            }
        }
        private TutorialRun? PartyRun(Guid visit) =>
            CurrentParty?.Dungeon is { } dungeon && dungeon.Visit==visit && dungeon.Members.Contains(SelectionId) ? dungeon.Run : null;
        internal bool InLoadedPartyRoom(Guid visit)
        {
            lock(owner._worldGate) return PartyRun(visit) is {Current.Loaded:true,ClearNotificationSent:false};
        }
        internal bool OperateRidable(Guid visit,int id,byte state)
        {
            lock(owner._worldGate)
                return PartyRun(visit) is { Current.Loaded:true,ClearNotificationSent:false } run && run.Current.ChangeRidable(id,state);
        }
        internal void GmPartyDrop(Guid visit,int item,ushort actor)
        {
            lock(owner._worldGate)
                if (CurrentParty is { Dungeon:{ } dungeon } party && PartyRun(visit) is { } run
                    && run.GmDropGear(dungeon.Lease.Resources,item,actor) is { } notice)
                    foreach (var peer in dungeon.Present(party)) Notify(peer.Member,(NotificationType)notice.Id,notice.Body);
        }

        internal bool GmPartyMerchant(Guid visit,int npc)
        {
            lock(owner._worldGate)
            {
                if (CurrentParty is { Dungeon:{ } dungeon } party && PartyRun(visit) is { Merchant:{ } merchant }
                    && merchant.GmChangeNpc(npc) is { } notice)
                {
                    foreach (var peer in dungeon.Present(party))
                    {
                        var change=merchant.GmStock(peer.Character.Character.Id,owner.DungeonStore.SecretShopEvent);
                        Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_MESSAGE,change.Message);
                        Notify(peer.Member,(NotificationType)notice.Id,notice.Body);
                        if (change.Menu is { } menu)
                            Notify(peer.Member,(NotificationType)menu.Id,menu.Body);
                    }
                    return true;
                }
                return false;
            }
        }
        internal DungeonMerchant? PartyMerchant(Guid visit)
        {
            lock(owner._worldGate) return PartyRun(visit)?.Merchant;
        }
        internal byte[] SelectPartyTrap(Guid visit,long sequence,NativeMt19937 random)
        {
            lock(owner._worldGate)
            {
                if(CurrentParty?.Dungeon is not { } dungeon || dungeon.Dead.Contains(SelectionId) || PartyRun(visit) is not { } run)
                    return [0,19];
                return run.SelectTrap(sequence,random);
            }
        }
        internal bool CanSellInPartyDungeon(Guid visit)
        {
            lock(owner._worldGate) return PartyRun(visit)?.CanSellToNpc==true;
        }
        internal (byte[] Reply, LoadedCharacter? Loaded, int Slot) PartyMission(Guid visit, CommandType command, byte[] body)
        {
            lock (owner._worldGate)
            {
                if (CurrentParty?.Dungeon is not { Run.Mission: { } mission } dungeon || dungeon.Visit != visit ||
                    _binding == null || !dungeon.Members.Contains(_binding.SelectionId)) return ([0,1],null,-1);
                var role = owner._inWorld[_binding.SelectionId].Character.Character;
                return mission.Handle(command,body,owner.DungeonStore,role,dungeon.Lease.Resources,
                    dungeon.Run.Current,owner.DungeonTime.GetUtcNow().ToUnixTimeSeconds());
            }
        }

        internal byte? OpenPartyDungeon(NativePvfRuntime.Lease request, CharacterDisplayRules display)
        {
            lock (owner._worldGate)
            {
                var party = CurrentParty;
                if (party == null || party.Dungeon == null && party.Members.Count() == 1) return null;
                if (party.Dungeon != null || party.Leader.Member.SelectionId != _binding!.SelectionId) return 0;
                var peers = party.Members.Select(m => owner._inWorld[m.Member.SelectionId]).ToArray();
                if (peers.Any(p => p.Member.InDungeon || p.Member.Village != _binding.Village || p.Member.Area != _binding.Area
                    || owner._trades.ContainsKey(p.Member.SelectionId))) return 21;
                var resources = request.Resources;
                var members = peers.Select(p => new WorldPackets.DungeonMember(
                    owner.DungeonStore.LoadCharacter(p.Account.Id,p.Member.CharacterId,resources.Templates[p.Character.Character.Job],resources.Archive),
                    p.Member.WorldUid, p.Visibility,
                    owner.DungeonStore.CharacterManage(p.Account.Id, resources.CharacterManage).Level,
                    checked((byte)Array.FindIndex(party.Seats,s=>s?.Member.SelectionId==p.Member.SelectionId)))).ToArray();
                var packets = WorldPackets.EnterDungeonSelection(members, (byte)party.ManagerSeat, display, resources.Archive,
                    owner.DungeonStore.BloodJackpot(),party.Leader.Character,
                    resources.HellParty.Percentage(party.HellGauge ??= resources.HellParty.InitialGauge));
                var dungeon = new PartyDungeon(request.Retain(), peers.Select(p => p.Member.SelectionId));
                party.Dungeon = dungeon;
                foreach (var peer in peers) Post(peer.Member, dungeon, PartyDungeonPhase.Selector, packets);
                return 0;
            }
        }

        internal NativePvfRuntime.Lease? AcquirePartyDungeon(Guid visit)
        {
            lock (owner._worldGate)
                return CurrentParty?.Dungeon is { } dungeon && dungeon.Visit == visit && dungeon.Members.Contains(_binding!.SelectionId)
                    ? dungeon.Lease.Retain() : null;
        }

        internal (byte Error, byte Seat) StartPartyDungeon(Guid visit, ushort dungeonId, byte difficulty,
            Func<TutorialScene, TutorialRun> createRun,List<byte>? hellMissing=null)
        {
            lock (owner._worldGate)
            {
                var party = CurrentParty;
                if (party?.Dungeon is not { } dungeon || dungeon.Visit != visit || dungeon.Run != null
                    || party.Leader.Member.SelectionId != _binding!.SelectionId) return (0, 0);
                return PreparePartyEntry(party, dungeon, dungeonId, difficulty, createRun, null,hellMissing);
            }
        }

        private (byte Error, byte Seat) PreparePartyEntry(Recruitment party, PartyDungeon dungeon, ushort dungeonId,
            byte difficulty, Func<TutorialScene, TutorialRun> createRun, Action? joined,List<byte>? hellMissing=null)
        {
                var resources = dungeon.Lease.Resources;
                if (resources.Tower.IsFloor(dungeonId)) return (171,0);
                if (!resources.Dungeons.Index.ContainsKey(dungeonId) || resources.GlobalTutorials.IsDungeon(dungeonId)
                    || resources.Templates.Keys.Any(job => NativeTutorial.DungeonIdFor(job) == dungeonId)) return (21, 0);
                var definition = resources.Dungeons.Get(dungeonId);
                if(!owner.DungeonStore.EventDungeonOpen(definition,resources,owner.DungeonTime.GetUtcNow())) return (21,0);
                var seats = party.Seats.Select((peer, seat) => (peer, seat)).Where(p => p.peer != null).ToArray();
                var members = seats.Select(p => ((byte)p.seat, p.peer!.Character.Character)).ToArray();
                TutorialRun? run = null;
                IReadOnlyList<NativePacket> packets = [];
                var strikers = new List<(ushort,SelectedStriker)>();
                foreach (var (peer, _) in seats)
                    if (owner.DungeonStore.RestoreStriker(peer!.Character.Character,resources) is { } companion)
                        strikers.Add((peer.Member.WorldUid,companion));
                var result = owner.DungeonStore.TryEnterPartyDungeon(resources, definition, difficulty, members, party.ManagerSeat, loaded =>
                {
                    var leader = loaded.Single(p => p.Character.Id == party.Leader.Member.CharacterId);
                    var world = resources.WorldMaps.AtArea(resources.Towns,leader.State.Village,leader.State.Area);
                    bool randomHell = hellMissing==null && resources.HellParty.RandomEncounter(
                        party.HellGauge ?? resources.HellParty.InitialGauge,definition,world,loaded);
                    var scene = NativeSoloDungeon.Load(resources, leader, definition, difficulty, owner.DungeonStore.DungeonMonsterEvent, loaded,
                        hell:hellMissing!=null,randomHell:randomHell,quickMatched:party.QuickMatched);
                    run = createRun(scene);
                    if (scene.EscortCart != null)
                    {
                        run.Escort = new(resources,run);
                        foreach (var (peer,_) in seats) run.Escort.AddMember(peer!.Member.CharacterId,peer.Member.WorldUid);
                    }
                    run.Merchant = new(resources, definition);
                    run.Mission = owner.DungeonStore.PrepareMission(resources, run.Scene, leader.Character.Id);
                    packets = [run.Merchant.Spawn(), ..WorldPackets.StartTutorialDungeon(run.Scene, run.Current, run.Mission)];
                    if (strikers.Count != 0)
                        packets = [..packets,new(0,(ushort)NotificationType.ENUM_NOTIPACKET_TAG_CHARACTER_INFO,
                            WorldPackets.Strikers(strikers,default,resources))];
                    run.AwaitRoomLoad(owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds(), 0);
                },hellMissing);
                if (result.Error != 0) return (result.Error, result.Seat);
                dungeon.Run = run;
                joined?.Invoke();
                if(run!.Scene.HellDifficulty!=0)
                {
                    party.HellGauge=resources.HellParty.AfterEntry(party.HellGauge ?? resources.HellParty.InitialGauge);
                    SendParty(party,NotificationType.ENUM_NOTIPACKET_HELLPARTY_VALUE,BitConverter.GetBytes(resources.HellParty.Percentage(party.HellGauge.Value)));
                }
                for (int i = 0; i < seats.Length; i++)
                {
                    var binding=seats[i].peer!.Member;
                    if(hellMissing!=null) binding.Queue.TryWrite(new NativeTradeInventoryReload(binding.SelectionId));
                    Post(binding,dungeon,PartyDungeonPhase.FirstRoom,run.Scene.ChampionBuffs.TryGetValue(binding.CharacterId,out var buff)
                        ? [buff.Notice(),..packets] : packets,result.Refills[i]);
                }
                return (0, 0);
        }

        internal (bool Accepted, bool MissingTicket, int? Slot, LoadedCharacter? Owner,bool CountChanged) LoadPartyRoom(Guid visit)
        {
            lock (owner._worldGate)
            {
                var party = CurrentParty;
                if (party?.Dungeon is not { Run: { } run } dungeon || dungeon.Visit != visit || run.Current.Loaded
                    || !dungeon.Members.Contains(_binding!.SelectionId) || dungeon.Loaded.Contains(_binding.SelectionId)) return default;
                var resources = dungeon.Lease.Resources;
                (LoadedCharacter? Owner, int? Slot) charge = default;
                var definition=resources.Dungeons.Get(run.Scene.DungeonId);
                if (!run.HasEnteredDungeon && (definition.RequiredItem is { Consume:true } || definition.DeclaredTags.Contains("[dimension dungeon]")))
                {
                    var role = owner._inWorld[_binding.SelectionId].Character.Character;
                    var admission = owner.DungeonStore.FinishDungeonAdmission(_account, role.Id, resources.Templates[role.Job],
                        resources.Archive,definition);
                    charge=(admission.Owner,admission.Slot);
                    if (!admission.Accepted) return (false,true,null,charge.Owner,false);
                }
                dungeon.Loaded.Add(_binding.SelectionId);
                owner.CompletePartyLoad(party, dungeon);
                return (true, false, charge.Slot, charge.Owner,charge.Owner!=null && definition.DeclaredTags.Contains("[dimension dungeon]"));
            }
        }

        internal bool ReportPartyKill(Guid visit, TutorialDieMonsterRequest death,long sequence)
        {
            lock (owner._worldGate)
            {
                var party = CurrentParty;
                if (party?.Dungeon is not { Run: { } run } dungeon || dungeon.Visit != visit ||
                    !dungeon.Members.Contains(_binding!.SelectionId)) return false;
                if(run.Scene.TimeSpiral!=null && death.PassiveObject==1 && death.MonsterUniqueId==NativeTimeSpiral.TrapObject)
                    return !dungeon.Dead.Contains(SelectionId) && run.TryDestroyObject(death.MonsterUniqueId,sequence);
                if(!run.CanKill(death, out var mob) || mob == null) return false;
                var peers = dungeon.Present(party).Select(p => owner._inWorld[p.Member.SelectionId]).ToArray();
                var reporter = owner._inWorld[_binding.SelectionId].Character;
                var resources = dungeon.Lease.Resources;
                var lootLuck=new NativeLootLuck(peers.Select(p=>((int)p.Character.Character.Level,p.Character.State.LuckPoint)));
                var drops = run.GenerateMonsterDrops(death, mob, reporter.Character.Level, reporter.State.Money,
                    reporter.State.LuckPoint, partyLuck: lootLuck.Points,lootLuck:lootLuck,
                    standardDropRate:owner.Effects(serverGroup,channelId).MonsterDropRate(owner.DungeonStore.MonsterTableRatio),
                    tableRatio:owner.DungeonStore.MonsterTableRatio,
                    growthMembers:peers.Count(p=>p.Character.Character.GrowthContractUntil>run.CurrentUtcSecond),
                    pcDrops:owner.DungeonStore.PcDropEvents(peers.Any(p=>HasPcRoom(p.Member,p.Character.Character,run.CurrentUtcSecond))));
                var prepared = run.PrepareGroundItems(drops, checked((ushort)mob.Id), amplifierResolved: true);
                var dropList = MonsterDropPackets.DropList(prepared, NativeItemCatalog.For(resources.Archive));
                var awards = owner.DungeonStore.AwardMonsterKill(peers.Select(p => (p.Account.Id, p.Character.Character.Id,
                    p.Character.Character.Job)).ToArray(), resources, run.Scene, mob,death.SuppressRewards == 0,lootLuck,run.Escort is { Started:true,Complete:false });
                bool championBefore=run.ChampionSuccess;
                if (!run.TryKill(death, out _) || !run.CommitGroundItems(prepared))
                    throw new InvalidOperationException("队伍击杀与房间锁状态不一致。");
                byte keys = unchecked((byte)run.KeyCount);
                byte[] dead = MonsterDropPackets.DieMonster(death.MonsterUniqueId, mob.Kind, dropList, keys);
                bool clear = run.TryComplete();
                if(clear && run.Scene.HellDifficulty==0 && run.Scene.Width+run.Scene.Height>3)
                {
                    int levelGap=Math.Abs(run.Scene.BasisLevel-peers.Max(p=>(int)p.Character.Character.Level));
                    bool ancient=resources.Dungeons.Get(run.Scene.DungeonId).DeclaredTags.Contains("[ancient dungeon]");
                    party.HellGauge=resources.HellParty.AfterClear(party.HellGauge ?? resources.HellParty.InitialGauge,
                        levelGap,peers.Length,run.Scene.Difficulty,ancient);
                    SendParty(party,NotificationType.ENUM_NOTIPACKET_HELLPARTY_VALUE,BitConverter.GetBytes(resources.HellParty.Percentage(party.HellGauge.Value)));
                }
                for (int i = 0; i < peers.Length; i++)
                {
                    var peer = peers[i].Member;
                    if(!championBefore && run.ChampionSuccess)
                        Notify(peer,NotificationType.ENUM_NOTIPAKCET_SUCCESS_CHAMPION_BREAK_SYSTEM,[]);
                    peer.Queue.TryWrite(new PartyHuntingAward(peer.SelectionId, visit, awards[i].Award, awards[i].QuestItems));
                    Notify(peer, NotificationType.ENUM_NOTIPACKET_DIE_MONSTER, dead);
                    if (NativeDungeonKillStatistics.MonsterRole(mob.Kind) == 1)
                        Notify(peer, NotificationType.ENUM_NOTIPACKET_KEY_COUNT, [keys]);
                    if (clear)
                    {
                        Notify(peer, NotificationType.ENUM_NOTIPACKET_ENABLE_CLEAR_DUNGEON, []);
                        if (run.Merchant?.OpenStock(peer.CharacterId, owner.DungeonStore.SecretShopEvent) is { } menu)
                            Notify(peer, (NotificationType)menu.Id, menu.Body);
                    }
                }
                return true;
            }
        }

        internal byte MovePartyRoom(Guid visit, TutorialMoveMapRequest move)
        {
            lock (owner._worldGate)
            {
                var party = CurrentParty;
                if (party?.Dungeon is not { Run: { } run } dungeon || dungeon.Visit != visit ||
                    !dungeon.Members.Contains(_binding!.SelectionId)) return 19;
                var peers = dungeon.Present(party).ToArray();
                bool[] refills = new bool[peers.Length];
                if (dungeon.Vote is { } pending) FinishRouting(party,dungeon,pending,0);
                NativePacket? packet = null;
                byte error = run.Move(move, room =>
                {
                    packet = WorldPackets.MoveTutorialDungeon(run.Scene, room, run.Mission);
                    if (room.Layer==0 && !run.Scene.NoFatigue) refills = owner.DungeonStore.ChargePartyRoom(
                        peers.Select(p => p.Character.Character).ToArray(), dungeon.Lease.Resources,run.Scene.DungeonId);
                });
                if (error != 0) return error;
                packet ??= WorldPackets.RevisitDungeonRoom(run.Scene, run.Current, run.Mission);
                dungeon.Loaded.Clear();
                run.AwaitRoomLoad(owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds(), 0);
                for (int i = 0; i < peers.Length; i++)
                    Post(peers[i].Member, dungeon, PartyDungeonPhase.NextRoom, [packet], refills[i]);
                return 0;
            }
        }

        internal bool PartyLoadMissing(Guid visit)
        {
            lock (owner._worldGate)
                return CurrentParty?.Dungeon is { } dungeon && dungeon.Visit == visit && !dungeon.Loaded.Contains(_binding!.SelectionId);
        }

        internal TutorialBossCheckResult PartyBossCheck(Guid visit, TutorialBossCheckRequest request)
        {
            lock (owner._worldGate)
                return CurrentParty?.Dungeon is { Run: { } run } dungeon && dungeon.Visit == visit && dungeon.Members.Contains(_binding!.SelectionId)
                    ? run.CheckBossDeath(request) : default;
        }

        internal void ScorePartyDungeon(Guid visit, PlayResultReport report, ChannelDefinition channel)
        {
            lock (owner._worldGate)
            {
                var party = CurrentParty;
                if (party?.Dungeon is not { Run: { CanReportResult: true } run } dungeon || dungeon.Visit != visit ||
                    dungeon.ScoreSent || party.Leader.Member.SelectionId != _binding!.SelectionId) return;
                var resources = dungeon.Lease.Resources;
                var peers = dungeon.Present(party).Select(p => owner._inWorld[p.Member.SelectionId]).ToArray();
                var result = NativeDungeonResult.FromCompletedRun(run, resources.Ranks, report, peers.Length);
                var context = run.Kills.GoldContext(run.Scene.BasisLevel, peers.Length, result.Difficulty, resources.Ranks.RewardBonusIndex(result.GradeScore));
                var gold = resources.Economy.GenerateClearGold(resources.ClearRewards, context, NativeLibcRandom.Shared);
                var characters = peers.Select(p => owner.DungeonStore.LoadCharacter(p.Account.Id,p.Member.CharacterId,
                    resources.Templates[p.Character.Character.Job], resources.Archive)).ToArray();
                var luck = characters.Select(p => p.State.LuckPoint).ToArray();
                var members = new NativeDungeonMemberPreparation?[party.Seats.Length];
                var plan = new NativeSoloClearPlan(report,0);
                float globalExperience=owner.Effects(channel).Value(2);
                long now=owner.DungeonTime.GetUtcNow().ToUnixTimeSeconds();
                // Local GM PC-room membership has a single room per realm.
                var pcRoom=peers.Select((p,i)=>HasPcRoom(p.Member,characters[i].Character,now)).ToArray();
                bool sharedRoom=pcRoom.Count(active=>active)>1;
                for (int i = 0; i < peers.Length; i++)
                {
                    var p = peers[i];
                    int seat = Array.FindIndex(party.Seats, s => s?.Member.SelectionId == p.Member.SelectionId);
                    int cardGold = party.QuickMatched ? resources.QuickParties.ResultCardGold(gold[i], party.Members.Count()) : gold[i];
                    members[seat] = plan.GenerateMember(run,result,characters[i],channel,resources,owner.DungeonStore.MonsterRewards,
                        owner.DungeonStore.ClearRewardEvents,owner.DungeonStore.CharacterManage(p.Account.Id,resources.CharacterManage),
                        p.Member.WorldUid,luck,cardGold,globalExperience,pcRoom[i],sharedRoom && pcRoom[i]);
                }
                var prepared = owner.DungeonStore.PrepareDungeonClear(run,result,resources.Archive,resources.Templates,members,
                    owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds());
                byte[] score = DungeonResultPackets.PlayResult(result,peers.Select(p => (p.Member.WorldUid,
                    prepared.BestTimes.Single(b => b.Loaded.Character.Id == p.Member.CharacterId))).ToArray());
                dungeon.ScoreSent = true;
                int hellPercent=resources.HellParty.Percentage(party.HellGauge ?? resources.HellParty.InitialGauge);
                foreach (var p in peers) p.Member.Queue.TryWrite(new PartyClearNotice(p.Member.SelectionId,visit,run.InstanceId,score,prepared,hellPercent));
            }
        }

        internal int? LeavePartyDungeon(Guid visit)
        {
            lock (owner._worldGate)
            {
                if (CurrentParty is not { Dungeon: { } dungeon } party || dungeon.Visit != visit) return null;
                int? abandoned = dungeon.Run is { BattleEnded:false } run
                    ? run.Scene.DungeonId : null;
                owner.RemoveDungeonMember(party, _binding!);
                return abandoned;
            }
        }
    }
}
