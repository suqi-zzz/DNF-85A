using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeItemDefinition(int Id, string Resource, bool Stackable, int StackLimit, int Durability,
    int EquipmentSlot, int MinimumLevel, int[] UsableJobs, string StackableType)
{
    internal int Grade { get; init; }
    internal int Price { get; init; }
    internal int SellPrice { get; init; }
    internal int CashPrice { get; init; }
    internal int WinPointPrice { get; init; }
    internal int FinishPointPrice { get; init; }
    internal int GuildPowerPrice { get; init; }
    internal int UserPowerPrice { get; init; }
    internal int NeedMaterialId { get; init; } = -1;
    internal int NeedMaterialCount { get; init; }
    internal int RepairPrice { get; init; }
    internal bool ConsumesOnUse => !Stackable || StackableType != "[unlimited waste]";
    // Current 85A equipment-script clear 0x1570F90 writes 85 at +0x228;
    // the recovered Linux source still carries the older default 70.
    internal int MaximumLevel { get; init; } = 85;
    internal string AttachType { get; init; } = "[free]";
    internal int PeriodDays { get; init; }
    internal int ExpirationDate { get; init; }
    internal int UnsealPeriodDays { get; init; }
    internal int TradeLimitCount { get; init; }
    internal bool RandomOption { get; init; }
    internal bool Packagable { get; init; } = true;
    internal bool ImpossibleUpgrade { get; init; }
    internal bool CanNormalUpgrade => !Stackable && !ImpossibleUpgrade
        && (EquipmentSlot == 11 || EquipmentSlot is >= 13 and <= 22);
    internal int RequiredSkill { get; init; } = -1;
    internal int ControlRateLimit { get; init; } = -1;
    internal (int Type, int MinimumLevel)[] ExpertJobs { get; init; } = [];
    internal Func<LocalCharacter, WorldState, int>? ResolveExpertLevel { get; init; }
    internal byte EquipError(LocalCharacter character, int slot, WorldState? state = null)
    {
        // IsEquipable owns restrictions, not [suitable job] (a preference set).
        if (Stackable || EquipmentSlot != slot || !(UsableJobs.Contains(12) || UsableJobs.Contains(character.Job))) return 17;
        if (character.Level < MinimumLevel || AttachType == "[account]" && character.Level > MaximumLevel) return 14;
        if (ControlRateLimit >= 0 && (state?.HelpControlRatio ?? 0) / 10000 > ControlRateLimit) return 17;
        if (RequiredSkill != -1 && (state == null || !state.Skills.Any(skill => skill.Id == RequiredSkill && skill.Level > 0))) return 17;
        if (ExpertJobs.Length != 0)
        {
            int type = state?.ExpertJobType ?? 0;
            int level = state != null && ResolveExpertLevel != null ? ResolveExpertLevel(character, state) : 0;
            // Native isExpertJobUsable returns on the first matching type.
            foreach (var expert in ExpertJobs)
                if (expert.Type == type || expert.Type == 5 && type != 0) return expert.MinimumLevel <= level ? (byte)0 : (byte)17;
            return 17;
        }
        return 0;
    }
    internal bool CanEquip(LocalCharacter character, int slot, WorldState? state = null) => EquipError(character, slot, state) == 0;
    internal int InventoryCategory => !Stackable ? 1 : StackableType switch
    {
        // CStackableItem::make_item / CInventory::GetItemType project the
        // stackable subtype into an inventory category. [etc] is subtype11,
        // hence category2; category10 belongs to expert-job materials.
        "[material]" => 3,
        "[material expert job]" => 10,
        "[quest]" => 4,
        "[creature]" or "[feed]" => 7,
        "[avatar emblem]" => 9,
        "[waste]" or "[recipe]" or "[throw]" or "[set]" or "[legacy]" or "[stackable legacy]"
            or "[etc]" or "[only effect]" or "[upgradable legacy]" or "[cera package]" or "[cera booster]"
            or "[booster]" or "[booster random]" or "[unlimited waste]" or "[quest receive]" or "[unlimited etc]"
            or "[disguise]" or "[global effect]" or "[expert town potion]" or "[contract]"
            or "[multi upgradable legacy]" or "[random upgradable legacy]" or "[multi upgradable legacy bonus cera]"
            or "[enchant waste]" or "[upgrade limit cube]" or "[tarot card lottery]" or "[tarot card]"
            or "[town and dungeon]" or "[unlimited town and dungeon]" or "[booster selection]"
            or "[creature expitem]" or "[dye]" or "[teleport potion]" or "[usable cera package]" => 2,
        _ => throw new InvalidDataException($"物品 {Id} 的原生堆叠子类尚未核验：{StackableType}")
    };
    internal IEnumerable<int> StorageSlots(ushort capacity)
    {
        // CSlotBoundChecker keys 0/8/16 are purchased expansion bytes,
        // not the final number of slots. Each ordinary page starts with40.
        if (capacity is not (0 or 8 or 16)) throw new InvalidDataException("原生背包扩展容量值无效。");
        int count = 40 + capacity;
        return InventoryCategory switch
        {
            1 => Enumerable.Range(9, count),
            2 => Enumerable.Range(3, 6).Concat(Enumerable.Range(65, count)),
            3 => Enumerable.Range(121, count),
            4 => Enumerable.Range(177, count),
            9 => Enumerable.Range(289, 63),
            10 => Enumerable.Range(233, count),
            _ => throw new InvalidDataException($"物品 {Id} 须由独立宠物背包 owner 处理。")
        };
    }
}

