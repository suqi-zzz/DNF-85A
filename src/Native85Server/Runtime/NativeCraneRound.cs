namespace Native85Server.Runtime;

internal sealed class NativeCraneRound : IDisposable
{
    private NativePvfRuntime.Lease? _rules;
    internal NativePvfRuntime.Lease? Rules => _rules;
    internal long LastStart { get; private set; } = -1;
    internal void Start(NativePvfRuntime.Lease rules,long sequence)
    {
        Dispose();
        _rules = rules.Retain();
        LastStart = sequence;
    }
    public void Dispose() => Interlocked.Exchange(ref _rules,null)?.Dispose();
}
