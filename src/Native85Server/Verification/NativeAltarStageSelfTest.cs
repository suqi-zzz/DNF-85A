using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeAltarStageSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory)
    {
        var rules = new NativeAltarStages(archive);
        if (rules.Stages.Count != 13 || rules.First != 3511) throw new InvalidDataException("Altar stage map order");
        var stage = rules.Stages[rules.First];
        var seen = new HashSet<int>();
        while (seen.Add(stage.Id) && stage.Next != 0)
        {
            if (stage.Maps.Any(m => m == null) || stage.Rewards.Any(r => r.Length == 0))
                throw new InvalidDataException("Altar difficulty definitions");
            stage = rules.Stages[stage.Next];
        }
        if (seen.Count != 13 || !stage.Survival || stage.Next != 0 || stage.SurvivalMaps.Length != 99 ||
            stage.RoundRewards[0] is not { From:1,To:1 } || stage.RoundRewards[0].Items.Single().Count != 2)
            throw new InvalidDataException("Altar survival map and reward pool");
        const string map = "stagemap/advancealtar.stm";
        var tokens = archive.Tokens(map);
        int start = tokens.ToList().FindIndex(t => t.Text == "[stage]") + 1;
        byte[] reordered = NativePvfFixture.ChangeToken(archive,map,tokens[start],3512);
        NativePvfFixture.ChangeToken(archive,map,tokens[start+4],3511,reordered);
        var first = rules.Stages[rules.First];
        string dgn = first.Resource.ToLowerInvariant();
        byte[] remap = NativePvfFixture.ChangeAfter(archive,dgn,"[advance altar map]",2,25082);
        string next = Path.Combine(directory,"stages.pvf");
        NativePvfFixture.Write(archive,next,new Dictionary<string,byte[]> { [map]=reordered,[dgn]=remap });
        using var updated = new NativePvfArchive(next);
        var latest = new NativeAltarStages(updated);
        if (latest.First != 3512 || latest.Stages[3512].Next != 3511 || latest.Stages[3511].Maps[0]?.Id != 25082 ||
            rules.Stages[3511].Maps[0]?.Id != 25081) throw new InvalidDataException("Altar stage PVF replacement");
        Console.WriteLine("PASS twelve three-difficulty altar stages, survival rounds and rewards, PVF reordering and remapping");
    }
}
