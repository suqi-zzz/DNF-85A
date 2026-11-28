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
    internal bool IsFloor(int dungeon) => _floors.ContainsValue(dungeon);
    internal int Next(DespairProgress state) => state.LastFloor >= Top ? 1 : state.LastFloor + 1;
    internal int Dungeon(int floor) => _floors[floor];
    internal int RosterIndex(int floor) => Array.IndexOf(_dynamic.ToArray(),floor);
    internal NativeDespairTower(NativePvfArchive archive)
    {
        const string file = "etc/towerofdespair.etc";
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
        if (MinimumLevel < 0 || Top is <1 or >100 || !_floors.Keys.SequenceEqual(Enumerable.Range(1,Top)) ||
            _dynamic.Any(f => f < 0 || f > Top)) throw new InvalidDataException(file);
    }

    internal byte Admission(LoadedCharacter owner, NativePvfResources resources, int floor, long day, bool gm,
        TowerApcProfile? profile)
    {
        if (owner.Character.Level < MinimumLevel) return 14;
        if (!LocalStore.HasLeftIntroduction(owner.State) || resources.WorldMaps.AtArea(resources.Towns,owner.State.Village,
            owner.State.Area)?.HasDungeon(BaseDungeon) != true) return 8;
        var state = owner.State.Despair;
        if (floor != Next(state) || _dynamic.Contains(floor) && (profile == null || profile.Floor != floor)) return 19;
        if (state.Day == day && state.Entries > 0)
        {
            if (!gm && state.LastClear >= day) return 245;
            var ticket = resources.Dungeons.Get(Dungeon(floor)).RequiredItem;
            if (ticket == null || !owner.State.Items.Any(i => i.Location=="main" && i.ItemId==ticket.Value.Id)) return 245;
            if (NativeSoloDungeon.FindTicket(owner.State,resources.Archive,ticket.Value.Id,ticket.Value.Count)==null) return 17;
        }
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
    internal (byte Error,LoadedCharacter Owner,int Slot) EnterTowerFloor(LocalCharacter role, NativePvfResources resources,
        TutorialRun run, long now, long day, bool gm)
    {
        lock (_gate)
        {
            using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var previous=owner.State.Despair;
            if (previous.LastEntryRun==run.InstanceId) return (0,owner,-1);
            int floor=run.Scene.TowerFloor;
            byte error=resources.Tower.Admission(owner,resources,floor,day,gm,run.Scene.TowerApc);
            if(error!=0) return (error,owner,-1);
            int entries=previous.Day==day ? previous.Entries : 0;
            var state=owner.State;
            int slot=-1;
            if(entries>0 && resources.Dungeons.Get(run.Scene.DungeonId).RequiredItem is { Consume:true } ticket)
            {
                var item=NativeSoloDungeon.FindTicket(state,resources.Archive,ticket.Id,ticket.Count);
                if(item==null) return (17,owner,-1);
                slot=item.Slot;
                state=state with { Items = item.Count==ticket.Count ? state.Items.Where(i=>i!=item).ToArray() :
                    state.Items.Select(i=>i==item ? i with { Count=i.Count-ticket.Count } : i).ToArray() };
            }
            state=state with { Despair=previous with { Entries=checked(entries+1), WeeklyEntries=checked(previous.WeeklyEntries+1),
                FirstEntry=previous.LastFloor==0 ? now : previous.FirstEntry, Day=day, LastEntryRun=run.InstanceId } };
            ValidateWorldState(role,state);SaveWorldAndItems(db,tx,role.Id,state);tx.Commit();
            return (0,owner with { State=state },slot);
        }
    }
    internal (LoadedCharacter Owner,byte[] Packet,IReadOnlyList<int> Slots,bool Mail) ClearTowerFloor(
        LocalCharacter role, NativePvfResources resources,TutorialRun run,long now)
    {
        lock (_gate)
        {
            using var db=Open();using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var state=owner.State;
            if(state.Despair.LastEntryRun!=run.InstanceId || state.Despair.LastClearRun==run.InstanceId ||
                run.Scene.TowerFloor!=resources.Tower.Next(state.Despair) || !run.ClearNotificationSent)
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
            bool namedFloor = run.Scene.TowerApc != null;
            int rollCount = namedFloor ? 9 : 5;
            for(int i=0;i<rollCount;i++)
            {
                if(generator.GenerateItem(definition,context) is not { } selection) continue;
                Grant(selection.ItemId,selection.CreationParameter);rolls.Add((selection.ItemId,selection.CreationParameter));
            }
            int period=run.Scene.TowerFloor==100 ? 3314 : namedFloor ? 1252 : -1;
            if(period>0) Grant(period,1);
            state=state with { Despair=state.Despair with { LastFloor=run.Scene.TowerFloor,LastClear=now,LastClearRun=run.InstanceId } };
            using var w=new PacketWriter();w.I32(unchecked((int)run.Clock.PlayingMilliseconds));w.U16((ushort)run.Scene.TowerFloor);w.Byte(10);
            for(int i=0;i<9;i++) { w.I32(i<rolls.Count ? rolls[i].Item : -1); w.I32(i<rolls.Count ? rolls[i].Count : 0); }
            w.I32(period);w.I32(period>0 ? 1 : 0);
            ValidateWorldState(role,state);SaveWorldAndItems(db,tx,role.Id,state);tx.Commit();
            return (owner with { State=state },w.ToArray(),slots.ToArray(),mailed);
        }
    }
}
