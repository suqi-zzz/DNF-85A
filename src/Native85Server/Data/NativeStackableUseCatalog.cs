using System.Runtime.CompilerServices;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal enum NativeStackableRecoveryMode : byte
{
    Additive = 0,
    Percent = 1
}

internal enum NativeStackableRecoveryTarget : byte
{
    Self = 0
}

internal sealed record NativeStackableRecovery(
    NativeStackableRecoveryMode Mode,
    int Value,
    int Duration,
    NativeStackableRecoveryTarget Target);

internal sealed record NativeStackableUseDefinition(
    int ItemId,
    string Resource,
    NativeStackableRecovery? HpRecovery,
    NativeStackableRecovery? MpRecovery,
    int CoolTimeMilliseconds,
    bool CoolTimeEnabled,
    bool EffectItemEnabled,
    int[] UsablePlaces);

/// <summary>Reads ordinary stackable recovery effects from the current native PVF generation.</summary>
internal sealed class NativeStackableUseCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeStackableUseCatalog> Catalogs = new();
    private readonly NativePvfArchive _archive;
    private readonly IReadOnlyDictionary<int, string> _resources;
    private readonly Dictionary<int, NativeStackableUseDefinition> _definitions = [];
    private readonly object _gate = new();

    private NativeStackableUseCatalog(NativePvfArchive archive)
    {
        _archive = archive;
        _resources = NativeCharacterInitialData.Index(archive, "stackable/stackable.lst");
    }

    internal static NativeStackableUseCatalog For(NativePvfArchive archive) =>
        Catalogs.GetValue(archive, value => new(value));

    internal NativeStackableUseDefinition Get(int itemId)
    {
        lock (_gate)
        {
            if (_definitions.TryGetValue(itemId, out var cached)) return cached;
            if (!_resources.TryGetValue(itemId, out string? relative))
                throw new InvalidDataException($"物品 {itemId} 不属于原生 stackable.lst。");

            string resource = "stackable/" + relative.Replace('\\', '/');
            var tokens = _archive.Tokens(resource);
            var definition = new NativeStackableUseDefinition(itemId, resource,
                ReadRecovery(tokens, itemId, resource, "[hp recovery]"),
                ReadRecovery(tokens, itemId, resource, "[mp recovery]"),
                ReadScalar(tokens, itemId, resource, "[cool time]", 0),
                ReadCoolTimeEnabled(tokens, itemId, resource),
                ReadEffectItemEnabled(tokens, itemId, resource),
                ReadUsablePlaces(tokens, itemId, resource));
            _definitions.Add(itemId, definition);
            return definition;
        }
    }

    internal int ValidateAllDefinitions()
    {
        foreach (int itemId in _resources.Keys) _ = Get(itemId);
        return _definitions.Count;
    }

    private static int ReadScalar(IReadOnlyList<ScriptToken> tokens, int itemId, string resource,
        string tag, int fallback)
    {
        int start = -1;
        for (int index = 0; index < tokens.Count; index++)
        {
            if (tokens[index].Type != 5 || tokens[index].Text != tag) continue;
            if (start >= 0) throw new InvalidDataException($"原生堆叠物品标量重复：item={itemId} {resource} {tag}");
            start = index;
        }
        if (start < 0) return fallback;
        if (start + 1 >= tokens.Count || tokens[start + 1].Type != 2
            || start + 2 < tokens.Count && tokens[start + 2].Type != 5)
            throw new InvalidDataException($"原生堆叠物品标量截断：item={itemId} {resource} {tag}");
        int value = tokens[start + 1].Integer;
        return value;
    }

    private static bool ReadCoolTimeEnabled(IReadOnlyList<ScriptToken> tokens, int itemId, string resource)
    {
        int start = -1;
        for (int index = 0; index < tokens.Count; index++)
        {
            if (tokens[index].Type != 5 || tokens[index].Text != "[cooltime maintenance]") continue;
            if (start >= 0) throw new InvalidDataException($"原生堆疊冷卻維護段重複：item={itemId} {resource}");
            start = index;
        }
        if (start < 0) return false;
        if (start + 3 >= tokens.Count || Enumerable.Range(start + 1, 3).Any(index => tokens[index].Type != 2)
            || start + 4 < tokens.Count && tokens[start + 4].Type != 5)
            throw new InvalidDataException($"原生堆疊冷卻維護段截斷：item={itemId} {resource}");
        return tokens[start + 3].Integer != 0;
    }

    private static bool ReadEffectItemEnabled(IReadOnlyList<ScriptToken> tokens, int itemId, string resource)
    {
        int start = -1;
        for (int index = 0; index < tokens.Count; index++)
        {
            if (tokens[index].Type != 5 || tokens[index].Text != "[effect maintenance]") continue;
            if (start >= 0) throw new InvalidDataException($"原生堆疊效果維護段重複：item={itemId} {resource}");
            start = index;
        }
        if (start < 0) return false;
        if (start + 4 >= tokens.Count || Enumerable.Range(start + 1, 4).Any(index => tokens[index].Type != 2)
            || start + 5 < tokens.Count && tokens[start + 5].Type != 5)
            throw new InvalidDataException($"原生堆疊效果維護段截斷：item={itemId} {resource}");
        return tokens[start + 3].Integer != 0;
    }

    private static int[] ReadUsablePlaces(IReadOnlyList<ScriptToken> tokens, int itemId, string resource)
    {
        int start = -1;
        for (int index = 0; index < tokens.Count; index++)
        {
            if (tokens[index].Type != 5 || tokens[index].Text != "[action usable place]") continue;
            if (start >= 0) throw new InvalidDataException($"原生堆疊使用地點段重複：item={itemId} {resource}");
            start = index;
        }
        if (start < 0) return [];
        var result = new List<int>();
        for (int index = start + 1; index < tokens.Count && tokens[index].Type != 5; index++)
        {
            if (tokens[index].Type != 7 || tokens[index].Text == null)
                throw new InvalidDataException($"原生堆疊使用地點字段無效：item={itemId} {resource}");
            result.Add(tokens[index].Text switch
            {
                "[village]" => 1,
                "[dungeon]" => 2,
                "[pvp]" => 3,
                "[seria room]" => 4,
                "[dont use assult]" => 5,
                _ => 1 // Native getStackableActionUsablePlace defaults unknown tags to village.
            });
        }
        return result.ToArray();
    }

    internal static NativeStackableRecovery? ReadRecovery(
        IReadOnlyList<ScriptToken> tokens, int itemId, string resource, string tag)
    {
        if (tag is not ("[hp recovery]" or "[mp recovery]"))
            throw new ArgumentOutOfRangeException(nameof(tag));

        int start = -1;
        for (int index = 0; index < tokens.Count; index++)
        {
            if (tokens[index].Type != 5 || tokens[index].Text != tag) continue;
            if (start >= 0) throw Invalid("duplicate recovery block");
            start = index;
        }
        if (start < 0) return null;
        if (start + 4 >= tokens.Count) throw Invalid("truncated recovery block");

        var modeToken = tokens[start + 1];
        var valueToken = tokens[start + 2];
        var durationToken = tokens[start + 3];
        var targetToken = tokens[start + 4];
        if (modeToken.Type != 7 || valueToken.Type != 2 || durationToken.Type != 2 || targetToken.Type != 7)
            throw Invalid("recovery fields have unexpected token types");
        if (start + 5 < tokens.Count && tokens[start + 5].Type != 5)
            throw Invalid("recovery block contains unconsumed fields");

        NativeStackableRecoveryMode mode = modeToken.Text switch
        {
            "+" => NativeStackableRecoveryMode.Additive,
            "%" => NativeStackableRecoveryMode.Percent,
            _ => throw Invalid($"unknown recovery mode '{modeToken.Text}'")
        };
        NativeStackableRecoveryTarget target = targetToken.Text switch
        {
            "myself" => NativeStackableRecoveryTarget.Self,
            _ => throw Invalid($"unsupported recovery target '{targetToken.Text}'")
        };
        int value = valueToken.Integer;
        int duration = durationToken.Integer;
        if (duration < 0) throw Invalid("negative recovery duration");
        return new(mode, value, duration, target);

        InvalidDataException Invalid(string reason) =>
            new($"原生恢复效果无效：item={itemId} resource={resource} tag={tag}: {reason}。");
    }
}
