using System.ComponentModel;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Services.Advanced.Analysis;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Advanced;

[McpServerToolType]
public class QualityTools
{
    private readonly AntiPatternEngine _antiPatternEngine;
    private readonly ThreadSafetyEngine _threadSafetyEngine;
    private readonly DiagnosticEngine _diagnosticEngine;
    private readonly CodeStyleAnalysisEngine _codeStyleAnalysisEngine;
    private readonly StackOverflowEngine _stackOverflowEngine;
    private readonly ILogger<QualityTools> _logger;

    public QualityTools(
        TestingEngine testingEngine,
        ControlFlowEngine controlFlowEngine,
        AntiPatternEngine antiPatternEngine,
        ThreadSafetyEngine threadSafetyEngine,
        DiagnosticEngine diagnosticEngine,
        CodeStyleAnalysisEngine codeStyleAnalysisEngine,
        StackOverflowEngine stackOverflowEngine,
        MsToolAugmentEngine toolAugmentEngine,
        ISolutionProvider workspaceManager,
        ILogger<QualityTools> logger)
    {
        _antiPatternEngine = antiPatternEngine;
        _threadSafetyEngine = threadSafetyEngine;
        _diagnosticEngine = diagnosticEngine;
        _codeStyleAnalysisEngine = codeStyleAnalysisEngine;
        _stackOverflowEngine = stackOverflowEngine;
        _solutionProvider = workspaceManager;
        _logger = logger;
        _qualityService = new QualityService(testingEngine, controlFlowEngine, antiPatternEngine, threadSafetyEngine, diagnosticEngine, codeStyleAnalysisEngine, stackOverflowEngine, toolAugmentEngine, workspaceManager, logger);
    }

    // ── describe_advanced_tool_options ─────────────────────────────────────────────────

    // The covered set: lookup and CoveredTools both come from this table. The tool description repeats the names (const).
    private static readonly Dictionary<string, Func<ToolOptionsResult>> OptionsByTool = new(StringComparer.Ordinal)
    {
        ["scan"] = ScanTools.ScanOptions,
        ["apply_file_codetransform"] = CodeTransformCatalogues.ApplyFileCodeTransformOptions,
        ["apply_method_codetransform"] = CodeTransformCatalogues.ApplyMethodCodeTransformOptions,
        ["apply_class_codetransform"] = CodeTransformCatalogues.ApplyClassCodeTransformOptions,
        ["generate"] = GenerationTools.GenerateOptions,
        ["convert_switch_to_pattern_safe"] = ConvertSwitchOptions,
        ["analyze_switch_for_pattern_conversion"] = AnalyzeSwitchOptions,
        ["analyze_foreach_for_linq_conversion"] = AnalyzeForeachOptions,
    };
    private readonly ISolutionProvider _solutionProvider;
    private readonly QualityService _qualityService;

    [McpServerTool(Name = "DescribeAdvancedToolOptions", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("""
        Returns reference documentation for a named tool's valid input values - transform/kind/detector catalogues and parameter defaults. Only covers tools whose valid values cannot be inferred from the schema alone. Covered tools: scan, apply_file_codetransform, apply_method_codetransform, apply_class_codetransform, generate, convert_switch_to_pattern_safe, analyze_switch_for_pattern_conversion, analyze_foreach_for_linq_conversion. Returns hasOptionsTable=false and coveredTools if the tool is not in the covered set - this does not mean the tool is invalid, only that its schema is self-describing.
        """)]
    public SentinelCallToolResult<ToolOptionsResult> DescribeAdvancedToolOptionsTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [ToolOption(ToolOptionTag.ToolName, required: true)] string toolName,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        var covered = OptionsByTool.TryGetValue(toolName ?? string.Empty, out var factory);
        var result = ToolCall.Run("DescribeAdvancedToolOptions", _logger, () =>
        {
            if (factory is not null)
            {
                return factory();
            }

            string[] coveredTools = [.. OptionsByTool.Keys];
            return new ToolOptionsResult
            {
                HasOptionsTable = false,
                CoveredTools = coveredTools,
                Description = $"'{toolName}' is not in the describe_advanced_tool_options covered set. " +
                               "This does not mean the tool is invalid - its parameter schema fully " +
                               $"describes its inputs. Covered tools: {string.Join(", ", coveredTools)}.",
            };
        });

        if (covered)
        {
            return result;
        }

        // The hint omits toolName: hint text must not carry caller input that could be an absolute path.
        return result with
        {
            Hints =
            [
                new ResponseHint(
                    ResponseHintKind.Caveat,
                    "No options table is registered for this tool name. That does not mean the tool is invalid: " +
                    "its parameter schema describes its inputs.")
            ],
        };
    }

