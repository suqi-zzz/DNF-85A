namespace Native85Server.Data;

internal sealed record NativeEventPeriod(int Type,int Record,string File,int Start,int End,bool Enabled);

internal sealed class NativeInGameEvents
{
    private readonly Dictionary<int,NativeEventPeriod> _periods = [];
    internal bool HasRecord(int record) => _periods.ContainsKey(record);
    internal NativeAttendanceRules? Attendance { get; }

    internal NativeInGameEvents(NativePvfArchive archive)
    {
        const string path = "event/ingameeventlist.evt";
        var tokens = archive.Tokens(path);
        int at = 0;
        string Tag() => at < tokens.Count && tokens[at++] is {Type:5,Text:{ } value} ? value : throw new InvalidDataException(path);
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        if (Tag() != "[event_list]") throw new InvalidDataException(path);
        while (at < tokens.Count)
        {
            string tag = Tag();
            if (tag == "[/event_list]")
            {
                var attendance = _periods.Values.LastOrDefault(e => e.Enabled && e.Type == 86);
                if (attendance != null) Attendance = new(archive,attendance);
                return;
            }
            if (tag != "[event]") throw new InvalidDataException(path);
            var fields = new HashSet<string>();
            int type=0,record=0,start=0,end=0,enabled=0;
            string file = "";
            while ((tag = Tag()) != "[/event]")
            {
                if (!fields.Add(tag)) throw new InvalidDataException(path);
                switch (tag)
                {
                    case "[idx]":
                        type=Number();
                        file = at < tokens.Count && tokens[at++] is {Type:7,Text:{ } name} ? name : throw new InvalidDataException(path);
                        break;
                    case "[record type]": record=Number(); break;
                    case "[start]": start=Number(); break;
                    case "[end]": end=Number(); break;
                    case "[state]": enabled=Number(); break;
                    default: throw new InvalidDataException(path);
                }
            }
            if (fields.Count!=5) throw new InvalidDataException(path);
            _periods.TryAdd(record,new(type,record,file,start,end,enabled!=0));
        }
        throw new InvalidDataException(path);
    }
}

internal sealed class NativeAttendanceRules
{
    internal NativeEventPeriod Period { get; }
    internal int Fatigue, FinalDays, Money;
    internal bool Direct;
    internal string Title = "", DailyText = "", FinalText = "";
    internal (int Item,int Count) Final;
    internal readonly List<(int Item,int Count)> Rewards = [];
    internal readonly Dictionary<int,(int Item,int Count)> JobItems = [];

    internal NativeAttendanceRules(NativePvfArchive archive,NativeEventPeriod period)
    {
        Period=period;
        string path="event/"+period.File;
        var tokens=archive.Tokens(path);
        int at=0;
        int Number() => at<tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        string Key() => at<tokens.Count && tokens[at++] is {Type:7,Text:{ } value} ? value : throw new InvalidDataException(path);
        while(at<tokens.Count)
        {
            if(tokens[at++] is not {Type:5,Text:{ } tag}) continue;
            switch(tag)
            {
                case "[fatigue]": Fatigue=Number(); break;
                case "[reward]":
                    while(at<tokens.Count && tokens[at].Type is 2 or 3 or 4) Rewards.Add((Number(),Number()));
                    break;
                case "[final day condition]": FinalDays=Number(); break;
                case "[final reward]": Final=(Number(),Number()); break;
                case "[reward explain]": DailyText=Key(); break;
                case "[final reward explain]": FinalText=Key(); break;
                case "[inven]": Direct=Number()!=0; break;
                case "[detail]":
                    _=Number(); _=Number(); Money=Number(); _=Number(); Title=Key(); _=Key(); break;
                case "[job]":
                    while(at<tokens.Count && tokens[at] is {Type:5,Text:{ } profession} && profession!="[/job]")
                    {
                        at++;
                        int job=NativeJobIds.FromItemTag(profession.Replace("atgunner","at gunner").Replace("atfighter","at fighter"));
                        if(job<NativeJobIds.Count) JobItems.TryAdd(job,(Number(),Number()));
                    }
                    break;
            }
        }
    }
}
