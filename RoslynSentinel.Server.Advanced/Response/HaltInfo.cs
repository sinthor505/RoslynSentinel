using System.Text.Json.Serialization;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Server.Advanced.Response;

/// <summary>
/// Describes why the session (or part of its tool surface) is currently halted, in one place, so a
/// response stamp can tell the caller the exact recovery call without a discovery round trip.
/// </summary>
/// <param name="Kind">One of "unrecoverable", "orientation", "mutation".</param>
/// <param name="Reason">What tripped.</param>
/// <param name="Recovery">Why the halt holds and what ends it; never empty and names no tool.</param>
public sealed record HaltInfo(string Kind, string Reason, string Recovery) : IHasFacts
{
    /// <summary>The next steps of the halt, for a layer above to render; not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];

    /// <summary>Kind value for a server-integrity fault that no agent action can clear.</summary>
    public const string KindUnrecoverable = "unrecoverable";
    /// <summary>Kind value for the orientation (zero-match search) breaker.</summary>
    public const string KindOrientation = "orientation";
    /// <summary>Kind value for the batch-mutation breaker.</summary>
    public const string KindMutation = "mutation";

    private const string UnrecoverableRecovery =
        "No reset exists for this halt in this session; a server restart clears it. " +
        "Read-only operations still work.";

    private const string OrientationReason =
        "The orientation breaker is tripped: repeated text searches returned no matches.";

    private const string OrientationRecovery =
        "Listing the solution, outlining a file or reading a file clears this halt.";

    private const string MutationReason =
        "The batch-mutation breaker is tripped after repeated failed batches; batch mutations are disabled.";

    private const string MutationRecovery =
        "Batch mutations stay disabled until the breaker is reset.";

    /// <summary>
    /// Returns the highest-precedence active halt, or null when nothing is tripped.
    /// Precedence: unrecoverable, orientation, mutation.
    /// </summary>
    /// <param name="unrecoverable">Server-integrity breaker.</param>
    /// <param name="orientation">Zero-match search breaker.</param>
    /// <param name="mutation">Batch-mutation breaker.</param>
    public static HaltInfo? From(
        IUnrecoverableBreaker unrecoverable,
        IAutomaticCircuitBreaker orientation,
        IManualCircuitBreaker mutation)
    {
        if (unrecoverable.IsTripped())
        {
            return new HaltInfo(
                KindUnrecoverable,
                unrecoverable.StateMessage() ?? "The server recorded an unrecoverable integrity failure.",
                UnrecoverableRecovery)
            {
                Facts = unrecoverable.Facts,
            };
        }

        if (orientation.IsTripped())
        {
            return new HaltInfo(
                KindOrientation,
                OrientationReason,
                orientation.StateMessage() ?? OrientationRecovery)
            {
                Facts = orientation.Facts,
            };
        }

        if (mutation.IsTripped())
        {
            return new HaltInfo(
                KindMutation,
                MutationReason,
                MutationRecovery)
            {
                Facts = mutation.Facts,
            };
        }

        return null;
    }
}
