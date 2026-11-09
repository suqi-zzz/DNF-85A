namespace Native85Server.Runtime;

/// <summary>GNU libc's degree31/separation3 rand() stream used by the native
/// Linux get_rand_int(0). This is independent of the CMTRand item-selection streams.</summary>
internal sealed class NativeLibcRandom
{
    internal static NativeLibcRandom Shared { get; } = new(unchecked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
    private readonly object _gate = new();
    private readonly uint[] _state = new uint[31];
    private int _front = 3, _rear;
    internal NativeLibcRandom(uint seed)
    {
        if (seed == 0) seed = 1;
        _state[0] = seed; int word = unchecked((int)seed);
        for (int index = 1; index < _state.Length; index++)
        {
            int high = word / 127773, low = word % 127773;
            word = unchecked(16807 * low - 2836 * high);
            if (word < 0) word += int.MaxValue;
            _state[index] = unchecked((uint)word);
        }
        for (int index = 0; index < 310; index++) _ = NextInt31();
    }
    internal int NextInt31()
    {
        lock (_gate)
        {
            uint value = unchecked(_state[_front] + _state[_rear]); _state[_front] = value;
            if (++_front == _state.Length) _front = 0;
            if (++_rear == _state.Length) _rear = 0;
            return (int)(value >> 1);
        }
    }
    internal int Range(int first, int second)
    {
        int low = Math.Min(first, second), high = Math.Max(first, second);
        long length = (long)high - low + 1;
        if (length > int.MaxValue) throw new InvalidDataException("原生金币随机范围过大。");
        return checked(low + NextInt31() % (int)length);
    }
    internal int GetRandInt(int limit)
    {
        // common/manager/server_utility.cpp::get_rand_int, which is distinct
        // from GetRandomRange. Preserve both draw count and the small-first
        // three-step uint32 LCG branch, including its <=limit endpoint.
        lock (_gate)
        {
            if (limit < 0) return 0;
            if (limit == 0) return NextInt31();
            int first = NextInt31();
            if (first > limit) return NextInt31() % limit;
            uint one = unchecked(1103515245u * (uint)first + 12345u);
            uint two = unchecked(1103515245u * one + 12345u);
            uint three = unchecked(1103515245u * two + 12345u);
            uint value = ((three >> 16) & 0x3FFu)
                ^ ((((two >> 16) & 0x3FFu) ^ (((one >> 16) & 0x7FFu) << 10)) << 10);
            return (int)((uint)limit >= value ? value : value % (uint)limit);
        }
    }
}
