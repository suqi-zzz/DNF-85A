using Microsoft.Data.Sqlite;
using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeMonsterRewardTableSelfTest
{
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "native85.db");
        var firstStore = new LocalStore(path);
        Check(firstStore.MonsterRewards.HighestConfiguredLevel == 100
            && firstStore.MonsterRewards.AtLevel(1) == 30
            && firstStore.MonsterRewards.AtLevel(50) == 1066
            && firstStore.MonsterRewards.AtLevel(100) == 3575
            && firstStore.MonsterRewards.AtLevel(101) == 3575
            && firstStore.MonsterRewards.AtLevel(199) == 3575
            && firstStore.MonsterRewards.AtLevel(0) == 0
            && firstStore.MonsterRewards.AtLevel(200) == 0,
            "Native85 seeds A21 levels 1..100 and applies the 85A upper-tail rule through 199");

        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "UPDATE monster_reward_ref SET exp=1234 WHERE level=100";
            command.ExecuteNonQuery();
        }
        var reopenedStore = new LocalStore(path);
        Check(reopenedStore.MonsterRewards.AtLevel(100) == 1234
            && reopenedStore.MonsterRewards.AtLevel(199) == 1234,
            "existing Native85 reward rows survive restart without being reseeded");

        string sparsePath = Path.Combine(directory, "sparse.db");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = sparsePath }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "CREATE TABLE monster_reward_ref(level INTEGER PRIMARY KEY, exp INTEGER NOT NULL); INSERT INTO monster_reward_ref VALUES(1,30),(3,50)";
            command.ExecuteNonQuery();
        }
        var sparse = NativeMonsterRewardTable.LoadSqlite(sparsePath);
        Check(sparse.HighestConfiguredLevel == 3 && sparse.AtLevel(1) == 30
            && sparse.AtLevel(2) == 0 && sparse.AtLevel(3) == 50
            && sparse.AtLevel(4) == 50 && sparse.AtLevel(199) == 50,
            "85A loading preserves interior gaps and clamps only above the highest configured row");
        Console.WriteLine("PASS Native85 monster_reward_ref A21 seed, persistence, sparse gaps and 85A upper-tail behavior");
    }

    private static void Check(bool condition, string operation)
    {
        if (!condition) throw new InvalidDataException("Native monster reward table selftest failed: " + operation);
    }
}
