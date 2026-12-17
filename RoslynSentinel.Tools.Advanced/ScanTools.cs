using System.ComponentModel;
using System.Text;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Advanced.Data;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Basic.Queries;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Advanced.Scan;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Advanced;

[McpServerToolType]
public class ScanTools
{
    private readonly IWorkspaceManager _workspaceManager;
    private readonly ScanService _scanService;
    private readonly ILogger<ScanTools> _logger;
    public ScanTools(SecurityEngine securityEngine, AntiPatternEngine antiPatternEngine, AsyncAnalysisEngine asyncSafetyEngine, ThreadSafetyEngine threadSafetyEngine, ControlFlowEngine controlFlowEngine, PerformanceEngine performanceEngine, DeadCodeEngine deadCodeEngine, SolutionStructureEngine solutionStructureEngine, DependencyInjectionEngine dependencyInjectionEngine, MetricsEngine metricsEngine, CloneDetectionEngine cloneDetectionEngine, DiscoveryEngine discoveryEngine, StackOverflowEngine stackOverflowEngine, CodeStyleEngine codeStyleEngine, CodeStyleAnalysisEngine codeStyleAnalysisEngine, BasicRefactoringEngine refactoringEngine, SymbolNavigationEngine symbolNavigationEngine, IWorkspaceManager workspaceManager, ResourceSafetyEngine resourceSafetyEngine, ILogger<ScanTools> logger, SentinelConfiguration? config = null)
    {
        _workspaceManager = workspaceManager;
        _logger = logger;
        _scanService = new ScanService(securityEngine, antiPatternEngine, asyncSafetyEngine, threadSafetyEngine, controlFlowEngine, performanceEngine, deadCodeEngine, solutionStructureEngine, dependencyInjectionEngine, metricsEngine, cloneDetectionEngine, discoveryEngine, stackOverflowEngine, codeStyleEngine, codeStyleAnalysisEngine, refactoringEngine, symbolNavigationEngine, workspaceManager, resourceSafetyEngine, logger, config);
    }

