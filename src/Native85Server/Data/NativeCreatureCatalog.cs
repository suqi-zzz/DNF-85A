using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeCreatureState(bool Egg, int Experience, byte Stomach, long ExpiresAt)
{
    public string Name { get; init; } = "";
    internal byte[] NameBytes => System.Text.Encoding.UTF8.GetBytes(Name);
    internal int RemainingSeconds(long now) => ExpiresAt <= 0 ? checked((int)ExpiresAt)
        : ExpiresAt == now ? 1 : checked((int)(ExpiresAt - now));
}

internal sealed partial class LocalStore
{
    internal (byte Error, LoadedCharacter? Owner) RenameCreature(LocalCharacter role, NativePvfResources settings,
        ushort slot, byte space, byte[] name)
    {
        if (space != 7 || slot is < 189 or > 237) return (4, null);
        if (name.Length is 0 or > 12 || name.Contains((byte)0) || !settings.CharacterNames.InAllowedRange(name) ||
            settings.CharacterNames.HasInvalidByte(name) || HasRestrictedWord(name) || HasRestrictedPartyTitle(name))
            return (159, null);
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var pet = owner.State.EquippedCreature;
            if (pet?.Creature is not { Egg: false } creature) return (4, null);
            var items = owner.State.Items.ToList();
            var card = items.Find(i => i.Location == "creature" && i.Slot == slot);
            if (card == null) return (23, null);
            if (card.UnlockAtUtc.HasValue) return (213, null);
            if (!card.Stackable || !NativeItemCatalog.For(settings.Archive).Get(card.ItemId).IsCreatureRenameCard)
                return (4, null);
            items[items.IndexOf(pet)] = pet with { Creature = creature with { Name = System.Text.Encoding.UTF8.GetString(name) } };
            if (card.Count == 1) items.Remove(card);
            else items[items.IndexOf(card)] = card with { Count = card.Count - 1 };
            var state = owner.State with { Items = items.ToArray() };
            ValidateWorldState(role,state);
            SaveWorldAndItems(db,tx,role.Id,state);
            tx.Commit();
            return (0, owner with { State = state });
        }
    }
    internal (byte Error, LoadedCharacter? Owner) HatchCreature(LocalCharacter role, NativePvfResources settings,
        byte space, ushort slot)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var egg = owner.State.Items.FirstOrDefault(i => i.Location == "creature" && i.Slot == slot);
            if (space != 7 || egg?.Creature == null) return (21,null);
            if (egg.UnlockAtUtc.HasValue) return (213,null);
            if (!egg.Creature.Egg) return (23,null);
            var catalog = NativeItemCatalog.For(settings.Archive);
            int id = catalog.Get(egg.ItemId).HatchItem;
            if (id <= 0 || !catalog.Contains(id)) return (17,null);
            var species = catalog.Get(id);
            if (species.EquipmentSlot != 23 || species.CreatureSubtype != 0) return (17,null);
            _ = NativeCreatureCatalog.For(settings.Archive).Get(species.CreatureSpecies);
            long expires = species.PeriodDays == 0 ? species.ExpirationDate
                : checked(_clock.GetUtcNow().ToUnixTimeSeconds() + species.PeriodDays * 86400L);
            var items = owner.State.Items.ToArray();
            items[Array.IndexOf(items,egg)] = egg with { ItemId = id, SealState = 0, Creature = new(false,0,100,expires) };
            var state = owner.State with { Items = items };
            ValidateWorldState(role,state);
            SaveWorldAndItems(db,tx,role.Id,state);
            tx.Commit();
            return (0,owner with { State = state });
        }
    }

    private static InventoryMoveResult MoveCreature(LoadedCharacter loaded, InventoryMoveRequest move, NativePvfArchive archive)
    {
        static bool Valid(byte space, int slot) => space == 3 && slot is >= 23 and <= 26 || space == 7 && slot is >= 0 and <= 188;
        if (!Valid(move.SourceSpace, move.SourceSlot) || !Valid(move.DestinationSpace, move.DestinationSlot)
            || move.ChannelSwitch != 0 || move.ExpansionSwitch != 0)
            return new(loaded, 17, move.DestinationSlot);
        var items = loaded.State.Items.ToArray();
        string from = move.SourceSpace == 3 ? "equipment" : "creature";
        string to = move.DestinationSpace == 3 ? "equipment" : "creature";
        int left = Array.FindIndex(items, item => item.Location == from && item.Slot == move.SourceSlot);
        int right = Array.FindIndex(items, item => item.Location == to && item.Slot == move.DestinationSlot);
        bool Fits(int index, string location, int slot)
        {
            if (index < 0) return true;
            var item = items[index];
            if (item.Creature is { } pet)
                return location == "equipment" ? slot == 23 && !pet.Egg : slot < 140;
            var catalog = NativeItemCatalog.For(archive);
            var definition = catalog.Get(item.ItemId);
            if (!definition.IsCreatureArtifact) return false;
            if (location == "creature") return slot is >= 140 and <= 188;
            return slot == definition.EquipmentSlot && loaded.State.EquippedCreature is { } equipped
                && NativeCreatureCatalog.For(archive).Get(catalog.Get(equipped.ItemId).CreatureSpecies).ArtifactSlots.Contains(slot);
        }
        if (left < 0 && right < 0 || (left < 0 ? 0 : items[left].ItemId) != move.SourceItem
            || (right < 0 ? 0 : items[right].ItemId) != move.DestinationItem
            || !Fits(left, to, move.DestinationSlot) || !Fits(right, from, move.SourceSlot))
            return new(loaded, 17, move.DestinationSlot);
        WorldItem Place(WorldItem item, string location, int slot) => item with
        {
            Location = location, Slot = slot,
            SealState = location == "equipment" && slot is >= 24 and <= 26 ? (byte)0 : item.SealState
        };
        if (left >= 0) items[left] = Place(items[left], to, move.DestinationSlot);
        if (right >= 0) items[right] = Place(items[right], from, move.SourceSlot);
        return new(loaded with { State = loaded.State with { Items = items } }, 0, move.DestinationSlot);
    }
}
internal sealed record NativeCreatureScript(int MaximumLevel, bool UsesGrowthItems, int ItemsPerLevel,
    int EvolutionLevel, int SelectLevel, bool EvolutionQuest, int EvolutionSpecies, int[] Alternatives)
{
    internal HashSet<int> ArtifactSlots { get; init; } = [];
}

