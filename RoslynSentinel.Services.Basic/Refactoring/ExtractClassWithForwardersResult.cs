using System.Text.Json.Serialization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>
/// Result of <c>ExtractClassWithForwarders</c>: the applied change plus the warnings the extraction raised
/// (for example members the extracted methods still share with the source class).
/// </summary>
public sealed record ExtractClassWithForwardersResult : IOperationSuccess
{
    /// <summary>The applied (or dry-run) change: files touched, diff, validation state.</summary>
    public required AppliedChangeSummary Applied { get; init; }

    /// <summary>Warnings raised while extracting; empty when there are none.</summary>
    public required IReadOnlyList<ExtractionWarning> Warnings { get; init; }

    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts => ((IHasFacts)Applied).Facts;
}
