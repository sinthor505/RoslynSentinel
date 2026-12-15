namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Wire-safe copy of a <see cref="BuildGateBusyException"/>: the holder of the build gate and the requested operation. Callers box it into <c>ResultError.StructuredDetail</c>.</summary>
public sealed record GateBusyDetail(BuildGateOperation? InFlightOperation, DateTime? InFlightStartedUtc, BuildGateOperation RequestedOperation)
{
    /// <summary>Copies the three slots of a busy exception; the one place this mapping lives.</summary>
    public static GateBusyDetail From(BuildGateBusyException busy) => new(busy.InFlightOperation, busy.InFlightStartedUtc, busy.RequestedOperation);
}
