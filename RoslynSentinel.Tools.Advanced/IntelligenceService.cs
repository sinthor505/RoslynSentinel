using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tools.Advanced;

public class IntelligenceService
{
    private readonly AntiPatternEngine _antiPatternEngine;
    private readonly MetricsEngine _metricsEngine;
    private readonly InventoryEngine _inventoryEngine;
    private readonly SolutionStructureEngine _solutionStructureEngine;
    private readonly HealthOrchestrationEngine _healthOrchestrationEngine;
    private readonly SymbolNavigationEngine _symbolNavigationEngine;
    private readonly DependencyInjectionEngine _dependencyInjectionEngine;
    private readonly ISolutionProvider _workspaceManager;
    private readonly ILogger<IntelligenceTools> _logger;
    public IntelligenceService(ImpactAnalyzer impactAnalyzer, MetricsEngine metricsEngine, InventoryEngine inventoryEngine, DeadCodeEngine deadCodeEngine, DocumentationEngine documentationEngine, SolutionStructureEngine solutionStructureEngine, AsyncAnalysisEngine asyncSafetyEngine, HealthOrchestrationEngine healthOrchestrationEngine, SymbolNavigationEngine symbolNavigationEngine, DependencyInjectionEngine dependencyInjectionEngine, DiscoveryEngine discoveryEngine, ISolutionProvider workspaceManager, AntiPatternEngine antiPatternEngine, SentinelConfiguration config, ILogger<IntelligenceTools> logger)
    {
        _metricsEngine = metricsEngine;
        _inventoryEngine = inventoryEngine;
        _solutionStructureEngine = solutionStructureEngine;
        _healthOrchestrationEngine = healthOrchestrationEngine;
        _symbolNavigationEngine = symbolNavigationEngine;
        _dependencyInjectionEngine = dependencyInjectionEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
        _antiPatternEngine = antiPatternEngine;
    }

