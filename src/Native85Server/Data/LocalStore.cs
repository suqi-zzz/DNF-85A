using Microsoft.Data.Sqlite;
using System.Text;
using System.Text.Json;

namespace Native85Server.Data;

internal sealed record LocalAccount(int Id, string Login, byte Age, byte Sex, byte SlotLimit,
    long CreatedUtc);
internal sealed record LocalCharacter(int Id, int AccountId, int Slot, byte[] Name, byte Job, byte GrowType, byte Level)
{
    internal IReadOnlyList<StartingItem> EquipmentView { get; init; } = [];
    internal int FirstGrowType => unchecked((sbyte)(GrowType << 4)) >> 4;
    internal int SecondGrowType => unchecked((sbyte)(GrowType * 2)) >> 5;
}
internal sealed record ItemGrant(int Slot, int ItemId, int Count);
internal sealed record TutorialFlagUpdate(WorldState State, bool Changed, IReadOnlyList<ItemGrant>? RewardItems = null);

/// <summary>New native85-local-v1 database; never opens or migrates the A21 DB.</summary>
internal sealed partial class LocalStore
{
    private readonly string _connection;
    private readonly NativePvfHistory _pvfHistory;
    private readonly object _gate = new();
    internal NativeMonsterRewardTable MonsterRewards { get; }
    internal LocalStore(string path)
    {
        _pvfHistory = new(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "Pvf", "History"));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connection = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString();
        using var db = Open();
        using var migration = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = migration;
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='monster_reward_ref'";
        bool hasMonsterRewardTable = Convert.ToInt32(command.ExecuteScalar()) == 1;
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'";
        if (Convert.ToInt32(command.ExecuteScalar()) > 0)
        {
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='native_metadata'";
            if (Convert.ToInt32(command.ExecuteScalar()) != 1)
                throw new InvalidDataException("拒绝打开其他版本数据库；不会迁用 A21 数据。");
            command.CommandText = "SELECT baseline FROM native_metadata WHERE id=1";
            if (!Equals(command.ExecuteScalar(), "native85-local-v1"))
                throw new InvalidDataException("本地数据库基线不匹配。");
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='native_realm'";
            if (Convert.ToInt32(command.ExecuteScalar()) != 0)
            {
                command.CommandText = "SELECT server_group,group_name FROM native_realm WHERE id=1";
                using var realm = command.ExecuteReader();
                if (!realm.Read() || realm.GetInt32(0) != ChannelCatalog.ActiveServerGroup || realm.GetString(1) != "siroco")
                    throw new InvalidDataException("角色库大区归属不符，拒绝迁移或跨大区读取。");
            }
        }
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS native_metadata(id INTEGER PRIMARY KEY CHECK(id=1), baseline TEXT NOT NULL);
            INSERT OR IGNORE INTO native_metadata(id,baseline) VALUES(1,'native85-local-v1');
            CREATE TABLE IF NOT EXISTS native_realm(id INTEGER PRIMARY KEY CHECK(id=1), server_group INTEGER NOT NULL,
              group_name TEXT NOT NULL);
            INSERT OR IGNORE INTO native_realm(id,server_group,group_name) VALUES(1,3,'siroco');
            CREATE TABLE IF NOT EXISTS accounts(id INTEGER PRIMARY KEY AUTOINCREMENT, login TEXT NOT NULL UNIQUE,
              age INTEGER NOT NULL, sex INTEGER NOT NULL, slot_limit INTEGER NOT NULL DEFAULT 18,
              created_utc INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS account_game_etc_options(account_id INTEGER PRIMARY KEY REFERENCES accounts(id),
              option BLOB NOT NULL CHECK(length(option)=76));
            CREATE TABLE IF NOT EXISTS account_quick_chat_options(account_id INTEGER PRIMARY KEY REFERENCES accounts(id),
              option BLOB NOT NULL CHECK(length(option)=600));
            CREATE TABLE IF NOT EXISTS account_hotkey_options(account_id INTEGER NOT NULL REFERENCES accounts(id),
              key_type INTEGER NOT NULL CHECK(key_type IN (0,1)), option BLOB NOT NULL,
              PRIMARY KEY(account_id,key_type));
            CREATE TABLE IF NOT EXISTS account_chat_emoticons(account_id INTEGER PRIMARY KEY REFERENCES accounts(id),
              option BLOB NOT NULL CHECK(length(option)=528));
            CREATE TABLE IF NOT EXISTS characters(id INTEGER PRIMARY KEY AUTOINCREMENT,
              account_id INTEGER NOT NULL REFERENCES accounts(id), slot INTEGER NOT NULL, name BLOB NOT NULL UNIQUE,
              job INTEGER NOT NULL, grow_type INTEGER NOT NULL, level INTEGER NOT NULL, start_town INTEGER NOT NULL,
              initial_stats TEXT NOT NULL, created_utc INTEGER NOT NULL, UNIQUE(account_id,slot));
            CREATE TABLE IF NOT EXISTS character_items(id INTEGER PRIMARY KEY AUTOINCREMENT,
              character_id INTEGER NOT NULL REFERENCES characters(id), location TEXT NOT NULL, slot INTEGER NOT NULL,
              item_id INTEGER NOT NULL, count INTEGER NOT NULL, UNIQUE(character_id,location,slot));
            CREATE TABLE IF NOT EXISTS character_deletions(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
              original_slot INTEGER NOT NULL, deleted_utc INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS character_world_state(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
              format TEXT NOT NULL, document TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS character_options(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
              option BLOB NOT NULL CHECK(length(option)=512));
            CREATE TABLE IF NOT EXISTS character_tutorial_rewards(character_id INTEGER NOT NULL REFERENCES characters(id),
              flag INTEGER NOT NULL, granted_utc INTEGER NOT NULL, PRIMARY KEY(character_id,flag));
            CREATE TABLE IF NOT EXISTS native_dungeon_rounds(run_id TEXT PRIMARY KEY, dungeon_id INTEGER NOT NULL,
              pvf_hash TEXT NOT NULL, preparation_hash TEXT NOT NULL, revision INTEGER NOT NULL CHECK(revision>=0),
              format TEXT NOT NULL, document TEXT NOT NULL, settled INTEGER NOT NULL DEFAULT 0 CHECK(settled IN (0,1)),
              created_utc INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS native_dungeon_round_members(run_id TEXT NOT NULL REFERENCES native_dungeon_rounds(run_id),
              seat INTEGER NOT NULL CHECK(seat>=0 AND seat<4), character_id INTEGER NOT NULL REFERENCES characters(id),
              account_id INTEGER NOT NULL REFERENCES accounts(id), PRIMARY KEY(run_id,seat), UNIQUE(run_id,character_id));
            CREATE TABLE IF NOT EXISTS native_dungeon_reward_receipts(run_id TEXT NOT NULL, character_id INTEGER NOT NULL,
              document TEXT NOT NULL, created_utc INTEGER NOT NULL, PRIMARY KEY(run_id,character_id),
              FOREIGN KEY(run_id,character_id) REFERENCES native_dungeon_round_members(run_id,character_id));
            """;
        command.ExecuteNonQuery();
        CreateMailSchema(db, migration);
        InitializeCeraSchema(db, migration);
        NativeMonsterRewardTable.CreateLocalTable(db, migration, seedA21Values: !hasMonsterRewardTable);
        MonsterRewards = NativeMonsterRewardTable.LoadSqlite(db, migration);
        command.CommandText = "SELECT server_group,group_name FROM native_realm WHERE id=1";
        using (var realm = command.ExecuteReader())
            if (!realm.Read() || realm.GetInt32(0) != ChannelCatalog.ActiveServerGroup || realm.GetString(1) != "siroco")
                throw new InvalidDataException("角色库大区归属不符，拒绝跨大区读取。");
        // The first native85-local-v1 build did not persist account creation
        // time. Extend that same schema in place instead of silently using
        // the current select time for Inter_LoadEtc::getRegTime().
        command.CommandText = "PRAGMA table_info(accounts)";
        var accountColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var columns = command.ExecuteReader())
        {
            while (columns.Read()) accountColumns.Add(columns.GetString(1));
        }
        if (!accountColumns.Contains("created_utc"))
        {
            command.CommandText = "ALTER TABLE accounts ADD COLUMN created_utc INTEGER NOT NULL DEFAULT 0";
            command.ExecuteNonQuery();
            command.CommandText = """
                UPDATE accounts
                   SET created_utc = COALESCE(
                       (SELECT MIN(created_utc) FROM characters WHERE characters.account_id = accounts.id),
                       $now)
                 WHERE created_utc = 0
                """;
            command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            command.ExecuteNonQuery();
            command.Parameters.Clear();
        }
        command.CommandText = "SELECT baseline FROM native_metadata WHERE id=1";
        if (!Equals(command.ExecuteScalar(), "native85-local-v1")) throw new InvalidDataException("不是独立 85A 本地数据库。");
        migration.Commit();
    }
    private SqliteConnection Open() { var db = new SqliteConnection(_connection); db.Open(); return db; }
    internal LocalAccount Login(string login, byte age, byte sex)
    {
        lock (_gate)
        {
            using var db = Open(); using var command = db.CreateCommand();
            // AUTOINCREMENT can advance even when SQLite ignores a conflicting insert.
            command.CommandText = """
                INSERT INTO accounts(login,age,sex,created_utc)
                SELECT $login,$age,$sex,$created
                WHERE NOT EXISTS (SELECT 1 FROM accounts WHERE login=$login)
                """;
            command.Parameters.AddWithValue("$login", login); command.Parameters.AddWithValue("$age", age); command.Parameters.AddWithValue("$sex", sex);
            command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            command.ExecuteNonQuery();
            command.CommandText = "SELECT id,login,age,sex,slot_limit,created_utc FROM accounts WHERE login=$login";
            using var reader = command.ExecuteReader();
            if (!reader.Read()) throw new InvalidDataException("本地账号绑定失败。");
            if (reader.GetValue(5) is not long created || created <= 0)
                throw new InvalidDataException("本地账号缺少合法注册时间。");
            return new LocalAccount(reader.GetInt32(0), reader.GetString(1), reader.GetByte(2), reader.GetByte(3), reader.GetByte(4), created);
        }
    }
    internal IReadOnlyList<LocalCharacter> Characters(int accountId)
    {
        using var db = Open(); using var command = db.CreateCommand();
        command.CommandText = """
            SELECT c.id,c.account_id,c.slot,c.name,c.job,c.grow_type,c.level,i.slot,i.item_id
            FROM characters c LEFT JOIN character_items i
              ON i.character_id=c.id AND i.location='equipment' AND i.slot BETWEEN 0 AND 12
            WHERE c.account_id=$id AND c.slot>=0 ORDER BY c.slot,i.slot
            """;
        command.Parameters.AddWithValue("$id", accountId);
        var result = new List<LocalCharacter>();
        List<StartingItem>? appearance = null;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            int characterId = reader.GetInt32(0);
            if (appearance == null || result[^1].Id != characterId)
            {
                appearance = [];
                result.Add(new LocalCharacter(characterId, reader.GetInt32(1), reader.GetInt32(2),
                    (byte[])reader[3], reader.GetByte(4), reader.GetByte(5), reader.GetByte(6)) { EquipmentView = appearance });
            }
            if (!reader.IsDBNull(7)) appearance.Add(new StartingItem("equipment", reader.GetInt32(7), reader.GetInt32(8)));
        }
        return result;
    }
    internal TutorialFlagUpdate SetTutorialFlag(int accountId, int characterId, uint flag,
        NativeTutorialRewards? rewards = null, byte reward = 0, bool recoverReward = false)
    {
        if (flag > 77) throw new InvalidDataException("Native tutorial flags are limited to 0..77.");
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT format,document FROM character_world_state WHERE character_id=$id AND EXISTS (SELECT 1 FROM characters WHERE id=$id AND account_id=$account AND slot>=0)";
            command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$account", accountId);
            WorldState state;
            using (var row = command.ExecuteReader())
            {
                if (!row.Read()) throw new InvalidDataException("Tutorial flag owner or world-state record is invalid.");
                state = ReadWorldState(row, characterId, accountId);
            }
            bool changed = false;
            WorldState updated;
            if (flag == 77)
            {
                byte[] bits = (byte[])state.EscaladeTutorialFlags.Clone();
                changed = state.TutorialFlags != uint.MaxValue;
                for (int current = 32; current <= 77; current++)
                {
                    int escaladeFlag = current - 32;
                    int byteIndex = escaladeFlag / 8, bitIndex = escaladeFlag % 8;
                    byte mask = checked((byte)(1 << bitIndex));
                    changed |= (bits[byteIndex] & mask) == 0;
                    bits[byteIndex] |= mask;
                }
                updated = state with
                {
                    TutorialFlags = uint.MaxValue,
                    EscaladeTutorialFlags = bits
                };
            }
            else if (flag <= 31)
            {
                uint mask = 1u << checked((int)flag);
                changed = (state.TutorialFlags & mask) == 0;
                updated = state with { TutorialFlags = state.TutorialFlags | mask };
            }
            else
            {
                int escaladeFlag = checked((int)flag - 32);
                int byteIndex = escaladeFlag / 8, bitIndex = escaladeFlag % 8;
                byte[] bits = (byte[])state.EscaladeTutorialFlags.Clone();
                byte mask = checked((byte)(1 << bitIndex));
                changed = (bits[byteIndex] & mask) == 0;
                bits[byteIndex] |= mask;
                updated = state with { EscaladeTutorialFlags = bits };
            }
            IReadOnlyList<ItemGrant>? rewardItems = null;
            if (reward != 0 && flag != 77 && rewards != null && (changed || recoverReward))
            {
                if (recoverReward && changed) throw new InvalidDataException("补发要求奖励教程标志已经真实持久化。");
                command.Parameters.Clear(); command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$flag", flag);
                command.CommandText = "SELECT COUNT(*) FROM character_tutorial_rewards WHERE character_id=$id AND flag=$flag";
                bool granted = Convert.ToInt32(command.ExecuteScalar()) != 0;
                var configured = rewards.ForFlag(flag);
                if (!granted && configured.Count > 0)
                {
                    if (recoverReward && configured.Any(entry => entry.ItemId == 0 ? state.Money != 0 : state.Items.Any(item => item.ItemId == entry.ItemId)))
                        throw new InvalidDataException("已有同种奖励物品且无发放记录，拒绝自动补发。");
                    var grants = new List<ItemGrant>();
                    if (configured.Any(item => item.ItemId == 0))
                    {
                        command.Parameters.Clear(); command.Parameters.AddWithValue("$id", characterId);
                        command.CommandText = "SELECT level FROM characters WHERE id=$id";
                        int level = Convert.ToInt32(command.ExecuteScalar());
                        int requested = checked(configured.Where(item => item.ItemId == 0).Sum(item => item.Count));
                        int added = Math.Min(requested, Math.Max(0, rewards.GoldLimits.AtLevel(level) - updated.Money));
                        if (added < requested) throw new InvalidDataException("教程金币奖励超出原生携带上限；邮件补偿链未完成，本次未发奖且未修改标志。");
                        updated = updated with { Money = checked(updated.Money + added) }; grants.Add(new(0, 0, added));
                    }
                    var inserted = InsertNativeItems(updated, configured.Where(item => item.ItemId != 0).Select(item => (item.ItemId, item.Count)), rewards.Items);
                    updated = inserted.State; grants.AddRange(inserted.Changed); rewardItems = grants;
                    SaveWorldAndItems(db, transaction, characterId, updated);
                    command.Parameters.Clear(); command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$flag", flag);
                    command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                    command.CommandText = "INSERT INTO character_tutorial_rewards(character_id,flag,granted_utc) VALUES($id,$flag,$now)";
                    if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("教程奖励回执写入失败。");
                }
            }
            if (changed && rewardItems == null)
            {
                command.Parameters.Clear();
                command.Transaction = transaction;
                command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
                command.Parameters.AddWithValue("$id", characterId);
                command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(updated));
                if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("Tutorial progress persistence failed.");
            }
            transaction.Commit();
            return new TutorialFlagUpdate(updated, changed, rewardItems);
        }
    }
    internal byte Create(LocalAccount account, byte[] name, CharacterTemplate template)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT COUNT(*) FROM characters WHERE name=$name";
            command.Parameters.AddWithValue("$name", name);
            if (Convert.ToInt32(command.ExecuteScalar()) != 0) return 24;
            command.CommandText = "SELECT slot FROM characters WHERE account_id=$account AND slot>=0";
            command.Parameters.AddWithValue("$account", account.Id);
            var used = new HashSet<int>(); using (var rows = command.ExecuteReader()) while (rows.Read()) used.Add(rows.GetInt32(0));
            int slot = Enumerable.Range(0, account.SlotLimit).FirstOrDefault(x => !used.Contains(x), -1);
            if (slot < 0) return 4;
            command.CommandText = """
                INSERT INTO characters(account_id,slot,name,job,grow_type,level,start_town,initial_stats,created_utc)
                VALUES($account,$slot,$name,$job,0,1,$town,$stats,$time) RETURNING id
                """;
            command.Parameters.AddWithValue("$slot", slot); command.Parameters.AddWithValue("$job", template.Job);
            command.Parameters.AddWithValue("$town", template.StartTown);
            command.Parameters.AddWithValue("$stats", JsonSerializer.Serialize(template.InitialStats));
            command.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (command.ExecuteScalar() is not long characterId || characterId is <= 0 or > int.MaxValue) return 19;
            command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($character,$location,$itemslot,$item,1)";
            command.Parameters.Clear(); command.Parameters.AddWithValue("$character", characterId);
            var location = command.Parameters.Add("$location", SqliteType.Text);
            var itemSlot = command.Parameters.Add("$itemslot", SqliteType.Integer);
            var itemId = command.Parameters.Add("$item", SqliteType.Integer);
            foreach (var item in template.StartingItems)
            {
                location.Value = item.Location; itemSlot.Value = item.Slot; itemId.Value = item.ItemId;
                if (command.ExecuteNonQuery() != 1) return 19;
            }
            transaction.Commit(); return 0;
        }
    }
    internal byte Delete(int accountId, int characterId, byte[] name, DateTimeOffset now)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT slot,name,created_utc FROM characters WHERE id=$id AND account_id=$account AND slot>=0";
            command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$account", accountId);
            int slot; long created;
            using (var row = command.ExecuteReader())
            {
                if (!row.Read() || !((byte[])row[1]).AsSpan().SequenceEqual(name)) return 21;
                slot = row.GetInt32(0); created = row.GetInt64(2);
            }
            // CUser::CheckDeleteCharacTime compares calendar dates, not elapsed
            // 24 hours. The Taiwan host uses UTC+8, also used by Hello().
            if (DateTimeOffset.FromUnixTimeSeconds(created).ToOffset(TimeSpan.FromHours(8)).Date
                == now.ToOffset(TimeSpan.FromHours(8)).Date) return 22;
            // Native DB_DeleteCharac keeps charac_info and its inventory. Keep
            // the name reserved too. A negative internal slot releases the
            // active slot without changing either character identity or items.
            command.CommandText = "INSERT INTO character_deletions(character_id,original_slot,deleted_utc) VALUES($id,$slot,$time)";
            command.Parameters.AddWithValue("$slot", slot); command.Parameters.AddWithValue("$time", now.ToUnixTimeSeconds());
            if (command.ExecuteNonQuery() != 1) return 2;
            command.CommandText = "UPDATE characters SET slot=-id WHERE id=$id AND account_id=$account AND slot>=0";
            if (command.ExecuteNonQuery() != 1) return 21;
            transaction.Commit(); return 0;
        }
    }
    internal static bool ValidName(byte[] name)
    {
        if (name.Length is < 4 or > 18 || name.Any(b => b < 32)) return false;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var encoding = Encoding.GetEncoding(950, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            string text = encoding.GetString(name);
            return text.All(c => char.IsLetterOrDigit(c) || c is '_' or '-') && encoding.GetBytes(text).AsSpan().SequenceEqual(name);
        }
        catch (ArgumentException) { return false; }
    }
}
