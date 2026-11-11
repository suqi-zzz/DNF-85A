using System.Runtime.CompilerServices;
using Native85Server.Data;

namespace Native85Server.Runtime;

internal sealed record NativeObjectGeneratedDrop(WorldItem Item, sbyte PacketValue01);

/// <summary>Production owner for tutorial drops whose complete 85A PVF/runtime path is available.</summary>
internal sealed class NativeTutorialMonsterDropGenerator
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeTutorialMonsterDropGenerator> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly NativeMonsterDropRules _rules;
    private readonly NativeMonsterDropTable _objectRules;
    private readonly NativeGoldLimits _goldLimits;
    private readonly NativeItemDropCatalog _items;
    private readonly NativeItemCatalog _itemDefinitions;
    private readonly NativeLuckRules _luck;
    private readonly NativeItemFarmingRules _itemFarming;
    private readonly NativeDungeonCatalog _dungeons;
    private readonly NativeMonsterDropScriptCatalog _monsterScripts;
    private readonly NativeMapCatalog _maps;
    private readonly NativeItemFactory _itemFactory;
    private readonly NativeMonsterDropRandomSuite _streams;
    private readonly NativeMonsterDropRandomSuite _objectStreams;
    private readonly NativeMonsterGeneratorRandom _itemRateRandom;
    private readonly NativeMonsterGeneratorRandom _objectItemRateRandom;
    private readonly NativeMonsterGeneratorRandom _randomOptionRandom;
    private readonly NativeMonsterGeneratorRandom _objectRandomOptionRandom;
    private readonly NativeMonsterGeneratorRandom _upgradeRandom;
    private readonly NativeMonsterGeneratorRandom _objectUpgradeRandom;
    private readonly NativeMonsterGeneratorRandom _worldRandom;
    private readonly NativeMonsterGeneratorRandom _dungeonRandom;

    internal static NativeTutorialMonsterDropGenerator For(NativePvfArchive archive)
        => Catalogs.GetValue(archive, value => new NativeTutorialMonsterDropGenerator(value,
            NativeItemGeneratorRandomOwners.For(value)));

    internal static NativeTutorialMonsterDropGenerator CreateForTest(NativePvfArchive archive, uint seed,
        NativeItemFactory? itemFactory = null)
        => new(archive, NativeItemGeneratorRandomOwners.Create(seed), itemFactory);

    internal static NativeTutorialMonsterDropGenerator CreateForTest(NativePvfArchive archive,
        NativeItemGeneratorRandomOwners owners, NativeItemFactory? itemFactory = null)
        => new(archive, owners, itemFactory);

    private NativeTutorialMonsterDropGenerator(NativePvfArchive archive,
        NativeItemGeneratorRandomOwners owners, NativeItemFactory? itemFactory = null)
    {
        _archive = archive;
        _itemFactory = itemFactory ?? NativeItemFactory.Standalone;
        _rules = NativeMonsterDropRules.For(archive, NativeClearRewardRules.Load(archive));
        _objectRules = _rules.Object;
        _goldLimits = NativeGoldLimits.Load(archive);
        _items = NativeItemDropCatalog.For(archive);
        _itemDefinitions = NativeItemCatalog.For(archive);
        _luck = NativeLuckRules.Load(archive);
        _itemFarming = NativeItemFarmingRules.For(archive);
        // The generator is cached per archive, so it must not pin one tutorial
        // dungeon. The client selects a dungeon per class (10000 for most, and
        // 10001/10002/10003 for the class-advance jobs), and the caller passes
        // the actually loaded scene.
        _dungeons = NativeDungeonCatalog.For(archive);
        _monsterScripts = NativeMonsterDropScriptCatalog.For(archive);
        _maps = NativeMapCatalog.For(archive);

        _streams = owners.Monster;
        _objectStreams = owners.Object;
        // These CGenerateRandomNumber, CMTRand and RandomOption owners are
        // separate from the main CMonsterDrop stream array.
        _itemRateRandom = owners.MonsterItemRate;
        _objectItemRateRandom = owners.ObjectItemRate;
        _randomOptionRandom = owners.MonsterRandomOption;
        _objectRandomOptionRandom = owners.ObjectRandomOption;
        _upgradeRandom = owners.MonsterUpgrade;
        _objectUpgradeRandom = owners.ObjectUpgrade;
        _worldRandom = owners.World;
        _dungeonRandom = owners.Dungeon;
    }

    internal IReadOnlyList<NativeObjectGeneratedDrop> GenerateObjectDrops(TutorialScene scene, int mapId)
    {
        if (!StringComparer.Ordinal.Equals(scene.ArchiveHash, _archive.ContentHash))
            throw new InvalidDataException("Native object-drop scene belongs to another PVF generation.");
        if (!scene.SpecialPassiveItemDrops.TryGetValue(mapId, out var actions) || actions.Length == 0)
            return [];
        if (!_dungeons.Index.ContainsKey(scene.DungeonId) || scene.BasisLevel is < 1 or > 200)
            throw new InvalidDataException("Native object-drop context does not belong to its pinned dungeon/PVF.");

        var dungeon = _dungeons.Get(scene.DungeonId);
        var generated = new List<NativeObjectGeneratedDrop>();
        foreach (var action in actions)
        {
            if (action.AssignmentIndex < 0 || action.AssignmentIndex >= dungeon.SpecialPassiveObjectItems.Count)
                throw new InvalidDataException("Native special passive-object action is outside its PVF assignment table.");

            var assignment = dungeon.SpecialPassiveObjectItems[action.AssignmentIndex];
            int level = assignment.DungeonLevel == -1 ? scene.BasisLevel : assignment.DungeonLevel;
            if (level is < 1 or > 200)
                throw new InvalidDataException("Native special passive-object level is outside the dungeon level range.");
            var context = new NativeMonsterDropContext(level, 0, level, 0, 1, 0, 100);
            var randomItems = new List<WorldItem>();
            for (int attempt = 0; attempt < action.RandomDropCount; attempt++)
                GenerateObjectRandom(context, randomItems);
            foreach (var item in randomItems)
                generated.Add(new(item, action.PacketValue01));

            for (int attempt = 0; attempt < action.AssignedItemCount; attempt++)
            {
                uint draw = _objectStreams.Normal.Draw(2, 10000);
                int? itemId = SelectStrictWeighted(assignment.Items, draw);
                if (itemId is int selected)
                    generated.Add(new(CreateObjectSpecificItem(selected), action.PacketValue01));
            }

            // The native map builder calls CDungeonDrop for every inserted
            // object item, even when the PVF table is empty, so retain its draw.
            uint dungeonDraw = _dungeonRandom.Draw(1, 10000);
            int? dungeonItem = SelectStrictWeighted(dungeon.ObjectDropItems, dungeonDraw);
            if (dungeonItem is int dungeonItemId)
                generated.Add(new(CreateObjectSpecificItem(dungeonItemId), action.PacketValue01));
        }
        return generated;
    }

    private void GenerateObjectRandom(NativeMonsterDropContext context, List<WorldItem> generated)
    {
        int goldThreshold = NativeMonsterDropThresholds.Gold(_objectRules, context);
        if (_objectStreams.Normal.Draw(0, 10000) < (uint)goldThreshold)
        {
            if (!_rules.CommonGoldRanges.TryGetValue(context.CharacterLevel, out var range))
                throw new InvalidDataException($"Native object-drop gold table lacks level {context.CharacterLevel}.");
            int amount = range.Base + _itemFactory.Random.Range(-range.Deviation, range.Deviation)
                * range.Base / 100;
            generated.Add(new WorldItem("ground", 0, 0, Math.Max(1, amount), 0, true, int.MaxValue));
        }

        var noLuck = new NativeLuckContext([], 0, 0);
        for (int dropType = 1; dropType <= 4; dropType++)
        {
            int threshold = NativeMonsterDropThresholds.Item(_objectRules, context, dropType);
            uint probabilityDraw = _objectStreams.Normal.Draw(0, 10000);
            if (probabilityDraw > (uint)threshold) continue;

            int rarityBase = checked((dropType - 1) * 6);
            int rarity = _luck.SelectRarity(_objectRules.RarityDecisions
                    .Skip(rarityBase).Take(6).ToArray(),
                checked((int)_objectStreams.Normal.Draw(1, 1_000_000)), dropType, noLuck);
            if (dropType == 2)
            {
                var option = NativeRandomOptionCatalog.For(_archive)
                    .ChooseItem(rarity, context.CharacterLevel, _objectRandomOptionRandom);
                if (option.ItemId is not null)
                    throw new NotSupportedException("Native object drop selected a random-option item without its complete item owner.");
                rarity = option.Rarity;
            }

            var pool = _items.MonsterPool(_objectRules, dropType, rarity, context.CharacterLevel);
            if (pool.Rows.Count == 0) continue;
            var selectedItem = pool.AtInclusiveDraw(_objectItemRateRandom.Draw(0, pool.TotalWeight));
            if (selectedItem == null) continue;
            var definition = _itemDefinitions.Get(selectedItem.Id);
            if (dropType == 2)
            {
                if (selectedItem.Rarity > 1 || definition.InventoryCategory != 1
                    || definition.EquipmentSlot == 12 || definition.RandomOption
                    || definition.AttachType != "[free]")
                    throw new NotSupportedException($"Native object equipment {definition.Id} requires a complete equipment/random-option owner.");
                int upgradeLevel = context.CharacterLevel - selectedItem.Grade;
                int grade = _itemFarming.GenerateEquipmentGrade(upgradeLevel,
                    limit => _objectUpgradeRandom.Draw(0, limit));
                int upgrade = definition.CanNormalUpgrade
                    ? _itemFarming.GenerateUpgrade(selectedItem.Rarity, upgradeLevel,
                        limit => _objectUpgradeRandom.Draw(0, limit))
                    : 0;
                generated.Add(_itemFactory.CreateMonsterEquipment(definition, selectedItem.Rarity,
                    grade, upgrade > 0 ? upgrade & 31 : 0, _itemFarming.DamagedEquipmentRatio));
                continue;
            }
            if (!definition.Stackable || definition.RandomOption || definition.AttachType == "[trade limit]"
                || definition.InventoryCategory is not (2 or 3 or 4 or 9 or 10))
                throw new NotSupportedException($"Native object item {definition.Id} requires an unsupported inventory owner.");
            generated.Add(_itemFactory.CreateMonsterStackable(definition, 1).Item);
        }
    }

    private WorldItem CreateObjectSpecificItem(int itemId)
    {
        if (itemId <= 0) throw new InvalidDataException("Native object item assignment contains a non-item index.");
        var definition = _itemDefinitions.Get(itemId);
        if (definition.Stackable)
            return _itemFactory.CreateMonsterStackable(definition, 1).Item;
        if (!_items.Definitions.TryGetValue(itemId, out var dropDefinition)
            || dropDefinition.Rarity > 1 || dropDefinition.SpecialMonsterDrop || dropDefinition.RandomOption)
            throw new NotSupportedException($"Native assigned object equipment {itemId} needs its rarity/amplifier/random-option owner.");
        return _itemFactory.CreateObjectSpecificEquipment(definition, _itemFarming.DamagedEquipmentRatio);
    }

    internal static int? SelectStrictWeighted(IReadOnlyList<NativeDungeonItemRate> items, uint draw)
    {
        if (draw > 10000) throw new ArgumentOutOfRangeException(nameof(draw));
        int cumulative = 0;
        foreach (var item in items)
        {
            if (item.Rate < 0) throw new InvalidDataException("Native object-item weight cannot be negative.");
            cumulative = checked(cumulative + item.Rate);
            if (draw < (uint)cumulative) return item.ItemId;
        }
        return null;
    }

    internal IReadOnlyList<WorldItem> Generate(TutorialScene scene, int mapId,
        TutorialMonster monster, byte suppressRandomDrop, int characterLevel = 1, int characterMoney = 0,
        int? characterLuckPoint = 0, Action<string>? onUnsupportedEquipment = null)
    {
        if (suppressRandomDrop == 1 || monster.Team != 100)
            return [];
        if (!_dungeons.Index.ContainsKey(scene.DungeonId) || scene.BasisLevel is < 1 or > 200
            || monster.Level is < 1 or > 200)
            throw new InvalidDataException("Tutorial drop context does not belong to its pinned native dungeon/PVF.");
        var dungeon = _dungeons.Get(scene.DungeonId);
        uint mapCap = _maps.MonsterDropCap(mapId, _rules.MaximumMonsterDropPerMap);
        if (mapCap != 0)
            throw new NotSupportedException("Native tutorial monster-drop cap selection requires the room's complete kill-count history.");

        ValidateNoUnmodeledTutorialRoutes(scene, dungeon, monster, mapId, characterLevel);

        int role = NativeDungeonKillStatistics.MonsterRole(monster.Kind);
        int levelMoneyLimit = _goldLimits.AtLevel(characterLevel);
        int bourgeoisRate = levelMoneyLimit > 0 ? unchecked(100 * characterMoney / levelMoneyLimit) : 0;
        var context = new NativeMonsterDropContext(characterLevel, role, scene.BasisLevel,
            0, 1, bourgeoisRate, 100);
        var luckContext = new NativeLuckContext([characterLuckPoint], 0, 0);
        var generated = new List<WorldItem>();
        ConsumeEmptySpecialRoutes(context, monster.RandomDropCount);
        for (int attempt = 0; attempt < monster.RandomDropCount; attempt++)
        {
            int goldThreshold = NativeMonsterDropThresholds.Gold(_rules.Normal, context);
            uint goldDraw = _streams.Normal.Draw(0, 10000);
            if (NativeMonsterDropThresholds.PassesGoldDraw(goldThreshold, goldDraw))
                GenerateGold(monster, context, generated);

            for (int dropType = 1; dropType <= 4; dropType++)
            {
                int threshold = NativeMonsterDropThresholds.Item(_rules.Normal, context,
                    dropType, marketDropRate: 1, firstKillScale: 1, randomDropScale: 1);
                uint probabilityDraw = _streams.Normal.Draw(0, 10000);
                if (probabilityDraw > (uint)threshold) continue;

                uint rarityDraw = _streams.Normal.Draw(1, 1_000_000);
                if (dropType == 2 && characterLuckPoint == null)
                {
                    onUnsupportedEquipment?.Invoke($"missing-luckpoint level={context.CharacterLevel}");
                    continue;
                }
                int rarityBase = checked((dropType - 1) * 6);
                int rarity = _luck.SelectRarity(_rules.Normal.RarityDecisions
                        .Skip(rarityBase).Take(6).ToArray(), checked((int)rarityDraw), dropType, luckContext);
                if (dropType == 2)
                {
                    var randomOption = NativeRandomOptionCatalog.For(_archive)
                        .ChooseItem(rarity, context.CharacterLevel, _randomOptionRandom);
                    if (randomOption.ItemId is { } randomOptionItem)
                    {
                        onUnsupportedEquipment?.Invoke($"random-option item={randomOptionItem} rarity={randomOption.Rarity} level={context.CharacterLevel}");
                        continue;
                    }
                    rarity = randomOption.Rarity;
                }
                var pool = _items.MonsterPool(_rules.Normal, dropType, rarity, context.CharacterLevel);
                if (pool.Rows.Count == 0) continue;
                uint itemDraw = _itemRateRandom.Draw(0, pool.TotalWeight);
                NativeItemDropDefinition? selectedItem = dropType == 2
                    ? pool.AtInclusiveDraw(itemDraw)
                    : _items.SelectMonsterItem(_rules.Normal, dropType, rarity, context.CharacterLevel,
                        randomOptionDraws: null, ordinaryPoolDraw: itemDraw).Item;
                if (selectedItem == null) continue;
                if (dropType == 2)
                {
                    var definition = _itemDefinitions.Get(selectedItem.Id);
                    if (selectedItem.Rarity > 1 || definition.InventoryCategory != 1
                        || definition.EquipmentSlot == 12 || definition.RandomOption
                        || definition.AttachType != "[free]")
                    {
                        onUnsupportedEquipment?.Invoke($"item={selectedItem.Id} rarity={selectedItem.Rarity} level={context.CharacterLevel} category={definition.InventoryCategory} randomOption={definition.RandomOption} attach={definition.AttachType}");
                        continue;
                    }

                    int upgradeDungeonLevel = context.CharacterLevel - selectedItem.Grade;
                    int itemGrade = _itemFarming.GenerateEquipmentGrade(upgradeDungeonLevel,
                        limit => _upgradeRandom.Draw(0, limit));
                    int upgrade = definition.CanNormalUpgrade
                        ? _itemFarming.GenerateUpgrade(selectedItem.Rarity, upgradeDungeonLevel,
                            limit => _upgradeRandom.Draw(0, limit))
                        : 0;
                    generated.Add(_itemFactory.CreateMonsterEquipment(definition,
                        selectedItem.Rarity, itemGrade, upgrade > 0 ? upgrade & 31 : 0,
                        _itemFarming.DamagedEquipmentRatio));
                    continue;
                }
                if (!selectedItem.Stackable)
                    throw new NotSupportedException($"Selected tutorial monster item {selectedItem.Id} requires a complete equipment Inven_Item owner.");
                var created = _itemFactory.CreateMonsterStackable(
                    _itemDefinitions.Get(selectedItem.Id), 1);
                generated.Add(created.Item);
            }
        }

        ConsumeEmptyMonsterSpecificRoutes(monster);
        ConsumeEmptyDungeonAndWorldRoutes(monster, context);
        return generated;
    }

    private void GenerateGold(TutorialMonster monster, NativeMonsterDropContext context,
        List<WorldItem> generated)
    {
        if (!_rules.CommonGoldRanges.TryGetValue(context.CharacterLevel, out var range))
            throw new InvalidDataException($"Native common gold table lacks tutorial monster level {context.CharacterLevel}.");
        int amount = range.Base + _itemFactory.Random.Range(-range.Deviation, range.Deviation)
            * range.Base / 100;
        ushort goldCount = 1;
        ushort multiplier = 100;
        if (context.MonsterRole == 3)
        {
            int normalRate = _rules.Normal.BossConditionRates[0];
            int bossRate = _rules.Normal.BossConditionRates[1];
            bool bossSelection = bossRate > (int)_streams.Normal.Draw(0, checked((uint)(normalRate + bossRate)));
            int selection = bossSelection ? 1 : 0;
            int quantityAt = selection * 2;
            int minimum = _rules.Normal.BossGoldQuantities[quantityAt];
            int maximum = _rules.Normal.BossGoldQuantities[quantityAt + 1];
            goldCount = checked((ushort)(minimum + _streams.Normal.Draw(0, checked((uint)(maximum - minimum)))));
            multiplier = _rules.Normal.BossGoldVolumes[selection];
            amount = amount * multiplier / 100;
        }
        amount = Math.Max(1, amount);
        for (int index = 0; index < goldCount; index++)
            generated.Add(new WorldItem("ground", 0, 0, amount, 0, true, int.MaxValue));
    }

    private void ValidateNoUnmodeledTutorialRoutes(TutorialScene scene, NativeDungeonDefinition dungeon,
        TutorialMonster monster, int mapId, int characterLevel)
    {
        var script = _monsterScripts.Get(monster.Id);
        if (script.DropKinds.Values.Any(rows => rows.Length != 0) || script.SpecificRateItems.Count != 0
            || script.CatchItems.Count != 0 || script.AvatarDrop?.DropCount > 0
            || script.BaseIndependentDrops.Count != 0
            || dungeon.MonsterDropItems.Count != 0)
            throw new NotSupportedException($"Tutorial monster {monster.Id} has a native specific/auxiliary/dungeon drop route not yet materialized.");

        for (int dropType = 1; dropType <= 4; dropType++)
        for (int rarity = 0; rarity <= 5; rarity++)
        {
            if (_items.SpecialMonsterPool(_rules.Extra, dropType, rarity, characterLevel, 0, 0).Rows.Count != 0)
                throw new NotSupportedException($"Tutorial map {mapId} has an enabled special monster drop pool.");
            var normalPool = _items.MonsterPool(_rules.Normal, dropType, rarity, characterLevel);
            if (dropType == 2)
            {
                continue;
            }

            foreach (var row in normalPool.Rows)
            {
                var definition = _itemDefinitions.Get(row.Item.Id);
                if (!definition.Stackable || definition.RandomOption || definition.AttachType == "[trade limit]"
                    || definition.InventoryCategory is not (2 or 3 or 4 or 9 or 10))
                    throw new NotSupportedException($"Tutorial monster pool item {definition.Id} requires an unsupported inventory/amplifier owner.");
            }
        }

        var world = monster.Level == 1 ? _rules.WorldWarArea : _rules.World;
        if (world.At(monster.Level).Items.Any(item => item.Weight > 0))
            throw new NotSupportedException("Tutorial world-drop table contains items but its independent output owner is incomplete.");
    }

    private void ConsumeEmptySpecialRoutes(NativeMonsterDropContext context, int attemptCount)
    {
        for (int attempt = 0; attempt < attemptCount; attempt++)
        for (int dropType = 1; dropType <= 4; dropType++)
        {
            int threshold = NativeMonsterDropThresholds.Item(_rules.Extra, context, dropType);
            uint probability = _streams.Extra.Draw(0, 10000);
            if (probability > (uint)threshold) continue;
            _ = _streams.Extra.Draw(1, 1_000_000);
            for (int rarity = 0; rarity <= 5; rarity++)
                if (_items.SpecialMonsterPool(_rules.Extra, dropType, rarity,
                        context.CharacterLevel, context.Difficulty, 0).Rows.Count != 0)
                    throw new NotSupportedException("Tutorial extra-drop candidate became available; its map-item owner is not implemented.");
        }
    }

    private void ConsumeEmptyMonsterSpecificRoutes(TutorialMonster monster)
    {
        if (monster.Kind > 4) return; // HellParty specific items have a separate unsupported owner.
        for (int index = 0; index < monster.SpecificDropCount; index++)
            _ = _streams.Normal.Draw(2, 10000);
        if (monster.Kind != 0) _ = _streams.Normal.Draw(2, 10000);
    }

    private void ConsumeEmptyDungeonAndWorldRoutes(TutorialMonster monster,
        NativeMonsterDropContext context)
    {
        _ = _dungeonRandom.Draw(1, 10000);
        var world = monster.Level == 1 ? _rules.WorldWarArea : _rules.World;
        int routineCount = _rules.DropRoutineForParty(1);
        var row = world.At(monster.Level);
        if (row.TotalWeight != 0)
            throw new NotSupportedException("Tutorial world-drop row is nonempty but its independent generator has not been materialized.");
        int threshold = checked(context.StandardDropRate * row.TotalWeight / 100);
        for (int routine = 0; routine < routineCount; routine++)
        {
            uint chance = _worldRandom.Draw(0, 100000);
            if (chance <= (uint)threshold) _ = _worldRandom.Draw(1, checked((uint)row.TotalWeight));
        }
    }
}