internal sealed class NativeCreatureCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeCreatureCatalog> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int, string> _index;
    private readonly Lazy<Dictionary<int,int>> _speciesItems;
    private readonly int[] _thresholds = new int[99];
    private readonly ConcurrentDictionary<int, NativeCreatureScript> _scripts = new();

    internal static NativeCreatureCatalog For(NativePvfArchive archive) => Catalogs.GetValue(archive, a => new(a));

    private NativeCreatureCatalog(NativePvfArchive archive)
    {
        _archive = archive;
        _speciesItems = new(() =>
        {
            var items = NativeItemCatalog.For(archive);
            var result = new Dictionary<int,int>();
            foreach (var entry in NativeItemDropCatalog.For(archive).Definitions.Values)
            {
                if (entry.Stackable || entry.Type != "[creature]") continue;
                var definition = items.Get(entry.Id);
                if (definition.CreatureSubtype == 0) result.TryAdd(definition.CreatureSpecies, entry.Id);
            }
            return result;
        });
        _index = NativeCharacterInitialData.Index(archive, "creature/creature.lst");
        const string path = "creature/exptable.tbl";
        var table = archive.Tokens(path);
        for (int i = 0; i < _thresholds.Length && i < table.Count; i++)
            _thresholds[i] = table[i].ScanInt(path);
    }

    internal NativeCreatureScript Get(int species) => _scripts.GetOrAdd(species, Read);

    internal int SpeciesItem(int species) => _speciesItems.Value.GetValueOrDefault(species);

    internal bool OffersEvolutionQuest(WorldState state)
    {
        if (state.EquippedCreature is not { Creature: { } pet } equipped) return false;
        var script = Get(NativeItemCatalog.For(_archive).Get(equipped.ItemId).CreatureSpecies);
        int threshold = script.UsesGrowthItems ? script.SelectLevel : script.EvolutionLevel;
        return script.EvolutionQuest && (script.UsesGrowthItems ? threshold >= 0 : threshold > 0)
            && Level(script, pet.Experience) >= threshold;
    }

    internal WorldState? Evolve(WorldState state, int target, int requiredLevel)
    {
        if (state.EquippedCreature is not { Creature: { } pet } equipped || target <= 0) return null;
        var current = Get(NativeItemCatalog.For(_archive).Get(equipped.ItemId).CreatureSpecies);
        if (Level(current, pet.Experience) < requiredLevel ||
            current.EvolutionSpecies != target && !current.Alternatives.Contains(target)) return null;
        if (!_index.ContainsKey(target) || SpeciesItem(target) is not (> 0 and var item)) return null;
        _ = Get(target);
        return state with { Items = state.Items.Select(i => i == equipped ? i with { ItemId = item } : i).ToArray() };
    }

    internal byte Level(NativeCreatureScript script, int exp)
    {
        int level = 1;
        if (script.UsesGrowthItems)
            level += (short)(exp >> 16) / (script.ItemsPerLevel == 0 ? 25 : script.ItemsPerLevel);
        else
            while (level < 98 && _thresholds[level - 1] <= exp) level++;
        return checked((byte)Math.Min(level, script.MaximumLevel));
    }

    private NativeCreatureScript Read(int species)
    {
        if (!_index.TryGetValue(species, out var entry)) throw new InvalidDataException($"PVF 缺少宠物种类 {species}。");
        string path = "creature/" + entry;
        var tokens = _archive.Tokens(path);
        int maximum = 1, itemsPerLevel = 1, a = -1, b = -1;
        int evolution = 0, level = 0, selectLevel = -1;
        bool quest = false;
        int[] alternatives = [];
        var artifactSlots = new HashSet<int>();
        bool inGrowth = false, useItems = false;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type != 5) continue;
            int Number() => i + 1 < tokens.Count ? tokens[++i].ScanInt(path)
                : throw new InvalidDataException($"宠物脚本缺少数值：{path}");
            switch (tokens[i].Text)
            {
                case "[artifact slot]":
                    artifactSlots.Clear();
                    while (++i < tokens.Count && tokens[i].Type != 5)
                        artifactSlots.Add(tokens[i].Text switch
                        {
                            "red" => 24, "blue" => 25, "green" => 26,
                            _ => throw new InvalidDataException($"宠物装备槽颜色无效：{path}")
                        });
                    if (i >= tokens.Count || tokens[i].Text != "[/artifact slot]") throw new InvalidDataException(path);
                    break;
                case "[evolution quest]": quest = Number() != 0; break;
                case "[evolution level]": level = Number(); break;
                case "[evolution creature id]": evolution = Number(); break;
                case "[evolution creature multy id]":
                    int count = Number();
                    if (count is < 0 or > 4096) throw new InvalidDataException(path);
                    alternatives = new int[count];
                    for (int j = 0; j < count; j++) alternatives[j] = Number();
                    break;
                case "[grow level]" when inGrowth: selectLevel = Number(); break;
                case "[max level]": maximum = Number(); break;
                case "[selective grow creature]":
                    inGrowth = true; useItems = false; itemsPerLevel = 1; a = b = -1; break;
                case "[/selective grow creature]": inGrowth = false; break;
                case "[using exp item]" when inGrowth: useItems = Number() != 0; break;
                case "[grow Atype item index]" when inGrowth: a = Number(); break;
                case "[grow Btype item index]" when inGrowth: b = Number(); break;
                case "[item count for levelup]" when inGrowth: itemsPerLevel = Number(); break;
            }
        }
        if (inGrowth || maximum is < 0 or > 255 || itemsPerLevel < 0)
            throw new InvalidDataException($"宠物等级或成长段无效：{path}");
        return new(maximum, useItems && (a != -1 || b != -1), itemsPerLevel, level, selectLevel, quest, evolution, alternatives)
            { ArtifactSlots = artifactSlots };
    }
}
