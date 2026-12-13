namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Thrown by <see cref="BuildGate.AcquireAsync"/> when the bounded wait elapsed while another
/// build or test run held the gate. The message names the in-flight operation and its start time (UTC).</summary>
public sealed class BuildGateBusyException : Exception
{
    public BuildGateBusyException(string? inFlightOperation, DateTime? inFlightStartedUtc, string requestedOperation)
        : base(BuildGate.DescribeBusy(inFlightOperation, inFlightStartedUtc))
    {
        InFlightOperation = inFlightOperation;
        InFlightStartedUtc = inFlightStartedUtc;
        RequestedOperation = requestedOperation;
    }

    /// <summary>The operation holding the gate, or null when it was released between the timeout and the read.</summary>
    public string? InFlightOperation
    {
        get;
    }

    /// <summary>When the holder acquired the gate (UTC), or null as for <see cref="InFlightOperation"/>.</summary>
    public DateTime? InFlightStartedUtc
    {
        get;
    }

    /// <summary>The operation that gave up waiting.</summary>
    public string RequestedOperation
    {
        get;
    }
}
