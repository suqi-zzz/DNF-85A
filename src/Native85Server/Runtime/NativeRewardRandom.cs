namespace Native85Server.Runtime;

internal interface INativeRewardRandom
{
    uint Next(int stream, uint inclusiveLimit);
    uint NextItem(uint inclusiveLimit);
}

/// <summary>CClearReward's five independent CMTRand streams and the separate
/// CItemGenRateTable stream. The caller owns seed/session lifetime.</summary>
internal sealed class NativeRewardRandom : INativeRewardRandom
{
    private readonly NativeMt19937[] _streams;
    private readonly NativeMt19937 _items;
    internal NativeRewardRandom(uint firstSeed, uint itemSeed)
    {
        _streams = Enumerable.Range(0, 5).Select(index => new NativeMt19937(unchecked(firstSeed + (uint)index))).ToArray();
        _items = new(itemSeed);
    }
    public uint Next(int stream, uint inclusiveLimit)
    {
        if ((uint)stream >= _streams.Length) throw new ArgumentOutOfRangeException(nameof(stream));
        return _streams[stream].NextInclusive(inclusiveLimit);
    }
    public uint NextItem(uint inclusiveLimit) => _items.NextInclusive(inclusiveLimit);
}

/// <summary>The supplied native CMTRand initialize/reload/temper/bounded-draw ABI.</summary>
internal sealed class NativeMt19937
{
    private readonly uint[] _state = new uint[624];
    private int _position;
    internal NativeMt19937(uint seed)
    {
        _state[0] = seed;
        for (int index = 1; index < _state.Length; index++)
            _state[index] = unchecked(1812433253u * (_state[index - 1] ^ (_state[index - 1] >> 30)) + (uint)index);
        Reload();
    }
    private void Reload()
    {
        for (int index = 0; index < _state.Length; index++)
        {
            uint next = _state[(index + 1) % 624];
            uint mixed = (_state[index] & 0x80000000u) | (next & 0x7FFFFFFFu);
            _state[index] = _state[(index + 397) % 624] ^ (mixed >> 1) ^ ((next & 1) == 0 ? 0 : 0x9908B0DFu);
        }
        _position = 0;
    }
    internal uint NextUInt32()
    {
        if (_position == _state.Length) Reload();
        uint value = _state[_position++];
        value ^= value >> 11;
        value ^= (value << 7) & 0x9D2C5680u;
        value ^= (value << 15) & 0xEFC60000u;
        return value ^ (value >> 18);
    }
    internal uint NextInclusive(uint limit)
    {
        uint mask = limit;
        mask |= mask >> 1; mask |= mask >> 2; mask |= mask >> 4; mask |= mask >> 8; mask |= mask >> 16;
        uint value;
        do { value = NextUInt32() & mask; } while (value > limit);
        return value;
    }
}
