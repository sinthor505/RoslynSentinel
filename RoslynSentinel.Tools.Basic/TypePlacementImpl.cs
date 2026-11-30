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

    public async Task<SentinelCallToolResult<TypeConsumersResult, ResultError>> TypeConsumersAsync(
        string project,
        IReadOnlyList<ListAllKind>? kinds,
        bool includeTests,
        IReadOnlyList<string>? treatAsTestProjects,
        IProgress<EngineProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (kinds is not null)
        {
            var offending = kinds.Where(kind => !TypeConsumersEngine.AllowedKinds.Contains(kind)).Select(kind => kind.ToString()).ToList();
            if (offending.Count > 0)
            {
                return new SentinelCallToolResult<TypeConsumersResult, ResultError>
                {
                    IsError = true,
                    ErrorData = new ResultError(ToolErrorCode.InvalidArgument,
                        $"kinds contains {string.Join(", ", offending)}, which is not allowed. Allowed kinds: {string.Join(", ", TypeConsumersEngine.AllowedKinds.Select(kind => kind.ToString()))}."),
                };
            }
        }

        try
        {
            var result = await _engine.AnalyzeAsync(project, kinds, includeTests, treatAsTestProjects, progress, cancellationToken);
            return new SentinelCallToolResult<TypeConsumersResult, ResultError> { IsError = false, SuccessData = result };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{Tool} failed for project '{Project}'", TypeConsumersToolName, project);
            return new SentinelCallToolResult<TypeConsumersResult, ResultError>
            {
                IsError = true,
                ErrorData = RoslynSentinel.Impl.Core.ToolErrorMapper.ToResultError(ex, _workspaceManager, TypeConsumersToolName),
            };
        }
    }

    public async Task<SentinelCallToolResult<SuggestTypePlacementResult, ResultError>> SuggestTypePlacementAsync(
        IReadOnlyList<string> projects,
        CancellationToken cancellationToken)
    {
        if (projects is null || projects.Count == 0)
        {
            return new SentinelCallToolResult<SuggestTypePlacementResult, ResultError>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.InvalidArgument,
                    "projects was empty; expected one or more full project names that share a type."),
            };
        }

        try
        {
            var result = await _engine.SuggestPlacementAsync(projects, cancellationToken);
            return new SentinelCallToolResult<SuggestTypePlacementResult, ResultError> { IsError = false, SuccessData = result };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "{Tool} failed for {Count} project names", SuggestTypePlacementToolName, projects.Count);
            return new SentinelCallToolResult<SuggestTypePlacementResult, ResultError>
            {
                IsError = true,
                ErrorData = RoslynSentinel.Impl.Core.ToolErrorMapper.ToResultError(ex, _workspaceManager, SuggestTypePlacementToolName),
            };
        }
    }
}
