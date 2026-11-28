using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record NativeGlobalEffectRule(int Type,float Value,int Duration)
{
    internal static NativeGlobalEffectRule[] Read(NativePvfArchive archive,NativeItemDefinition item)
    {
        var tokens=archive.Tokens(item.Resource);
        int at=NativePvfSections.FindUnique(tokens,item.Resource,"[int data]")+1;
        var result=new List<NativeGlobalEffectRule>();
        while(at<tokens.Count && tokens[at].Type!=5)
        {
            if(at+2>=tokens.Count) throw new InvalidDataException(item.Resource);
            int type=tokens[at++].ScanInt(item.Resource);
            float value=tokens[at++].ScanInt(item.Resource)/10000f;
            int seconds=tokens[at++].ScanInt(item.Resource);
            if(seconds<=0) throw new InvalidDataException(item.Resource);
            result.Add(new(type,value,seconds));
        }
        if(result.Count==0 || at==tokens.Count || tokens[at].Text!="[/int data]") throw new InvalidDataException(item.Resource);
        return result.ToArray();
    }
}

internal sealed class NativeChannelEffects(TimeProvider clock,Action<byte[]> publish) : IDisposable
{
    private sealed record Entry(NativeGlobalEffectRule Rule,byte[] Name,long Start,long End);
    private readonly List<Entry> _pending=[],_active=[];
    private readonly object _gate=new();
    private ITimer? _timer;
    private bool _closed;

    internal bool Occupied
    {
        get { lock(_gate) { Advance(); return _pending.Count+_active.Count>0; } }
    }
    internal float Value(int type)
    {
        lock(_gate) { Advance(); return _active.Where(e=>e.Rule.Type==type).Sum(e=>e.Rule.Value); }
    }
    internal int MonsterDropRate(int baseline)
    {
        lock(_gate)
        {
            Advance();
            int rate=100;
            foreach(int type in new[] {1,4})
            {
                float scale=_active.Where(e=>e.Rule.Type==type).Sum(e=>e.Rule.Value);
                if(scale<=baseline) continue;
                rate=checked(rate+(int)(rate*((double)scale-baseline)));
                rate=Math.Max(0,Math.Min(rate,checked((int)(rate*(double)scale))));
            }
            return rate;
        }
    }
    internal byte[]? Current()
    {
        lock(_gate) { Advance(); return _active.Count+_pending.Count==0 ? null : Packet(true,_active); }
    }
    internal void Reserve(IEnumerable<NativeGlobalEffectRule> effects,byte[] name,long purchaseTime)
    {
        lock(_gate)
        {
            if(_closed) return;
            Advance();
            foreach(var rule in effects)
            {
                if(_active.Any(e=>e.Rule.Type==rule.Type)) continue;
                long start=checked(purchaseTime+5);
                _pending.Add(new(rule,name.ToArray(),start,checked(start+rule.Duration)));
            }
            Schedule();
        }
    }
    private static byte[] Packet(bool active,IReadOnlyList<Entry> effects)
    {
        using var w=new PacketWriter();
        w.Byte(active ? (byte)1 : (byte)0); w.I32(effects.Count);
        foreach(var effect in effects)
        {
            w.I32(effect.Rule.Type);
            w.I32((int)(effect.Rule.Value*10000f));
            w.Dstr(effect.Name);
            w.U32(unchecked((uint)effect.End));
        }
        return w.ToArray();
    }
    private void Advance()
    {
        long now=clock.GetUtcNow().ToUnixTimeSeconds();
        var expired=_active.Where(e=>e.End<=now).ToArray();
        if(expired.Length>0)
        {
            _active.RemoveAll(e=>e.End<=now);
            publish(Packet(false,expired));
        }
        if(!_pending.Any(e=>e.Start<=now)) return;
        _active.AddRange(_pending.Where(e=>e.Start<=now && e.End>now));
        _pending.RemoveAll(e=>e.Start<=now);
        publish(Packet(true,_active));
    }
    private void Schedule()
    {
        if(_closed) return;
        long? next=_pending.Select(e=>(long?)e.Start).Concat(_active.Select(e=>(long?)e.End)).Min();
        if(next==null) { _timer?.Dispose(); _timer=null; return; }
        long delay=Math.Clamp(next.Value*1000-clock.GetUtcNow().ToUnixTimeMilliseconds(),1,int.MaxValue);
        if(_timer==null) _timer=clock.CreateTimer(_=>Tick(),null,TimeSpan.FromMilliseconds(delay),Timeout.InfiniteTimeSpan);
        else _timer.Change(TimeSpan.FromMilliseconds(delay),Timeout.InfiniteTimeSpan);
    }
    private void Tick()
    {
        lock(_gate)
        {
            if(_closed) return;
            Advance(); Schedule();
        }
    }
    public void Dispose()
    {
        lock(_gate) { _closed=true; _timer?.Dispose(); _timer=null; }
    }
}
