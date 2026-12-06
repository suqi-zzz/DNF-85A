using System.Runtime.CompilerServices;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record BloodWeek(int Monday,int Entries,int Points,int Gold);

internal sealed class NativeBloodAdmission
{
    private static readonly ConditionalWeakTable<NativePvfArchive,NativeBloodAdmission> Tables = new();
    internal static NativeBloodAdmission For(NativePvfArchive archive) => Tables.GetValue(archive,a=>new(a));
    private readonly (int Limit,int Value)[] _averages,_increases,_points;
    private readonly int _lotteryCost;
    private readonly Dictionary<int,(int FromHour,int ToHour,int FromMinute,int ToMinute)> _windows = [];
    internal int Jackpot { get; }
    private NativeBloodAdmission(NativePvfArchive archive)
    {
        const string path="etc/serverparameter.etc";
        var tokens=archive.Tokens(path);
        int[] Section(string name) => tokens.Skip(NativePvfSections.FindUnique(tokens,path,name)+1)
            .TakeWhile(t=>t.Type!=5).Select(t=>t.ScanInt(path)).ToArray();
        (int,int)[] Table(string tag,int width)
        {
            var values=Section(tag);
            if(values.Length%width!=0) throw new InvalidDataException(path+" "+tag);
            return values.Chunk(width).Select(r=>(r[^2],r[^1])).ToArray();
        }
        _averages=Table("[price average]",3);_increases=Table("[admission increase]",2);_points=Table("[lotto point]",2);
        _lotteryCost=Section("[lotto cost]").Single();Jackpot=Section("[jackpot]").Single();
        foreach (var row in Section("[dungeon inout time]").Chunk(5))
        {
            if (row.Length!=5 || row[1]<0 || row[2]>23 || row[1]>row[2] ||
                row[3]<0 || row[4]>59 || row[3]>row[4]) throw new InvalidDataException(path+" [dungeon inout time]");
            _windows.TryAdd(row[0],(row[1],row[2],row[3],row[4]));
        }
    }
    private static int Lookup((int Limit,int Value)[] rows,int index)
    {
        foreach(var row in rows) if(row.Limit>=index) return row.Value;
        return rows.LastOrDefault().Value;
    }
    internal int Average(int level)=>Lookup(_averages,level);
    internal int Points(int entries)=>Lookup(_points,checked(entries+1));
    internal bool IsOpen(int id, DateTimeOffset now)
    {
        if (!_windows.TryGetValue(id,out var row)) return true;
        var local=now.ToOffset(TimeSpan.FromHours(8));
        return local.Hour>=row.FromHour && local.Hour<=row.ToHour && local.Minute>=row.FromMinute && local.Minute<=row.ToMinute;
    }
    internal int Fee(int level,int entries)
    {
        int average=Average(level);
        return checked(average+_lotteryCost+(int)((long)average*Lookup(_increases,checked(entries+1))/100));
    }
}

internal sealed partial class LocalStore
{
    private int _gmAltar = -1;
    internal bool GmUltimateAltarOpen { set => System.Threading.Volatile.Write(ref _gmAltar, value ? 1 : 0); }
    internal (LoadedCharacter Owner,byte Error,int Fee) BloodEntry(LocalCharacter role, NativePvfResources resources,
        NativeDungeonDefinition dungeon, byte difficulty, bool commit, bool gameMaster)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:!commit);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var state = owner.State;
        if (!HasLeftIntroduction(state) || resources.WorldMaps.AtArea(resources.Towns,state.Village,state.Area)?.HasDungeon(dungeon.Id)!=true)
            return (owner,8,0);
        if (difficulty>3 || (dungeon.FixedDifficulty is int fixedMode ? difficulty!=fixedMode :
            difficulty>(state.DungeonPermissions?.GetValueOrDefault(dungeon.Id)??0))) return (owner,19,0);
        var rules=NativeBloodAdmission.For(resources.Archive);
        var now=_clock.GetUtcNow();
        bool blood=dungeon.BloodDungeonType==1;
        int entries=state.UsedDungeonEntries.GetValueOrDefault(dungeon.Id);
        int fee=blood ? rules.Fee(role.Level,entries) : 0;
        int gmAltar = System.Threading.Volatile.Read(ref _gmAltar);
        if (!blood && (gmAltar == 0 || gmAltar < 0 && !gameMaster && !rules.IsOpen(dungeon.Id,now))) return (owner,244,0);
        if (!blood && LoadEventParameter(db,tx,30,now.ToUnixTimeSeconds()).HasValue) return (owner,246,0);
        if (state.Money<fee) return (owner,10,0);
        if (role.Level<dungeon.MinimumRequiredLevel) return (owner,blood ? (byte)95 : (byte)248,0);
        if (NativeDungeonEntryCounts.For(resources.Archive).Remaining(state,dungeon.Id)<=0) return (owner,245,0);
        if (!commit) return (owner,0,fee);
        var used=new Dictionary<int,int>(state.UsedDungeonEntries) { [dungeon.Id]=checked(entries+1) };
        state=state with { Money=checked(state.Money-fee),UsedDungeonEntries=used };
        if (blood)
        {
            var day=now.ToOffset(TimeSpan.FromHours(8)).AddHours(-6).Date;
            var monday=DateOnly.FromDateTime(day.AddDays(-((int)day.DayOfWeek+6)%7)).DayNumber;
            var week=state.BloodWeek is { } saved && saved.Monday==monday ? saved : new BloodWeek(monday,0,0,0);
            state=state with {BloodWeek=week with {Entries=checked(week.Entries+1),
                Points=checked(week.Points+rules.Points(entries)), Gold=checked(week.Gold+fee-rules.Average(role.Level))}};
        }
        SaveWorldDocument(db,tx,role.Id,state);
        tx.Commit();
        return (owner with {State=state},0,fee);
    }
    internal int? BloodJackpot()
    {
        long now=_clock.GetUtcNow().ToUnixTimeSeconds();
        using var db=Open();using var tx=db.BeginTransaction(deferred:true);
        var value=LoadEventParameter(db,tx,46,now) ?? LoadEventParameter(db,tx,45,now);
        return value.HasValue ? unchecked((ushort)value.Value) : null;
    }
}
