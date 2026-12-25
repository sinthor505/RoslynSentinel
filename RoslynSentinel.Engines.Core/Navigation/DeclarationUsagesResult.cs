using System.Text.Json.Serialization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>
/// The usages of the symbols one declaration declares: Callers holds one row per referencing file line and is null when
/// callers were not searched (not the same as none); Implementations holds the implementations and overrides.
/// </summary>
public sealed record DeclarationUsagesResult(
    IReadOnlyList<CallerInfo>? Callers,
    IReadOnlyList<ImplementationInfo> Implementations) : IOperationSuccess
{
    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}
