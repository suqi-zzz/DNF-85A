using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeWarRoomSlot(ushort Index, byte Mode, byte Number, ushort Dungeon);
internal sealed record NativeWarRoomView(NativeWarRoomSlot Slot, byte State, (byte State,ushort Uid)[] Seats);

internal sealed class NativeWarRoomSchedule
{
    private readonly int[] _hours;
    private readonly int[] _counts;
    private readonly int[] _fees;
    private readonly SortedDictionary<int,int[]> _hitPoints=[];
    internal int ReadyMilliseconds { get; }
    internal int KickPoint { get; }
    internal int Penalty { get; }
    internal int BanSeconds {get;}
    private readonly Dictionary<int, (float[] Weights, List<NativeWarRoomSlot> Rooms)> _channels = [];

    internal NativeWarRoomSchedule(NativePvfArchive archive, IReadOnlyList<ChannelDefinition> channels, IReadOnlySet<int> lightGroups)
    {
        const string path = "etc/wararea.etc";
        var tokens = archive.Tokens(path);
        int[] Section(string tag)
        {
            int first = NativePvfSections.FindUnique(tokens, path, tag) + 1;
            var values = tokens.Skip(first).TakeWhile(t => t.Type != 5).Select(t => t.ScanInt(path)).ToArray();
            if (first + values.Length >= tokens.Count || tokens[first + values.Length].Text != "[/" + tag[1..])
                throw new InvalidDataException($"{path} {tag} 缺少结束标记。");
            return values;
        }
        _hours = Section("[time table]");
        _counts = Section("[counter]");
        _fees = Section("[door fee]");
        foreach(var row in Section("[wp per monster hp]").Chunk(5))
            if(row.Length!=5 || row[0] is <0 or >100 || !_hitPoints.TryAdd(row[0],row[1..]))
                throw new InvalidDataException(path+" [wp per monster hp]");
        ReadyMilliseconds=tokens[NativePvfSections.FindUnique(tokens,path,"[ready count]")+1].ScanInt(path);
        KickPoint=tokens[NativePvfSections.FindUnique(tokens,path,"[kick point]")+1].ScanInt(path);
        Penalty=tokens[NativePvfSections.FindUnique(tokens,path,"[wp penalty]")+1].ScanInt(path);
        int at=NativePvfSections.FindUnique(tokens,path,"[ban interval]")+1;
        if(at==tokens.Count) throw new InvalidDataException(path+" 战场重入间隔缺失");
        int interval=tokens[at].ScanInt(path);
        if(interval<0) throw new InvalidDataException($"{path} 战场重入间隔应非负，实际 {interval}");
        BanSeconds=interval/1000;
        if(ReadyMilliseconds<0) throw new InvalidDataException(path+" [ready count]");
        int[] dungeons = Section("[wararea dungeon]");
        if (_hours.Length is < 1 or > 24 || _counts.Length != _hours.Length ||
            !_hours.SequenceEqual(_hours.Distinct().Order()) || _hours.Any(h => h is < 0 or > 23) ||
            _counts.Any(c => c < 0) || _fees.Length > 10 || _fees.Any(f => f < 0) || dungeons.Length > 8)
            throw new InvalidDataException($"原生战场时段或分区无效：{path}");

        var catalog = NativeDungeonCatalog.For(archive);
        int peak = _counts.Max();
        foreach (var channel in channels)
        {
            var weights = channel.Modifiers.ToArray();
            var rooms = new List<NativeWarRoomSlot>();
            _channels.Add(channel.Port, (weights, rooms));
            if (lightGroups.Contains(channel.ServerGroup)) continue;
            for (byte mode = 0; mode < weights.Length; mode++)
            {
                if (!float.IsFinite(weights[mode]) || weights[mode] < 0)
                    throw new InvalidDataException("战场频道分区比例无效。");
                int count = checked((int)(peak * (double)weights[mode]));
                if (count > 40 - rooms.Count) throw new InvalidDataException("战场房间超过原生池容量。");
                if (count == 0) continue;
                int dungeon = mode >= 2 && mode - 2 < dungeons.Length ? dungeons[mode - 2] : 0;
                if (dungeon <= 0 || dungeon > ushort.MaxValue || !catalog.Index.ContainsKey(dungeon))
                    throw new InvalidDataException($"战场分区 {mode} 缺少地下城。");
                for (byte index = 0; index < count; index++)
                    rooms.Add(new((ushort)rooms.Count, mode, index, (ushort)dungeon));
            }
        }
    }

    internal int EntryFee(byte number) => number < _fees.Length ? _fees[number] : 0;
    internal int? HitPoints(int previous,int current,byte group)
    {
        if (current>=previous || !_hitPoints.ContainsKey(current) || !_hitPoints.ContainsKey(previous)) return null;
        return _hitPoints.Where(row=>row.Key>=current && row.Key<previous).Sum(row=>row.Value[group]);
    }

    internal IEnumerable<(NativeWarRoomSlot Slot,byte State)> Rooms(int port, int hour)
    {
        int period = Array.FindLastIndex(_hours, start => start <= hour);
        if (period < 0) period = _hours.Length - 1;
        var channel = _channels[port];
        foreach (var room in channel.Rooms)
        {
            int open = (int)(_counts[period] * (double)channel.Weights[room.Mode]);
            yield return (room, room.Number < open ? (byte)0 : byte.MaxValue);
        }
    }

    internal byte[] List(int port, int hour, IReadOnlyDictionary<ushort,NativeWarRoomView>? occupied = null)
    {
        var rows = Rooms(port,hour).ToDictionary(row=>row.Slot.Index,row=>new NativeWarRoomView(row.Slot,row.State,[]));
        if (occupied != null)
            foreach (var (index,room) in occupied) rows[index]=room;
        using var w = new PacketWriter();
        w.U16(checked((ushort)rows.Count));
        foreach (var view in rows.Values.OrderBy(r=>r.Slot.Index))
        {
            var room = view.Slot;
            w.U16(room.Index);
            w.Byte(0);
            w.Byte(room.Mode);
            w.Byte(room.Number);
            w.Byte(view.State);
            w.U16(room.Dungeon);
            for (int seat = 0; seat < 6; seat++)
            {
                var (state,uid)=view.Seats.Length==0 ? (byte.MaxValue,ushort.MaxValue) : view.Seats[seat];
                w.Byte(state); w.U16(uid);
            }
        }
        return w.ToArray();
    }
}
