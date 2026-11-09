using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDungeonEconomySelfTest
{
    internal static void Run(NativePvfArchive archive, string directory)
    {
        var table = CreateSyntheticReference(directory);
        Check(table.HighestConfiguredLevel == 99 && table.AtLevel(1) == 100 && table.AtLevel(50) == 0
            && table.AtLevel(3) == 0 && table.AtLevel(100) == 10000 && table.AtLevel(199) == 10000 && table.AtLevel(200) == 0,
            "native reference loading preserves configured zero/interior gaps and extends only the missing upper tail");
        bool missingRejected = false;
        try { NativeMonsterRewardTable.LoadSqlite(Path.Combine(directory, "missing-native-reference.db")); }
        catch (FileNotFoundException) { missingRejected = true; }
        Check(missingRejected && !File.Exists(Path.Combine(directory, "missing-native-reference.db")),
            "a missing original base EXP source cannot be created or replaced with an invented table");

        VerifyFormulas(archive, table);
    }

    internal static NativeMonsterRewardTable CreateSyntheticReference(string directory)
    {
        Directory.CreateDirectory(directory); string data = Path.Combine(directory, "synthetic-monster-reward-ref.db");
        // Deliberately synthetic base values verify arithmetic/loading only.
        // This file is never a fallback for an actual runtime reference table.
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = data }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "CREATE TABLE fixture_label(note TEXT); INSERT INTO fixture_label VALUES('ISOLATED SYNTHETIC monster_reward_ref'); CREATE TABLE monster_reward_ref(level INTEGER PRIMARY KEY,exp INTEGER NOT NULL); INSERT INTO monster_reward_ref VALUES(1,100),(2,250),(50,0),(99,10000)";
            command.ExecuteNonQuery();
        }
        return NativeMonsterRewardTable.LoadSqlite(data);
    }

    private static void VerifyFormulas(NativePvfArchive archive, NativeMonsterRewardTable table)
    {
        var economy = NativeDungeonEconomyRules.Load(archive); var dungeon = NativeDungeonCatalog.For(archive).Get(1);
        var rewards = NativeClearRewardRules.Load(archive);
        var context = new NativeClearExpContext(10, 1, 1, 1, 0, 0, false);
        Check(economy.PartyWeight(1) == 1 && economy.PartyWeight(2) == 2 && economy.RankBonus(4) == 0.2f
            && economy.BaseClearExperience(dungeon, table, context) == 600
            && economy.BaseClearExperience(dungeon, table, context with { CharacterLevel = 7 }) == 120
            && economy.BaseClearExperience(dungeon, table, context with { CharacterLevel = 8 }) == 30
            && economy.BaseClearExperience(dungeon, table, context with { CharacterLevel = 8, RiskDungeon = true }) == 600
            && economy.BaseClearExperience(dungeon, table, context with { Members = 2 }) == 600
            && economy.BaseClearExperience(dungeon, table, context with { PartyEventWeight = 0.5f }) == 900
            && economy.BaseClearExperience(dungeon, table, context with { Difficulty = 1 }) == 1020,
            "ordinary clear base EXP uses required reference values, actual PVF weights, native level penalty and per-member truncation");
        var random = new NativeLibcRandom(1);
        var gold = economy.GenerateClearGold(rewards, new(1, 1, 0, 4, 10, 2, 1), random);
        Check(gold.SequenceEqual(new[] { 26 }) && random.NextInt31() == 846930886,
            "source gold calculation preserves integer stages, both multiplier applications and one native libc variance draw");
        bool fourSeatGoldRejected = false;
        try { _ = economy.GenerateClearGold(rewards, new(1, 4, 0, 4, 10, 2, 1), new(1)); }
        catch (InvalidDataException) { fourSeatGoldRejected = true; }
        Check(fourSeatGoldRejected,
            "the native four-seat clear-gold path indexes past its four-entry party-rate array, so the simulator rejects rather than inventing a count-4 rate");
        var reversed = new NativeLibcRandom(1);
        Check(reversed.Range(15, -15) == -5, "native GetRandomRange keeps its inclusive range under reversed endpoint arguments");
        var bounded = new NativeLibcRandom(1);
        Check(bounded.GetRandInt(100) == 86 && bounded.GetRandInt(100) == 15 && bounded.GetRandInt(100) == 35
            && bounded.NextInt31() == 719885386, "positive get_rand_int consumes two libc draws in its ordinary branch");
        var largeBound = new NativeLibcRandom(1);
        Check(largeBound.GetRandInt(int.MaxValue) == 1640212158 && largeBound.NextInt31() == 846930886,
            "small-first uint32 LCG branch matches the independent native vector and consumes only its first libc draw");
        var zeroBound = new NativeLibcRandom(1);
        Check(zeroBound.GetRandInt(-1) == 0 && zeroBound.GetRandInt(0) == 1804289383,
            "negative bounds consume no random value and zero bounds keep the raw native draw");

        var rates = new NativeClearBonusRates(0.5f, 0.1f, 0.002f, 0.001f, 0.2f, 0.1f, 0.2f, 0.3f,
            0.4f, 0.5f, 0.6f, 0.05f, 0.1f, 0.2f, 0.1f, 0.2f, 0.1f, 0.2f, 10, 7, 11, 13, 20);
        var experience = NativeClearExperience.Calculate(1000, 2, rates);
        uint[] components = [525, 50, 500, 1, 300, 100, 50, 50, 50, 7, 1, 100, 150, 100, 50, 100, 100, 0, 50, 100, 0];
        Check(experience.Total == 1908 && experience.BaseAfterDeathPenalty == 500 && experience.EventType == 1
            && experience.Components.SequenceEqual(components),
            "source bonus EXP preserves event precedence, display-only party component and all21 result slots independently of the credited total");
        var minima = new NativeClearBonusRates(0, 0, 0.01f, 0.01f, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        Check(NativeClearExperience.Calculate(0, 1, minima).Total == 2,
            "native nonzero avatar/creature rates keep their one-point minimum even when base EXP is zero");
        Console.WriteLine("PASS 原生经验数据入口、PVF结算倍率/等级惩罚、金币随机公式和21项经验分量；合成参考行未进入运行库");
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native dungeon economy selftest failed: " + operation); }
}