internal static class NativeJobIds
{
    private static readonly string[] Tags = ["[swordman]", "[fighter]", "[gunner]", "[mage]", "[priest]", "[at gunner]", "[thief]",
        "[at fighter]", "[at mage]", "[demonic swordman]", "[creator mage]", "[at swordman]", "[all]"];
    // The trailing [all] entry is a target wildcard, not a playable class.
    internal const int AllTag = 12;
    internal const int Count = AllTag;
    internal static string TagFor(int job) => job >= 0 && job < Tags.Length ? Tags[job] : $"[unknown:{job}]";
    internal static int FromTag(string value)
    {
        int id = Array.IndexOf(Tags, value);
        return id >= 0 ? id : throw new InvalidDataException($"原生职业标签未知：{value}");
    }
}

internal sealed class NativeItemCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeItemCatalog> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int, string> _equipment;
    private readonly IReadOnlyDictionary<int, string> _stackable;
    private readonly Dictionary<int, NativeItemDefinition> _definitions = [];
    private readonly object _gate = new();
    private NativeItemCatalog(NativePvfArchive archive)
    {
        _archive = archive;
        _equipment = NativeCharacterInitialData.Index(archive, "equipment/equipment.lst");
        _stackable = NativeCharacterInitialData.Index(archive, "stackable/stackable.lst");
    }
    internal static NativeItemCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, value => new(value));
    internal bool Contains(int id) => _equipment.ContainsKey(id) || _stackable.ContainsKey(id);
    internal NativeItemDefinition Get(int id)
    {
        lock (_gate)
        {
            if (_definitions.TryGetValue(id, out var definition)) return definition;
            bool equipment = _equipment.TryGetValue(id, out string? path);
            bool stackable = _stackable.TryGetValue(id, out string? stackPath);
            if (equipment == stackable) throw new InvalidDataException($"物品 {id} 的原生类型缺失或冲突。");
            path = equipment ? "equipment/" + path : "stackable/" + stackPath;
            IReadOnlyList<ScriptToken> tokens;
            try
            {
                tokens = _archive.Tokens(path);
            }
            catch (FileNotFoundException error)
            {
                throw new InvalidDataException($"物品 {id} 的原生定义缺少 PVF 条目：{path}。{error.Message}", error);
            }
            ScriptToken[] Row(string tag)
            {
                int at = -1;
                for (int i = 0; i < tokens.Count; i++) if (tokens[i].Type == 5 && tokens[i].Text == tag) { at = i; break; }
                if (at < 0) return [];
                int end = at + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
                return tokens.Skip(at + 1).Take(end - at - 1).ToArray();
            }
            int OptionalInt(string tag, int fallback)
            {
                var values = Row(tag);
                if (values.Length == 0) return fallback;
                if (values.Length != 1 || values[0].Type != 2) throw new InvalidDataException($"物品 {id} 的 {tag} 记录无效。");
                return values[0].Integer;
            }
            var jobValues = Row("[usable job]");
            if (jobValues.Any(token => token.Type != 7)) throw new InvalidDataException($"物品 {id} 的原生可用职业记录无效。");
            // STItemScript::Clear zeroes the usable-job flags. The separate
            // suitable-job preference set defaults to all jobs; it does not
            // grant equipment/use permission when [usable job] is absent.
            var jobs = jobValues.Select(token => NativeJobIds.FromTag(token.Text!)).ToArray();
            // STStackableScript::Clear supplies 9,999,999 when [stack limit]
            // is absent, including ordinary quest materials such as 3080.
            int level = OptionalInt("[minimum level]", 0), limit = stackable ? OptionalInt("[stack limit]", 9999999) : 1;
            if (level < 0 || limit <= 0) throw new InvalidDataException($"物品 {id} 的等级或堆叠配置无效。");
            string type = Row(equipment ? "[equipment type]" : "[stackable type]").FirstOrDefault(token => token.Type == 7)?.Text
                ?? throw new InvalidDataException($"物品 {id} 缺少类型标签。");
            int slot = equipment ? type switch
            {
                "[weapon]" => 11, "[title name]" => 12, "[coat]" => 13, "[shoulder]" => 14, "[pants]" => 15,
                "[shoes]" => 16, "[waist]" => 17, "[amulet]" => 18, "[wrist]" => 19, "[ring]" => 20,
                "[support]" => 21, "[magic stone]" => 22,
                _ => throw new InvalidDataException($"物品 {id} 的装备分类尚未核验：{type}")
            } : -1;
            var expertJobs = new List<(int, int)>();
            var needMaterial = Row("[need material]");
            int needMaterialId = -1, needMaterialCount = 0;
            if (needMaterial.Length != 0)
            {
                if (needMaterial.Length != 2 || needMaterial.Any(token => token.Type != 2))
                    throw new InvalidDataException($"物品 {id} 的素材价格记录无效。");
                needMaterialId = needMaterial[0].Integer;
                needMaterialCount = needMaterial[1].Integer;
                if (needMaterialId < -1 || needMaterialCount < 0 || needMaterialId == -1 && needMaterialCount != 0)
                    throw new InvalidDataException($"物品 {id} 的素材价格值无效。");
            }
            var expertRows = Row("[expertjob only]");
            for (int at = 0; at < expertRows.Length; at += 2)
            {
                if (at + 1 >= expertRows.Length || expertRows[at].Type != 7 || expertRows[at + 1].Type != 2)
                    throw new InvalidDataException($"物品 {id} 的专业职业条件截断。");
                int expertType = expertRows[at].Text switch { "enchanter" => 1, "alchemist" => 2,
                    "disjointer" => 3, "doll_controller" => 4, "all" => 5,
                    _ => throw new InvalidDataException($"物品 {id} 的专业职业条件未知。") };
                expertJobs.Add((expertType, expertRows[at + 1].Integer));
            }
            bool impossibleUpgrade = false;
            if (equipment)
                for (int at = 0; at < tokens.Count; at++)
                {
                    if (tokens[at].Type != 5 || tokens[at].Text != "[impossible contents]") continue;
                    for (at++; at < tokens.Count && tokens[at].Type != 5; at++)
                        impossibleUpgrade |= tokens[at].Type == 7 && tokens[at].Text == "upgrade";
                    at--;
                }
            definition = new NativeItemDefinition(id, path, stackable, limit, equipment ? OptionalInt("[durability]", 0) : 0, slot, level, jobs, stackable ? type : "")
            {
                Grade = OptionalInt("[grade]", 0),
                Price = OptionalInt("[price]", 0),
                SellPrice = OptionalInt("[value]", OptionalInt("[sell price]", 0)),
                CashPrice = OptionalInt("[cash]", 0),
                WinPointPrice = OptionalInt("[medal]", 0),
                FinishPointPrice = OptionalInt("[finish point price]", 0),
                GuildPowerPrice = OptionalInt("[guild power war point]", 0),
                UserPowerPrice = OptionalInt("[user power war point]", 0),
                NeedMaterialId = needMaterialId,
                NeedMaterialCount = needMaterialCount,
                RepairPrice = equipment ? OptionalInt("[repair price]", 0) : 0,
                MaximumLevel = equipment ? OptionalInt("[maximum level]", 85) : 0,
                AttachType = Row("[attach type]").FirstOrDefault(token => token.Type == 7)?.Text ?? "[free]",
                PeriodDays = OptionalInt("[usable period]", 0),
                ExpirationDate = OptionalInt("[expiration date]", 0),
                UnsealPeriodDays = equipment ? OptionalInt("[usable period after unsealing]", 0) : 0,
                TradeLimitCount = stackable ? OptionalInt("[trade limit max]", 0) : 0,
                RandomOption = equipment && tokens.Any(token => token.Type == 5 && token.Text == "[random option]"),
                Packagable = OptionalInt("[packagable]", 1) != 0,
                ImpossibleUpgrade = impossibleUpgrade,
                RequiredSkill = equipment ? OptionalInt("[required skill]", -1) : -1,
                ControlRateLimit = equipment ? OptionalInt("[control index]", -1) : -1,
                ExpertJobs = expertJobs.ToArray(),
                ResolveExpertLevel = (character, state) => NativeExpertJobCatalog.For(_archive)
                    .Level(character.Level, state.ExpertJobType, state.ExpertJobExperience)
            };
            _definitions.Add(id, definition); return definition;
        }
    }
}
