using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Services.Advanced.Analysis;

public class QualityService
{
    private readonly TestingEngine _testingEngine;
    private readonly ControlFlowEngine _controlFlowEngine;
    private readonly MsToolAugmentEngine _msToolAugmentEngine;
    private readonly ISolutionProvider _workspaceManager;
    private readonly ILogger _logger;

    // TODO: remove unused constructor parameters antiPatternEngine, codeStyleAnalysisEngine, stackOverflowEngine
    public QualityService(
        TestingEngine testingEngine,
        ControlFlowEngine controlFlowEngine,
        AntiPatternEngine antiPatternEngine,
        CodeStyleAnalysisEngine codeStyleAnalysisEngine,
        StackOverflowEngine stackOverflowEngine,
        MsToolAugmentEngine toolAugmentEngine,
        ISolutionProvider workspaceManager,
        ILogger logger)
    {
        _testingEngine = testingEngine;
        _controlFlowEngine = controlFlowEngine;
        _msToolAugmentEngine = toolAugmentEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

    [Produces(DataTag.Report)]
    public async Task<object> GetTestCoverageMapTool(
        ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Consumes(DataTag.SymbolName, required: true)] string methodName,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        var result = await _controlFlowEngine.GetTestCoverageMapAsync(resolvedFilePath, methodName, cancellationToken);
        return result;
    }

    [Produces(DataTag.Report)]
    public async Task<object> GetMethodComplexityTool(
        ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Consumes(DataTag.SymbolName, required: true)] string methodName,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);

        var result = await _testingEngine.CalculateComplexityAsync(resolvedFilePath, methodName, cancellationToken);
        return result;
    }

    // ── 7. AnalyzeForeachForLinqConversionTool ────────────────────────────────────

    [Produces(DataTag.ResultOnly)]
    public async Task<object> AnalyzeForeachForLinqConversionTool(
        ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Consumes(DataTag.ContextSnippet, required: true)] string contextSnippet,
        [ExternalInputRequired(DataTag.LineBefore)] string? lineBefore = null,
        [ExternalInputRequired(DataTag.LineAfter)] string? lineAfter = null,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("AnalyzeForeachForLinqConversion: {File}", resolvedFilePath);
        }
        var result = await _msToolAugmentEngine.AnalyzeForeachForLinqConversionAsync(resolvedFilePath, contextSnippet, lineBefore, lineAfter, cancellationToken);
        return result;
    }

    // ── 2. AnalyzeSwitchForPatternConversionTool ─────────────────────────────────

    [Produces(DataTag.Analysis)]
    public async Task<object> AnalyzeSwitchForPatternConversionTool(
        ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Consumes(DataTag.ContextSnippet, required: true)] string contextSnippet,
        [ExternalInputRequired(DataTag.LineBefore)] string? lineBefore = null,
        [ExternalInputRequired(DataTag.LineAfter)] string? lineAfter = null,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("AnalyzeSwitchForPatternConversion in {File}", resolvedFilePath);
        }
        var result = await _msToolAugmentEngine.AnalyzeSwitchForPatternConversionAsync(resolvedFilePath, contextSnippet, lineBefore, lineAfter, cancellationToken);
        return result;
    }
}
