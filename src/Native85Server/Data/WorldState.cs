using System.Text.Json;

namespace Native85Server.Data;

internal sealed record WorldSkill(byte Slot, byte Id, byte Level);
internal sealed record WorldQuest(int Slot, int QuestId, int Trigger);
internal sealed record WorldDungeonBestTime(int DungeonId, byte Difficulty, int Milliseconds);
internal sealed record WorldCoolTimeItem(int ItemId, long ExpireUtcSecond);
internal sealed record WorldItem(string Location, int Slot, int ItemId, int Count, int Durability,
    bool Stackable = false, int StackLimit = 1)
{
    public int AdditionalInfo { get; init; }
    public byte Attributes { get; init; }
    public byte SealState { get; init; }
    public NativeItemIdentity? Identity { get; init; }
    internal int WireAddInfo => Stackable ? Count : AdditionalInfo;
}
internal sealed record WorldState(byte[] Stats, WorldSkill[] Skills, int Sp, int Village, int Area, int X, int Y,
    ushort MaximumFatigue, ushort UsedFatigue, byte Stamina, int Money, int Coins, int WinPoints,
    ushort InventoryCapacity, ushort CargoCapacity, byte[] ClearedQuests, long CreatedUtc, WorldItem[] Items,
    uint TutorialFlags = 0, int Experience = 0)
{
    // Native character data stores tutorial_flag and a separate 16-byte
    // Escalade bitmap. Native flag accessors use IDs 32..127;
    // the database payload reserves sixteen bytes and retains the extra bytes.
    // System.Text.Json persists public properties by default. Keep the native
    // 16-byte bitfield public so it survives LocalStore's transaction reloads.
    public byte[] EscaladeTutorialFlags { get; init; } = new byte[16];
    public int InventoryRevision { get; init; }
    public WorldQuest[] ActiveQuests { get; init; } = [];
    public int Sfp { get; init; }
    public int QuestPoints { get; init; }
    public int QuestPieces { get; init; }
    public byte Direction { get; init; }
    public ushort Fatigue { get; init; }
    public int ExpertJobType { get; init; }
    public int ExpertJobExperience { get; init; }
    public int HelpControlRatio { get; init; }
    public sbyte SkillTreeIndex { get; init; } = -1;
    public WorldDungeonBestTime[] DungeonBestTimes { get; init; } = [];
    public WorldCoolTimeItem[] CoolTimeItems { get; init; } = [];
    // Native UserQuest persists ten 32-bit quest_notify entries (40 bytes);
    // CMD504 exposes at most the first five and zero-fills the rest, while
    // CMD4 sends the first five back.
    public uint[] QuestNotify { get; init; } = new uint[10];
    // UserQuest::urgent_quest_index is UINT32_MAX when no urgent quest has
    // been selected. Null in older local world documents means that sentinel.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? UrgentQuestIndex { get; init; }
    // Legacy world documents that never stored LuckPoint remain unknown.
    // New roles receive the 85A native zero initializer in LocalStore.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LuckPoint { get; init; }
}
internal sealed record LoadedCharacter(LocalCharacter Character, WorldState State);

