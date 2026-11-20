using Microsoft.Data.Sqlite;

namespace Native85Server.Data;

/// <summary>The native database monster_reward_ref, never a character EXP
/// table or a guessed PVF-derived substitute.</summary>
internal sealed class NativeMonsterRewardTable
{
    // Seed values imported from the requested A21 reference. Runtime lookup,
    // sparse-row handling and upper-tail behavior follow the supplied 85A source.
    private static readonly uint[] A21LevelValues =
    [
        30, 40, 50, 60, 70, 80, 90, 100, 110, 120,
        130, 140, 150, 160, 170, 185, 201, 218, 235, 253,
        271, 290, 310, 330, 351, 372, 394, 417, 440, 464,
        488, 513, 539, 565, 592, 619, 647, 676, 705, 735,
        765, 796, 828, 860, 893, 926, 960, 995, 1030, 1066,
        1102, 1139, 1177, 1215, 1254, 1293, 1333, 1374, 1415, 1457,
        1499, 1542, 1586, 1630, 1675, 1720, 1766, 1813, 1860, 1908,
        1956, 2005, 2055, 2105, 2156, 2207, 2259, 2312, 2365, 2419,
        2473, 2528, 2584, 2640, 2697, 2754, 2812, 2871, 2930, 2990,
        3050, 3111, 3173, 3235, 3298, 3361, 3425, 3490, 3555, 3575
    ];

    private readonly uint[] _values;
    internal int HighestConfiguredLevel { get; }
    private NativeMonsterRewardTable(IEnumerable<(int Level, uint Experience)> rows)
    {
        _values = new uint[201]; var configured = new HashSet<int>(); int highest = 0;
        foreach (var row in rows)
        {
            if (row.Level is < 1 or > 199 || !configured.Add(row.Level))
                throw new InvalidDataException("原生怪物经验表等级无效或重复。");
            _values[row.Level] = row.Experience; highest = Math.Max(highest, row.Level);
        }
        if (highest == 0) throw new InvalidDataException("原生monster_reward_ref没有真实数据，拒绝补造基础经验。");
        HighestConfiguredLevel = highest;
        // Current supplied 85A set_mob_reward preserves explicit values and
        // interior gaps, extending only its unconfigured upper tail.
        for (int level = highest + 1; level < 200; level++) _values[level] = _values[highest];
    }
    internal static NativeMonsterRewardTable LoadSqlite(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("缺少85A原生monster_reward_ref数据源。", path);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = Path.GetFullPath(path), Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        db.Open(); using var command = db.CreateCommand();
        command.CommandText = "SELECT level,exp FROM monster_reward_ref ORDER BY level";
        var rows = new List<(int, uint)>();
        using (var reader = command.ExecuteReader())
            while (reader.Read())
            {
                long value = reader.GetInt64(1);
                if (value < 0 || value > uint.MaxValue) throw new InvalidDataException("原生怪物经验值超出无符号整数范围。");
                rows.Add((reader.GetInt32(0), (uint)value));
            }
        return new(rows);
    }

    internal static void CreateLocalTable(SqliteConnection db, SqliteTransaction migration, bool seedA21Values)
    {
        using var command = db.CreateCommand();
        command.Transaction = migration;
        command.CommandText = "CREATE TABLE IF NOT EXISTS monster_reward_ref(level INTEGER PRIMARY KEY CHECK(level > 0 AND level < 200), exp INTEGER NOT NULL CHECK(exp >= 0 AND exp <= 4294967295))";
        command.ExecuteNonQuery();
        if (!seedA21Values) return;
        command.CommandText = "INSERT INTO monster_reward_ref(level,exp) VALUES($level,$exp)";
        var level = command.Parameters.Add("$level", SqliteType.Integer);
        var exp = command.Parameters.Add("$exp", SqliteType.Integer);
        for (int index = 0; index < A21LevelValues.Length; index++)
        {
            level.Value = index + 1;
            exp.Value = A21LevelValues[index];
            command.ExecuteNonQuery();
        }
    }

    internal static NativeMonsterRewardTable LoadSqlite(SqliteConnection db, SqliteTransaction transaction)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT level,exp FROM monster_reward_ref ORDER BY level";
        var rows = new List<(int, uint)>();
        using (var reader = command.ExecuteReader())
            while (reader.Read())
            {
                long value = reader.GetInt64(1);
                if (value < 0 || value > uint.MaxValue)
                    throw new InvalidDataException("原生怪物经验值超出无符号整数范围。");
                rows.Add((reader.GetInt32(0), (uint)value));
            }
        return new(rows);
    }
    internal uint AtLevel(int level) => level is >= 1 and <= 199 ? _values[level] : 0;
}