    [McpServerTool(Name = "GetTestCoverageMap", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Returns execution paths to cover and test methods that exercise a production method. Finds covering tests by name convention (test method name contains production method name) and by direct call-site presence. Returns BranchesToTest, CoveringTests (test file, method, line), and HasAnyCoverage flag.")]
    public Task<SentinelCallToolResult<object>> GetTestCoverageMapTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Consumes(DataTag.SymbolName, required: true)] string methodName,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("GetTestCoverageMap", _logger, () => _qualityService.GetTestCoverageMapTool(reason, filePath, methodName, cancellationToken));

    [McpServerTool(Name = "GetMethodComplexity", ReadOnly = true)]
    [Produces(DataTag.Report)]
    [Description("Calculates cyclomatic complexity of a method: 1 + one per if/else/case/while/for/foreach/catch/&&/||/?? branch. Returns complexity score and contributing conditionals. Guide: 1–4 = Low, 5–7 = Medium, 8–10 = High (refactoring candidate), >10 = Very High.")]
    public Task<SentinelCallToolResult<object>> GetMethodComplexityTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Consumes(DataTag.SymbolName, required: true)] string methodName,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("GetMethodComplexity", _logger, () => _qualityService.GetMethodComplexityTool(reason, filePath, methodName, cancellationToken));

    // ── 7. AnalyzeForeachForLinqConversionTool ────────────────────────────────────

