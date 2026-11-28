using System.Runtime.CompilerServices;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed class NativeDungeonEntryCounts
{
    private sealed record Entry(int Dungeon, byte Maximum, bool Tracked);
    private static readonly ConditionalWeakTable<NativePvfArchive,NativeDungeonEntryCounts> Catalogs = new();
    private readonly Dictionary<int,Entry> _byId = [];
    private readonly Entry[] _rows;
    internal static NativeDungeonEntryCounts For(NativePvfArchive archive) => Catalogs.GetValue(archive,a => new(a));

    private NativeDungeonEntryCounts(NativePvfArchive archive)
    {
        const string path = "etc/dungeonetc/dungeonincountinfo.etc";
        var tokens = archive.Tokens(path);
        int start = NativePvfSections.FindUnique(tokens,path,"[dungeon incount info]")+1;
        var rows = new List<Entry>();
        var catalog = NativeDungeonCatalog.For(archive);
        int channel=NativePvfSections.FindUnique(tokens,path,"[channel info]")+1;
        var impossible=new List<int>();
        bool dimension=false;
        while(channel<tokens.Count && tokens[channel].Type!=5)
        {
            var token=tokens[channel++];
            if(token.Type==7) dimension=token.Text=="[impossible]";
            else if(dimension) impossible.Add(token.ScanInt(path));
        }
        if(impossible.Count>6 || impossible.Distinct().Count()!=impossible.Count) throw new InvalidDataException(path);
        while (start < tokens.Count && tokens[start].Type != 5)
        {
            if (start+3 >= tokens.Count) throw new InvalidDataException(path);
            int channelType = tokens[start++].ScanInt(path);
            int id = tokens[start++].ScanInt(path);
            int maximum = tokens[start++].ScanInt(path);
            int resetGroup = tokens[start++].ScanInt(path);
            if (id<=0 || maximum is <0 or >127 || rows.Count==255) throw new InvalidDataException(path);
            var dgn=catalog.Index.ContainsKey(id) ? catalog.Get(id) : null;
            int dimensionSlot=impossible.IndexOf(id);
            if(dimensionSlot>=0 && (channelType!=0 || resetGroup!=1 || maximum==0 || dgn==null ||
                !dgn.DeclaredTags.Contains("[dimension dungeon]") || dgn.WorldMapIconFrame!=dimensionSlot))
                throw new InvalidDataException($"异界次数表与地下城图标序号不符：{id}");
            bool tracked = dimensionSlot>=0 || id==122 || dgn?.BloodDungeonType is 1 or 2 || dgn?.GoldenCommerce==true;
            var row = new Entry(id,(byte)maximum,tracked);
            if (!_byId.TryAdd(id,row)) throw new InvalidDataException(path);
            rows.Add(row);
        }
        if (start >= tokens.Count || tokens[start].Text != "[/dungeon incount info]") throw new InvalidDataException(path);
        if(impossible.Any(id=>!_byId.ContainsKey(id))) throw new InvalidDataException(path);
        _rows = rows.ToArray();
    }

    internal int Remaining(WorldState state,int id)
    {
        if (!_byId.TryGetValue(id,out var row) || !row.Tracked) return 0;
        return Math.Clamp(row.Maximum-state.UsedDungeonEntries.GetValueOrDefault(id),0,row.Maximum);
    }

    internal void Write(PacketWriter w,WorldState state)
    {
        w.Byte((byte)_rows.Length);
        foreach (var row in _rows)
        {
            w.I32(row.Dungeon); w.Byte(row.Maximum); w.Byte((byte)Remaining(state,row.Dungeon));
        }
    }
}
