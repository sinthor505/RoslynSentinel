using System.Text.Json.Serialization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>
/// The public API surface of a project: Entries holds one row per public type and per public or protected member.
/// </summary>
public sealed record PublicApiSurfaceResult(IReadOnlyList<ApiSurfaceEntry> Entries) : IOperationSuccess
{
    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}
