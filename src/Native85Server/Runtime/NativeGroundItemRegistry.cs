using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

/// <summary>MapInfo::items_ owner for one tutorial room; the initial UID comes from the native map seed draw.</summary>
internal sealed class NativeGroundItemRegistry
{
    private readonly Dictionary<ushort, NativeGroundDrop> _items = [];
    private int _nextUniqueId;

    internal NativeGroundItemRegistry(int initialUniqueId)
    {
        if (initialUniqueId is < 0 or > 60000)
            throw new ArgumentOutOfRangeException(nameof(initialUniqueId));
        _nextUniqueId = initialUniqueId;
    }

    internal int Count => _items.Count;
    internal bool HasAvailableUid => _nextUniqueId <= ushort.MaxValue;
    internal IReadOnlyList<NativeGroundDrop> Snapshot => _items.Values.OrderBy(item => item.UniqueId).ToArray();

    internal NativeGroundDrop Register(WorldItem item, ushort monsterType,
        bool amplifierResolved, byte? amplifyType = null, ushort? amplifyValue = null,
        sbyte packetValue01 = 0)
    {
        var drop = Prepare([item], monsterType, amplifierResolved, amplifyType, amplifyValue, packetValue01).Single();
        if (!CommitPrepared([drop])) throw new InvalidDataException("Native map-drop registration lost its UID reservation.");
        return drop;
    }

    internal NativeGroundDrop[] Prepare(IReadOnlyList<WorldItem> items, ushort monsterType,
        bool amplifierResolved, byte? amplifyType = null, ushort? amplifyValue = null,
        sbyte packetValue01 = 0)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count > ushort.MaxValue - _nextUniqueId + 1)
            throw new InvalidDataException("Native map-drop UID exceeded the client wire range.");
        return items.Select((item, index) => item == null
                ? throw new InvalidDataException("Native ground item is null.")
                : new NativeGroundDrop(checked((ushort)(_nextUniqueId + index)), monsterType,
                    item with { Location = "ground", Slot = 0 }, amplifierResolved,
                    amplifyType ?? item.DisplayAmplifyType, amplifyValue ?? item.DisplayAmplifyValue,
                    packetValue01))
            .ToArray();
    }

    internal bool CommitPrepared(IReadOnlyList<NativeGroundDrop> drops)
    {
        if (drops.Count > ushort.MaxValue - _nextUniqueId + 1) return false;
        for (int index = 0; index < drops.Count; index++)
            if (drops[index].UniqueId != _nextUniqueId + index || _items.ContainsKey(drops[index].UniqueId)) return false;
        foreach (var drop in drops) _items.Add(drop.UniqueId, drop);
        _nextUniqueId += drops.Count;
        return true;
    }

    internal bool TryGet(ushort uniqueId, out NativeGroundDrop? drop)
        => _items.TryGetValue(uniqueId, out drop);

    internal bool RemoveAfterCommit(ushort uniqueId, NativeGroundDrop expected)
    {
        if (!_items.TryGetValue(uniqueId, out var current) || !ReferenceEquals(current, expected)) return false;
        return _items.Remove(uniqueId);
    }
}