    [McpServerTool(Name = "RunScanDetector")]
    [Produces(DataTag.ResultId)]
    [Description("Dispatches a named scan detector across a file, project, or solution.")]
    public Task<SentinelCallToolResult<object>> RunScanDetectorTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.DetectorName)] DetectorId detector, [Description("Some detectors require a specific scope - see DescribeScanDetectors.")][ExternalInputRequired(DataTag.Scope)] ToolScope scope, [Description("Required when scope=file.")][Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, [Description("Required when scope=project. Also the root type name for duplicate_blocks_in_hierarchy.")][Consumes(DataTag.ProjectName, required: false)] string? scopeName = null, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync($"Scan ({detector})", _logger, () => _scanService.RunScanDetectorTool(reason, detector, scope, filePath, scopeName, cancellationToken));

    [McpServerTool(Name = "DescribeScanDetectors", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Lists available scan detectors with their id, domain, and scope requirements. A detector gated by analyzer rules also lists them in rules, each with its enabled state (see AnalyzerRules).")]
    public Task<SentinelCallToolResult<object>> DescribeScanDetectorsTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("Filter by domain (async/concurrency/config/convention/correctness/dead-code/misc/performance/security/structure). Omit for all.")][ToolOption(ToolOptionTag.Domain)] string? domain = null, [Description("Look up one detector by exact id. Omit for all.")][ToolOption(ToolOptionTag.Detector)] string? detector = null, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("DescribeScanDetectors", _logger, () => _scanService.DescribeScanDetectorsTool(reason, domain, detector, cancellationToken));

    [McpServerTool(Name = "AnalyzeMethod", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Analyses a method from a chosen angle: control flow, data flow, path coverage, or unreachable code.")]
    public Task<SentinelCallToolResult<object>> AnalyzeMethodTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName, required: true)] string methodName, [Description("controlFlow: return paths, throw sites, infinite loop detection. dataFlow: unassigned reads, written/read variables, closure captures. pathCoverage: execution paths for test coverage. unreachableCode: statements after an unconditional return/throw.")][ToolOption(ToolOptionTag.Aspect)] string aspect, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("AnalyzeMethod", _logger, () => _scanService.AnalyzeMethodTool(reason, filePath, methodName, aspect, cancellationToken));
    [McpServerTool(Name = "ScanBreakingChanges", ReadOnly = true)]
    [Produces(DataTag.ApiBaseline)]
    [Description("Compares a captured API baseline against current code and reports breaking changes.")]
    public Task<SentinelCallToolResult<object>> ScanBreakingChangesTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("From GetPublicApiSurface(persistBaseline: true).")][ExternalInputRequired(DataTag.ApiBaseline)] List<PublicApiMember> baseline, [Description("Scope to the project the baseline was captured from.")][Consumes(DataTag.ProjectName)] string? projectName = null, [Description("Scope to the file the baseline was captured from.")][Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("ScanBreakingChanges", _logger, () => _scanService.ScanBreakingChangesTool(reason, baseline, projectName, filePath, cancellationToken));

    [McpServerTool(Name = "ScanDuplicateBlocksInClass", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Finds duplicate statement sequences within a single class's methods via structural hashing.")]
    public Task<SentinelCallToolResult<object>> ScanDuplicateBlocksInClassTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.ClassName)] string className, [Description("Minimum statement-sequence length to report. Lower finds more/smaller clones.")][ToolOption(ToolOptionTag.Filter)] int minStatements = 4, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("ScanDuplicateBlocksInClass", _logger, () => _scanService.ScanDuplicateBlocksInClassTool(reason, filePath, className, minStatements, cancellationToken));

    [McpServerTool(Name = "GetPublicApiSurface")]
    [Produces(DataTag.Report)]
    [Description("Returns a project's public API surface (signatures, virtuality, XML docs), or a compact baseline for ScanBreakingChanges.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: projectName is required when persistBaseline=false (the default), but optional when persistBaseline=true (omit to scan the whole solution). Enforced at runtime, not by the schema.
    public Task<SentinelCallToolResult<object>> GetPublicApiSurfaceTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("Required when persistBaseline=false; optional (whole solution) when true.")][Consumes(DataTag.ProjectName, required: true)] string? projectName = null, [Description("false (default): full API surface. true: compact baseline for ScanBreakingChanges.")][ToolOption(ToolOptionTag.PersistBaseline)] bool persistBaseline = false, [Description("Narrows to one file. Only used when persistBaseline=true.")][Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null, [Description("Only used when persistBaseline=false.")][ToolOption(ToolOptionTag.IncludeMethods)] bool includeMethods = true, [Description("Only used when persistBaseline=false.")][ToolOption(ToolOptionTag.IncludeProperties)] bool includeProperties = true, [Description("Only used when persistBaseline=false.")][ToolOption(ToolOptionTag.IncludeTypes)] bool includeTypes = true, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("GetPublicApiSurface", _logger, () => _scanService.GetPublicApiSurfaceTool(reason, projectName, persistBaseline, filePath, includeMethods, includeProperties, includeTypes, cancellationToken));

    internal static ToolOptionsResult ScanOptions()
    {
        // Single source of truth: derived from ScanTools.scan_descriptors.
        // Adding, removing, or reclassifying a detector in scan_descriptors automatically
        // propagates here -> no manual sync required.
        var byDomain = ScanDetectorCatalog.scan_descriptors.GroupBy(d => d.Domain).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Select(d => d.Id).ToArray());
        int total = ScanDetectorCatalog.scan_descriptors.Length;
        var sb = new StringBuilder();
        sb.AppendLine($"scan - valid detector IDs grouped by domain ({total} total):");
        sb.AppendLine();
        foreach (var (domain, ids) in byDomain)
        {
            sb.AppendLine($"{domain} ({ids.Length}):");
            // Wrap ids at ~80 chars, indented two spaces
            const int Indent = 2;
            const int WrapAt = 80;
            var line = new StringBuilder(new string(' ', Indent));
            foreach (var id in ids)
            {
                string candidate = line.Length == Indent ? id.ToString() : ", " + id.ToString();
                if (line.Length + candidate.Length > WrapAt && line.Length > Indent)
                {
                    sb.AppendLine(line.ToString());
                    line.Clear().Append(new string(' ', Indent)).Append(id.ToString());
                }
                else
                {
                    line.Append(candidate);
                }
            }

            if (line.Length > Indent)
            {
                sb.AppendLine(line.ToString());
            }

            sb.AppendLine();
        }

        sb.AppendLine("scope values: \"file\" | \"project\" | \"solution\"");
        sb.AppendLine("scopeName: resolvedFilePath for scope=file; projectName for scope=project; omit for solution.");
        sb.AppendLine("  For duplicate_blocks_in_hierarchy, scopeName is the root type name.");
        sb.AppendLine("File-scope-only detectors require scope=\"file\". unused_references requires scope=\"project\".");
        sb.Append("Call " + ToolCallHint.Call("DescribeScanDetectors") + " for per-detector scope hints and descriptions.");
        return new ToolOptionsResult
        {
            HasOptionsTable = true,
            Description = sb.ToString(),
            StructuredOptions = new Dictionary<string, object>(byDomain.Select(kvp => new KeyValuePair<string, object>(kvp.Key, kvp.Value)))
        };
    }
} // v2 -> async domain extracted from concurrency; blocking_calls_in and unawaited_dispose relocated

// v2 -> async domain extracted; scan_descriptors made internal; ScanOptions derived from scan_descriptors
