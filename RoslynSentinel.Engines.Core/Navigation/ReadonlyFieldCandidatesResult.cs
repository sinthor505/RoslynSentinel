using System.Text.Json.Serialization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>
/// The fields of one file that could be readonly: Candidates holds one row per private instance field that is never
/// assigned outside a constructor.
/// </summary>
public sealed record ReadonlyFieldCandidatesResult(IReadOnlyList<ReadonlyFieldCandidate> Candidates) : IOperationSuccess
{
    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}
