using Microsoft.Data.Sqlite;
using System.Text;
using System.Text.Json;

namespace Native85Server.Data;

internal sealed record LocalAccount(int Id, string Login, byte Age, byte Sex, byte SlotLimit,
    long CreatedUtc)
{
    internal byte SlotEffectCount { get; init; } = SlotLimit;
    internal bool RestingUser { get; init; }
    internal int SchoolId { get; init; }
}
internal readonly record struct EquipmentAppearance(int Slot, int ItemId, byte Attributes, bool Amplified = false,
    uint Expansion = 0, bool FullOverlay = false, byte Forging = 0, int ClearAvatar = 0);
internal sealed record LocalCharacter(int Id, int AccountId, int Slot, byte[] Name, byte Job, byte GrowType, byte Level)
{
    internal IReadOnlyList<EquipmentAppearance> EquipmentView { get; init; } = [];
    internal bool NameRestricted { get; init; }
    internal bool RenamePending { get; init; }
    internal int LinkedCharacter { get; init; }
    internal long MercenaryFinishTime { get; init; }
    internal bool RosterGrowAvatarVisible { get; init; }
    internal int RosterGuildId { get; init; }
    internal int BlacklistPoints { get; init; }
    internal uint BlacklistSince { get; init; }
    internal NativePvpRecord PvpRecord { get; init; }
    internal int GuildExperienceSkillLevel { get; init; }
    internal int ContractSkillLevels { get; init; }
    internal long GrowthContractUntil { get; init; }
    internal long PcRoomUntil {get;init;}
    internal bool PrivateStorePermit {get;init;}
    internal int AdvantageExperience { get; init; }
    internal int InventoryPercent { get; init; }
    internal int FatiguePercent { get; init; }
    internal ushort TotalFatigueLimit(ushort basis)=>checked((ushort)(basis+(long)basis*FatiguePercent/100));
    internal NativePremiumProduct? GrowthContract(NativePvfArchive archive,long now) =>
        GrowthContractUntil>now ? NativeCeraCatalog.For(archive).GrowthContract : null;
    internal IReadOnlyDictionary<string,int>? ContractEquipmentLevels { get; init; }
    internal int FirstGrowType => unchecked((sbyte)(GrowType << 4)) >> 4;
    internal int SecondGrowType => unchecked((sbyte)(GrowType * 2)) >> 5;
}
internal sealed record ItemGrant(int Slot, int ItemId, int Count);
internal sealed record TutorialFlagUpdate(WorldState State, bool Changed, IReadOnlyList<ItemGrant>? RewardItems = null);

