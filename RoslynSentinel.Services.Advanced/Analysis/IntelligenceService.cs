using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Basic.Queries;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Services.Advanced.Analysis;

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
    private readonly ILogger _logger;
    public IntelligenceService(ImpactAnalyzer impactAnalyzer, MetricsEngine metricsEngine, InventoryEngine inventoryEngine, DeadCodeEngine deadCodeEngine, DocumentationEngine documentationEngine, SolutionStructureEngine solutionStructureEngine, AsyncAnalysisEngine asyncSafetyEngine, HealthOrchestrationEngine healthOrchestrationEngine, SymbolNavigationEngine symbolNavigationEngine, DependencyInjectionEngine dependencyInjectionEngine, DiscoveryEngine discoveryEngine, ISolutionProvider workspaceManager, AntiPatternEngine antiPatternEngine, SentinelConfiguration config, ILogger logger)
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
    public async Task<object> GetComprehensiveHealthReportTool(ToolCallReason reason, List<HealthEngineType>? engines = null, [Consumes(DataTag.ProjectName)] string? projectName = null, [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, [ToolOption(ToolOptionTag.Offset)] int offset = 0, [ToolOption(ToolOptionTag.ResultLimit)] int limit = 10, [ToolOption(ToolOptionTag.Timeout)] int timeoutSeconds = 25, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        var result = await _healthOrchestrationEngine.GenerateComprehensiveHealthReportAsync(engines, projectName, filePath, offset, limit, timeoutSeconds, cancellationToken);
        return result;
    }

    [Produces(DataTag.Report)]
    public async Task<object> GetSolutionMetricsTool(ToolCallReason reason, [ExternalInputRequired(DataTag.ProjectName)] string? projectName = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        var result = await _metricsEngine.GetSolutionMetricsAsync(projectName, cancellationToken);
        return result;
    }

    [Produces(DataTag.Report)]
    public async Task<object> GetCodeInventoryTool(ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        var results = await _inventoryEngine.GetCodeInventoryAsync(resolvedFilePath, cancellationToken);
        return results;
    }

    [Produces(DataTag.Report)]
    public async Task<object> GetDiRegistrationsTool(ToolCallReason reason, [Consumes(DataTag.ProjectName)] string? projectName = null, [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, [ToolOption(ToolOptionTag.Filter)] string? lifetimeFilter = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        var result = await _dependencyInjectionEngine.FindDiRegistrationsAsync(projectName, resolvedFilePath, lifetimeFilter, cancellationToken);
        return result;
    }

    [Produces(DataTag.ResultOnly)]
    public async Task<object> GetCallGraphTool(ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName, required: true)] string methodName, [ToolOption(ToolOptionTag.Direction)] string direction = "forward", [ToolOption(ToolOptionTag.MaxDepth)] int maxDepth = 3, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        if (direction == "forward")
        {
            var fwd = await _symbolNavigationEngine.GetCallGraphAsync(resolvedFilePath, methodName, maxDepth, contextSnippet, lineBefore, lineAfter, cancellationToken);

            return fwd;
        }

        if (direction == "reverse")
        {
            var rev = await _symbolNavigationEngine.GetReverseCallGraphAsync(resolvedFilePath, methodName, maxDepth, contextSnippet, lineBefore, lineAfter, cancellationToken);

            return rev;
        }

        if (direction == "tree")
        {
            var result = await _antiPatternEngine.GenerateCallTreeAsync(resolvedFilePath, methodName, maxDepth, contextSnippet, lineBefore, lineAfter, cancellationToken);
            if (RefactoringToolHelpers.CheckEngineResult(result, "GetCallGraph", $"method '{methodName}' in '{resolvedFilePath}'", string.Empty, NoOpHandling.Error($"No call tree could be built for '{methodName}' in '{resolvedFilePath}'."), new SourceOutlineHint(resolvedFilePath.ToString(), SourceOutlinePurpose.LocateMember)) is { } noOpMessage)
            {
                return noOpMessage;
            }

            return result;
        }

        throw new InvalidArgumentException($"Unknown direction '{direction}'. Valid values: forward, reverse, tree.");
    }

    [Produces(DataTag.Report)]
    public async Task<string> PreviewMoveFileToNamespaceFolderTool(ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        var result = await _solutionStructureEngine.PreviewMoveFileToNamespaceFolderAsync(resolvedFilePath, cancellationToken);
        return result.ToJsonSummary();
    }

    [Produces(DataTag.Report)]
    public async Task<object> TraceVariableLifetimeTool(ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName)] string variableName, [Consumes(DataTag.StartLine)] int lineNumber, // RequestContext<CallToolRequestParams> requestParams = null,
    string? contextSnippet = null,
    CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        try
        {
            var result = await _symbolNavigationEngine.TraceVariableLifetimeAsync(resolvedFilePath, variableName, lineNumber, contextSnippet, cancellationToken);
            if (result.IsError)
            {
                if (result.Code == FailureCode.InvalidArgument)
                {
                    throw new InvalidArgumentException(result.Error!)
                    {
                        Facts = [new SourceOutlineHint(resolvedFilePath.ToString(), SourceOutlinePurpose.LocateLines)],
                    };
                }

                throw WriteRefusal.ToException(new ResultError(result.Code!, result.Error!));
            }

            return result;
        }
        catch (NotFoundException ex) when (ex.MissingTargetKind == MissingTargetKinds.Variable)
        {
            throw ex.WithFacts([new SourceOutlineHint(resolvedFilePath.ToString(), SourceOutlinePurpose.LocateMember)]);
        }
    }
}
