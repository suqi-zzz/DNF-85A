namespace Native85Server.Data;

/// <summary>The 85A CWorldDrop selection math, separated from map-item ownership.</summary>
internal static class NativeWorldDropGenerator
{
    internal static int? Select(NativeWorldDropTableData table, int worldIndex,
        int standardDropRate, uint chanceDraw, uint itemDraw)
    {
        if (worldIndex is < 0 or > 199 || standardDropRate < 0 || chanceDraw > 100000)
            throw new InvalidDataException("WorldDrop generation context or chance draw is invalid.");
        var row = table.At(worldIndex);
        if (row.TotalWeight == 0) return null;
        long threshold = (long)standardDropRate * row.TotalWeight / 100;
        if (threshold > int.MaxValue) throw new InvalidDataException("WorldDrop threshold exceeds native int range.");
        if (chanceDraw > threshold) return null;
        if (itemDraw > row.TotalWeight) throw new ArgumentOutOfRangeException(nameof(itemDraw));

        int cumulative = 0;
        foreach (var item in row.Items)
        {
            cumulative = checked(cumulative + item.Weight);
            if (itemDraw < cumulative) return item.ItemId;
        }
        return null;
    }
}
