using Microsoft.Extensions.Logging;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Services.Advanced.Analysis;

public class QualityService
{
    private readonly TestingEngine _testingEngine;
    private readonly ControlFlowEngine _controlFlowEngine;
    private readonly PatternConversionAnalysisEngine _patternConversionEngine;
    private readonly ISolutionProvider _workspaceManager;
    private readonly ILogger _logger;

    public QualityService(
        TestingEngine testingEngine,
        ControlFlowEngine controlFlowEngine,
        PatternConversionAnalysisEngine patternConversionEngine,
        ISolutionProvider workspaceManager,
        ILogger logger)
    {
        _testingEngine = testingEngine;
        _controlFlowEngine = controlFlowEngine;
        _patternConversionEngine = patternConversionEngine;
        _workspaceManager = workspaceManager;
        _logger = logger;
    }

    public async Task<object> GetTestCoverageMapTool(
        ToolCallReason reason,
        string filePath,
        string methodName,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        var result = await _controlFlowEngine.GetTestCoverageMapAsync(resolvedFilePath, methodName, cancellationToken);
        return result;
    }

    public async Task<object> GetMethodComplexityTool(
        ToolCallReason reason,
        string filePath,
        string methodName,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);

        var result = await _testingEngine.CalculateComplexityAsync(resolvedFilePath, methodName, cancellationToken);
        return result;
    }

    // ── 7. AnalyzeForeachForLinqConversionTool ────────────────────────────────────

    public async Task<object> AnalyzeForeachForLinqConversionTool(
        ToolCallReason reason,
        string filePath,
        string contextSnippet,
        string? lineBefore = null,
        string? lineAfter = null,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);
        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("AnalyzeForeachForLinqConversion: {File}", resolvedFilePath);
        }
        var result = await _patternConversionEngine.AnalyzeForeachForLinqConversionAsync(resolvedFilePath, contextSnippet, lineBefore, lineAfter, cancellationToken);
        return result;
    }

    // ── 2. AnalyzeSwitchForPatternConversionTool ─────────────────────────────────

    public async Task<object> AnalyzeSwitchForPatternConversionTool(
        ToolCallReason reason,
        string filePath,
        string contextSnippet,
        string? lineBefore = null,
        string? lineAfter = null,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        FilePathWrapper resolvedFilePath = _workspaceManager.ResolveFromWire(filePath);

        if (_logger.IsEnabled(LogLevel.Information))
        {
            _logger.LogInformation("AnalyzeSwitchForPatternConversion in {File}", resolvedFilePath);
        }
        var result = await _patternConversionEngine.AnalyzeSwitchForPatternConversionAsync(resolvedFilePath, contextSnippet, lineBefore, lineAfter, cancellationToken);
        return result;
    }
}
