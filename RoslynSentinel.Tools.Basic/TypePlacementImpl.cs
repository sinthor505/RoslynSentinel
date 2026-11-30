using Microsoft.Extensions.Logging;
using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// Backs <see cref="TypePlacementTools"/>: validates the tool arguments, runs <see cref="TypeConsumersEngine"/>
/// and shapes its result for the caller. Skeleton only; the bodies are implemented in a later step.
/// </summary>
public class TypePlacementImpl
{
    private const string TypeConsumersToolName = "TypeConsumers";
    private const string SuggestTypePlacementToolName = "SuggestTypePlacement";

    private readonly TypeConsumersEngine _engine;
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ILogger _logger;

    public TypePlacementImpl(TypeConsumersEngine engine, IWorkspaceManager workspaceManager, ILogger logger)
    {
        _engine = engine;
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

    public Task<SentinelCallToolResult<TypeConsumersResult, ResultError>> TypeConsumersAsync(
        string project,
        IReadOnlyList<ListAllKind>? kinds,
        bool includeTests,
        IReadOnlyList<string>? treatAsTestProjects,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 11)
    }

    public Task<SentinelCallToolResult<SuggestTypePlacementResult, ResultError>> SuggestTypePlacementAsync(
        IReadOnlyList<string> projects,
        CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 11)
    }
}
