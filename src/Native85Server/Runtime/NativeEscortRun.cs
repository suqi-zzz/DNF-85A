using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record EscortMovement(ushort Uid,byte X,byte Y,int ValueX,int ValueY,int ValueZ,byte Action)
{
    internal static EscortMovement Read(byte[] bytes)
    {
        var r=new PacketReader(bytes);
        var move=new EscortMovement(r.U16(),r.Byte(),r.Byte(),r.I32(),r.I32(),r.I32(),r.Byte());
        r.EndWithCipherTail();
        return move;
    }
}

internal sealed class NativeEscortRun(NativePvfResources settings,TutorialRun run)
{
    private readonly Dictionary<int,(ushort Uid,int Item)> _members = [];
    internal bool Started { get; private set; }
    internal long? Deadline { get; private set; }
    private EscortMovement? _position;
    private EscortMovement? _terminalOrigin;
    internal bool AtTerminalStep { get; private set; }
    internal bool TerminalRoomLoaded { get; private set; }
    private readonly Dictionary<int,byte> _reports=[];
    private readonly HashSet<int> _delivered=[];
    private readonly HashSet<int> _shown=[];
    internal long? ReturnDue { get; private set; }
    private bool _returning;
    internal void ResultShown(int character,long now)
    {
        _shown.Add(character);
        OpenMenu(now);
    }
    private void OpenMenu(long now)
    {
        // GoldenCommerce0828Result waits for all current recipients, without a card round.
        if(ReturnDue==null && _members.Count>0 && _members.Keys.All(_shown.Contains))
            ReturnDue=checked(now+60000);
    }
    internal byte[][] Menu(TutorialEplpRequest request,bool leader,long now)
    {
        if(!leader) return [[0,8,request.Command]];
        if(!ReturnDue.HasValue || _returning) return [];
        byte[] response=[1,request.Request,request.Command];
        if(request.Request!=1 || request.Command==3) return [response];
        if(run.Merchant?.Shopping==true) return [response,[0,0x85,request.Command]];
        _returning=true;
        ReturnDue=checked(now+(request.Command==2 ? 1000 : 3000));
        return request.Command>3 ? [response,[0,1,request.Command]] : [response];
    }
    private byte? _percent;
    private long _retryAfter;
    internal bool Complete => _percent.HasValue;
    internal bool Delivered(int role) => _delivered.Contains(role);
    internal bool Ready(int role) => AtTerminalStep && TerminalRoomLoaded && run.Current.Loaded &&
        run.Current.X==run.Scene.BossX && run.Current.Y==run.Scene.BossY && _reports.ContainsKey(role) && !Delivered(role);
    internal long? ClaimDue(int role) => Ready(role) ? _retryAfter : null;
    internal bool Report(int role,byte value)
    {
        if (!Started || value>100 || !_members.ContainsKey(role) || (!AtTerminalStep && !TerminalRoomLoaded)) return false;
        if (_reports.TryGetValue(role,out byte previous)) return value==previous;
        if (_reports.Values.Any(other=>Math.Abs(other-value)>1)) return false;
        _reports.Add(role,value);
        return true;
    }
    internal EscortPayout? Deliver(LocalCharacter role,LocalStore store,ChannelDefinition channel,
        float globalExperience,int seat,bool samePcRoom)
    {
        if (!Ready(role.Id)) return null;
        byte percent=_percent ?? _members.Keys.Where(_reports.ContainsKey).Select(id=>_reports[id]).First();
        var member=_members[role.Id];
        var cargo=settings.GoldenCommerce.Cargo(Dungeon,member.Item)!;
        var payout=store.SettleEscort(role,settings,run,channel,globalExperience,member.Uid,seat,_members.Count,cargo,percent,samePcRoom);
        _percent=percent;
        _delivered.Add(role.Id);
        run.Clock.Freeze();
        return payout;
    }
    internal void Retry(long now) => _retryAfter=now+1000;
    private int Dungeon => run.Scene.DungeonId;