/// <summary>New native85-local-v1 database; never opens or migrates the A21 DB.</summary>
internal sealed partial class LocalStore
{
    private readonly string _connection;
    private readonly TimeProvider _clock;
    private readonly NativeChannelSchedule _eventSchedule;
    private readonly NativePvfHistory _pvfHistory;
    private readonly object _gate = new();
    private readonly HashSet<string> _restrictedWords = new(StringComparer.Ordinal);
    private readonly HashSet<string> _mailWords = new(StringComparer.Ordinal);
    internal NativeMonsterRewardTable MonsterRewards { get; }
    private sealed record EventSettings(NativeClearRewardEvents Clear, bool Weekend, bool Unlimited, bool Monster,
        int TableRatio, bool SecretShop, int MaxFatigue, int? School, int? Cera,
        (int First,int Second)? PcDrop,bool PcDrop2);
    internal (bool First,bool Second) PcDropEvents(bool pcRoom)
    {
        var events=_eventSettings;
        return (pcRoom ? events.PcDrop.HasValue : events.PcDrop is (1,0), pcRoom && events.PcDrop2);
    }
    private volatile EventSettings _eventSettings;
    internal NativeClearRewardEvents ClearRewardEvents => _eventSettings.Clear;
    internal bool WeekendFatigueEvent => _eventSettings.Weekend;
    internal bool UnlimitedFatigueEvent => _eventSettings.Unlimited;
    internal bool DungeonMonsterEvent => _eventSettings.Monster;
    internal int MonsterTableRatio => _eventSettings.TableRatio;
    internal bool SecretShopEvent => _eventSettings.SecretShop;
    internal int MaximumFatigueFactor => _eventSettings.MaxFatigue;
    internal int? SchoolMatchParameter => _eventSettings.School;
    private int? CeraBonusRate => _eventSettings.Cera;
    private static EventSettings ReadEventSettings(SqliteConnection db, SqliteTransaction tx, long now)
    {
        int? Param(int id) => LoadEventParameter(db, tx, id, now);
        var cera = Param(17);
        return new(new(Param(16).HasValue,Param(19).HasValue,Param(3) ?? 0,Param(15).HasValue,Param(29).HasValue,Param(8) ?? 0,Param(24) ?? 0),
            Param(87).HasValue,Param(1).HasValue,Param(36).HasValue,Param(7) ?? 1,Param(58).HasValue,
            Param(2) ?? 100,Param(9),cera is > 1000 ? 0 : cera,LoadEventWords(db,tx,22,now),Param(48).HasValue);
    }
    internal LocalStore(string path, TimeProvider? clock = null, NativeChannelSchedule? schedule = null)
    {
        _clock = clock ?? TimeProvider.System;
        string guildRules=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,"cfg","guild_attendance.tbl");
        _guildAttendancePath=File.Exists(guildRules) ? guildRules : Path.Combine(AppContext.BaseDirectory,"cfg","guild_attendance.tbl");
        _eventSchedule = schedule ?? NativeChannelSchedule.Load(Path.GetDirectoryName(Path.GetFullPath(path))!);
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
            CREATE TABLE IF NOT EXISTS allow_proxy_user(m_id INTEGER PRIMARY KEY REFERENCES accounts(id));
            CREATE TABLE IF NOT EXISTS account_cargo(m_id INTEGER PRIMARY KEY REFERENCES accounts(id),
                capacity INTEGER NOT NULL CHECK(capacity BETWEEN 1 AND 56),
                money INTEGER NOT NULL CHECK(money BETWEEN 0 AND 2147483647)) STRICT;
            CREATE TABLE IF NOT EXISTS account_cargo_items(m_id INTEGER NOT NULL REFERENCES account_cargo(m_id),
                slot INTEGER NOT NULL CHECK(slot BETWEEN 0 AND 55), document TEXT NOT NULL, PRIMARY KEY(m_id,slot)) STRICT;
            CREATE TABLE IF NOT EXISTS member_login(m_id INTEGER PRIMARY KEY REFERENCES accounts(id), school_id INTEGER NOT NULL DEFAULT 0) STRICT;
            CREATE TABLE IF NOT EXISTS member_avatar_coin(m_id INTEGER PRIMARY KEY REFERENCES accounts(id),
                avatar_coin INTEGER NOT NULL CHECK(avatar_coin BETWEEN 0 AND 4294967295)) STRICT;
            CREATE TABLE IF NOT EXISTS native_kiri_purchases(account_id INTEGER PRIMARY KEY REFERENCES accounts(id),archive TEXT NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS native_attendance_fatigue(account_id INTEGER PRIMARY KEY REFERENCES accounts(id),
                event_day INTEGER NOT NULL, used INTEGER NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS event_ingame_history(m_id INTEGER NOT NULL REFERENCES accounts(id),
                type INTEGER NOT NULL, history_1 INTEGER NOT NULL, history_2 INTEGER NOT NULL,
                PRIMARY KEY(m_id,type)) STRICT;
            CREATE TABLE IF NOT EXISTS login_common(m_id INTEGER PRIMARY KEY REFERENCES accounts(id),
              inform_notice BLOB NOT NULL CHECK(length(inform_notice)=16)) STRICT;
            CREATE TABLE IF NOT EXISTS member_punish_info(
              m_id INTEGER NOT NULL REFERENCES accounts(id), punish_type INTEGER NOT NULL,
              occ_time INTEGER NOT NULL, punish_value INTEGER NOT NULL,
              apply_flag INTEGER NOT NULL, start_time INTEGER NOT NULL, end_time INTEGER NOT NULL
            ) STRICT;
            CREATE INDEX IF NOT EXISTS member_punish_account ON member_punish_info(m_id);
            CREATE TABLE IF NOT EXISTS gm_manifest(m_id INTEGER PRIMARY KEY REFERENCES accounts(id), level INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS limit_npc_item(item_index INTEGER PRIMARY KEY CHECK(item_index > 0),
              max_count INTEGER NOT NULL CHECK(max_count BETWEEN 0 AND 4294967295),
              sell_count INTEGER NOT NULL CHECK(sell_count BETWEEN 0 AND 4294967295)) STRICT;
            CREATE TABLE IF NOT EXISTS slang_list(slang TEXT PRIMARY KEY NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS native_private_store_goods(
                character_id INTEGER NOT NULL REFERENCES characters(id), slot INTEGER NOT NULL CHECK(slot BETWEEN 0 AND 13),
                price INTEGER NOT NULL CHECK(price>=0), item TEXT NOT NULL, mail_name BLOB NOT NULL, mail_text BLOB NOT NULL,
                PRIMARY KEY(character_id,slot)) STRICT;
            CREATE TABLE IF NOT EXISTS slang_list_name(slang TEXT PRIMARY KEY NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS native_marble_entry(character_id INTEGER PRIMARY KEY REFERENCES characters(id) ON DELETE CASCADE,
                day INTEGER NOT NULL,used INTEGER NOT NULL CHECK(used BETWEEN 0 AND 255)) STRICT;
            CREATE TABLE IF NOT EXISTS limited_shop_manager(
                server_id INTEGER NOT NULL, ipg_no INTEGER NOT NULL, item_no INTEGER NOT NULL, item_cnt INTEGER NOT NULL CHECK(item_cnt BETWEEN 1 AND 65535),
                cera_price INTEGER NOT NULL DEFAULT 0 CHECK(cera_price>=0), gold_price INTEGER NOT NULL DEFAULT 0 CHECK(gold_price>=0),
                avatar_period_type INTEGER NOT NULL DEFAULT 0, total_cnt INTEGER NOT NULL CHECK(total_cnt>=-1),
                sell_cnt INTEGER NOT NULL DEFAULT 0 CHECK(sell_cnt>=0), restrict_no INTEGER NOT NULL DEFAULT 0,
                start_time INTEGER NOT NULL, end_time INTEGER NOT NULL,npc_idx INTEGER NOT NULL DEFAULT 0,
                cond_charac_job INTEGER NOT NULL DEFAULT -1,cond_lev_begin INTEGER NOT NULL DEFAULT 0,cond_lev_end INTEGER NOT NULL DEFAULT 0,
                cond_acc_create_time_begin INTEGER NOT NULL DEFAULT 0,cond_acc_create_time_end INTEGER NOT NULL DEFAULT 0,
                cond_cha_create_time_begin INTEGER NOT NULL DEFAULT 0,cond_cha_create_time_end INTEGER NOT NULL DEFAULT 0,
                status_flag INTEGER NOT NULL DEFAULT 0,PRIMARY KEY(server_id,ipg_no)) STRICT;
            CREATE TABLE IF NOT EXISTS native_fair_pvp_skill(character_id INTEGER PRIMARY KEY REFERENCES characters(id) ON DELETE CASCADE,
                document TEXT NOT NULL CHECK(json_valid(document))) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild(id INTEGER PRIMARY KEY, name BLOB NOT NULL UNIQUE,
                address TEXT NOT NULL, master INTEGER NOT NULL UNIQUE REFERENCES characters(id), created_utc INTEGER NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_departure(character_id INTEGER PRIMARY KEY REFERENCES characters(id) ON DELETE CASCADE,
                guild_id INTEGER NOT NULL, departed_utc INTEGER NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_expired(id INTEGER PRIMARY KEY,name BLOB NOT NULL,address TEXT NOT NULL,
                master INTEGER NOT NULL,created_utc INTEGER NOT NULL,expired_utc INTEGER NOT NULL,level INTEGER NOT NULL,
                fund INTEGER NOT NULL,experience INTEGER NOT NULL,skill_points INTEGER NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS death_tower_best(
                dungeon INTEGER NOT NULL, character_id INTEGER NOT NULL REFERENCES characters(id),
                name BLOB NOT NULL, job INTEGER NOT NULL, growth INTEGER NOT NULL,
                stage INTEGER NOT NULL, elapsed INTEGER NOT NULL,
                PRIMARY KEY(dungeon,character_id)) STRICT;
            CREATE UNIQUE INDEX IF NOT EXISTS native_guild_address ON native_guild(address COLLATE NOCASE) WHERE address<>'';
            CREATE TABLE IF NOT EXISTS native_guild_member(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
                guild_id INTEGER NOT NULL REFERENCES native_guild(id), joined_utc INTEGER NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_grade(character_id INTEGER PRIMARY KEY REFERENCES native_guild_member(character_id) ON DELETE CASCADE,
                grade INTEGER NOT NULL CHECK(grade BETWEEN 0 AND 255 AND grade<>1)) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_member_memo(character_id INTEGER PRIMARY KEY REFERENCES native_guild_member(character_id) ON DELETE CASCADE,
                memo BLOB NOT NULL CHECK(length(memo)<=20)) STRICT;
            CREATE VIEW IF NOT EXISTS native_guild_roles AS
                SELECT m.character_id,m.guild_id,CASE WHEN g.master=m.character_id THEN 1 ELSE COALESCE(r.grade,0) END AS grade
                FROM native_guild_member m JOIN native_guild g ON g.id=m.guild_id LEFT JOIN native_guild_grade r USING(character_id);
            CREATE TABLE IF NOT EXISTS native_guild_application(character_id INTEGER PRIMARY KEY REFERENCES characters(id) ON DELETE CASCADE,
                guild_id INTEGER NOT NULL REFERENCES native_guild(id), memo BLOB NOT NULL, created_utc INTEGER NOT NULL) STRICT;
            CREATE INDEX IF NOT EXISTS native_guild_applications_by_guild ON native_guild_application(guild_id,created_utc);
            CREATE TRIGGER IF NOT EXISTS native_guild_clear_application AFTER INSERT ON native_guild_member
                BEGIN DELETE FROM native_guild_application WHERE character_id=NEW.character_id; END;
            CREATE TABLE IF NOT EXISTS member_relations(
                upper_id INTEGER NOT NULL REFERENCES characters(id) ON DELETE CASCADE,
                lower_id INTEGER PRIMARY KEY REFERENCES characters(id) ON DELETE CASCADE,
                lower_level INTEGER NOT NULL CHECK(lower_level BETWEEN 1 AND 255),
                experience INTEGER NOT NULL DEFAULT 0 CHECK(experience>=0),
                joined_utc INTEGER NOT NULL,
                UNIQUE(upper_id,lower_id)) STRICT;
            CREATE INDEX IF NOT EXISTS idx_member_relations_upper ON member_relations(upper_id,lower_id);
            CREATE TABLE IF NOT EXISTS member_relation_dates(
                character_id INTEGER PRIMARY KEY REFERENCES characters(id) ON DELETE CASCADE,
                joined INTEGER NOT NULL DEFAULT 0,
                departed INTEGER NOT NULL DEFAULT 0) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_finance(guild_id INTEGER PRIMARY KEY REFERENCES native_guild(id),
                fund INTEGER NOT NULL DEFAULT 0 CHECK(fund>=0), level INTEGER NOT NULL DEFAULT 1) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_agit(guild_id INTEGER PRIMARY KEY REFERENCES native_guild(id) ON DELETE CASCADE,
                level INTEGER NOT NULL CHECK(level>0), capacity INTEGER NOT NULL CHECK(capacity BETWEEN 1 AND 120)) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_war_points(guild_id INTEGER PRIMARY KEY REFERENCES native_guild(id) ON DELETE CASCADE,
                points INTEGER NOT NULL CHECK(points BETWEEN 0 AND 4294967295)) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_cargo(guild_id INTEGER NOT NULL REFERENCES native_guild_agit(guild_id) ON DELETE CASCADE,
                slot INTEGER NOT NULL CHECK(slot BETWEEN 0 AND 119), record BLOB NOT NULL CHECK(length(record)=53),
                PRIMARY KEY(guild_id,slot)) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_cargo_log(id INTEGER PRIMARY KEY,
                guild_id INTEGER NOT NULL REFERENCES native_guild_agit(guild_id) ON DELETE CASCADE,
                created INTEGER NOT NULL, behavior INTEGER NOT NULL, name BLOB NOT NULL,
                item INTEGER NOT NULL, quantity INTEGER NOT NULL, options BLOB NOT NULL CHECK(length(options)=14)) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_progress(guild_id INTEGER PRIMARY KEY REFERENCES native_guild(id),
                experience INTEGER NOT NULL DEFAULT 0 CHECK(experience>=0), skill_points INTEGER NOT NULL DEFAULT 0 CHECK(skill_points>=0)) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_profile(guild_id INTEGER PRIMARY KEY REFERENCES native_guild(id) ON DELETE CASCADE,
                guild_points INTEGER NOT NULL DEFAULT 0, rank INTEGER NOT NULL DEFAULT 0 CHECK(rank BETWEEN 0 AND 255),
                message BLOB NOT NULL DEFAULT X'' CHECK(length(message)<=100),
                power_side INTEGER NOT NULL DEFAULT 0 CHECK(power_side BETWEEN 0 AND 255),
                power_join_count INTEGER NOT NULL DEFAULT 0 CHECK(power_join_count BETWEEN 0 AND 255)) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_skill(guild_id INTEGER NOT NULL REFERENCES native_guild(id) ON DELETE CASCADE,
                skill_id INTEGER NOT NULL, level INTEGER NOT NULL CHECK(level BETWEEN 1 AND 255),
                PRIMARY KEY(guild_id,skill_id)) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_attendance(guild_id INTEGER NOT NULL REFERENCES native_guild(id) ON DELETE CASCADE,
                character_id INTEGER NOT NULL, day INTEGER NOT NULL, PRIMARY KEY(guild_id,day,character_id)) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_last_play(character_id INTEGER PRIMARY KEY REFERENCES native_guild_member(character_id) ON DELETE CASCADE,
                logout_utc INTEGER NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS native_guild_memo(id INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id INTEGER NOT NULL REFERENCES native_guild(id), author INTEGER NOT NULL REFERENCES characters(id),
                name BLOB NOT NULL, job INTEGER NOT NULL, text BLOB NOT NULL, created_utc INTEGER NOT NULL) STRICT;
            CREATE INDEX IF NOT EXISTS idx_native_guild_memo ON native_guild_memo(guild_id,id);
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
            CREATE TABLE IF NOT EXISTS creature_item_ids(ui_id INTEGER PRIMARY KEY AUTOINCREMENT,
                charac_no INTEGER NOT NULL REFERENCES characters(id)) STRICT;
            CREATE TABLE IF NOT EXISTS avatar_item_ids(ui_id INTEGER PRIMARY KEY AUTOINCREMENT,
                character_id INTEGER NOT NULL REFERENCES characters(id)) STRICT;
            CREATE TABLE IF NOT EXISTS character_deletions(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
              original_slot INTEGER NOT NULL, deleted_utc INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS character_pending_rename(character_id INTEGER PRIMARY KEY REFERENCES characters(id));
            CREATE TABLE IF NOT EXISTS character_links(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
                partner INTEGER NOT NULL UNIQUE REFERENCES characters(id), CHECK(character_id<>partner));
            CREATE TABLE IF NOT EXISTS character_striker(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
                partner INTEGER NOT NULL REFERENCES characters(id), skill INTEGER NOT NULL, CHECK(character_id<>partner));
            CREATE TABLE IF NOT EXISTS native_pvp_buddies(first_id INTEGER NOT NULL REFERENCES characters(id) ON DELETE CASCADE,
                second_id INTEGER NOT NULL REFERENCES characters(id) ON DELETE CASCADE, CHECK(first_id<second_id), PRIMARY KEY(first_id,second_id)) STRICT;
            CREATE INDEX IF NOT EXISTS idx_pvp_buddy_second ON native_pvp_buddies(second_id);
            CREATE TABLE IF NOT EXISTS charac_friends(charac_no INTEGER NOT NULL REFERENCES characters(id),
              friend_no INTEGER NOT NULL REFERENCES characters(id), PRIMARY KEY(charac_no,friend_no),
              CHECK(charac_no<>friend_no)) STRICT;
            CREATE INDEX IF NOT EXISTS idx_charac_friends_target ON charac_friends(friend_no);
            CREATE TABLE IF NOT EXISTS character_world_state(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
              format TEXT NOT NULL, document TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS charac_tower_despair_apc(charac_no INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS character_pvp_result(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
              result BLOB NOT NULL CHECK(length(result)=132)) STRICT;
            CREATE TABLE IF NOT EXISTS integrated_match_pvp_score_0828(
              charac_no INTEGER PRIMARY KEY REFERENCES characters(id),
              one_on_one_wins INTEGER NOT NULL DEFAULT 0 CHECK(one_on_one_wins BETWEEN 0 AND 4294967295),
              one_on_one_current_streak INTEGER NOT NULL DEFAULT 0 CHECK(one_on_one_current_streak BETWEEN 0 AND 4294967295),
              one_on_one_max_streak INTEGER NOT NULL DEFAULT 0 CHECK(one_on_one_max_streak BETWEEN 0 AND 4294967295),
              one_on_one_perfect_wins INTEGER NOT NULL DEFAULT 0 CHECK(one_on_one_perfect_wins BETWEEN 0 AND 4294967295),
              leader_battle_wins INTEGER NOT NULL DEFAULT 0 CHECK(leader_battle_wins BETWEEN 0 AND 4294967295),
              leader_battle_kills INTEGER NOT NULL DEFAULT 0 CHECK(leader_battle_kills BETWEEN 0 AND 4294967295),
              leader_battle_double_kills INTEGER NOT NULL DEFAULT 0 CHECK(leader_battle_double_kills BETWEEN 0 AND 4294967295),
              team_battle_wins INTEGER NOT NULL DEFAULT 0 CHECK(team_battle_wins BETWEEN 0 AND 4294967295),
              team_battle_kills INTEGER NOT NULL DEFAULT 0 CHECK(team_battle_kills BETWEEN 0 AND 4294967295),
              team_battle_double_kills INTEGER NOT NULL DEFAULT 0 CHECK(team_battle_double_kills BETWEEN 0 AND 4294967295),
              individual_battle_wins INTEGER NOT NULL DEFAULT 0 CHECK(individual_battle_wins BETWEEN 0 AND 4294967295),
              individual_battle_kills INTEGER NOT NULL DEFAULT 0 CHECK(individual_battle_kills BETWEEN 0 AND 4294967295),
              individual_battle_multi_kills INTEGER NOT NULL DEFAULT 0 CHECK(individual_battle_multi_kills BETWEEN 0 AND 4294967295),
              legacy_accumulated_wins INTEGER NOT NULL DEFAULT 0 CHECK(legacy_accumulated_wins BETWEEN 0 AND 4294967295)) STRICT;
            CREATE TABLE IF NOT EXISTS character_options(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
              option BLOB NOT NULL CHECK(length(option)=512));
            CREATE TABLE IF NOT EXISTS character_inform_notice(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
              flags BLOB NOT NULL CHECK(length(flags)=16)) STRICT;
            CREATE TABLE IF NOT EXISTS charac_link_bonus(charac_no INTEGER PRIMARY KEY REFERENCES characters(id),
              mercenary_start_time INTEGER NOT NULL DEFAULT 0, mercenary_finish_time INTEGER NOT NULL DEFAULT 0,
              mercenary_area INTEGER NOT NULL DEFAULT -1, mercenary_period INTEGER NOT NULL DEFAULT -1) STRICT;
            CREATE TABLE IF NOT EXISTS native_mercenary_snapshot(
              charac_no INTEGER PRIMARY KEY REFERENCES characters(id), pvf_hash TEXT NOT NULL,
              level INTEGER NOT NULL, avatar INTEGER NOT NULL) STRICT;
            CREATE TABLE IF NOT EXISTS character_view_options(character_id INTEGER PRIMARY KEY REFERENCES characters(id),
              grow_avatar_visible INTEGER NOT NULL CHECK(grow_avatar_visible IN (0,1)));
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
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='trigger' AND name='native_default_account_gm'";
        if (command.ExecuteScalar() == null)
        {
            // Install once so an operator's later change or revocation survives restarts.
            command.CommandText = """
                CREATE TRIGGER native_default_account_gm AFTER INSERT ON accounts WHEN NEW.login='codex85'
                BEGIN
                    INSERT INTO gm_manifest(m_id,level) VALUES(NEW.id,1);
                END;
                INSERT INTO gm_manifest(m_id,level) SELECT id,1 FROM accounts WHERE login='codex85'
                ON CONFLICT(m_id) DO NOTHING;
                """;
            command.ExecuteNonQuery();
        }
        CreateMailSchema(db, migration);
        CreateAuctionSchema(db, migration);
        command.CommandText = "SELECT CAST(slang AS BLOB),1 FROM slang_list UNION ALL SELECT CAST(slang AS BLOB),0 FROM slang_list_name";
        using (var words = command.ExecuteReader())
            while (words.Read())
            {
                var bytes = (byte[])words.GetValue(0);
                if (bytes.Length is 0 or > 50 || bytes.Contains((byte)0)) continue;
                string word = Encoding.Latin1.GetString(bytes);
                if (bytes.Length <= 18) _restrictedWords.Add(word);
                if (words.GetBoolean(1)) _mailWords.Add(word);
            }
        InitializeCeraSchema(db, migration);
        using (var cargoSchema = db.CreateCommand())
        {
            cargoSchema.Transaction = migration;
            cargoSchema.CommandText = "SELECT COUNT(*) FROM pragma_table_info('native_guild_cargo') WHERE name='document'";
            if ((long)cargoSchema.ExecuteScalar()! == 0)
            {
                cargoSchema.CommandText = "ALTER TABLE native_guild_cargo ADD COLUMN document TEXT CHECK(document IS NULL OR json_valid(document))";
                cargoSchema.ExecuteNonQuery();
            }
        }
        _eventSettings = ReadEventSettings(db, migration, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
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
        if (!accountColumns.Contains("slot_effect_count"))
        {
            command.CommandText = """
                ALTER TABLE accounts ADD COLUMN slot_effect_count INTEGER NOT NULL DEFAULT 18;
                UPDATE accounts SET slot_effect_count=slot_limit;
                """;
            command.ExecuteNonQuery();
        }
        command.CommandText = "SELECT baseline FROM native_metadata WHERE id=1";
        if (!Equals(command.ExecuteScalar(), "native85-local-v1")) throw new InvalidDataException("不是独立 85A 本地数据库。");
        migration.Commit();
    }
    private SqliteConnection Open() { var db = new SqliteConnection(_connection); db.Open(); return db; }
    internal int? GameMasterLevel(int accountId)
    {
        using var db = Open(); using var command = db.CreateCommand();
        command.CommandText = "SELECT level FROM gm_manifest WHERE m_id=$id";
        command.Parameters.AddWithValue("$id", accountId);
        return command.ExecuteScalar() is long level && level is >= int.MinValue and <= int.MaxValue
            ? (int)level : null;
    }
    internal bool AllowsProxy(int accountId)
    {
        using var db = Open(); using var command = db.CreateCommand();
        command.CommandText = "SELECT 1 FROM allow_proxy_user WHERE m_id=$id";
        command.Parameters.AddWithValue("$id", accountId);
        return command.ExecuteScalar() != null;
    }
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
            // DB_Login::GetPunishUserInfo examines up to 50 applied rows; type 10
            // stays in force until its apply flag is cleared, including past its end time.
            command.CommandText = """
                SELECT a.id,a.login,a.age,a.sex,a.slot_limit,a.created_utc,a.slot_effect_count,
                       EXISTS(SELECT 1 FROM (
                           SELECT p.punish_type FROM member_punish_info p
                           WHERE p.m_id=a.id AND p.apply_flag>=1 ORDER BY p.rowid LIMIT 50
                       ) WHERE punish_type=10),COALESCE((SELECT school_id FROM member_login WHERE m_id=a.id),0)
                FROM accounts a WHERE a.login=$login
                """;
            using var reader = command.ExecuteReader();
            if (!reader.Read()) throw new InvalidDataException("本地账号绑定失败。");
            if (reader.GetValue(5) is not long created || created <= 0)
                throw new InvalidDataException("本地账号缺少合法注册时间。");
            return new LocalAccount(reader.GetInt32(0), reader.GetString(1), reader.GetByte(2), reader.GetByte(3), reader.GetByte(4), created)
                { SlotEffectCount = reader.GetByte(6), RestingUser = reader.GetBoolean(7), SchoolId = reader.GetInt32(8) };
        }
    }
    private static (byte Limit, byte Effect) ReadSlotCounts(SqliteConnection db, SqliteTransaction tx, int accountId)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT slot_limit,slot_effect_count FROM accounts WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", accountId);
        using var row = cmd.ExecuteReader();
        if (!row.Read()) throw new InvalidDataException("缺少角色槽位所属账号。");
        return (row.GetByte(0), row.GetByte(1));
    }
    internal (LocalAccount Account, IReadOnlyList<LocalCharacter> Roles) LobbyRoster(LocalAccount account)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: true);
        var slots = ReadSlotCounts(db, tx, account.Id);
        var roles = Characters(db, tx, account.Id);
        tx.Commit();
        return (account with { SlotLimit = slots.Limit, SlotEffectCount = slots.Effect }, roles);
    }
    internal byte[] ConfirmSlotExpansion(int accountId)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var slots = ReadSlotCounts(db, tx, accountId);
        if (slots.Effect >= slots.Limit) return [0, 18];
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE accounts SET slot_effect_count=slot_limit WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", accountId);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("角色槽位确认写入失败。");
        tx.Commit();
        return [1, slots.Limit, slots.Limit];
    }
    internal IReadOnlyList<LocalCharacter> Characters(int accountId)
    {
        using var db = Open();
        return Characters(db, null, accountId);
    }
    internal CharacterManageInfo CharacterManage(int accountId, NativeCharacterManageRules rules)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT level FROM characters WHERE account_id=$id AND slot>=0";
        command.Parameters.AddWithValue("$id", accountId);
        using var reader = command.ExecuteReader();
        var levels = new List<byte>();
        while (reader.Read()) levels.Add(reader.GetByte(0));
        return rules.Calculate(levels);
    }
    private List<LocalCharacter> Characters(SqliteConnection db, SqliteTransaction? transaction, int accountId)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT c.id,c.account_id,c.slot,c.name,c.job,c.grow_type,c.level,
                   COALESCE(i.slot,e.value->>'Slot') AS equip_slot,COALESCE(i.item_id,e.value->>'ItemId'),
                   COALESCE(v.grow_avatar_visible,0),COALESCE(m.mercenary_finish_time,0),COALESCE(e.value->>'Attributes',0),
                   COALESCE(e.value->>'AmplifyType',0)<>0, r.character_id IS NOT NULL, COALESCE(link.partner,0),
                   COALESCE(e.value->>'$.Avatar.Expansion',0),COALESCE(e.value->>'$.Avatar.FullOverlay',0),
                   COALESCE(e.value->>'Forging',0),COALESCE(e.value->>'$.Avatar.ClearAvatar',0),COALESCE(g.guild_id,0)
            FROM characters c
            LEFT JOIN native_guild_member g ON g.character_id=c.id
            LEFT JOIN character_pending_rename r ON r.character_id=c.id
            LEFT JOIN character_links link ON link.character_id=c.id
            LEFT JOIN character_world_state w ON w.character_id=c.id AND w.format='native85-world-v1'
              AND typeof(w.document)='text' AND json_valid(w.document)
            LEFT JOIN character_items i ON w.character_id IS NULL AND i.character_id=c.id
              AND i.location='equipment' AND i.slot BETWEEN 0 AND 12
            LEFT JOIN json_each(w.document,'$.Items') e ON CASE WHEN e.type='object' THEN e.value->>'Location' END='equipment'
              AND e.value->>'Slot' BETWEEN 0 AND 12
            LEFT JOIN character_view_options v ON v.character_id=c.id
            LEFT JOIN charac_link_bonus m ON m.charac_no=c.id
            WHERE c.account_id=$id AND c.slot>=0 ORDER BY c.slot,equip_slot
            """;
        command.Parameters.AddWithValue("$id", accountId);
        var result = new List<LocalCharacter>();
        List<EquipmentAppearance>? appearance = null;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            int characterId = reader.GetInt32(0);
            if (appearance == null || result[^1].Id != characterId)
            {
                appearance = [];
                var name = (byte[])reader[3];
                result.Add(new LocalCharacter(characterId, reader.GetInt32(1), reader.GetInt32(2),
                    name, reader.GetByte(4), reader.GetByte(5), reader.GetByte(6))
                    { EquipmentView = appearance, NameRestricted = HasRestrictedWord(name), RosterGrowAvatarVisible = reader.GetBoolean(9),
                        RosterGuildId = reader.GetInt32(19),
                        MercenaryFinishTime = reader.GetInt64(10), RenamePending = reader.GetBoolean(13), LinkedCharacter = reader.GetInt32(14) });
            }
            if (!reader.IsDBNull(7)) appearance.Add(new(reader.GetInt32(7), reader.GetInt32(8), reader.GetByte(11), reader.GetBoolean(12),
                checked((uint)reader.GetInt64(15)),reader.GetBoolean(16),reader.GetByte(17),reader.GetInt32(18)));
        }
        return result;
    }
    internal IReadOnlyList<LocalCharacter>? MoveRosterSlot(int accountId, IReadOnlyList<LocalCharacter> displayed, uint from, uint to)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
            var current = Characters(db, tx, accountId);
            if (!current.Select(c => c.Id).SequenceEqual(displayed.Select(c => c.Id))) return null;
            if (from >= current.Count || to >= current.Count || from == to) return current;
            var slots = current.Select(c => c.Slot).ToArray();
            var moved = current[(int)from];
            current.RemoveAt((int)from);
            current.Insert((int)to, moved);
            using var update = db.CreateCommand();
            update.Transaction = tx;
            update.CommandText = "UPDATE characters SET slot=$dest WHERE id=$id AND account_id=$account AND slot=$source";
            update.Parameters.AddWithValue("$account", accountId);
            var id = update.Parameters.Add("$id", SqliteType.Integer);
            var source = update.Parameters.Add("$source", SqliteType.Integer);
            var dest = update.Parameters.Add("$dest", SqliteType.Integer);
            void Move(int characterId, int oldSlot, int newSlot)
            {
                id.Value = characterId; source.Value = oldSlot; dest.Value = newSlot;
                if (update.ExecuteNonQuery() != 1) throw new InvalidDataException("角色排序写入失败。");
            }
            // One free slot lets the shift preserve UNIQUE(account_id,slot) at every step.
            int spare = checked(slots[^1] + 1);
            Move(moved.Id, moved.Slot, spare);
            int step = from < to ? 1 : -1;
            for (int i = (int)from; i != (int)to; i += step)
                Move(current[i].Id, current[i].Slot, slots[i]);
            Move(moved.Id, spare, slots[(int)to]);
            var ordered = Characters(db, tx, accountId);
            tx.Commit();
            return ordered;
        }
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
                command.CommandText = UpdateWorldDocumentSql;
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
        if (HasRestrictedWord(name)) return 159;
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
            int slot = Enumerable.Range(0, ReadSlotCounts(db, transaction, account.Id).Limit).FirstOrDefault(x => !used.Contains(x), -1);
            if (slot < 0) return 4;
            command.CommandText = """
                INSERT INTO characters(account_id,slot,name,job,grow_type,level,start_town,initial_stats,created_utc)
                VALUES($account,$slot,$name,$job,0,1,$town,$stats,$time) RETURNING id
                """;
            command.Parameters.AddWithValue("$slot", slot); command.Parameters.AddWithValue("$job", template.Job);
            command.Parameters.AddWithValue("$town", template.StartTown);
            command.Parameters.AddWithValue("$stats", JsonSerializer.Serialize(template.InitialStats));
            long created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            command.Parameters.AddWithValue("$time", created);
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
            var state = InitialWorld(template, template.Town, created, template.StartingItems.ToArray()) with { InventoryRevision = 1 };
            ValidateWorldState(state, account.Id);
            if (!InsertWorldDocument(db, transaction, checked((int)characterId), state)) return 19;
            transaction.Commit(); return 0;
        }
    }
    // Latin1 provides a lossless one-byte key. Match each native UTF-8 byte substring
    // exactly, even for an existing role whose original wire bytes cannot be decoded.
    private bool HasRestrictedWord(byte[] name) => HasRestrictedWord(name, _restrictedWords);
    internal bool HasRestrictedPartyTitle(byte[] title) => HasRestrictedWord(title, _mailWords);
    internal void FilterChat(byte[] bytes)
    {
        if (_mailWords.Count == 0) return;
        var text = Encoding.Latin1.GetString(bytes);
        var lookup = _mailWords.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int start = 0; start < bytes.Length; start++)
            for (int length = 1; length <= Math.Min(50, bytes.Length - start); length++)
                if (lookup.Contains(text.AsSpan(start, length)))
                {
                    bytes.AsSpan(start, length).Fill((byte)'*');
                    start += length - 1;
                    break;
                }
    }
    private static bool HasRestrictedWord(byte[] bytes, HashSet<string> words)
    {
        if (words.Count == 0) return false;
        var text = Encoding.Latin1.GetString(bytes);
        var lookup = words.GetAlternateLookup<ReadOnlySpan<char>>();
        for (int start = 0; start < text.Length; start++)
            for (int length = 1; length <= Math.Min(50, text.Length - start); length++)
                if (lookup.Contains(text.AsSpan(start, length))) return true;
        return false;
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
            command.CommandText = "DELETE FROM charac_black_list WHERE charac_no=$id; DELETE FROM charac_black_info WHERE charac_no=$id";
            command.ExecuteNonQuery();
            command.CommandText = "DELETE FROM character_links WHERE character_id=$id OR partner=$id";
            command.ExecuteNonQuery();
            command.CommandText = "DELETE FROM character_striker WHERE character_id=$id OR partner=$id";
            command.ExecuteNonQuery();
            command.CommandText = "DELETE FROM member_relations WHERE upper_id=$id OR lower_id=$id";
            command.ExecuteNonQuery();
            command.CommandText = "DELETE FROM member_relation_dates WHERE character_id=$id";
            command.ExecuteNonQuery();
            transaction.Commit(); return 0;
        }
    }
}
