using System.ComponentModel;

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
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Basic.Queries;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Advanced.Analysis;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Advanced;

[McpServerToolType]
public class IntelligenceTools
{
    private readonly ImpactAnalyzer _impactAnalyzer;
    private readonly AsyncAnalysisEngine _asyncSafetyEngine;
    private readonly DiscoveryEngine _discoveryEngine;
    private readonly ISolutionProvider _solutionProvider;
    private readonly IntelligenceService _intelligenceService;
    private readonly ILogger<IntelligenceTools> _logger;
    public IntelligenceTools(ImpactAnalyzer impactAnalyzer, MetricsEngine metricsEngine, InventoryEngine inventoryEngine, DeadCodeEngine deadCodeEngine, DocumentationEngine documentationEngine, SolutionStructureEngine solutionStructureEngine, AsyncAnalysisEngine asyncSafetyEngine, HealthOrchestrationEngine healthOrchestrationEngine, SymbolNavigationEngine symbolNavigationEngine, DependencyInjectionEngine dependencyInjectionEngine, DiscoveryEngine discoveryEngine, ISolutionProvider workspaceManager, AntiPatternEngine antiPatternEngine, SentinelConfiguration config, ILogger<IntelligenceTools> logger)
    {
        _impactAnalyzer = impactAnalyzer;
        _asyncSafetyEngine = asyncSafetyEngine;
        _discoveryEngine = discoveryEngine;
        _solutionProvider = workspaceManager;
        _logger = logger;
        _intelligenceService = new IntelligenceService(impactAnalyzer, metricsEngine, inventoryEngine, deadCodeEngine, documentationEngine, solutionStructureEngine, asyncSafetyEngine, healthOrchestrationEngine, symbolNavigationEngine, dependencyInjectionEngine, discoveryEngine, workspaceManager, antiPatternEngine, config, logger);
    }

    [McpServerTool(Name = "GetComprehensiveHealthReport", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Generates a paged health report across one or more engines (Structure, Modernization, Performance, Safety, Architecture).")]
    public Task<SentinelCallToolResult<object>> GetComprehensiveHealthReportTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("Engines to include. Omit for all.")] List<HealthEngineType>? engines = null, [Description("Restricts to one project. Omit for the whole solution.")][Consumes(DataTag.ProjectName)] string? projectName = null, [Description("Restricts to one file. Omit for the whole solution.")][Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, [Description("Number of project results to skip before taking limit.")][ToolOption(ToolOptionTag.Offset)] int offset = 0, [Description("Maximum number of project results to return.")][ToolOption(ToolOptionTag.ResultLimit)] int limit = 10, [Description("Maximum seconds to spend before returning partial results.")][ToolOption(ToolOptionTag.Timeout)] int timeoutSeconds = 25, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default) => ToolCall.RunAsync("GetComprehensiveHealthReport", _logger, () => _intelligenceService.GetComprehensiveHealthReportTool(reason, engines, projectName, filePath, offset, limit, timeoutSeconds, cancellationToken));

    [McpServerTool(Name = "GetSolutionMetrics", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Returns deep metrics for the solution or a single project.")]
    public Task<SentinelCallToolResult<object>> GetSolutionMetricsTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("Restricts to one project. Omit for the whole solution.")][ExternalInputRequired(DataTag.ProjectName)] string? projectName = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default) => ToolCall.RunAsync("GetSolutionMetrics", _logger, () => _intelligenceService.GetSolutionMetricsTool(reason, projectName, cancellationToken));

    [McpServerTool(Name = "GetCodeInventory", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Returns a structured inventory of namespaces, classes, methods, and properties in a file.")]
    public Task<SentinelCallToolResult<object>> GetCodeInventoryTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default) => ToolCall.RunAsync("GetCodeInventory", _logger, () => _intelligenceService.GetCodeInventoryTool(reason, filePath, cancellationToken));

    [McpServerTool(Name = "GetDiRegistrations", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Scans for DI registrations (AddSingleton/AddScoped/AddTransient) across the solution or a scoped project/file.")]
    public Task<SentinelCallToolResult<object>> GetDiRegistrationsTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("Restricts to one project. Omit for the whole solution.")][Consumes(DataTag.ProjectName)] string? projectName = null, [Description("Restricts to one file. Omit for the whole solution.")][Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, [Description("Filters by lifetime (Singleton/Scoped/Transient). Omit for all.")][ToolOption(ToolOptionTag.Filter)] string? lifetimeFilter = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default) => ToolCall.RunAsync("GetDiRegistrations", _logger, () => _intelligenceService.GetDiRegistrationsTool(reason, projectName, filePath, lifetimeFilter, cancellationToken));

    [McpServerTool(Name = "GetCallGraph", ReadOnly = true)]
    [Produces(DataTag.ResultOnly)]
    [Description("Builds a multi-level call graph for a method.")]
    public Task<SentinelCallToolResult<object>> GetCallGraphTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName, required: true)] string methodName, [Description("forward: what it calls. reverse: who calls it. tree: markdown call-tree string.")][ToolOption(ToolOptionTag.Direction)] string direction = "forward", [Description("Maximum levels of depth to traverse.")][ToolOption(ToolOptionTag.MaxDepth)] int maxDepth = 3, [Description(ToolParams.ContextSnippet)] string? contextSnippet = null, [Description(ToolParams.LineBefore)] string? lineBefore = null, [Description(ToolParams.LineAfter)] string? lineAfter = null, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default) => ToolCall.RunAsync("GetCallGraph", _logger, () => _intelligenceService.GetCallGraphTool(reason, filePath, methodName, direction, maxDepth, contextSnippet, lineBefore, lineAfter, cancellationToken));

    [McpServerTool(Name = "PreviewMoveFileToNamespaceFolder", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Returns the folder path a file should reside in based on its declared namespace.")]
    public Task<SentinelCallToolResult<string>> PreviewMoveFileToNamespaceFolderTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, // RequestContext<CallToolRequestParams> requestParams = null,
    CancellationToken cancellationToken = default) => ToolCall.RunAsync("PreviewMoveFileToNamespaceFolder", _logger, () => _intelligenceService.PreviewMoveFileToNamespaceFolderTool(reason, filePath, cancellationToken));

    [McpServerTool(Name = "TraceVariableLifetime", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Traces a local variable/parameter's full lifetime: every read, write, ref/out pass, return, and capture across all code paths. Use Search(mode: references) for methods/properties/fields instead.")]
    public Task<SentinelCallToolResult<object>> TraceVariableLifetimeTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Description("Name of the local variable or parameter to trace.")][Consumes(DataTag.SymbolName)] string variableName, [Description("1-based line that declares the variable or parameter.")][Consumes(DataTag.StartLine)] int lineNumber, // RequestContext<CallToolRequestParams> requestParams = null,
    [Description("Text from that line, to pick one when the line declares the name more than once.")] string? contextSnippet = null,
    CancellationToken cancellationToken = default) => ToolCall.RunAsync("TraceVariableLifetime", _logger, () => _intelligenceService.TraceVariableLifetimeTool(reason, filePath, variableName, lineNumber, contextSnippet, cancellationToken));
}