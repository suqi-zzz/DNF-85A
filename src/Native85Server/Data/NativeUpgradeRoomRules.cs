namespace Native85Server.Data;

internal sealed record NativeUpgradeRoomRules(int Spectators, int DefaultGold, int GoldLimit, int CubeLimit)
{
    internal const string Path = "event/upgraderoom/upgraderoom.info";

    internal static NativeUpgradeRoomRules? Load(NativePvfArchive archive)
    {
        if (archive.ResolveServerScript(Path) == null) return null;
        var tokens = archive.Tokens(Path);
        int[] Values(string tag)
        {
            int at = NativePvfSections.FindUnique(tokens, Path, tag) + 1;
            return tokens.Skip(at).TakeWhile(t => t.Type != 5).Select(t => t.ScanInt(Path)).ToArray();
        }
        int Positive(string tag)
        {
            var values = Values(tag);
            if (values is not [> 0]) throw new InvalidDataException(Path + " " + tag);
            return values[0];
        }
        var limits = Values("[give item info]");
        if (limits.Length != 4 || limits[0] == limits[2] || limits[1] <= 0 || limits[3] <= 0)
            throw new InvalidDataException(Path);
        var amounts = new Dictionary<int,int> { [limits[0]] = limits[1], [limits[2]] = limits[3] };
        int spectators = Positive("[max spectator]"), gold = Positive("[set default gold]");
        if (!amounts.TryGetValue(0,out int goldLimit) || !amounts.TryGetValue(3037,out int cubes)
            || gold > goldLimit || spectators > ushort.MaxValue) throw new InvalidDataException(Path);
        return new(spectators,gold,goldLimit,cubes);
    }
}
