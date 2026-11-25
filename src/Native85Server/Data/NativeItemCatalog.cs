using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeEquipmentGrowth(int BeginLevel, int EndLevel, int BeginGrade, int EndGrade,
    int BeginCost, int EndCost)
{
    internal int GradeAt(int level) => Interpolate(BeginGrade, EndGrade, level);

    internal (int Grade, int Cost) RepairAt(int level)
    {
        return (GradeAt(level), Interpolate(BeginCost, EndCost, level));
    }

    private int Interpolate(int from, int to, int level)
    {
        double ratio = (double)(level - (long)BeginLevel) / (EndLevel - (long)BeginLevel);
        if (double.IsNaN(ratio)) return 0;
        ratio = Math.Clamp(ratio, 0, 1);
        return Math.Max(0, (int)(from + Math.Floor(ratio * 1_000_000 + 0.5) / 1_000_000 * (to - (long)from)));
    }
}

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
    internal NativeEquipmentGrowth? Growth { get; init; }
    internal int UpgradeGradeAt(int characterLevel) => Growth?.GradeAt(characterLevel) ?? Grade;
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
    internal bool AuctionFree { get; init; }
    internal bool ImpossibleUpgrade { get; init; }
    internal bool BanRedeem { get; init; }
    internal bool CannotStoreInCharacterCargo { get; init; }
    internal int Rarity { get; init; }
    internal float UpgradeCostDiscount { get; init; }
    internal float UpgradeProbabilityIncrease { get; init; }
    internal bool ReinforceTicket { get; init; }
    internal int ReinforceValue { get; init; }
    internal int ReinforceRate { get; init; }
    internal (int Level, int Rate)? AmplificationTicket { get; init; }
    internal IReadOnlyDictionary<int, int>? RandomAmplifyRates { get; init; }
    internal int? PortableUpgradeMinimum { get; init; }
    internal int? PortableUpgradeMaximum { get; init; }
    internal (int Minimum, int Maximum)? UsableEquipmentLevel { get; init; }
    internal bool AllowsKiriProtection { get; init; }
    internal bool ImpossibleAmplify { get; init; }
    internal bool DropAmplificationIdentified { get; init; }
    internal int UsableWorldMask { get; init; } = 1;
    internal IReadOnlyDictionary<int, (int Min, int Max)> UpgradeLevels { get; init; } = new Dictionary<int, (int, int)>();
    internal bool AllowsUpgradeLevel(int type, int level) =>
        !UpgradeLevels.TryGetValue(type, out var bounds) || (level >= bounds.Min && level <= bounds.Max);
    internal bool CanNormalUpgrade => !Stackable && !ImpossibleUpgrade
        && (EquipmentSlot == 11 || EquipmentSlot is >= 13 and <= 22);
    internal int RequiredSkill { get; init; } = -1;
    internal int ControlRateLimit { get; init; } = -1;
    internal (int Type, int MinimumLevel)[] ExpertJobs { get; init; } = [];
    internal Func<LocalCharacter, WorldState, int>? ResolveExpertLevel { get; init; }
    internal byte EquipError(LocalCharacter character, int slot, WorldState? state = null, bool revisedLevelChannel = false)
    {
        // IsEquipable owns restrictions, not [suitable job] (a preference set).
        if (Stackable || EquipmentSlot != slot || !(UsableJobs.Contains(NativeJobIds.AllTag) || UsableJobs.Contains(character.Job))) return 17;
        if (ControlRateLimit >= 0 && (state?.HelpControlRatio ?? 0) / 10000 > ControlRateLimit) return 17;
        if (character.Level < MinimumLevel || AttachType == "[account]" && character.Level > MaximumLevel)
            return revisedLevelChannel ? (byte)7 : (byte)14;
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
    internal IEnumerable<int> StorageSlots(ushort capacity) => StorageSlots(InventoryCategory, capacity);

    internal static IEnumerable<int> StorageSlots(int category, ushort capacity)
    {
        // CSlotBoundChecker keys 0/8/16 are purchased expansion bytes,
        // not the final number of slots. Each ordinary page starts with40.
        if (capacity is not (0 or 8 or 16)) throw new InvalidDataException("原生背包扩展容量值无效。");
        int count = 40 + capacity;
        return category switch
        {
            1 => Enumerable.Range(9, count),
            2 => Enumerable.Range(3, 6).Concat(Enumerable.Range(65, count)),
            3 => Enumerable.Range(121, count),
            4 => Enumerable.Range(177, count),
            9 => Enumerable.Range(289, 63),
            10 => Enumerable.Range(233, count),
            _ => throw new InvalidDataException($"物品分类 {category} 使用独立背包。")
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
    // The native getCharacterJob used by the two item readers returns common on a miss.
    internal static int FromItemTag(string value)
    {
        int job = Array.IndexOf(Tags, value);
        return job >= 0 ? job : AllTag;
    }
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
                for (int i = 0; i < tokens.Count; i++)
                {
                    if (tokens[i].Type != 5 || tokens[i].Text != tag) continue;
                    at = i;
                    break;
                }
                if (at < 0) return [];
                int end = at + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
                return tokens.Skip(at + 1).Take(end - at - 1).ToArray();
            }
            int ReadInt(int index, string tag)
            {
                if (index < tokens.Count)
                    return tokens[index].ScanInt(tag);
                throw new InvalidDataException($"物品 {id} 的 {tag} 数值无效。");
            }
            float NumericFloat(int index, string tag)
            {
                if ((uint)index >= tokens.Count) throw new InvalidDataException($"物品 {id} 的 {tag} 数值无效。");
                float value = tokens[index].Type switch { 2 or 3 => tokens[index].Integer, 4 => tokens[index].Float, _ => float.NaN };
                if (!float.IsFinite(value)) throw new InvalidDataException($"物品 {id} 的 {tag} 数值无效。");
                return value;
            }
            var jobs = new HashSet<int>();
            // STStackableScript::Clear supplies 9,999,999 when [stack limit]
            // is absent, including ordinary quest materials such as 3080.
            int level = 0, durability = 0, limit = stackable ? 9999999 : 1;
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
            int gold = 0, cash = 0, medal = 0, finishPoints = 0, equipmentRepairPrice = 0;
            int guildPoints = 0, userPoints = 0, maximumLevel = equipment ? 85 : 0, rarity = 0;
            int period = 0, expirationDate = 0, unsealPeriod = 0, tradeLimit = 0, requiredSkill = -1, controlIndex = -1;
            string attachType = "[free]";
            int reinforceValue = 0, reinforceRate = 0;
            bool reinforceTicket = false;
            (int, int)? amplificationTicket = null;
            SortedDictionary<int, int>? randomAmplifyRates = null;
            float upgradeCostDiscount = 0, upgradeProbabilityIncrease = 0;
            int? portableUpgradeMinimum = null, portableUpgradeMaximum = null;
            (int, int)? usableEquipmentLevel = null;
            bool allowsKiriProtection = false;
            int sellValue = -1;
            bool growsWithLevel = false;
            int grade = 0, beginLevel = 0, endLevel = 0, beginGrade = 0, endGrade = 0, beginCost = 0, endCost = 0;
            int needMaterialId = -1, needMaterialCount = 0;
            bool impossibleUpgrade = false, impossibleAmplify = false, banRedeem = false, packagable = true;
            bool cannotStoreInCharacterCargo = false;
            var upgradeLevels = new Dictionary<int, (int, int)>();
            int usableWorlds = 1;
            bool dropAmplificationIdentified = false;
            for (int at = 0; at < tokens.Count; at++)
            {
                if (tokens[at].Type != 5) continue;
                switch (tokens[at].Text)
                {
                    case "[usable world]":
                        usableWorlds = 0;
                        while (at + 1 < tokens.Count && tokens[at + 1].Type == 7)
                        {
                            string? world = tokens[++at].Text;
                            if (world == "[common]") usableWorlds |= 1;
                            else if (world == "[fair]") usableWorlds |= 2;
                            else break;
                        }
                        break;
                    case "[limit upgradable level]" when equipment:
                    {
                        if (at + 1 >= tokens.Count || tokens[at + 1].Type != 7) break;
                        string? kind = tokens[++at].Text;
                        if (at + 1 >= tokens.Count || tokens[at + 1].Type is not (2 or 3 or 4)) break;
                        int min = ReadInt(++at, "[limit upgradable level]");
                        int max = at + 1 < tokens.Count && tokens[at + 1].Type is 2 or 3 or 4
                            ? ReadInt(++at, "[limit upgradable level]") : -1;
                        var range = (min == -1 ? 1 : min, max == -1 ? 85 : max);
                        int kindIndex = kind switch { "normal upgrade" => 1, "amplify upgrade" => 2,
                            "separate upgrade" => 3, "3rd chronicle upgrade" => 4, _ => 0 };
                        if (kind == "all upgrade")
                            for (int i = 1; i <= 4; i++) upgradeLevels.TryAdd(i, range);
                        else if (kindIndex != 0) upgradeLevels.TryAdd(kindIndex, range);
                        break;
                    }
                    case "[usable job]":
                        // Both item loaders accumulate flags across sections.
                        while (at + 1 < tokens.Count && tokens[at + 1].Type == 7)
                            jobs.Add(NativeJobIds.FromItemTag(tokens[++at].Text!));
                        break;
                    case "[expertjob only]":
                        expertJobs.Clear();
                        while (at + 1 < tokens.Count && tokens[at + 1].Type == 7)
                        {
                            int profession = tokens[++at].Text switch
                            {
                                "enchanter" => 1, "alchemist" => 2, "disjointer" => 3,
                                "doll_controller" => 4, "all" => 5,
                                _ => throw new InvalidDataException($"物品 {id} 的专业职业条件未知。")
                            };
                            expertJobs.Add((profession, ReadInt(++at, "[expertjob only]")));
                        }
                        if (expertJobs.Count == 0) throw new InvalidDataException($"物品 {id} 的专业职业条件为空。");
                        break;
                    case "[level section ani]" when equipment:
                        if (at + 2 < tokens.Count && tokens[at + 1].Type is 2 or 4 && tokens[at + 2].Type == 7)
                            growsWithLevel = true;
                        break;
                    case "[level linear ability]" when equipment:
                        beginLevel = ReadInt(at + 1, "[level linear ability]");
                        endLevel = ReadInt(at + 2, "[level linear ability]");
                        for (at += 3; at < tokens.Count; at++)
                        {
                            if (tokens[at].Type != 5) continue;
                            if (tokens[at].Text == "[/level linear ability]") break;
                            if (tokens[at].Text == "[grade]")
                                (beginGrade, endGrade) = (ReadInt(at + 1, "[grade]"), ReadInt(at + 2, "[grade]"));
                            if (tokens[at].Text == "[repair price]")
                                (beginCost, endCost) = (ReadInt(at + 1, "[repair price]"), ReadInt(at + 2, "[repair price]"));
                        }
                        if (at == tokens.Count) throw new InvalidDataException($"物品 {id} 的 [level linear ability] 区段截断。");
                        break;
                    case "[all skill item]" when equipment:
                        // The nested skill condition has its own [value] field.
                        while (++at < tokens.Count && !(tokens[at].Type == 5 && tokens[at].Text == "[/all skill item]")) { }
                        if (at == tokens.Count) throw new InvalidDataException($"物品 {id} 的 [all skill item] 区段截断。");
                        break;
                    case "[price]": gold = ReadInt(at + 1, "[price]"); break;
                    case "[attach type]":
                        if (at + 1 >= tokens.Count || tokens[at + 1] is not { Type: 7, Text: { } attachment })
                            throw new InvalidDataException($"物品 {id} 的 [attach type] 缺少类型名称。");
                        if (attachment is "[free]" or "[trade]" or "[trade delete]" or "[sealing]" or "[account]" ||
                            equipment && attachment == "[sealing trade]" || stackable && attachment == "[trade limit]")
                            attachType = attachment;
                        break;
                    case "[rarity]": rarity = ReadInt(at + 1, "[rarity]"); break;
                    case "[guild power war point]": guildPoints = ReadInt(at + 1, "[guild power war point]"); break;
                    case "[user power war point]": userPoints = ReadInt(at + 1, "[user power war point]"); break;
                    case "[usable period]": period = ReadInt(at + 1, "[usable period]"); break;
                    case "[expiration date]": expirationDate = ReadInt(at + 1, "[expiration date]"); break;
                    case "[maximum level]" when equipment: maximumLevel = ReadInt(at + 1, "[maximum level]"); break;
                    case "[usable period after unsealing]" when equipment: unsealPeriod = ReadInt(at + 1, "[usable period after unsealing]"); break;
                    case "[required skill]" when equipment: requiredSkill = ReadInt(at + 1, "[required skill]"); break;
                    case "[control index]" when equipment: controlIndex = ReadInt(at + 1, "[control index]"); break;
                    case "[trade limit max]" when stackable:
                        if (at + 1 < tokens.Count && tokens[at + 1].Type is 2 or 3 or 4)
                            tradeLimit = ReadInt(at + 1, "[trade limit max]");
                        break;
                    case "[minimum level]": level = ReadInt(at + 1, "[minimum level]"); break;
                    case "[stack limit]" when stackable: limit = ReadInt(at + 1, "[stack limit]"); break;
                    case "[durability]" when equipment: durability = ReadInt(at + 1, "[durability]"); break;
                    case "[upgrade cost discount]" when equipment: upgradeCostDiscount = NumericFloat(at + 1, "[upgrade cost discount]"); break;
                    case "[upgrade prob increase]" when equipment: upgradeProbabilityIncrease = NumericFloat(at + 1, "[upgrade prob increase]"); break;
                    case "[equipment reinforcement ticket]" when stackable:
                        reinforceTicket = true;
                        reinforceValue = ReadInt(at + 1, "[equipment reinforcement ticket]");
                        reinforceRate = ReadInt(at + 2, "[equipment reinforcement ticket]");
                        break;
                    case "[equipment amplify reinforcement ticket]" when stackable:
                        amplificationTicket = (ReadInt(at + 1, "[equipment amplify reinforcement ticket]"),
                            ReadInt(at + 2, "[equipment amplify reinforcement ticket]"));
                        break;
                    case "[amplification random value]" when stackable:
                        randomAmplifyRates ??= new();
                        while (at + 2 < tokens.Count && tokens[at + 1].Type is 2 or 3 or 4 && tokens[at + 2].Type is 2 or 3 or 4)
                        {
                            int value = ReadInt(++at, "[amplification random value]");
                            randomAmplifyRates.TryAdd(value, ReadInt(++at, "[amplification random value]"));
                        }
                        break;
                    case "[possible kiri protect]" when equipment:
                        allowsKiriProtection = true;
                        break;
                    case "[not amplify]" when equipment:
                        dropAmplificationIdentified = ReadInt(at + 1, "[not amplify]") == 1;
                        break;
                    case "[check usable itemlevel]" when stackable:
                        usableEquipmentLevel = (ReadInt(at + 1, "[check usable itemlevel]"),
                            ReadInt(at + 2, "[check usable itemlevel]"));
                        break;
                    case "[action type]" when stackable:
                        if (at + 1 < tokens.Count && tokens[at + 1] is { Type: 7, Text: "[portable upgrade]" })
                        {
                            int actionEnd = at + 2;
                            while (actionEnd < tokens.Count && tokens[actionEnd].Type != 5) actionEnd++;
                            if (actionEnd - (at + 2) != 2)
                                throw new InvalidDataException($"物品 {id} 的 portable upgrade 范围必须包含两个等级。");
                            portableUpgradeMinimum = tokens[at + 2].ScanInt("[portable upgrade]");
                            portableUpgradeMaximum = tokens[at + 3].ScanInt("[portable upgrade]");
                            if (portableUpgradeMinimum < 0 || portableUpgradeMaximum < portableUpgradeMinimum)
                                throw new InvalidDataException($"物品 {id} 的 portable upgrade 等级范围无效。");
                        }
                        break;
                    case "[packagable]": packagable = ReadInt(at + 1, "[packagable]") != 0; break;
                    case "[grade]": grade = ReadInt(at + 1, "[grade]"); break;
                    case "[value]": sellValue = ReadInt(at + 1, "[value]"); break;
                    case "[cash]": cash = ReadInt(at + 1, "[cash]"); break;
                    case "[medal]": medal = ReadInt(at + 1, "[medal]"); break;
                    case "[finish point price]": finishPoints = ReadInt(at + 1, "[finish point price]"); break;
                    case "[repair price]" when equipment: equipmentRepairPrice = ReadInt(at + 1, "[repair price]"); break;
                    case "[need material]":
                        needMaterialId = ReadInt(at + 1, "[need material]");
                        needMaterialCount = ReadInt(at + 2, "[need material]");
                        break;
                }
                if (tokens[at] is not { Type: 5, Text: "[impossible contents]" }) continue;
                while (at + 1 < tokens.Count && tokens[at + 1].Type == 7)
                {
                    string? content = tokens[++at].Text;
                    impossibleUpgrade |= equipment && content == "upgrade";
                    impossibleAmplify |= equipment && content == "amplify upgrade";
                    banRedeem |= content == "ban redeemitem";
                    cannotStoreInCharacterCargo |= content == "charac cargo";
                }
            }
            if (needMaterialId < -1 || needMaterialCount < 0 || needMaterialId == -1 && needMaterialCount != 0)
                throw new InvalidDataException($"物品 {id} 的素材价格值无效。");
            if (level < 0 || limit <= 0) throw new InvalidDataException($"物品 {id} 的等级或堆叠配置无效。");
            definition = new NativeItemDefinition(id, path, stackable, limit, durability, slot, level, jobs.ToArray(), stackable ? type : "")
            {
                Grade = grade,
                Growth = growsWithLevel ? new(beginLevel, endLevel, beginGrade, endGrade, beginCost, endCost) : null,
                Price = gold,
                // Both native loaders resolve an unspecified [value] after parsing the final [price].
                SellPrice = sellValue == -1 ? gold : sellValue,
                CashPrice = cash,
                WinPointPrice = medal,
                FinishPointPrice = finishPoints,
                GuildPowerPrice = guildPoints,
                UserPowerPrice = userPoints,
                NeedMaterialId = needMaterialId,
                NeedMaterialCount = needMaterialCount,
                RepairPrice = equipmentRepairPrice,
                MaximumLevel = maximumLevel,
                AttachType = attachType,
                PeriodDays = period,
                ExpirationDate = expirationDate,
                UnsealPeriodDays = unsealPeriod,
                TradeLimitCount = tradeLimit,
                RandomOption = equipment && tokens.Any(token => token.Type == 5 && token.Text == "[random option]"),
                Packagable = packagable,
                AuctionFree = tokens.Any(token => token.Type == 5 && token.Text == "[auction free]"),
                ImpossibleUpgrade = impossibleUpgrade,
                ImpossibleAmplify = impossibleAmplify,
                DropAmplificationIdentified = dropAmplificationIdentified,
                UpgradeLevels = upgradeLevels,
                UsableWorldMask = usableWorlds,
                BanRedeem = banRedeem,
                CannotStoreInCharacterCargo = cannotStoreInCharacterCargo,
                Rarity = rarity,
                UpgradeCostDiscount = upgradeCostDiscount,
                UpgradeProbabilityIncrease = upgradeProbabilityIncrease,
                ReinforceTicket = reinforceTicket,
                ReinforceValue = reinforceValue,
                ReinforceRate = reinforceRate,
                AmplificationTicket = amplificationTicket,
                RandomAmplifyRates = randomAmplifyRates,
                PortableUpgradeMinimum = portableUpgradeMinimum,
                PortableUpgradeMaximum = portableUpgradeMaximum,
                UsableEquipmentLevel = usableEquipmentLevel,
                AllowsKiriProtection = allowsKiriProtection,
                RequiredSkill = requiredSkill,
                ControlRateLimit = controlIndex,
                ExpertJobs = expertJobs.ToArray(),
                ResolveExpertLevel = (character, state) => NativeExpertJobCatalog.For(_archive)
                    .Level(character.Level, state.ExpertJobType, state.ExpertJobExperience)
            };
            _definitions.Add(id, definition); return definition;
        }

    }
}
