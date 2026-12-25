using System.Text.Json.Serialization;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Core.WorkspaceManagement;

/// <summary>
/// The solution files under one directory: Solutions holds one row per .sln or .slnx file, ordered by path.
/// </summary>
public sealed record WorkspaceSolutionsResult(IReadOnlyList<SolutionFileInfo> Solutions) : IOperationSuccess
{
    /// <summary>Typed facts a layer above turns into hints; not serialized.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts { get; init; } = [];
}
