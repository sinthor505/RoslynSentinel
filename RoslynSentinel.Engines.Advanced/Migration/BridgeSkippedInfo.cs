using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Migration;

/// <summary>
/// Describes a method that could not be bridged during a <c>run_bridge_batch</c> operation.
/// The method has been flagged with <c>[MigrationCandidate("NeedsManualReview")]</c>.
/// </summary>
/// <param name="FilePath">Absolute path of the source file.</param>
/// <param name="MethodName">Name of the method that was not bridged.</param>
/// <param name="Reason">Human-readable reason for skipping.</param>
/// <param name="Diagnostics">Roslyn compiler diagnostics that caused the skip (may be empty).</param>
// NOTE: the skip cause stays text (Reason); no production code reads a typed cause (2026-12-25).
public record BridgeSkippedInfo(
    FilePathWrapper FilePath,
    string MethodName,
    string Reason,
    List<DiagnosticInfo> Diagnostics,
    string? AttemptedSource = null
)
{
    /// <summary>Typed facts copied from the exception behind this skip; empty when the skip did not come from one. Not serialized.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}

