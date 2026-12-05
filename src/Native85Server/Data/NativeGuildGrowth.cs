namespace Native85Server.Data;

internal sealed class NativeGuildGrowth
{
    private readonly Dictionary<int,int> _experience = [];
    internal readonly Dictionary<int,int> MasterBooks = [];
    internal int? RequiredExperience(int next) => next is >=1 and <=16 && _experience.TryGetValue(next,out int xp) ? xp : null;
    internal int BookLimit => _experience.TryGetValue(17,out int value) ? value : throw new InvalidDataException("公会经验书缺少最高经验设置。");
    internal int LevelForExperience(long exp)
    {
        for (int i=0;i<17;i++)
            if (_experience.TryGetValue(i+1,out int limit) && exp<limit) return i;
        return 16;
    }
    private readonly List<(int Members, int[] Prices)> _prices = [];
    internal readonly Dictionary<int, (int Fund, int WarPoints, int Materials, int Slots)> CargoUpgrades = [];
    internal int CreateCost { get; }

    internal NativeGuildGrowth(NativePvfArchive archive)
    {
        const string path = "etc/guild.etc";
        var tokens = archive.Tokens(path);
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type != 5) continue;
            string? tag = tokens[i].Text;
            if (tag is not ("[guild create cost]" or "[guild levelup cost]" or "[guild levelup price]" or "[guild exp book]" or "[guild storage upgrade info]")) continue;
            var values = tokens.Skip(i + 1).TakeWhile(t => t.Type != 5).Select(t => t.ScanInt(path)).ToArray();
            i += values.Length;
            int width = tag switch { "[guild create cost]" => 1, "[guild levelup cost]" => 3, "[guild exp book]" => 2,
                "[guild storage upgrade info]" => 5, _ => 18 };
            if (values.Length % width != 0 || values.Any(v => v < 0)) throw new InvalidDataException(path + " " + tag);
            if (tag == "[guild create cost]")
            {
                if (values.Length != 1) throw new InvalidDataException(path + " " + tag);
                CreateCost = values[0];
            }
            else if (tag == "[guild storage upgrade info]")
            {
                foreach (var row in values.Chunk(width))
                {
                    if (row[0] < 1 || row[4] < 1 || (long)row[0] + row[4] > 120) throw new InvalidDataException(path + " " + tag);
                    CargoUpgrades.TryAdd(row[0], (row[1],row[2],row[3],row[4]));
                }
            }
            else if (tag == "[guild exp book]")
            {
                foreach (var row in values.Chunk(2)) MasterBooks.TryAdd(row[0],row[1]);
            }
            else if (tag == "[guild levelup cost]")
            {
                foreach (var row in values.Chunk(width))
                {
                    if (row[0] > 17) break;
                    if (row[0] == 0) throw new InvalidDataException(path + " " + tag);
                    _experience[row[0]] = row[1];
                }
            }
            else
            {
                foreach (var row in values.Chunk(width))
                    _prices.Add((row[0], row[1..].Select(v => checked(10000 * v)).ToArray()));
            }
        }
    }

    internal bool TryLevelUp(int next, int members, out int cost, out int experience)
    {
        cost = 0;
        if (!_experience.TryGetValue(next, out experience) || _prices.Count == 0) return false;
        int index = _prices.FindLastIndex(row => row.Members <= members);
        cost = _prices[Math.Max(0, index)].Prices[next];
        return true;
    }
}

