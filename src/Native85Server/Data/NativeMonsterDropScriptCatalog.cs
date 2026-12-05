using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeMonsterSpecificDrop(int ItemId, int Weight);
internal sealed record NativeMonsterCatchItem(int ItemId, int Count, float Probability);
internal sealed record NativeMonsterAvatarDrop(float[] PartRates, float[] GradeRates, int BaseRate,
    int DropCount, IReadOnlyList<NativeMonsterAvatarDropItem> Items);
internal sealed record NativeMonsterAvatarDropItem(int ItemId, int Weight, int AvatarPart, int CumulativeWeight);
internal sealed record NativeMonsterDropScript(int MonsterId, string Resource,
    IReadOnlyDictionary<int, NativeMonsterSpecificDrop[]> DropKinds,
    int SpecificDropTotalRate, IReadOnlyList<NativeMonsterSpecificDrop> SpecificRateItems,
    IReadOnlyList<NativeMonsterCatchItem> CatchItems,
    NativeMonsterAvatarDrop? AvatarDrop,
    IReadOnlyList<NativeIndependentDropEntry> BaseIndependentDrops)
{
    internal bool IsHellMonster { get; init; }
    internal IReadOnlyList<NativeMonsterSpecificDrop> DropKind(int kind)
        => DropKinds.GetValueOrDefault(kind, []);
    internal bool UsesSpecificRateItems => SpecificRateItems.Count != 0;

    internal int SelectSpecificItem(int dropKind, int dropKindDraw, int specificRateDraw)
    {
        if (dropKind is < 0 or > 3 || dropKindDraw < 0 || specificRateDraw < 0)
            throw new ArgumentOutOfRangeException(nameof(dropKind));
        var rows = UsesSpecificRateItems ? SpecificRateItems : DropKind(dropKind);
        int draw = UsesSpecificRateItems ? specificRateDraw : dropKindDraw;
        int cumulative = 0;
        foreach (var row in rows)
        {
            cumulative = checked(cumulative + row.Weight);
            if (draw < cumulative) return row.ItemId;
        }
        return -2;
    }
}

