namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Holds a <see cref="BuildGate"/> until disposed. Disposing more than once is harmless.</summary>
public sealed class BuildGateLease : IDisposable
{
    private BuildGate? _gate;

    internal BuildGateLease(BuildGate gate) => _gate = gate;

    public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
}