internal sealed partial class LocalStore
{
    private static (byte Error, byte Level) BuyGuildSkill(Microsoft.Data.Sqlite.SqliteConnection db,
        Microsoft.Data.Sqlite.SqliteTransaction tx, LocalCharacter role, Native85Server.Protocol.SkillBuyEntry entry,
        NativeSkillLearning rules)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT m.guild_id,m.grade,COALESCE(f.level,1),COALESCE(f.fund,0),COALESCE(p.skill_points,0),
                   (SELECT count(*) FROM native_guild_skill WHERE guild_id=m.guild_id),
                   COALESCE((SELECT level FROM native_guild_skill WHERE guild_id=m.guild_id AND skill_id=$skill),0)
            FROM native_guild_roles m LEFT JOIN native_guild_finance f ON f.guild_id=m.guild_id
            LEFT JOIN native_guild_progress p ON p.guild_id=m.guild_id WHERE m.character_id=$role
            """;
        cmd.Parameters.AddWithValue("$role",role.Id);
        cmd.Parameters.AddWithValue("$skill",entry.Id);
        int guild, guildLevel, fund, points, next;
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read() || row.GetInt32(1) is not (1 or 2)) return (21,0);
            if (row.GetInt32(5) > 15) return (22,0);
            guild = row.GetInt32(0); guildLevel = row.GetInt32(2); fund = row.GetInt32(3);
            points = row.GetInt32(4); next = row.GetInt32(6) + 1;
        }
        if (next > rules.GrowthMaximum(role.FirstGrowType, role.SecondGrowType) || next > byte.MaxValue) return (18,0);
        int Cost(int[] values) => next <= values.Length ? values[next-1] :
            values.Length != 0 && next <= rules.MaximumLevel ? values[^1] : -1;
        int gold = Cost(rules.GuildGoldCosts), gsp = Cost(rules.GuildPointCosts);
        if (gold < 0 || gold > fund) return (91,0);
        if (gsp < 0 || gsp > points) return (22,0);
        if (guildLevel < rules.GuildLevel + (long)(next-1) * rules.GuildLevelInterval) return (92,0);
        cmd.Parameters.AddWithValue("$guild",guild); cmd.Parameters.AddWithValue("$next",next);
        cmd.Parameters.AddWithValue("$gold",gold); cmd.Parameters.AddWithValue("$gsp",gsp);
        cmd.CommandText = """
            UPDATE native_guild_finance SET fund=fund-$gold WHERE guild_id=$guild;
            UPDATE native_guild_progress SET skill_points=skill_points-$gsp WHERE guild_id=$guild;
            INSERT INTO native_guild_skill VALUES($guild,$skill,$next)
              ON CONFLICT(guild_id,skill_id) DO UPDATE SET level=excluded.level
            """;
        cmd.ExecuteNonQuery();
        return (0,checked((byte)next));
    }
    private static (byte Error,int Value) ApplyGuildBook(Microsoft.Data.Sqlite.SqliteConnection db,
        Microsoft.Data.Sqlite.SqliteTransaction tx,LoadedCharacter role,NativeItemDefinition item,NativeGuildGrowth rules)
    {
        using var cmd=db.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="""
            SELECT g.id,g.master,COALESCE(f.level,1),COALESCE(p.experience,0)
            FROM native_guild_member m JOIN native_guild g ON g.id=m.guild_id
            LEFT JOIN native_guild_finance f ON f.guild_id=g.id LEFT JOIN native_guild_progress p ON p.guild_id=g.id
            WHERE m.character_id=$role
            """;
        cmd.Parameters.AddWithValue("$role",role.Character.Id);
        bool masterOnly=item.Id==690000220;
        int guild,level; long experience;
        using(var r=cmd.ExecuteReader())
        {
            if(!r.Read()) return (masterOnly ? (byte)219 : (byte)64,0);
            if(masterOnly && r.GetInt32(1)!=role.Character.Id) return (219,0);
            guild=r.GetInt32(0); level=r.GetInt32(2); experience=r.GetInt64(3);
        }
        if(rules.RequiredExperience(level+1) is not int next || experience>=next) return (210,0);
        int value=masterOnly ? rules.MasterBooks.GetValueOrDefault(item.Id) : item.GuildPowerPrice;
        if(value<=0) return (17,0);
        // Older local saves created a level-one guild with zero experience. Let it earn
        // the missing experience without lowering its saved level or charging a failed book.
        if(rules.LevelForExperience(experience)>level) return (210,0);
        long updated=Math.Max(experience,Math.Min(experience+value,rules.BookLimit));
        cmd.CommandText="""
            INSERT INTO native_guild_progress(guild_id,experience) VALUES($guild,$updated)
            ON CONFLICT(guild_id) DO UPDATE SET experience=excluded.experience
            """;
        cmd.Parameters.AddWithValue("$guild",guild); cmd.Parameters.AddWithValue("$updated",updated);
        cmd.ExecuteNonQuery();
        return (0,value);
    }
    internal byte LevelUpGuild(int character, NativeGuildGrowth rules)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$role", character);
            cmd.CommandText = """
                SELECT g.id,me.grade,COALESCE(f.level,1),COALESCE(f.fund,0),COALESCE(p.experience,0),
                    (SELECT count(*) FROM native_guild_member m JOIN characters c ON c.id=m.character_id WHERE m.guild_id=g.id AND c.slot>=0)
                FROM native_guild_roles me JOIN native_guild g ON me.guild_id=g.id
                LEFT JOIN native_guild_finance f ON f.guild_id=g.id
                LEFT JOIN native_guild_progress p ON p.guild_id=g.id WHERE me.character_id=$role
                """;
            int guild, level, fund, experience, members;
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read()) return 34;
                if (r.GetInt32(1) is not (1 or 2)) return 83;
                guild = r.GetInt32(0); level = r.GetInt32(2); fund = r.GetInt32(3);
                experience = r.GetInt32(4); members = r.GetInt32(5);
            }
            if (level >= 16) return 37;
            if (!rules.TryLevelUp(level + 1, members, out int price, out int needed)) return 34;
            if (fund < price) return 22;
            if (experience < needed) return 84;
            cmd.Parameters.AddWithValue("$guild", guild);
            cmd.Parameters.AddWithValue("$cost", price);
            cmd.CommandText = """
                INSERT INTO native_guild_finance(guild_id) VALUES($guild) ON CONFLICT DO NOTHING;
                UPDATE native_guild_finance SET fund=fund-$cost,level=level+1 WHERE guild_id=$guild;
                INSERT INTO native_guild_progress(guild_id,skill_points) VALUES($guild,1)
                    ON CONFLICT(guild_id) DO UPDATE SET skill_points=skill_points+1
                """;
            cmd.ExecuteNonQuery();
            tx.Commit();
            return 0;
        }
    }
}
