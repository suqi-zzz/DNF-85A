namespace Native85Server.Data;

internal sealed class NativePvpArenaMaps
{
    private readonly record struct Map(byte Index, bool Deathmatch, bool Exposed, bool AllowsIndividual);
    private readonly List<Map> _maps = [];
    private readonly int _mapCount;

    internal NativePvpArenaMaps(NativePvfArchive archive)
    {
        const string path = "etc/pvpmapbasicdata.etc";
        var tokens = archive.Tokens(path);
        var order = new List<int>();
        var rows = new List<(bool Deathmatch, bool Exposed)>();
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at].Text == "[pvp map order]")
            {
                while (at + 1 < tokens.Count && tokens[at + 1].Type != 5)
                    order.Add(tokens[++at].ScanInt(path));
            }
            else if (tokens[at].Text == "[pvp map basic data]")
            {
                if (at + 7 >= tokens.Count) throw new InvalidDataException($"决斗地图配置截断：{path}");
                int[] fields = tokens.Skip(at + 1).Take(7).Select(t => t.ScanInt(path)).ToArray();
                rows.Add((fields[3] != 0, fields[5] != 0));
                at += 7;
            }
        }
        var single = new Dictionary<string, int>();
        const string externPath = "data/extern.sd";
        var externs = archive.Tokens(externPath);
        for (int i = 0; i < externs.Count; i++)
        {
            if (externs[i].Text != "[int]") continue;
            while (i + 1 < externs.Count && externs[i+1].Type == 7)
            {
                string key = externs[++i].Text!;
                if (++i >= externs.Count) throw new InvalidDataException($"外部整数表截断：{externPath}");
                single.TryAdd(key, externs[i].ScanInt(externPath));
            }
        }
        var byIndex = new Dictionary<int, int>();
        foreach (int mapId in NativeCharacterInitialData.Index(archive, "map/map.lst").Keys)
        {
            if (mapId is <= 50000 or > 51000) continue;
            _mapCount++;
            int index = order.IndexOf(mapId);
            byIndex[index < 0 ? order.Count : index] = mapId;
        }
        for (int index = 1; index <= _mapCount && index <= 19 && index < rows.Count; index++)
        {
            bool exists = byIndex.TryGetValue(index, out int mapId);
            _maps.Add(new((byte)index, exists && rows[index].Deathmatch, rows[index].Exposed,
                exists && single.GetValueOrDefault($"pvp deathmatch single play {mapId}") == 1));
        }
    }

    internal (byte Map, byte BattleMode)? Draw(ushort matchingMode, Random random)
    {
        byte mode = matchingMode switch { 0 or 3 => 2, 1 => 3, 2 => 1, _ => throw new ArgumentOutOfRangeException(nameof(matchingMode)) };
        if (_mapCount is <= 0 or > byte.MaxValue) return null;
        var eligible = _maps.Where(map => map.Exposed && (!map.Deathmatch ||
            mode != 3 && (mode != 1 || map.AllowsIndividual))).ToArray();
        var ordinary = eligible.Where(map => !map.Deathmatch).ToArray();
        var pool = ordinary.Length == 0 ? eligible : ordinary;
        byte index = pool.Length == 0 ? (byte)random.Next(1, _mapCount + 1) : pool[random.Next(pool.Length)].Index;
        if (_maps.Any(map => map.Index == index && map.Deathmatch))
            mode = mode switch { 1 => 4, 2 => 5, _ => mode };
        return (index, mode);
    }

    internal (bool Deathmatch,bool Individual) Properties(ushort requested)
    {
        var map=_maps.Find(m=>m.Index==requested);
        return (map.Deathmatch,map.AllowsIndividual);
    }

    internal (byte Map, byte BattleMode)? ManualMap(ushort requested, byte mode)
    {
        if (requested == 0 || requested > _mapCount)
        {
            var selected = Draw(0, Random.Shared);
            return selected == null ? null : (selected.Value.Map, mode == 2 ? selected.Value.BattleMode : mode);
        }
        return (checked((byte)requested), mode == 2 && _maps.Any(m => m.Index == requested && m.Deathmatch) ? (byte)5 : mode);
    }
}
