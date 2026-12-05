using System.Globalization;
using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed class NativeDailyItemRules
{
    private const string Path="etc/chn_server_limititemusageinfo.etc";
    private static readonly ConditionalWeakTable<NativePvfArchive,NativeDailyItemRules> Cache=new();
    internal static NativeDailyItemRules For(NativePvfArchive archive)=>Cache.GetValue(archive,a=>new(a));
    private readonly List<(int Id,long At)> _resets=[];
    private readonly List<(int Id,int Count,long Until)> _refills=[];

    internal IEnumerable<(int Id,int Count,long Until)> ActiveRefills(long now)=>_refills.Where(r=>r.Until>now);
    internal HashSet<int> ResetItems(long now)=>_resets.Where(r=>r.At<=now).Select(r=>r.Id)
        .Concat(ActiveRefills(now).Where(r=>r.Count==0).Select(r=>r.Id)).ToHashSet();

    private NativeDailyItemRules(NativePvfArchive archive)
    {
        var tokens=archive.Tokens(Path);
        int at=0;
        int Number()=>at<tokens.Count ? tokens[at++].ScanInt(Path) : throw new InvalidDataException($"{Path} 缺少数字，位置 {at}。");
        long Time()
        {
            if(at>=tokens.Count || tokens[at++] is not {Type:7,Text:{ } text} ||
                !DateTime.TryParseExact(text,"yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))
                throw new InvalidDataException($"{Path} 日期应为 yyyy-MM-dd HH:mm:ss，位置 {at}。");
            return new DateTimeOffset(date,TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        }
        while(at<tokens.Count)
        {
            var tag=tokens[at++];
            if(tag.Type!=5) throw new InvalidDataException($"{Path} 预期段名，位置 {at-1}。");
            while(at<tokens.Count && tokens[at].Type!=5)
            {
                switch(tag.Text)
                {
                    case "[refill item]":
                        int id=Number(), count=Number();
                        if(id<=0 || count<0) throw new InvalidDataException($"{Path} 补给应为正物品号和非负数量，实际 {id}/{count}。");
                        _refills.Add((id,count,Time()));break;
                    case "[reset item]":
                        int resetId=Number();
                        if(resetId<=0) throw new InvalidDataException($"{Path} 清除物品号应为正数，实际 {resetId}。");
                        _resets.Add((resetId,Time()));break;
                    case "[Limit Item Usage Info]": Number();Number();Number();break;
                    default: throw new InvalidDataException($"{Path} 未识别的数据段 {tag.Text}。");
                }
            }
        }
    }
}
