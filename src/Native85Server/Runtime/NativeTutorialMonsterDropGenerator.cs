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
    private readonly NativeItemFactory _itemFactory;
    private readonly NativeMonsterDropRandomSuite _streams;
    private readonly NativeMonsterDropRandomSuite _objectStreams;
    private readonly NativeMonsterGeneratorRandom _itemRateRandom;
    private readonly NativeMonsterGeneratorRandom _hellItemRate, _hellOptionRandom;
    private readonly NativeMonsterGeneratorRandom _objectItemRateRandom;
    private readonly NativeMonsterGeneratorRandom _randomOptionRandom;
    private readonly NativeMonsterGeneratorRandom _objectRandomOptionRandom;
    private readonly NativeMonsterGeneratorRandom _upgradeRandom;
    private readonly NativeMonsterGeneratorRandom _objectUpgradeRandom;
    private readonly NativeMonsterGeneratorRandom _worldRandom;
    private readonly NativeMonsterGeneratorRandom _pcWorldRandom, _pcWorld2Random;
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

        _streams = owners.Monster;
        _objectStreams = owners.Object;
        // These CGenerateRandomNumber, CMTRand and RandomOption owners are
        // separate from the main CMonsterDrop stream array.
        _itemRateRandom = owners.MonsterItemRate;
        _hellItemRate = owners.HellItemRate;
        _hellOptionRandom = owners.HellRandomOption;
        _objectItemRateRandom = owners.ObjectItemRate;
        _randomOptionRandom = owners.MonsterRandomOption;
        _objectRandomOptionRandom = owners.ObjectRandomOption;
        _upgradeRandom = owners.MonsterUpgrade;
        _objectUpgradeRandom = owners.ObjectUpgrade;
        _worldRandom = owners.World;
        _pcWorldRandom = owners.PcWorld;
        _pcWorld2Random = owners.PcWorld2;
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
            var context = new NativeMonsterDropContext(level, 0, level, scene.Difficulty, 1, 0, 100);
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
            int? selectedId=null;
            if (dropType==2)
            {
                var option=NativeRandomOptionCatalog.For(_archive).ChooseItem(rarity,context.CharacterLevel,_objectRandomOptionRandom);
                selectedId=option.ItemId;
                rarity=option.Rarity;
            }
            if(selectedId==null)
            {
                var pool=_items.MonsterPool(_objectRules,dropType,rarity,context.CharacterLevel);
                if(pool.Rows.Count==0) continue;
                selectedId=pool.AtInclusiveDraw(_objectItemRateRandom.Draw(0,pool.TotalWeight))?.Id;
            }
            if(selectedId==null) continue;
            var definition=_itemDefinitions.Get(selectedId.Value);
            if(dropType==2)
            {
                if(!CanDropGear(definition)) throw new NotSupportedException($"物件掉落需要专用背包：{definition.Id}");
                generated.Add(_itemFactory.CreateFarmingEquipment(definition,context.CharacterLevel,_archive,_itemFarming,_objectUpgradeRandom));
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
        if (definition.RandomOption)
            throw new NotSupportedException($"Native assigned object equipment {itemId} requires random-option generation.");
        return _itemFactory.CreateObjectSpecificEquipment(definition, _itemFarming.DamagedEquipmentRatio, _archive);
    }

    private static bool CanDropGear(NativeItemDefinition item) => item.IsCreatureArtifact || item.InventoryCategory==1 &&
        (item.EquipmentSlot==11 || item.EquipmentSlot is >=13 and <=22) &&
        item.AttachType is "[free]" or "[sealing]" or "[trade]" or "[account]" or "[trade delete]";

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
        int? characterLuckPoint = 0, Action<string>? onUnsupportedEquipment = null, bool dropLimitExcluded = false,
        bool markCompleted = false, IReadOnlyList<int?>? partyLuck = null,NativeLootLuck? lootLuck=null, int standardDropRate=100,int tableRatio=1,
        bool finishedHellGroup=false,int growthMembers=0,(bool First,bool Second) pcDrops=default)
    {
        if (suppressRandomDrop == 1 || monster.Team != 100)
            return [];
        if (!_dungeons.Index.ContainsKey(scene.DungeonId) || scene.BasisLevel is < 1 or > 200
            || monster.Level is < 1 or > 200)
            throw new InvalidDataException("Tutorial drop context does not belong to its pinned native dungeon/PVF.");
        var dungeon = _dungeons.Get(scene.DungeonId);
        var generated = new List<WorldItem>();
        if (dropLimitExcluded)
        {
            if (monster.HellGroupOrder != 0)
            {
                var hellContext = new NativeMonsterDropContext(monster.Level, 0, scene.BasisLevel, scene.Difficulty,
                    partyLuck?.Count ?? 1, 0, standardDropRate);
                GenerateHellSpecific(monster, hellContext, new(lootLuck?.Points ?? partyLuck ?? [characterLuckPoint], 0, 0),
                    lootLuck, markCompleted, finishedHellGroup, generated, onUnsupportedEquipment);
            }
            GenerateDungeonItem(dungeon, generated);
            return generated;
        }

        int role = NativeDungeonKillStatistics.MonsterRole(monster.Kind);
        int levelMoneyLimit = _goldLimits.AtLevel(characterLevel);
        int bourgeoisRate = levelMoneyLimit > 0 ? (int)(100L * characterMoney / levelMoneyLimit) : 0;
        int premiumRate=0;
        if (growthMembers>0 && monster.Kind==3 && monster.HellGroupOrder==0 && dungeon.BloodDungeonType==0 &&
            !dungeon.DeclaredTags.Overlaps(["[ancient dungeon]","[dimension dungeon]","[tower of despair]"]))
            premiumRate=NativeCeraCatalog.For(_archive).GrowthContract.IndependentDropPercent[growthMembers-1];
        int[]? upgradeBonus=null;
        foreach(var buff in scene.ChampionBuffs.Values)
        {
            if(buff.Effect=="unique_rarity_item_drop_rate") premiumRate=Math.Max(premiumRate,buff.Values[1]);
            if(buff.Effect=="upgrade_random_item_drop_rate") upgradeBonus=buff.Values;
        }
        // _MakeDropItems fills the generator's character_level field from the monster.
        var context = new NativeMonsterDropContext(monster.Level, role, scene.BasisLevel,
            scene.Difficulty, partyLuck?.Count ?? 1, bourgeoisRate, standardDropRate,tableRatio,premiumRate);
        var luckContext = new NativeLuckContext(lootLuck?.Points ?? partyLuck ?? [characterLuckPoint], 0, 0);
        return GenerateKillDrops(dungeon,monster,context,luckContext,characterLuckPoint,lootLuck,markCompleted,onUnsupportedEquipment,false,finishedHellGroup,pcDrops,upgradeBonus);
    }

    internal IReadOnlyList<WorldItem> TournamentDrops(NativeTournamentRun run,LoadedCharacter owner,NativeLootLuck luck,
        int rate,int tableRatio,(bool First,bool Second) pcDrops,Action<string> onUnsupported)
    {
        var monster=run.Opponent;
        int limit=_goldLimits.AtLevel(owner.Character.Level);
        int ratio=limit>0 ? (int)(100L*owner.State.Money/limit) : 0;
        var context=new NativeMonsterDropContext(monster.Level,NativeDungeonKillStatistics.MonsterRole(monster.Kind),
            run.Dungeon.BasisLevel,run.Difficulty,1,ratio,rate,tableRatio);
        return GenerateKillDrops(run.Dungeon,monster,context,new(luck.Points,0,0),owner.State.LuckPoint,luck,false,
            onUnsupported,false,pcDrops:pcDrops);
    }

    internal IReadOnlyList<WorldItem> WarDrops(NativeDungeonDefinition dungeon,WarFieldMonster mob,LoadedCharacter? target)
    {
        int limit=target==null ? 0 : _goldLimits.AtLevel(target.Character.Level);
        int ratio=limit>0 ? (int)(100L*target!.State.Money/limit) : 0;
        var monster=new TutorialMonster(mob.Item,mob.Level,mob.Group,100,0);
        var context=new NativeMonsterDropContext(mob.Level,mob.Group,dungeon.BasisLevel,1,1,ratio,100);
        return GenerateKillDrops(dungeon,monster,context,new NativeLuckContext([0],0,0),0,null,false,null,true);
    }

    private IReadOnlyList<WorldItem> GenerateKillDrops(NativeDungeonDefinition dungeon,TutorialMonster monster,NativeMonsterDropContext context,
        NativeLuckContext luckContext,int? characterLuckPoint,NativeLootLuck? lootLuck,bool markCompleted,Action<string>? onUnsupportedEquipment,bool warArea,
        bool finishedHellGroup=false,(bool First,bool Second) pcDrops=default,int[]? upgradeBonus=null)
    {
        var generated=new List<WorldItem>();
        ConsumeSpecialRoutes(context, monster.RandomDropCount, onUnsupportedEquipment);
        int attempts=monster.RandomDropCount;
        if(upgradeBonus!=null && _itemFactory.Random.GetRandInt(100)<upgradeBonus[2]) attempts++;
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            bool extra=attempt==monster.RandomDropCount;
            int goldThreshold = NativeMonsterDropThresholds.Gold(_rules.Normal, context);
            uint goldDraw = _streams.Normal.Draw(0, 10000);
            if (!extra && NativeMonsterDropThresholds.PassesGoldDraw(goldThreshold, goldDraw))
                GenerateGold(monster, context, generated);

            for (int dropType = 1; dropType <= 4; dropType++)
            {
                int threshold = NativeMonsterDropThresholds.Item(_rules.Normal, context,
                    dropType, marketDropRate: 1, firstKillScale: 1, randomDropScale: 1);
                uint probabilityDraw = _streams.Normal.Draw(0, 10000);
                if (probabilityDraw > (uint)threshold) continue;

                uint rarityDraw = _streams.Normal.Draw(1, 1_000_000);
                if(extra && dropType!=2) continue;
                if (dropType == 2 && characterLuckPoint == null)
                {
                    onUnsupportedEquipment?.Invoke($"missing-luckpoint level={context.CharacterLevel}");
                    continue;
                }
                int rarityBase = checked((dropType - 1) * 6);
                int rarity = _luck.SelectRarity(_rules.Normal.RarityDecisions
                        .Skip(rarityBase).Take(6).ToArray(), checked((int)rarityDraw), dropType, luckContext);
                int? id=null;
                if (dropType==2)
                {
                    var selected=NativeRandomOptionCatalog.For(_archive).ChooseItem(rarity,context.CharacterLevel,_randomOptionRandom);
                    id=selected.ItemId; rarity=selected.Rarity;
                }
                if(id==null)
                {
                    var pool=_items.MonsterPool(_rules.Normal,dropType,rarity,context.CharacterLevel);
                    if(pool.Rows.Count==0) continue;
                    id=pool.AtInclusiveDraw(_itemRateRandom.Draw(0,pool.TotalWeight))?.Id;
                }
                if(id==null) continue;
                var selectedItem=_items.Definitions[id.Value];
                if(dropType==2)
                {
                    var definition=_itemDefinitions.Get(selectedItem.Id);
                    if(!CanDropGear(definition))
                    {
                        onUnsupportedEquipment?.Invoke($"item={definition.Id} category={definition.InventoryCategory} attach={definition.AttachType}");
                        continue;
                    }
                    var equipment=_itemFactory.CreateFarmingEquipment(definition,context.CharacterLevel,_archive,_itemFarming,_upgradeRandom);
                    int upgrade=equipment.Attributes&31;
                    if(extra && (upgrade<upgradeBonus![0] || upgrade>upgradeBonus[1])) continue;
                    generated.Add(equipment);
                    lootLuck?.Spend(definition,_luck);
                    continue;
                }
                var stackable = _itemDefinitions.Get(selectedItem.Id);
                if (!stackable.Stackable || stackable.RandomOption || stackable.AttachType == "[trade limit]"
                    || stackable.InventoryCategory is not (2 or 3 or 4 or 9 or 10))
                {
                    onUnsupportedEquipment?.Invoke($"random-drop item={selectedItem.Id} category={stackable.InventoryCategory}");
                    continue;
                }
                var created = _itemFactory.CreateMonsterStackable(
                    stackable, 1);
                generated.Add(created.Item);
            }
        }

        if (monster.HellGroupOrder != 0)
            GenerateHellSpecific(monster, context, luckContext, lootLuck, markCompleted, finishedHellGroup, generated, onUnsupportedEquipment);
        else
            GenerateMonsterSpecificItems(monster, context, markCompleted, generated, onUnsupportedEquipment);
        GenerateDungeonItem(dungeon, generated);
        bool warTable=warArea || monster.Level==1;
        GenerateWorldItems(monster,context,generated,onUnsupportedEquipment,warTable ? _rules.WorldWarArea : _rules.World,
            _worldRandom,_rules.DropRoutineForParty(context.PartyMemberCount));
        if(pcDrops.First) GenerateWorldItems(monster,context,generated,onUnsupportedEquipment,
            warTable ? _rules.PcRoomWarArea : _rules.PcRoomWorld,_pcWorldRandom,1);
        if(pcDrops.Second) GenerateWorldItems(monster,context,generated,onUnsupportedEquipment,
            warTable ? _rules.PcRoomWarArea : _rules.PcRoomWorld2,_pcWorld2Random,1);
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

    private void ConsumeSpecialRoutes(NativeMonsterDropContext context, int attemptCount, Action<string>? onUnsupported)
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
                {
                    onUnsupported?.Invoke($"extra-drop pool type={dropType} level={context.CharacterLevel}");
                    break;
                }
        }
    }

    private void GenerateMonsterSpecificItems(TutorialMonster monster, NativeMonsterDropContext context, bool markCompleted,
        List<WorldItem> generated, Action<string>? onUnsupported)
    {
        if (monster.Kind > 4) return;
        var script = _monsterScripts.Get(monster.Id);
        GenerateScriptDrops(script, monster.Level, context, markCompleted, generated, onUnsupported);
        void Select(int kind)
        {
            int draw = checked((int)_streams.Normal.Draw(2, 10000));
            int alternative = script.UsesSpecificRateItems ? _itemFactory.Random.GetRandInt(script.SpecificDropTotalRate) : 0;
            int itemId = script.SelectSpecificItem(kind, draw, alternative);
            if (itemId > 0) AddSelectedItem(itemId, generated, onUnsupported, typeOne: true);
        }
        for (int i = 0; i < monster.SpecificDropCount; i++) Select(0);
        if (monster.Kind != 0) Select(monster.Kind);
    }

    private void GenerateScriptDrops(NativeMonsterDropScript script, int level, NativeMonsterDropContext context,
        bool markCompleted, List<WorldItem> generated, Action<string>? onUnsupported)
    {
        foreach (var entry in script.BaseIndependentDrops)
            GenerateIndependentItems(entry, level, context, generated, onUnsupported);
        if (script.AvatarDrop?.DropCount > 0)
            onUnsupported?.Invoke($"monster={script.MonsterId} avatar={script.AvatarDrop.DropCount}");
        if (!markCompleted) return;
        foreach (var rule in script.CatchItems)
        {
            if (rule.Count <= 0 || rule.Probability <= 0 || rule.Probability <= _itemFactory.Random.GetRandInt(100)) continue;
            AddSelectedItem(rule.ItemId, generated, onUnsupported, typeOne: true, copies: rule.Count);
        }
    }

    private void GenerateHellSpecific(TutorialMonster monster, NativeMonsterDropContext context, NativeLuckContext luck,
        NativeLootLuck? lootLuck, bool markCompleted, bool finishedGroup, List<WorldItem> generated, Action<string>? onUnsupported)
    {
        var actor = _monsterScripts.Actor(monster.Id);
        var regular = _monsterScripts.Monster(monster.Id);
        if (actor != null) GenerateScriptDrops(actor, monster.Level, context, false, generated, onUnsupported);
        if (regular != null) GenerateScriptDrops(regular, monster.Level, context, markCompleted, generated, onUnsupported);
        if (!finishedGroup || (regular ?? actor)?.IsHellMonster != false) return;

        var table = _rules.Hell;
        int level = context.DungeonStandardLevel;
        if (!table.DifficultyProbabilities.Any(row => row.FirstLevel <= level && level <= row.LastLevel)) return;
        int threshold = NativeMonsterDropThresholds.HellItem(table, level, context.Difficulty, context.StandardDropRate);
        var thresholds = table.RarityDecisions.Skip((monster.HellDifficulty - 1) * 6).Take(6).ToArray();
        for (int i = 0; i < monster.SpecificDropCount; i++)
        {
            if (!NativeMonsterDropThresholds.PassesHellItemDraw(threshold, _streams.Hell.Draw(0, 1000))) continue;
            int rarity = _luck.SelectRarity(thresholds, (int)_streams.Hell.Draw(1, 1_000_000), 2, luck);
            var option = NativeRandomOptionCatalog.For(_archive).ChooseItem(rarity, level, _hellOptionRandom);
            int? id = option.ItemId;
            if (id == null)
            {
                var pool = _items.MonsterPool(table, 2, option.Rarity, level);
                if (pool.Rows.Count == 0) continue;
                id = pool.AtInclusiveDraw(_hellItemRate.Draw(0, pool.TotalWeight))?.Id;
            }
            if (id == null) continue;
            var definition = _itemDefinitions.Get(id.Value);
            generated.Add(_itemFactory.CreateHellEquipment(definition, _itemFarming.DamagedEquipmentRatio, _archive));
            lootLuck?.Spend(definition, _luck);
        }
    }

    private void GenerateDungeonItem(NativeDungeonDefinition dungeon, List<WorldItem> generated)
    {
        int? item = SelectStrictWeighted(dungeon.MonsterDropItems, _dungeonRandom.Draw(1, 10000));
        if (item.HasValue) generated.Add(CreateObjectSpecificItem(item.Value));
    }

    internal List<WorldItem> BossTowerDrops(TutorialMonster monster)
    {
        var script=monster.Kind==5 ? _monsterScripts.Actor(monster.Id) : _monsterScripts.Get(monster.Id);
        if(script==null) throw new InvalidDataException($"首领塔找不到 APC {monster.Id}。");
        // Solo CBossStage supplies monster level, member-count class 0 and party size 1.
        // The character-level and premium fields of its drop reference are zero.
        var context=new NativeMonsterDropContext(0,0,0,0,1,0,0);
        var items=new List<WorldItem>();
        foreach(var entry in script.BaseIndependentDrops)
            GenerateIndependentItems(entry,monster.Level,context,items,reason=>throw new InvalidDataException(reason));
        return items;
    }

    private void GenerateIndependentItems(NativeIndependentDropEntry entry, int monsterLevel,
        NativeMonsterDropContext context, List<WorldItem> generated, Action<string>? onUnsupported)
    {
        if ((entry.MinimumMonsterLevel != 0 || entry.MaximumMonsterLevel != 0)
            && (monsterLevel < entry.MinimumMonsterLevel || monsterLevel > entry.MaximumMonsterLevel)) return;
        int attempts = entry.AttemptsByPartyCount[context.PartyMemberCount - 1];
        if (entry.ItemId == 0 && entry.TotalItemWeight == 0)
        {
            if (attempts > 0) generated.Add(new WorldItem("ground", 0, 0, attempts, 0, true, int.MaxValue));
            return;
        }

        int rate = entry.DifficultyRates[context.Difficulty];
        int gap = context.CharacterLevel - monsterLevel;
        foreach (var control in NativeIndependentDropCatalog.For(_archive).RateControls)
        {
            if (control.ItemId != entry.ItemId || gap < control.MinimumGap || rate == 0) continue;
            float scale = 10000 - gap * control.RateScale;
            if (scale < 0) scale = 1;
            rate = (int)(rate * (double)(scale / 10000f));
        }
        if (entry.TotalItemWeight>0 && context.PremiumIndependentRate>0)
            rate=checked((int)((100L+context.PremiumIndependentRate)*rate/100));
        int accepted = 0;
        for (int i = 0; i < attempts; i++)
            if (rate > _itemFactory.Random.GetRandInt(1000000)) accepted++;
        accepted = Math.Min(accepted, entry.MaximumAccepted);
        if (accepted == 0) return;
        if (entry.TotalItemWeight == 0)
        {
            AddSelectedItem(entry.ItemId, generated, onUnsupported, typeOne: true, copies: accepted);
            return;
        }
        // The native loop initializes one Inven_Item outside the draw loop.
        // An inclusive draw at total weight keeps the previous item index.
        int selected = 0;
        for (int i = 0; i < accepted; i++)
        {
            int draw = _itemFactory.Random.GetRandInt(entry.TotalItemWeight);
            int cumulative = 0;
            foreach (var candidate in entry.Items)
            {
                cumulative += candidate.Weight;
                if (draw >= cumulative) continue;
                selected = candidate.ItemId;
                break;
            }
            if (selected > 0) AddSelectedItem(selected, generated, onUnsupported, typeOne: true);
        }
    }

    private void AddSelectedItem(int itemId, List<WorldItem> generated, Action<string>? onUnsupported, bool typeOne, int copies = 1)
    {
        var definition = _itemDefinitions.Get(itemId);
        bool supported = typeOne && !definition.Stackable ? CanDropGear(definition)
            : definition.AttachType is "[free]" or "[trade]" or "[account]" or "[trade delete]"
                && definition.InventoryCategory is 1 or 2 or 3 or 4 or 9 or 10;
        if (definition.RandomOption || !supported)
        {
            onUnsupported?.Invoke($"assigned item={itemId} category={definition.InventoryCategory} attach={definition.AttachType}");
            return;
        }
        if (copies > byte.MaxValue - generated.Count)
            throw new InvalidDataException("Monster drop rows exceed the death notification count.");
        var item = typeOne ? CreateObjectSpecificItem(itemId) : _itemFactory.CreateDefault(definition, 1, 0, addInfo: 1);
        for (int i = 0; i < copies; i++) generated.Add(item);
    }

    private void GenerateWorldItems(TutorialMonster monster, NativeMonsterDropContext context, List<WorldItem> generated,
        Action<string>? onUnsupported,NativeWorldDropTableData world,NativeMonsterGeneratorRandom random,int routineCount)
    {
        if (monster.Level > 199) return;
        var row = world.At(monster.Level);
        long threshold = (long)context.StandardDropRate * row.TotalWeight / 100;
        for (int routine = 0; routine < routineCount; routine++)
        {
            uint chance = random.Draw(0, 100000);
            if (chance > threshold) continue;
            uint draw = random.Draw(1, checked((uint)row.TotalWeight));
            int? item = NativeWorldDropGenerator.Select(world, monster.Level, context.StandardDropRate, chance, draw);
            if (item.HasValue) AddSelectedItem(item.Value, generated, onUnsupported, typeOne: false);
        }
    }
}
