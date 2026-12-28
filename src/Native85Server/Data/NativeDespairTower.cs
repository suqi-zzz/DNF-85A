using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record DespairProgress(int LastFloor = 0, long FirstEntry = 0, long LastClear = 0,
    long Day = 0, int Entries = 0, int WeeklyEntries = 0, Guid LastEntryRun = default, Guid LastClearRun = default);

internal sealed class NativeDespairTower
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NativePvfArchive,NativeDespairTower> Tables=new();
    internal static NativeDespairTower For(NativePvfArchive archive)=>Tables.GetValue(archive,a=>new(a));
    private readonly SortedDictionary<int,int> _floors = [];
    private readonly SortedSet<int> _dynamic = [];
    internal int BaseDungeon => _floors[1];
    internal int Top { get; }
    internal int MinimumLevel { get; }
    internal int RevivalStone {get;}
    internal bool IsFloor(int dungeon) => _floors.ContainsValue(dungeon);
    internal int Next(DespairProgress state) => state.LastFloor >= Top ? 1 : state.LastFloor + 1;
    internal int Dungeon(int floor) => _floors[floor];
    internal int RosterIndex(int floor) => Array.IndexOf(_dynamic.ToArray(),floor);
    private readonly bool _sao;
    private readonly int _entryLimit;
    internal DespairProgress Progress(WorldState state)=>_sao ? state.Aincrad : state.Despair;
    internal WorldState SaveProgress(WorldState state,DespairProgress progress)=>
        _sao ? state with {Aincrad=progress} : state with {Despair=progress};
    internal NativeDespairTower(NativePvfArchive archive,bool sao=false)
    {
        _sao=sao;
        string file = sao ? "etc/sao_towerofdespair.etc" : "etc/towerofdespair.etc";
        var tokens = archive.Tokens(file);
        var index = NativeDungeonCatalog.For(archive).Index;
        int at = 0;
        int Read() => at < tokens.Count ? tokens[at++].ScanInt(file) : throw new InvalidDataException(file);
        while (at < tokens.Count)
        {
            var tag = tokens[at++];
            if (tag.Type != 5) continue;
            switch (tag.Text)
            {
                case "[top layer]": Top = Read(); break;
                case "[enterable count]": _entryLimit=Read(); break;
                case "[SAO coin]" when sao: RevivalStone=Read();break;
                case "[min Level]": MinimumLevel = Read(); break;
                case "[each layer matching dungeon]":
                    while (at < tokens.Count && tokens[at].Type != 5)
                    {
                        int floor = Read(), dungeon = Read(), quest = Read();
                        if (quest < -1 || !index.ContainsKey(dungeon) || !_floors.TryAdd(floor,dungeon))
                            throw new InvalidDataException($"绝望之塔层表无效：{floor}");
                    }
                    break;
                case "[npc layer]":
                    while (at < tokens.Count && tokens[at].Type != 5)
                        if (!_dynamic.Add(Read())) throw new InvalidDataException("绝望之塔 APC 楼层重复。");
                    break;
            }
        }
        if(sao && (RevivalStone<=0 || !NativeItemCatalog.For(archive).Get(RevivalStone).Stackable))
            throw new InvalidDataException($"{file} [SAO coin] 无效 {RevivalStone}");
        if (sao && _entryLimit<=0 || MinimumLevel < 0 || Top is <1 or >100 || !_floors.Keys.SequenceEqual(Enumerable.Range(1,Top)) ||
            _dynamic.Any(f => f < 0 || f > Top)) throw new InvalidDataException(file);
    }

    internal byte Admission(LoadedCharacter owner, NativePvfResources resources, int floor, long day, bool gm,
        TowerApcProfile? profile) => Admission(owner,resources,floor,day,gm,profile,out _);

    internal byte Admission(LoadedCharacter owner, NativePvfResources resources, int floor, long day, bool gm,
        TowerApcProfile? profile,out (int Id,int Count,int Have)? missing)
    {
        missing=null;
        if (owner.Character.Level < MinimumLevel) return 14;
        if (!LocalStore.HasLeftIntroduction(owner.State) || resources.WorldMaps.AtArea(resources.Towns,owner.State.Village,
            owner.State.Area)?.HasDungeon(BaseDungeon) != true) return 8;
        var state = Progress(owner.State);
        if (!_sao && floor != Next(state) || _dynamic.Contains(floor) && (profile == null || profile.Floor != floor)) return 19;
        var dungeon=resources.Dungeons.Get(Dungeon(floor));
        if (_sao)
        {
            if(owner.Character.Level<dungeon.MinimumRequiredLevel) return 14;
            if(state.Day==day && state.Entries>=_entryLimit) return 245;
            if(dungeon.RequiredItem==null) throw new InvalidDataException($"艾恩葛朗特 {floor} 层缺少门票配置");
        }
        bool repeated=state.Day==day && state.Entries>0;
        if(dungeon.RequiredItem is not {} pass) return repeated ? (byte)245 : (byte)0;
        // VM 0x84A0240 checks the usable stack before the ordinary tower's same-day restriction.
        int have=NativeSoloDungeon.FindTicket(owner.State,resources.Archive,pass.Id,1)?.Count ?? 0;
        if(have<pass.Count)
        {
            missing=(pass.Id,pass.Count,have);
            return _sao ? (byte)17 : (byte)19;
        }
        if(!_sao && repeated && !gm && state.LastClear>=day) return 245;
        return 0;
    }

    internal static byte[] EmptyApc()
    {
        using var w = new PacketWriter();
        w.Byte(0); w.Dstr([]); w.Zeros(3); w.Dstr([]); w.I32(0);
        w.Zeros(23 * sizeof(int)); w.Dstr([]); w.I32(0); w.Byte(0);
        return w.ToArray();
    }
}

