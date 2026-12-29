using System.Globalization;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal readonly record struct NativeScheduleKey(int Kind, int Id)
{
    internal byte[] Packet(int state, int seconds)
    {
        using var w = new PacketWriter();
        w.I32(Kind); w.I32(state); w.I32(Id); w.I32(seconds);
        return w.ToArray();
    }
}

internal sealed class NativeDailySchedules
{
    private sealed record Window(NativeScheduleKey Key, int Event, DateTime Start, DateTime End, int Weekday, TimeOnly From, TimeOnly Until);
    private readonly List<Window> _windows = [];
    private readonly Dictionary<NativeScheduleKey,DateTime> _restoredEvents = [];

    internal NativeDailySchedules(NativePvfArchive archive)
    {
        Read(archive,"etc/chn_servercheckschedule.etc",null);
        var catalog=NativeDungeonCatalog.For(archive);
        foreach(var (id,file) in catalog.Index)
            Read(archive,"dungeon/"+file,new(0,id));
        var maps=NativeWorldMapCatalog.For(archive).Maps.Values;
        foreach(var schedule in _windows.Where(w=>w.Key.Kind==0).GroupBy(w=>w.Key))
        {
            int id=schedule.Key.Id;
            if(catalog.Get(id).EventDungeon && maps.Any(map=>map.HasDungeon(id)))
                _restoredEvents.Add(schedule.Key,schedule.Max(w=>w.End));
        }
    }

    private void Read(NativePvfArchive archive,string path,NativeScheduleKey? dungeon)
    {
        var tokens = archive.Tokens(path);
        int i = 0;
        string Str() => i < tokens.Count && tokens[i++] is { Type: 7, Text: { } value } ? value : throw new InvalidDataException(path);
        DateTime Date() => DateTime.TryParseExact(Str(),"yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
            DateTimeStyles.None,out var value) ? value : throw new InvalidDataException(path);
        TimeOnly Time() => TimeOnly.TryParseExact(Str(),"HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,
            out var value) ? value : throw new InvalidDataException(path);
        while (i < tokens.Count)
        {
            if (tokens[i++].Text != "[schedule]") continue;
            while (i < tokens.Count && tokens[i].Type != 5)
            {
                if (tokens.Count - i < (dungeon.HasValue ? 6 : 8)) throw new InvalidDataException($"{path} 日程行截断。");
                int repeat = tokens[i++].ScanInt(path);
                var key=dungeon ?? new NativeScheduleKey(tokens[i++].ScanInt(path),tokens[i++].ScanInt(path));
                var start = Date(); var end = Date();
                int weekday = Str() switch { "SUN" => 0, "MON" => 1, "TUE" => 2, "WED" => 3, "THU" => 4,
                    "FRI" => 5, "SAT" => 6, "ALL" => 7, _ => throw new InvalidDataException(path) };
                _windows.Add(new(key,repeat,start,end,weekday,Time(),Time()));
            }
        }
    }

    internal Dictionary<NativeScheduleKey,int> Active(DateTimeOffset now, Func<int,bool> eventActive)
    {
        DateTime local = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds()).ToOffset(TimeSpan.FromHours(8)).DateTime;
        var time = TimeOnly.FromDateTime(local);
        var active = new Dictionary<NativeScheduleKey,int>();
        foreach (var row in _windows)
        {
            // Only lift the final calendar cutoff for events restored on the world map.
            if (local < row.Start || local > row.End && (!_restoredEvents.TryGetValue(row.Key,out var last) || local<=last) ||
                row.Weekday != 7 && row.Weekday != (int)local.DayOfWeek ||
                time < row.From || time > row.Until || row.Event != 0 && !eventActive(row.Event)) continue;
            int remaining = (int)(row.Until.ToTimeSpan() - time.ToTimeSpan()).TotalSeconds;
            active[row.Key] = Math.Max(remaining,active.GetValueOrDefault(row.Key));
        }
        return active;
    }
}

internal sealed partial class LocalStore
{
    internal bool EventDungeonOpen(NativeDungeonDefinition dungeon,NativePvfResources settings,DateTimeOffset now) =>
        !(dungeon.DeclaredTags.Contains("[schedule]") &&
            (dungeon.EventDungeon || dungeon.SouthernDale || dungeon.DeclaredTags.Contains("[ancient dungeon]"))) ||
        settings.Schedules.Active(now,id=>IsScheduleEventActive(id,now.ToUnixTimeSeconds())).ContainsKey(new(0,dungeon.Id));

    internal bool IsScheduleEventActive(int eventId, long now)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:true);
        return LoadEventParameter(db,tx,eventId,now).HasValue;
    }
}
