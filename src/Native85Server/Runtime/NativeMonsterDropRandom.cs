namespace Native85Server.Runtime;

/// <summary>A native CGenerateRandomNumber instance with its own CMTRand array.</summary>
internal sealed class NativeMonsterGeneratorRandom
{
    private readonly NativeMt19937[] _streams;
    internal int StreamCount => _streams.Length;

    internal NativeMonsterGeneratorRandom(int streamCount, uint firstSeed, uint seedStep = 1)
    {
        if (streamCount is < 1 or > 32) throw new ArgumentOutOfRangeException(nameof(streamCount));
        _streams = Enumerable.Range(0, streamCount)
            .Select(index => new NativeMt19937(unchecked(firstSeed + (uint)index * seedStep))).ToArray();
    }

    internal uint Draw(int stream, uint inclusiveLimit)
    {
        if ((uint)stream >= (uint)_streams.Length) throw new ArgumentOutOfRangeException(nameof(stream));
        return _streams[stream].NextInclusive(inclusiveLimit);
    }
}

internal sealed record NativeMonsterDropRandomSuite(
    NativeMonsterGeneratorRandom Normal,
    NativeMonsterGeneratorRandom Hell,
    NativeMonsterGeneratorRandom Extra,
    uint NextGeneratorSeed)
{
    // CMonsterDrop's base owner is constructed before its embedded 2-stream
    // hell and 3-stream extra owners; each advances the native global seed
    // increment independently. Rate-table and upgrade MT owners are separate.
    internal static NativeMonsterDropRandomSuite Create(uint seedAtNormalOwner)
    {
        var normal = new NativeMonsterGeneratorRandom(3, seedAtNormalOwner);
        var hell = new NativeMonsterGeneratorRandom(2, unchecked(seedAtNormalOwner + 3));
        var extra = new NativeMonsterGeneratorRandom(3, unchecked(seedAtNormalOwner + 5));
        return new(normal, hell, extra, unchecked(seedAtNormalOwner + 8));
    }

    internal static NativeMonsterGeneratorRandom CreateOtherOwner(int streamCount, uint seedAtOwner)
        => new(streamCount, seedAtOwner);

    internal static NativeMonsterGeneratorRandom CreateRepeatedSeedOwner(int streamCount, uint seed)
        => new(streamCount, seed, 0);
}