internal sealed partial class LocalStore
{
    // Keep the advancing run's ordinal in its reward transaction. Older saves only have LastFloor.
    private static long AincradAdvance(Microsoft.Data.Sqlite.SqliteConnection db,Microsoft.Data.Sqlite.SqliteTransaction tx)
    {
        using var read=db.CreateCommand();read.Transaction=tx;
        read.CommandText="""
            SELECT MAX(MAX(COALESCE(json_extract(document,'$.AincradAdvance'),0),
                           COALESCE(json_extract(document,'$.Aincrad.LastFloor'),0)))
            FROM character_world_state
            """;
        return read.ExecuteScalar() is long n ? n : throw new InvalidDataException("艾恩葛朗特缺少已选角色的世界存档。");
    }

    internal int CurrentAincradFloor(NativeDespairTower tower)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:true);
        return (int)(AincradAdvance(db,tx)%tower.Top)+1;
    }

    internal (byte Error,LoadedCharacter Owner,int Slot) EnterTowerFloor(LocalCharacter role, NativePvfResources resources,
        TutorialRun run, long now, long day, bool gm)
    {
        lock (_gate)
        {
            using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            bool sao=resources.Aincrad.IsFloor(run.Scene.DungeonId);
            var tower=sao ? resources.Aincrad : resources.Tower;
            var previous=tower.Progress(owner.State);
            if (previous.LastEntryRun==run.InstanceId) return (0,owner,-1);
            int floor=run.Scene.TowerFloor;
            byte error=tower.Admission(owner,resources,floor,day,gm,run.Scene.TowerApc);
            if(error!=0) return (error,owner,-1);
            int entries=previous.Day==day ? previous.Entries : 0;
            var state=owner.State;
            int slot=-1;
            if(resources.Dungeons.Get(run.Scene.DungeonId).RequiredItem is { Consume:true } ticket)
            {
                var item=NativeSoloDungeon.FindTicket(state,resources.Archive,ticket.Id,ticket.Count)!;
                slot=item.Slot;
                state=state with { Items = item.Count==ticket.Count ? state.Items.Where(i=>i!=item).ToArray() :
                    state.Items.Select(i=>i==item ? i with { Count=i.Count-ticket.Count } : i).ToArray() };
            }
            state=tower.SaveProgress(state,previous with { Entries=checked(entries+1), WeeklyEntries=checked(previous.WeeklyEntries+1),
                FirstEntry=previous.LastFloor==0 ? now : previous.FirstEntry, Day=day, LastEntryRun=run.InstanceId });
            ValidateWorldState(role,state);SaveWorldAndItems(db,tx,role.Id,state);tx.Commit();
            return (0,owner with { State=state },slot);
        }
    }
    internal (LoadedCharacter Owner,byte[]? Packet,IReadOnlyList<int> Slots,bool Mail,int? AdvancedFloor) ClearTowerFloor(
        LocalCharacter role, NativePvfResources resources,TutorialRun run,long now)
    {
        lock (_gate)
        {
            using var db=Open();using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var state=owner.State;
            bool sao=resources.Aincrad.IsFloor(run.Scene.DungeonId);
            var tower=sao ? resources.Aincrad : resources.Tower;
            var progress=tower.Progress(state);
            if(progress.LastEntryRun!=run.InstanceId || progress.LastClearRun==run.InstanceId ||
                !sao && run.Scene.TowerFloor!=tower.Next(progress) || !run.ClearNotificationSent)
                throw new InvalidDataException("绝望之塔领奖与已进入的楼层不符。");
            var definition=resources.Dungeons.Get(run.Scene.DungeonId);
            var generator=resources.CreateClearRewardGenerator(NativeItemGeneratorRandomOwners.For(resources.Archive).ClearCards);
            // CParty::die_mob initializes the tower-specific reward context with level 70, difficulty 0 and scale 1.
            var context=new NativeClearItemContext(70,0,"default",100,1,0,new([state.LuckPoint],0,0));
            var items=NativeItemCatalog.For(resources.Archive);
            List<(int Item,int Count)> rolls=[];
            var slots=new HashSet<int>();bool mailed=false;
            void Grant(int id,int count)
            {
                var item=NativeItemFactory.Standalone.CreateDefault(items.Get(id),count,0);
                if(TryInsertPreparedItems(state,[item],items,out var inserted))
                {
                    state=inserted.State;
                    foreach(var changed in inserted.Changed) slots.Add(changed.Slot);
                }
                else
                {
                    var strings=NativeScriptStrings.For(resources.Archive);
                    InsertMail(db,tx,role.Id,0,strings.Lookup(4,"game_server_msg_191"u8,true).ToArray(),
                        strings.Lookup(4,"game_server_msg_192"u8,true).ToArray(),0,item with { Location="mail" },now,now+30L*86400);
                    mailed=true;
                }
            }
            state=tower.SaveProgress(state,progress with { LastFloor=run.Scene.TowerFloor,LastClear=now,LastClearRun=run.InstanceId });
            if(sao)
            {
                long advance=AincradAdvance(db,tx);
                int? nextFloor=null;
                if(run.Scene.TowerFloor==advance%tower.Top+1)
                {
                    state=state with {AincradAdvance=checked(advance+1)};
                    nextFloor=(int)(state.AincradAdvance%tower.Top)+1;
                    Grant(resources.AincradRewards.FirstClear,1);
                }
                ValidateWorldState(role,state);SaveWorldAndItems(db,tx,role.Id,state);tx.Commit();
                return (owner with {State=state},null,slots.ToArray(),mailed,nextFloor);
            }
            bool namedFloor = run.Scene.TowerApc != null;
            int rollCount = namedFloor ? 9 : 5;
            for(int i=0;i<rollCount;i++)
            {
                if(generator.GenerateItem(definition,context) is not { } selection) continue;
                Grant(selection.ItemId,selection.CreationParameter);rolls.Add((selection.ItemId,selection.CreationParameter));
            }
            int period=run.Scene.TowerFloor==100 ? 3314 : namedFloor ? 1252 : -1;
            if(period>0) Grant(period,1);
            using var w=new PacketWriter();w.I32(unchecked((int)run.Clock.PlayingMilliseconds));w.U16((ushort)run.Scene.TowerFloor);w.Byte(10);
            for(int i=0;i<9;i++) { w.I32(i<rolls.Count ? rolls[i].Item : -1); w.I32(i<rolls.Count ? rolls[i].Count : 0); }
            w.I32(period);w.I32(period>0 ? 1 : 0);
            ValidateWorldState(role,state);SaveWorldAndItems(db,tx,role.Id,state);tx.Commit();
            return (owner with { State=state },w.ToArray(),slots.ToArray(),mailed,null);
        }
    }
}