    internal void AddMember(int character,ushort uid) => _members.Add(character,(uid,0));
    internal void Leave(int character,long now)
    {
        _members.Remove(character);
        // After the first payout, every later claim is checked against the same captured reports.
        if(!Complete) _reports.Remove(character);
        OpenMenu(now);
    }
    internal void Open(long now)
    {
        var cart=run.Scene.EscortCart!;
        bool terminal=Started && run.Current.X==run.Scene.BossX && run.Current.Y==run.Scene.BossY;
        // The final CMD541 can arrive after the room bootstrap and the CMD548 report.
        _terminalOrigin=terminal && !AtTerminalStep ? _position : null;
        _position=new(run.EscortUid,(byte)run.Current.X,(byte)run.Current.Y,cart.X,cart.Y,cart.Z,5);
        if (terminal) TerminalRoomLoaded=true;
        if (!Started && Deadline == null)
            Deadline = checked(now+settings.GoldenCommerce.SelectMilliseconds+5000L);
    }
    internal NativePacket? Move(EscortMovement move,bool leader)
    {
        if (!leader || !Started || Complete || move.Uid!=run.EscortUid || _position is not { } prev ||
            move==prev) return null;
        bool terminal=move.X==run.Scene.BossX && move.Y==run.Scene.BossY;
        if(!run.Current.Loaded && (!terminal || AtTerminalStep || move.Action>3 ||
            run.Current.X!=move.X || run.Current.Y!=move.Y)) return null;
        if(terminal && move.Action!=5 && _terminalOrigin is { } origin) prev=origin;
        int dx=move.X-prev.X,dy=move.Y-prev.Y;
        if (move.Action==5)
        {
            if (dx!=0 || dy!=0) return null;
        }
        else
        {
            if (move.ValueX!=0 || move.ValueY!=0 || move.ValueZ!=0 || (dx,dy,move.Action) is not
                ((1,0,0) or (-1,0,1) or (0,1,2) or (0,-1,3))) return null;
            _terminalOrigin=null;
            if (terminal) AtTerminalStep=true;
        }
        _position=move;
        // During loading, keep the step for CMD548. The new room sends its own NOTI476 before NOTI30.
        if(!run.Current.Loaded) return null;
        return run.Scene.EscortCart!.Movement(move.Uid,move.ValueX,move.ValueY,move.ValueZ,move.Action);
    }

    private NativePacket Selection()
    {
        using var w = new PacketWriter();
        var selected = _members.Values.Where(m=>m.Item!=0).ToArray();
        w.Byte(checked((byte)selected.Length));
        foreach (var m in selected) { w.U16(m.Uid); w.I32(m.Item); }
        return new(0,(ushort)NotificationType.ENUM_NOTIPACKET_LOADING_CART,w.ToArray());
    }
    private static NativePacket StartNotice() => new(0,(ushort)NotificationType.ENUM_NOTIPACKET_GOLDEN_COMMERCE_START,[]);

    internal (byte Error,LoadedCharacter? Owner,int Slot,NativePacket[] Notices) Select(LocalCharacter role,
        int item,LocalStore store)
    {
        if (Complete || !_members.TryGetValue(role.Id,out var member) || !run.Current.Loaded) return (23,null,-1,[]);
        // The client closes the cargo picker on NOTI480, even when its choice lost the start timer race.
        if (Started && member.Item!=item) return (23,null,-1,[StartNotice()]);
        if (member.Item!=0)
            return member.Item==item ? (0,null,-1,Started ? [Selection(),StartNotice()] : [Selection()]) : ((byte)23,null,-1,[]);
        if (Deadline==null || Started) return (23,null,-1,[]);
        var paid = store.LoadEscortCargo(role,settings,Dungeon,item);
        if (paid.Owner == null) return (paid.Error,null,-1,[]);
        _members[role.Id]=(member.Uid,item);
        return (0,paid.Owner,paid.Slot,[Selection()]);
    }
    internal NativePacket[] Start(bool leader)
    {
        if (!leader || Complete || !run.Current.Loaded || _members.Count==0 || _members.Values.Any(m=>m.Item==0)) return [];
        Started = true;
        Deadline = null;
        return [StartNotice()];
    }
    internal NativePacket[] Tick(long now)
    {
        if (Deadline is not long due || now<due || !run.Current.Loaded) return [];
        int free = settings.GoldenCommerce.Default(Dungeon).Item;
        foreach (var (id,member) in _members.ToArray())
            if (member.Item==0) _members[id]=(member.Uid,free);
        return [Selection(),..Start(true)];
    }
}