/// <summary>Archive-scoped PVF [item]/champion/boss and specific-rate drop tables.</summary>
internal sealed class NativeMonsterDropScriptCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeMonsterDropScriptCatalog> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int, string> _index;
    private readonly IReadOnlyDictionary<int, string> _actorIndex;
    private readonly ConcurrentDictionary<int, NativeMonsterDropScript> _actorScripts = new();
    private readonly ConcurrentDictionary<int, NativeMonsterDropScript> _scripts = new();

    internal static NativeMonsterDropScriptCatalog For(NativePvfArchive archive)
        => Catalogs.GetValue(archive, value => new NativeMonsterDropScriptCatalog(value));

    private NativeMonsterDropScriptCatalog(NativePvfArchive archive)
    {
        _archive = archive;
        _index = NativeCharacterInitialData.Index(archive, "monster/monster.lst");
        _actorIndex = NativeCharacterInitialData.Index(archive, "aicharacter/aicharacter.lst");
    }
    internal NativeMonsterDropScript? Monster(int id) => _index.ContainsKey(id) ? Get(id) : null;
    internal NativeMonsterDropScript? Actor(int id) => _actorIndex.TryGetValue(id, out var path)
        ? _actorScripts.GetOrAdd(id, key => Read(key, "aicharacter/" + path, actor: true)) : null;

    internal NativeMonsterDropScript Get(int monsterId)
    {
        if (!_index.TryGetValue(monsterId, out string? relative))
            throw new KeyNotFoundException($"原生85A PVF缺少怪物脚本索引：{monsterId}");
        return _scripts.GetOrAdd(monsterId, _ => Read(monsterId, "monster/" + relative));
    }

    private NativeMonsterDropScript Read(int monsterId, string resource, bool actor = false)
    {
        var tokens = _archive.Tokens(resource);
        var kinds = new Dictionary<int, NativeMonsterSpecificDrop[]>();
        int specificTotalRate = 0;
        NativeMonsterSpecificDrop[] specificRateItems = [];
        var catchItems = new List<NativeMonsterCatchItem>();
        NativeMonsterAvatarDrop? avatarDrop = null;
        bool isHellMonster = false;
        for (int at = 0; at < tokens.Count; at++)
        {
            var tag = tokens[at];
            if (tag.Type != 5 || tag.Text == null) continue;
            if (tag.Text == "[hell monster]")
                isHellMonster = ReadScanInt(tokens, at + 1, resource, tag.Text) != 0;
            if (actor && tag.Text != "[drop avatar item]") continue;
            int kind = tag.Text switch
            {
                "[item]" => 0,
                "[common champion drop item]" => 1,
                "[super champion drop item]" => 2,
                "[boss drop item]" => 3,
                _ => -1
            };
            if (kind >= 0)
            {
                var pairs = ReadPairs(tokens, at + 1, resource, tag.Text);
                kinds[kind] = pairs.Rows;
                at = pairs.EndIndex;
                continue;
            }
            if (tag.Text == "[specific gen rate item]")
            {
                int cursor = at + 1;
                specificTotalRate = ReadScanInt(tokens, cursor++, resource, tag.Text);
                var pairs = ReadPairs(tokens, cursor, resource, tag.Text);
                specificRateItems = pairs.Rows;
                at = pairs.EndIndex;
                continue;
            }
            if (tag.Text == "[drop avatar item]")
            {
                int cursor = at + 1;
                float[] partRates = ReadFloatRow(tokens, ref cursor, 4, resource, tag.Text);
                float[] gradeRates = ReadFloatRow(tokens, ref cursor, 5, resource, tag.Text);
                int baseRate = ReadScanInt(tokens, cursor++, resource, tag.Text);
                int dropCount = ReadScanInt(tokens, cursor++, resource, tag.Text);
                var items = new List<NativeMonsterAvatarDropItem>(); int cumulative = 0;
                while (cursor < tokens.Count && IsScanInt(tokens[cursor]))
                {
                    int itemId = ReadScanInt(tokens, cursor++, resource, tag.Text);
                    int weight = ReadScanInt(tokens, cursor++, resource, tag.Text);
                    int part = ReadScanInt(tokens, cursor++, resource, tag.Text);
                    if (itemId <= 0 || weight < 0 || part is < 0 or > 4)
                        throw new InvalidDataException($"怪物avatar掉落记录无效：{resource}");
                    cumulative = checked(cumulative + weight);
                    items.Add(new(itemId, weight, part, cumulative));
                }
                if (baseRate < 0 || dropCount < 0)
                    throw new InvalidDataException($"怪物avatar掉落率或次数无效：{resource}");
                avatarDrop = new(partRates, gradeRates, baseRate, dropCount, items.ToArray());
                at = cursor - 1;
                continue;
            }
            if (tag.Text == "[catch item]")
            {
                int item = ReadScanInt(tokens, at + 1, resource, tag.Text);
                int count = ReadScanInt(tokens, at + 2, resource, tag.Text);
                float probability = ReadScanFloat(tokens, at + 3, resource, tag.Text);
                int close = at + 4;
                if (item <= 0 || count <= 0 || probability < 0 || close >= tokens.Count
                    || tokens[close].Type != 5 || tokens[close].Text != "[/catch item]")
                    throw new InvalidDataException($"怪物 catch item 记录无效：{resource}");
                catchItems.Add(new(item, count, probability));
                at = close;
            }
        }
        if (specificTotalRate < 0)
            throw new InvalidDataException($"怪物指定掉落总权重无效：{resource}");
        var independent = NativeIndependentDropCatalog.For(_archive);
        var baseIndependentDrops = actor ? independent.Entries.Where(e => e.DungeonId == 1 && e.MonsterScriptIndex == monsterId).ToArray()
            : independent.ForBaseMonster(monsterId);
        return new(monsterId, resource, kinds, specificTotalRate, specificRateItems,
            catchItems.ToArray(), avatarDrop, baseIndependentDrops) { IsHellMonster = isHellMonster };
    }

    private static (NativeMonsterSpecificDrop[] Rows, int EndIndex) ReadPairs(
        IReadOnlyList<ScriptToken> tokens, int start, string resource, string section)
    {
        var rows = new List<NativeMonsterSpecificDrop>();
        int at = start;
        while (at < tokens.Count && IsScanInt(tokens[at]))
        {
            if (at + 1 >= tokens.Count || !IsScanInt(tokens[at + 1]))
                throw new InvalidDataException($"怪物指定掉落键值记录截断：{resource} {section}");
            int item = ReadScanInt(tokens, at++, resource, section);
            int weight = ReadScanInt(tokens, at++, resource, section);
            if (item <= 0 || weight < 0)
                throw new InvalidDataException($"怪物指定掉落键值记录无效：{resource} {section}");
            rows.Add(new(item, weight));
        }
        return (rows.ToArray(), at - 1);
    }

    private static int ReadScanInt(IReadOnlyList<ScriptToken> tokens, int at, string resource, string section)
    {
        if (at >= tokens.Count) throw new InvalidDataException($"怪物记录截断：{resource} {section}");
        return tokens[at].ScanInt(section);
    }

    private static float ReadScanFloat(IReadOnlyList<ScriptToken> tokens, int at, string resource, string section)
    {
        if (at >= tokens.Count) throw new InvalidDataException($"怪物记录截断：{resource} {section}");
        return tokens[at].ScanFloat(section);
    }

    private static float[] ReadFloatRow(IReadOnlyList<ScriptToken> tokens, ref int at,
        int count, string resource, string section)
    {
        var values = new float[count];
        for (int index = 0; index < count; index++) values[index] = ReadScanFloat(tokens, at++, resource, section);
        if (values.Any(value => value < 0)) throw new InvalidDataException($"怪物avatar倍率为负数：{resource}");
        return values;
    }

    private static bool IsScanInt(ScriptToken token) => token.Type is 2 or 3 or 4;
}
