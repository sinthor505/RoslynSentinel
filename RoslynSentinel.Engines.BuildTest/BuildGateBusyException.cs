using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Thrown by <see cref="BuildGate.AcquireAsync"/> when the bounded wait elapsed while another
/// build or test run held the gate. The message names the in-flight operation and its start time (UTC).
/// Maps to <see cref="FailureCode.BuildGateBusy"/>.</summary>
public sealed class BuildGateBusyException : OperationBlockedException
{
    public override string ErrorCode => FailureCode.BuildGateBusy;

    public override IReadOnlyList<object>? StructuredDetail => [GateBusyDetail.From(this)];

    public BuildGateBusyException(BuildGateOperation? inFlightOperation, DateTime? inFlightStartedUtc, BuildGateOperation requestedOperation)
        : base(FailureCode.BuildGateBusy, BuildGate.DescribeBusy(inFlightOperation, inFlightStartedUtc))
    {
        InFlightOperation = inFlightOperation;
        InFlightStartedUtc = inFlightStartedUtc;
        RequestedOperation = requestedOperation;
    }

    /// <summary>The operation holding the gate, or null when it was released between the timeout and the read.</summary>
    public BuildGateOperation? InFlightOperation
    {
        get;
    }

    /// <summary>When the holder acquired the gate (UTC), or null as for <see cref="InFlightOperation"/>.</summary>
    public DateTime? InFlightStartedUtc
    {
        get;
    }

    /// <summary>The operation that gave up waiting.</summary>
    public BuildGateOperation RequestedOperation
    {
        get;
    }
}
