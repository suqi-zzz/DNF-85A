namespace Native85Server.Data;

internal sealed record SpiralRoute(byte X,byte Y,int Weight,byte Result);
internal sealed record SpiralTrap(SpiralRoute[] Routes,SpiralRoute OrdinaryExit)
{
    internal SpiralRoute Select(int roll)
    {
        foreach(var route in Routes)
        {
            if(roll<route.Weight) return route;
            roll-=route.Weight;
        }
        throw new InvalidDataException("螺旋陷阱抽选超出路线权重。");
    }
}

internal sealed class NativeTimeSpiral
{
    internal const int DungeonId=3900,TrapObject=12577,WeightTotal=1000000;
    private const string Path="etc/global_timespiral.etc";
    private readonly Dictionary<int,SpiralTrap> _sources=[];
    private readonly Dictionary<(int X,int Y),int> _maps=[];
    private readonly HashSet<(int X,int Y)> _terminals=[];
    internal SpiralTrap? At(int map)=>_sources.GetValueOrDefault(map);
    internal int MapAt(int x,int y)=>_maps[(x,y)];
    internal bool IsTerminal(int x,int y)=>_terminals.Contains((x,y));

    internal NativeTimeSpiral(NativePvfArchive archive,NativeDungeonDefinition dungeon,NativeMapCatalog catalog)
    {
        if(dungeon.Mazes.Count!=1) throw new InvalidDataException($"螺旋地下城 {dungeon.Id} 需要一个固定迷宫，实际 {dungeon.Mazes.Count}。");
        var maze=dungeon.Mazes[0];
        if(maze.Starts.Count!=1 || maze.Bosses.Count!=1 || maze.LayeredMaps.Count!=0 || dungeon.MaximumPartyMembers!=1)
            throw new InvalidDataException($"螺旋地下城 {dungeon.Id} 应有单人、单起点、单首领的固定地图。");
        foreach(var (cell,ids) in maze.Maps.Concat(maze.BossMaps))
        {
            if(ids.Length!=1 || !catalog.BelongsToDungeon(ids[0],dungeon.Id) || !_maps.TryAdd(cell,ids[0]))
                throw new InvalidDataException($"螺旋地下城 {dungeon.Id} 在 {cell} 缺少唯一固定房间。");
        }
        if(maze.Grids.Any(c=>c.Value!=0 && !_maps.ContainsKey(c.Key)) || !_maps.ContainsKey(maze.Starts[0]) ||
            !_maps.ContainsKey(maze.Bosses[0]) || _maps.Values.Distinct().Count()!=_maps.Count)
            throw new InvalidDataException($"螺旋地下城 {dungeon.Id} 的固定地图与迷宫格不匹配。");
        _terminals.Add(maze.Bosses[0]);
        var tokens=archive.Tokens(Path);int at=0;
        InvalidDataException Invalid(string expected)=>new($"{Path} 位置 {at} 需要 {expected}。");
        bool Is(string value)=>at<tokens.Count && tokens[at].Type==5 && tokens[at].Text==value;
        void Tag(string value){if(!Is(value))throw Invalid(value);at++;}
        int Number()=>at<tokens.Count && tokens[at].Type is 2 or 3 ? tokens[at++].Integer : throw Invalid("整数");
        Tag("[timespiral trap map list]");
        var maps=new List<int>();
        while(!Is("[/timespiral trap map list]")) maps.Add(Number());
        Tag("[/timespiral trap map list]");
        var positions=_maps.ToDictionary(pair=>pair.Value,pair=>pair.Key);
        foreach(int map in maps)
        {
            Tag("[teleport trap]");
            if(Number()!=map || !positions.TryGetValue(map,out var source))throw Invalid($"陷阱地图 {map}");
            Tag("[move list]");var routes=new List<SpiralRoute>();var targets=new HashSet<(int,int)>();
            long total=0;
            while(!Is("[/move list]"))
            {
                int x=Number(),y=Number(),weight=Number(),result=Number();
                if(x is <0 or >255 || y is <0 or >255 || !_maps.ContainsKey((x,y)) || (x,y)==source || !targets.Add((x,y)) || weight<=0 || result is not (0 or 1))
                    throw Invalid($"地图 {map} 的有效目标和正权重，实际 {x}/{y}/{weight}/{result}");
                routes.Add(new(checked((byte)x),checked((byte)y),weight,(byte)result));total+=weight;
            }
            var normal=routes.Where(r=>r.Result==0).ToArray();
            if(total!=WeightTotal || normal.Length!=1 || Math.Abs(source.X-normal[0].X)+Math.Abs(source.Y-normal[0].Y)!=1 ||
                !_sources.TryAdd(map,new(routes.ToArray(),normal[0]))) throw Invalid($"地图 {map} 的唯一普通出口与总权重 {WeightTotal}");
            _terminals.Add((normal[0].X,normal[0].Y));
            Tag("[/move list]");Tag("[/teleport trap]");
        }
        Tag("[trap buff rate]");var buffs=new HashSet<int>();int chance=0;
        while(!Is("[/trap buff rate]"))
        {
            int id=Number(),weight=Number();if(id<0 || !buffs.Add(id) || weight<=0)throw Invalid("有效的增益选择");
            chance=checked(chance+weight);
        }
        if(chance!=100)throw Invalid("增益总权重 100");Tag("[/trap buff rate]");
        while(at<tokens.Count)
        {
            Tag("[trap buff]");if(!buffs.Remove(Number()))throw Invalid("已声明的增益号");
            if(NativeScriptStrings.ReadText(archive,tokens,ref at,Path).IsEmpty)throw Invalid("增益名称");
            at++;
            while(!Is("[buff time]"))
            {
                if(!Is("[physical attack]") && !Is("[magical attack]") && !Is("[move speed]") && !Is("[attack speed]") && !Is("[cast speed]"))
                    throw Invalid("增益属性");
                at++;Number();
            }
            Tag("[buff time]");if(Number()<=0)throw Invalid("正的增益持续时间");Tag("[/trap buff]");
        }
        if(buffs.Count!=0 || maps.Count==0)throw Invalid("完整的陷阱和增益定义");
    }
    internal void CheckTrapMaps(HashSet<int> validated)
    {
        if(!validated.SetEquals(_sources.Keys))throw new InvalidDataException($"{Path} 的陷阱地图与 MAP 内实际陷阱物件不符。");
    }
}