    [Produces(DataTag.Report)]
    public async Task<SentinelCallToolResult<object>> GetComprehensiveHealthReportTool(ToolCallReason reason, List<HealthEngineType>? engines = null, [Consumes(DataTag.ProjectName)] string? projectName = null, [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, [ToolOption(ToolOptionTag.Offset)] int offset = 0, [ToolOption(ToolOptionTag.ResultLimit)] int limit = 10, [ToolOption(ToolOptionTag.Timeout)] int timeoutSeconds = 25, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            var result = await _healthOrchestrationEngine.GenerateComprehensiveHealthReportAsync(engines, projectName, filePath, offset, limit, timeoutSeconds, cancellationToken);
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetComprehensiveHealthReport failed");
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetComprehensiveHealthReport")
            };
        }
    }

    [Produces(DataTag.Report)]
    public async Task<SentinelCallToolResult<object>> GetSolutionMetricsTool(ToolCallReason reason, [ExternalInputRequired(DataTag.ProjectName)] string? projectName = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _metricsEngine.GetSolutionMetricsAsync(projectName, cancellationToken);
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetSolutionMetrics failed");
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetSolutionMetrics")
            };
        }
    }

    [Produces(DataTag.Report)]
    public async Task<SentinelCallToolResult<object>> GetCodeInventoryTool(ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            var results = await _inventoryEngine.GetCodeInventoryAsync(resolvedFilePath, cancellationToken);
            return new SentinelCallToolResult<object> { IsError = false, SuccessData = results };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetCodeInventory failed for '{FilePathWrapper}'", resolvedFilePath);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetCodeInventory")
            };
        }
    }

    [Produces(DataTag.Report)]
    public async Task<SentinelCallToolResult<object>> GetDiRegistrationsTool(ToolCallReason reason, [Consumes(DataTag.ProjectName)] string? projectName = null, [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, [ToolOption(ToolOptionTag.Filter)] string? lifetimeFilter = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            var result = await _dependencyInjectionEngine.FindDiRegistrationsAsync(projectName, resolvedFilePath, lifetimeFilter, cancellationToken);
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetDiRegistrations failed");
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetDiRegistrations")
            };
        }
    }

    [Produces(DataTag.ResultOnly)]
    public async Task<SentinelCallToolResult<object>> GetCallGraphTool(ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName, required: true)] string methodName, [ToolOption(ToolOptionTag.Direction)] string direction = "forward", [ToolOption(ToolOptionTag.MaxDepth)] int maxDepth = 3, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            if (direction == "forward")
            {
                var fwd = await _symbolNavigationEngine.GetCallGraphAsync(resolvedFilePath, methodName, maxDepth, contextSnippet, lineBefore, lineAfter, cancellationToken);

                return new SentinelCallToolResult<object>
                {
                    IsError = false,
                    SuccessData = fwd
                };
            }

            if (direction == "reverse")
            {
                var rev = await _symbolNavigationEngine.GetReverseCallGraphAsync(resolvedFilePath, methodName, maxDepth, contextSnippet, lineBefore, lineAfter, cancellationToken);

                return new SentinelCallToolResult<object>
                {
                    IsError = false,
                    SuccessData = rev
                };
            }

            if (direction == "tree")
            {
                var result = await _antiPatternEngine.GenerateCallTreeAsync(resolvedFilePath, methodName, maxDepth, contextSnippet, lineBefore, lineAfter, cancellationToken);
                if (RefactoringToolHelpers.GuardEngineResult(result, "GetCallGraph", $"method '{methodName}' in '{resolvedFilePath}'", ToolCallHint.Call("GetFileOutline"), NoOpHandling.Error($"No call tree could be built for '{methodName}' in '{resolvedFilePath}'.")) is { } outcomeGuard)
                {
                    return outcomeGuard;
                }

                return new SentinelCallToolResult<object>
                {
                    IsError = false,
                    SuccessData = result
                };
            }

            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = new ResultError(ToolErrorCode.InvalidArgument, $"Unknown direction '{direction}'. Valid values: forward, reverse, tree.")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "GetCallGraph ({Direction}) failed for '{MethodName}'", direction, methodName);
            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "GetCallGraph")
            };
        }
    }

    [Produces(DataTag.Report)]
    public async Task<SentinelCallToolResult<string>> PreviewMoveFileToNamespaceFolderTool(ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            var result = await _solutionStructureEngine.PreviewMoveFileToNamespaceFolderAsync(resolvedFilePath, cancellationToken);
            // NoCandidatesFound means the file is already in its namespace folder: an idempotent no-op, not an error.
            if (result.IsError && result.Outcome != EditOutcome.NoCandidatesFound)
            {
                return new SentinelCallToolResult<string>
                {
                    IsError = true,
                    ErrorData = new ResultError(result.Code ?? ToolErrorCode.Exception, result.Message ?? "PreviewMoveFileToNamespaceFolder failed.")
                };
            }

            return new SentinelCallToolResult<string>
            {
                IsError = false,
                SuccessData = result.ToJsonSummary()
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PreviewMoveFileToNamespaceFolder failed for '{FilePathWrapper}'", resolvedFilePath);
            return new SentinelCallToolResult<string>
            {
                IsError = true,
                ErrorData = ToolErrorMapper.ToResultError(ex, _workspaceManager, "PreviewMoveFileToNamespaceFolder")
            };
        }
    }

    [Produces(DataTag.Report)]
    public async Task<SentinelCallToolResult<object>> TraceVariableLifetimeTool(ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName)] string variableName, [Consumes(DataTag.StartLine)] int lineNumber, // RequestContext<CallToolRequestParams> requestParams = null,
    string? contextSnippet = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            var result = await _symbolNavigationEngine.TraceVariableLifetimeAsync(resolvedFilePath, variableName, lineNumber, contextSnippet, cancellationToken);
            if (result.IsError)
            {
                var hint = result.Code == ToolErrorCode.InvalidArgument
                    ? $" lineNumber is 1-based; {ToolCallHint.Call("GetFileOutline", ("filePath", filePath))} shows the line ranges in the file."
                    : string.Empty;
                return new SentinelCallToolResult<object>
                {
                    IsError = true,
                    ErrorData = new ResultError(result.Code!, result.Error! + hint)
                };
            }
            return new SentinelCallToolResult<object>
            {
                IsError = false,
                SuccessData = result
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TraceVariableLifetime failed for '{VariableName}' in '{FilePathWrapper}'", variableName, resolvedFilePath);
            var error = ToolErrorMapper.ToResultError(ex, _workspaceManager, "TraceVariableLifetime");
            if (ex is ToolNotFoundException { MissingTargetKind: MissingTargetKinds.Variable })
            {
                error = error with { Message = $"{error.Message} {ToolCallHint.Call("GetFileOutline", ("filePath", filePath))} on the file shows each member's line range; lineNumber is the line that declares the name." };
            }

            return new SentinelCallToolResult<object>
            {
                IsError = true,
                ErrorData = error
            };
        }
    }
}
