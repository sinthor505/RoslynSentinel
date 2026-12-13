namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Serialises the `dotnet build` / `dotnet test` subprocesses one server spawns: they share the
/// solution's obj/ and the instance's artifacts directory, so two at once would race each other. Callers
/// (<see cref="BuildEngine.RunFullBuildAsync"/>, <see cref="TestRunEngine.RunAsync"/>) take the lease once
/// around the whole operation and never call each other while holding it, so there is no nested
/// acquisition (the semaphore is not re-entrant). quickBuild is in-memory and does not take the gate.
/// Production code uses <see cref="Shared"/>; tests create their own instance.</summary>
public sealed class BuildGate
{
    /// <summary>Default bounded wait: the longest RunTest.</summary>
    public static readonly TimeSpan DefaultMaxWait = TimeSpan.FromMinutes(10);

    /// <summary>The one gate for this server process.</summary>
    public static BuildGate Shared { get; } = new();

    /// <summary>True while a build or test run holds the gate. A point-in-time read for the idle-restart guard; it can change immediately after the call returns.</summary>
    public bool IsBusy => _semaphore.CurrentCount == 0;

    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private readonly Lock _holderLock = new();
    private string? _holderOperation;
    private DateTime? _holderStartedUtc;

    /// <summary>Waits up to <paramref name="maxWait"/> for the gate. Throws <see cref="BuildGateBusyException"/>
    /// on timeout and <see cref="OperationCanceledException"/> when <paramref name="cancellationToken"/> fires
    /// (nothing is held in either case).</summary>
    public async Task<BuildGateLease> AcquireAsync(string operationName, TimeSpan maxWait, CancellationToken cancellationToken = default)
    {
        if (!await _semaphore.WaitAsync(maxWait, cancellationToken))
        {
            string? operation;
            DateTime? startedUtc;
            lock (_holderLock)
            {
                operation = _holderOperation;
                startedUtc = _holderStartedUtc;
            }

            throw new BuildGateBusyException(operation, startedUtc, operationName);
        }

        lock (_holderLock)
        {
            _holderOperation = operationName;
            _holderStartedUtc = DateTime.UtcNow;
        }

        return new BuildGateLease(this);
    }

    /// <summary>The message shared by the timeout exception and the engines' not-run results.</summary>
    public static string DescribeBusy(string? inFlightOperation, DateTime? inFlightStartedUtc)
    {
        var what = string.IsNullOrEmpty(inFlightOperation) ? "build or test run" : inFlightOperation;
        var since = inFlightStartedUtc is { } started ? $" started {started:yyyy-MM-dd HH:mm:ss} UTC" : string.Empty;
        return $"Another {what}{since} is still running in this server; retry when it finishes.";
    }

    internal void Release()
    {
        lock (_holderLock)
        {
            _holderOperation = null;
            _holderStartedUtc = null;
        }

        _semaphore.Release();
    }
}
