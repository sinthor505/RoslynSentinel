using System.Text.Json.Serialization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.ProjectStructure;

namespace RoslynSentinel.Services.Core.WorkspaceManagement;

/// <summary>
/// The target frameworks of the loaded solution: Projects holds one row per project with its TargetFramework value.
/// </summary>
public sealed record ProjectFrameworkTargetsResult(IReadOnlyList<ProjectFrameworkSummary> Projects) : IOperationSuccess
{
    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}