    [McpServerTool(Name = "AnalyzeForeachForLinqConversion", ReadOnly = true)]
    [Produces(DataTag.ResultOnly)]
    [Description("Pre-flight safety check before converting a foreach loop to LINQ: detects mutation of the collection being iterated within the loop body (a common pattern the standard conversion tool produces incorrect code for) using Roslyn's ControlFlowAnalysis and DataFlowAnalysis. Returns IsSafeToConvert and rejection reasons.")]
    public Task<SentinelCallToolResult<object>> AnalyzeForeachForLinqConversionTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Description("Short snippet identifying the foreach statement, e.g. \"foreach (var item in\".")]
        [Consumes(DataTag.ContextSnippet, required: true)] string contextSnippet,
        [Description(ToolParams.LineBefore)]
        [ExternalInputRequired(DataTag.LineBefore)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)]
        [ExternalInputRequired(DataTag.LineAfter)] string? lineAfter = null,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("AnalyzeForeachForLinqConversion", _logger, () => _qualityService.AnalyzeForeachForLinqConversionTool(reason, filePath, contextSnippet, lineBefore, lineAfter, cancellationToken));

    // ── 2. AnalyzeSwitchForPatternConversionTool ─────────────────────────────────

    [McpServerTool(Name = "AnalyzeSwitchForPatternConversion", ReadOnly = true)]
    [Produces(DataTag.Analysis)]
    [Description("Pre-flight safety check before converting a switch statement to a switch expression: detects variables assigned in more than one case arm, or read later in the method (indicating a dependency on the variable retaining its value across cases) - a pattern the standard conversion tool silently drops, using Roslyn's ControlFlowAnalysis and DataFlowAnalysis. Returns IsSafeToConvert and rejection reasons.")]
    public Task<SentinelCallToolResult<object>> AnalyzeSwitchForPatternConversionTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Description("Verbatim substring from the switch keyword line, e.g. \"switch (unit)\".")]
        [Consumes(DataTag.ContextSnippet, required: true)] string contextSnippet,
        [Description(ToolParams.LineBefore)]
        [ExternalInputRequired(DataTag.LineBefore)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)]
        [ExternalInputRequired(DataTag.LineAfter)] string? lineAfter = null,
        // RequestContext<CallToolRequestParams> requestParams = null,
        CancellationToken cancellationToken = default) => ToolCall.RunAsync("AnalyzeSwitchForPatternConversion", _logger, () => _qualityService.AnalyzeSwitchForPatternConversionTool(reason, filePath, contextSnippet, lineBefore, lineAfter, cancellationToken));

    private static ToolOptionsResult ConvertSwitchOptions() => new()
    {
        HasOptionsTable = true,
        Description = """
            convert_switch_to_pattern_safe - supported switch forms and rejection rules:

            SUPPORTED forms:
              1. All cases assign to the SAME variable:
                   case "g": factor = 1.0; break;
                   -> factor = unit switch { "g" => 1.0, ... };
              2. All cases are return statements:
                   case "g": return 1.0;
                   -> return unit switch { "g" => 1.0, ... };
              3. All cases are throw statements (or mixed with return).

            REJECTED (returned as error, not silently dropped):
              • Cases assigning to MULTIPLE different variables per case
              • Cases assigning to different variables across cases
              • Cases with complex multi-statement bodies

            Parameters:
              filePath       - absolute path to the .cs file.
              contextSnippet - verbatim substring from the switch keyword line, e.g. "switch (unit)".
              lineBefore/lineAfter - disambiguate when the snippet matches multiple locations.

            Run analyze_switch_for_pattern_conversion first if you are unsure whether conversion is safe.
            """,
        StructuredOptions = new Dictionary<string, object>
        {
            ["supportedForms"] = new[] { "single-variable assignment", "return statements", "throw statements" },
            ["rejectedForms"] = new[] { "multiple-variable assignment per case", "different variables across cases", "complex multi-statement bodies" }
        }
    };

    private static ToolOptionsResult AnalyzeSwitchOptions() => new()
    {
        HasOptionsTable = true,
        Description = """
            analyze_switch_for_pattern_conversion - pre-flight analysis output fields:

            Returns SwitchConversionAnalysis with:
              IsSafeToConvert     - true when the standard tool or convert_switch_to_pattern_safe will produce correct output.
              CaseCount           - total number of cases analysed.
              Cases[]             - per-case detail: CaseLabel, AssignmentCount, VariablesAssigned[], IsSafe, BlockingReason.
              BlockingReason      - human-readable reason why IsSafeToConvert is false (null when safe).
              Recommendation      - suggested next step.

            WHY THIS TOOL EXISTS: The standard 'convert_to_pattern_matching' tool silently drops
            variable assignments in switch cases that assign to more than one variable, producing
            broken code without any warning. This tool detects that condition before conversion.

            Parameters:
              filePath       - absolute path to the .cs file.
              contextSnippet - verbatim substring from the switch keyword line.
              lineBefore/lineAfter - optional disambiguation.
            """,
        StructuredOptions = new Dictionary<string, object>
        {
            ["outputFields"] = new[] { "IsSafeToConvert", "CaseCount", "Cases", "BlockingReason", "Recommendation" }
        }
    };

    private static ToolOptionsResult AnalyzeForeachOptions() => new()
    {
        HasOptionsTable = true,
        Description = """
            analyze_foreach_for_linq_conversion - pre-flight analysis output fields:

            Returns ForeachLinqAnalysis with:
              IsSafeToConvert          - true when convert_foreach_linq will produce correct output.
              CollectionVariableName   - the collection variable being built by the foreach.
              StatementsBeforeForeach  - list of statements that modify the collection BEFORE the loop
                                         (these would be discarded by the standard tool if present).
              BlockingReason           - human-readable reason when IsSafeToConvert is false.
              Recommendation           - suggested next step.

            WHY THIS TOOL EXISTS: The standard 'convert_foreach_linq' tool silently destroys data.
            When a collection is modified before the foreach (e.g., results.Add("header")), the
            standard tool re-initialises the variable with 'new List<T>()', discarding those
            pre-loop additions WITHOUT any warning.

            ALWAYS call this before convert_foreach_linq. Only proceed if IsSafeToConvert=true.

            Parameters:
              filePath        - absolute path to the .cs file.
              contextSnippet  - short snippet of the foreach statement (e.g., "foreach (var item in").
              lineBefore/lineAfter - optional disambiguation.
            """,
        StructuredOptions = new Dictionary<string, object>
        {
            ["outputFields"] = new[] { "IsSafeToConvert", "CollectionVariableName", "StatementsBeforeForeach", "BlockingReason", "Recommendation" }
        }
    };
}
// v2 -> ScanOptions() now derived from ScanTools.scan_descriptors (single source of truth)