internal sealed partial class LocalStore
{
    internal LoadedCharacter LoadCharacter(int accountId, int characterId, CharacterTemplate template, NativePvfArchive archive)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT id,account_id,slot,name,job,grow_type,level,start_town,initial_stats,created_utc FROM characters WHERE id=$id AND account_id=$account AND slot>=0";
            command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$account", accountId);
            LocalCharacter character; int town; long created; Dictionary<string,float> initial;
            using (var row = command.ExecuteReader())
            {
                if (!row.Read()) throw new InvalidDataException("选角不存在或不属于当前账号。");
                character = new LocalCharacter(row.GetInt32(0),row.GetInt32(1),row.GetInt32(2),(byte[])row[3],row.GetByte(4),row.GetByte(5),row.GetByte(6));
                town = row.GetInt32(7); initial = JsonSerializer.Deserialize<Dictionary<string,float>>(row.GetString(8))
                    ?? throw new InvalidDataException("已存角色缺少初始属性。");
                created = row.GetInt64(9);
            }
            if (character.Job != template.Job) throw new InvalidDataException("选角职业模板归属不符。");
            command.CommandText = "SELECT format,document FROM character_world_state WHERE character_id=$id";
            WorldState state;
            using (var row = command.ExecuteReader())
            {
                if (row.Read())
                {
                    if (row.GetString(0) != "native85-world-v1") throw new InvalidDataException("角色世界数据格式不匹配。");
                    state = JsonSerializer.Deserialize<WorldState>(row.GetString(1)) ?? throw new InvalidDataException("角色世界数据损坏。");
                    ValidateWorldState(character, state);
                    state = NormalizeStartingInventory(db, transaction, character, state, archive);
                    state = RefreshDerivedStats(db, transaction, character, state, template, archive);
                    transaction.Commit(); return new LoadedCharacter(character, state);
                }
            }
            // Prior native85-local-v1 only implemented new level-one characters.
            // Initialize its missing sidecar from that real creation record and
            // the pinned native template; never invent progress for an old role.
            if (character.Level != 1 || character.GrowType != 0 || town <= 0)
                throw new InvalidDataException("缺少世界数据的非初始角色拒绝自动补造。");
            _ = NativeCharacterInitialData.StatBytes(initial); // validate the true creation snapshot, independent of later PVF edits
            var historicalTown = NativeCharacterInitialData.Town(archive, town);
            command.CommandText = "SELECT location,slot,item_id,count FROM character_items WHERE character_id=$id ORDER BY location,slot";
            var items = new List<WorldItem>();
            var definitions = NativeItemCatalog.For(archive);
            using (var row = command.ExecuteReader())
            {
                while (row.Read())
                {
                    string location = row.GetString(0); int slot = row.GetInt32(1), itemId = row.GetInt32(2), count = row.GetInt32(3);
                    var definition = definitions.Get(itemId);
                    bool legacyWeapon = location == "main" && slot == 0 && definition.EquipmentSlot == 11;
                    if (count != 1 || definition.Stackable || (!legacyWeapon
                        && (location != "equipment" || definition.EquipmentSlot != slot)))
                        throw new InvalidDataException("已有创建记录的装备槽位或类型与原生定义冲突，未改动物品。");
                    int durability = definition.Durability;
                    // local-v1's main slot is a zero-based equipment gift ordinal.
                    // Native inventory reserves 0/1/2 for currencies, 3..8 for
                    // quickslots, and starts equipment storage at config.h slot 9.
                    items.Add(new WorldItem(location, location == "main" ? 9 + slot : slot, itemId, count, durability));
                }
            }
            if (items.Count == 0) throw new InvalidDataException("角色创建记录没有真实物品，拒绝补造初始装备。");
            var skillSlots = new Dictionary<int,WorldSkill>();
            foreach (var skill in template.Skills)
            {
                int slot = skill.Active && template.Job != 9 ? Enumerable.Range(0, 6).Concat(Enumerable.Range(198, 6))
                    .FirstOrDefault(x => !skillSlots.ContainsKey(x), -1) : -1;
                if (slot < 0)
                {
                    int start = skill.Group switch { 0=>6,1=>54,2=>102,3=>150,_=>throw new InvalidDataException("初始技能组无效。") };
                    slot = Enumerable.Range(start,48).FirstOrDefault(x => !skillSlots.ContainsKey(x),-1);
                }
                if (slot < 0) throw new InvalidDataException("初始技能槽位溢出。");
                skillSlots.Add(slot,new WorldSkill(checked((byte)slot),skill.Id,skill.Level));
            }
            // Native CreateCharac/DB_CreateCharac/InventoryMemory defaults, not
            // fabricated rewards: stamina 100, max fatigue 156, no spent fatigue,
            // empty cleared-quest bitset, unexpanded inventories, zero balances.
            state = new WorldState(template.StatBytes.ToArray(),skillSlots.Values.OrderBy(x=>x.Slot).ToArray(),template.InitialSp,
                town,historicalTown.GateArea,historicalTown.X,historicalTown.Y,156,0,100,0,0,0,0,0,new byte[30000],created,items.ToArray())
            { LuckPoint = 0 };
            ValidateWorldState(character,state);
            command.CommandText = "INSERT INTO character_world_state(character_id,format,document) VALUES($id,'native85-world-v1',$document)";
            command.Parameters.AddWithValue("$document",JsonSerializer.Serialize(state)); command.ExecuteNonQuery();
            state = NormalizeStartingInventory(db, transaction, character, state, archive);
            transaction.Commit(); return new LoadedCharacter(character,state);
        }
    }

    private WorldState RefreshDerivedStats(Microsoft.Data.Sqlite.SqliteConnection db, Microsoft.Data.Sqlite.SqliteTransaction transaction,
        LocalCharacter character, WorldState state, CharacterTemplate template, NativePvfArchive archive)
    {
        if (character.GrowType != 0) return state;
        byte[] expected = NativeCharacterInitialData.UnadvancedStatBytes(archive, template, character.Level);
        if (state.Stats.AsSpan().SequenceEqual(expected)) return state;
        var updated = state with { Stats = expected };
        ValidateWorldState(character, updated); SaveWorldAndItems(db, transaction, character.Id, updated); return updated;
    }

    private static void ValidateWorldState(LocalCharacter character, WorldState state)
    {
        if (state.Stats.Length != 82 || state.ClearedQuests.Length != 30000
            || state.EscaladeTutorialFlags.Length != 16 || state.CreatedUtc <= 0
            || state.Experience < 0 || state.Money < 0 || state.LuckPoint is < 0 or > 100000
            || state.Sp is < 0 or > ushort.MaxValue || state.Sfp is < 0 or > ushort.MaxValue
            || state.QuestPoints < 0 || state.QuestPieces < 0
            || state.ExpertJobType is < 0 or > 4 || state.ExpertJobExperience < 0 || state.HelpControlRatio < 0
            || state.Direction > 1 || state.X is < 0 or > ushort.MaxValue || state.Y is < 0 or > ushort.MaxValue
            || state.SkillTreeIndex is < -1 or > 1
            || state.CoolTimeItems.Length > 50 || state.CoolTimeItems.Any(item => item.ItemId is < 0 or > 0x7ffffffe
                || item.ExpireUtcSecond < 0 || item.ExpireUtcSecond > 0x77359400)
            || state.CoolTimeItems.Select(item => item.ItemId).Distinct().Count() != state.CoolTimeItems.Length
            || state.DungeonBestTimes.Any(time => time.DungeonId is <= 0 or > ushort.MaxValue || time.Difficulty > 4 || time.Milliseconds < 0)
            || state.DungeonBestTimes.Select(time => (time.DungeonId, time.Difficulty)).Distinct().Count() != state.DungeonBestTimes.Length
            || state.DungeonBestTimes.Select(time => time.DungeonId).Distinct().Count() > 1000
            || state.Skills.Length == 0 || state.Skills.Any(s=>s.Id==0 || s.Level==0 || s.Slot>=204)
            || state.Skills.Select(x=>x.Slot).Distinct().Count()!=state.Skills.Length
            || state.InventoryRevision is < 0 or > 1
            || state.InventoryCapacity is not (0 or 8 or 16)
            || state.ActiveQuests.Length > 20 || state.ActiveQuests.Any(quest => quest.Slot is < 0 or >= 20 || quest.QuestId is <= 0 or >= 30000 || quest.Trigger < 0)
            || state.ActiveQuests.Select(quest => quest.Slot).Distinct().Count() != state.ActiveQuests.Length
            || state.ActiveQuests.Select(quest => quest.QuestId).Distinct().Count() != state.ActiveQuests.Length
            || state.QuestNotify.Length != 10 || state.QuestNotify.Any(questId => questId > int.MaxValue)
            || state.UrgentQuestIndex is <= 0 or >= 30000
            || state.Items.Any(x=>x.ItemId<=0 || x.Count<=0 || x.Count>x.StackLimit || x.StackLimit<=0
                || (!x.Stackable && x.Count!=1) || (x.Stackable && x.Location!="main")
                || x.Slot<0 || x.Location is not ("main" or "equipment") || x.Durability is < 0 or > ushort.MaxValue
                || x.Identity is { Sequence: > 0xEA5F })
            || state.Items.Select(x=>(x.Location,x.Slot)).Distinct().Count()!=state.Items.Length
            || state.Fatigue>state.MaximumFatigue || state.Stamina>100 || character.AccountId<=0)
            throw new InvalidDataException("角色世界数据结构不完整或校验失败。");
    }
}
