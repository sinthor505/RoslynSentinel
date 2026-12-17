using System.ComponentModel;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Services.Advanced.Refactoring;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Advanced;
[McpServerToolType]
public class AdvancedRefactoringTools
{
    private readonly SentinelConfiguration _config;
    private readonly IWorkspaceManager _workspaceManager;
   private readonly AdvancedRefactoringService _advancedRefactoringService;
   private readonly ILogger<AdvancedRefactoringTools> _logger;
   public AdvancedRefactoringTools(BasicRefactoringEngine refactoringEngine, AdvancedRefactoringEngine advancedRefactoringEngine, StructuralRefactoringEngine advancedStructuralEngine, SemanticRefactoringEngine semanticRefactoringEngine, MappingEngine mappingEngine, SyntaxModernizationEngine modernizationEngine, MsToolAugmentEngine augmentEngine, CodeGenerationEngine codeGenerationEngine, SymbolNavigationEngine symbolNavigationEngine, IWorkspaceManager workspaceManager, ValidationEngine validationEngine, SentinelConfiguration config, ILogger<AdvancedRefactoringTools> logger, ValidateAndApplyService validateAndApply, ActiveToolSurface? activeToolSurface = null)
    {
        _logger = logger;
      _config = config;
        _workspaceManager = workspaceManager;
      _advancedRefactoringService = new AdvancedRefactoringService(refactoringEngine, advancedRefactoringEngine, advancedStructuralEngine, semanticRefactoringEngine, mappingEngine, modernizationEngine, augmentEngine, codeGenerationEngine, symbolNavigationEngine, workspaceManager, validationEngine, config, logger, validateAndApply, activeToolSurface);
    }

    [McpServerTool(Name = "ConvertAnonymousToNamed")]
    [Produces(DataTag.ChangeId)]
   // TODO: description says "first"; a file with several anonymous objects is now refused (change with the goldens).
   [Description("Converts the first anonymous object creation in a file into a named class declaration.")]
    public Task<SentinelCallToolResult<object>> ConvertAnonymousToNamedTool([Description(ToolParams.Reason)] ToolCallReason reason, [ExternalInputRequired(DataTag.SourceFilepath, required: true)] string filePath, [ExternalInputRequired(DataTag.ClassName, required: true)] string newClassName, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("ConvertAnonymousToNamed", _logger, () => _advancedRefactoringService.ConvertAnonymousToNamedTool(reason, filePath, newClassName, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "InlineClass")]
    [Produces(DataTag.ChangeId)]
    [Description("Merges a source class's members into a target class and removes the source declaration.")]
    public Task<SentinelCallToolResult<object>> InlineClassTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string rawSourceFilePath, [Consumes(DataTag.SourceFilepath, required: true)] string rawTargetFilePath, [Consumes(DataTag.SymbolName, required: true)] string className, [Description("Class to merge into; needed when the target file holds more than one other class.")] string? targetClassName = null, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("InlineClass", _logger, () => _advancedRefactoringService.InlineClassTool(reason, rawSourceFilePath, rawTargetFilePath, className, targetClassName, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "InvertAssignments")]
    [Produces(DataTag.ChangeId)]
    [Description("Swaps left and right sides of all assignment statements within a range.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: exactly one of (startLine and endLine) or contextSnippet must be supplied; none of these params is individually required by the schema.
    public Task<SentinelCallToolResult<object>> InvertAssignmentsTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Description("Provide both startLine and endLine, or use contextSnippet instead.")][Consumes(DataTag.StartLine)] int startLine = 0, [Description("Provide both startLine and endLine, or use contextSnippet instead.")][Consumes(DataTag.EndLine)] int endLine = 0, [Description(ToolParams.ContextSnippet)][Consumes(DataTag.ContextSnippet)] string? contextSnippet = null, [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore)] string? lineBefore = null, [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter)] string? lineAfter = null, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("InvertAssignments", _logger, () => _advancedRefactoringService.InvertAssignmentsTool(reason, filePath, startLine, endLine, contextSnippet, lineBefore, lineAfter, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "IntroduceParameterObject")]
    [Produces(DataTag.ChangeId)]
    [Description("Encapsulates method parameters into a new C# 12 record type; call sites need manual follow-up (flagged with TODO).")]
    public Task<SentinelCallToolResult<object>> IntroduceParameterObjectTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName, required: true)] string methodName, [Description("Name for the generated record type. Defaults to a name derived from the method.")] string? newTypeName = null, [Description("Parameters to group into the record. Defaults to all non-CancellationToken parameters. A name matching no parameter of the method is an error.")] string[]? parameterNames = null, [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null, [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null, [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("IntroduceParameterObject", _logger, () => _advancedRefactoringService.IntroduceParameterObjectTool(reason, filePath, methodName, newTypeName, parameterNames, contextSnippet, lineBefore, lineAfter, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "Introduce")]
    [Produces(DataTag.ChangeId)]
    [Description("Introduces a named local variable, field, parameter, or constant from an expression.")]
    public Task<SentinelCallToolResult<object>> IntroduceSymbolTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.ContextSnippet, required: true)][Description("Short unique fragment identifying the target when its name alone is ambiguous, copied verbatim from a prior result.")] string contextSnippet, [ExternalInputRequired(DataTag.SymbolName)][Description("The name of the new symbol to introduce.")] string newName, [ExternalInputRequired(DataTag.SymbolKind)][Description("The kind of symbol to introduce.")] IntroduceAsType newType, [Consumes(DataTag.LineBefore)] string? lineBefore = null, [Consumes(DataTag.LineAfter)] string? lineAfter = null, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("Introduce", _logger, () => _advancedRefactoringService.IntroduceSymbolTool(reason, filePath, contextSnippet, newName, newType, lineBefore, lineAfter, dryRun, returnDiff, cancellationToken));

    // Not wired into MemberChangedContentResult for any of its three branches (interface/partial/
    // superclass): each engine call (ExtractInterfaceAsync/ExtractMembersToPartialAsync/
    // ExtractSuperclassAsync) only returns whole-file Changes dicts, with no separately-exposed "just the
    // new type's text" fragment. Wiring this needs an engine-API-extension pass, not tool-layer wiring ->
    // revisit only if those engine methods start returning the extracted type's text alongside Changes.
    // newType=class was removed in favor of MoveMemberTool, which supersedes it (targetClassName omitted from the
    // solution -> same new-class behavior) and additionally supports moving into an EXISTING class.
    [McpServerTool(Name = "ExtractMembers")]
    [Produces(DataTag.ChangeId)]
    [Description("Extracts class members into a new interface or partial class (newType=superclass is not implemented).")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: newTypeName required for newType=interface/superclass; memberNames required for newType=partial; none individually required by the schema. Enforced at runtime.
    public Task<SentinelCallToolResult<AppliedChangeSummary>> ExtractMembersTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)][Description("Source file containing the members to extract.")] string filePath, [Consumes(DataTag.SymbolName, required: true)][Description("The name of the class from which to extract members.")] string className, [ExternalInputRequired(DataTag.SymbolKind)][Description("Extraction target kind: interface, partial class, or superclass.")] ExtractAsType newType, [ExternalInputRequired(DataTag.SymbolName)][Description("Required for newType=interface/superclass: name of the new type.")] string? newTypeName = null, [ExternalInputRequired(DataTag.SymbolName)][Description("Required for newType=partial class: members to extract.")] string[]? memberNames = null, [ExternalInputRequired(DataTag.SourceFilepath)][Description("Required for newType=superclass: file paths matching classNames.")] string[]? memberFilePaths = null, [ExternalInputRequired(DataTag.ClassName)][Description("Required for newType=superclass: classes to extract common members from.")] string[]? classNames = null, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                   // [ToolOption(ToolOptionTag.AutoStage, required: false)][Description("true (default) = write immediately; false = return content without writing.")] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("ExtractMembers", _logger, () => _advancedRefactoringService.ExtractMembersTool(reason, filePath, className, newType, newTypeName, memberNames, memberFilePaths, classNames, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "SyncInterface")]
    [Produces(DataTag.ResultOnly)]
    [Description("Generates stub implementations, syncs missing members into an interface, or verifies implementation coverage.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: className required for action=implement/sync; not needed for action=verify. Enforced at runtime, not by the schema.
    public Task<SentinelCallToolResult<object>> SyncInterfaceTool([Description(ToolParams.Reason)] ToolCallReason reason, [Description("Required for action=implement/sync; ignored for verify.")][Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName, required: true)] string interfaceName, [Description("implement: stub unimplemented interface members on className. sync: add className's missing public members to interfaceName. verify: report coverage across implementers (className not needed).")][Consumes(DataTag.Action, required: true)] SyncInterfaceAction action, [Description("Required for action=implement/sync.")][Consumes(DataTag.SymbolName)] string? className = null, [Description("Scopes action=verify to one project.")][Consumes(DataTag.ProjectName)] string? projectName = null, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("SyncInterface", _logger, () => _advancedRefactoringService.SyncInterfaceTool(reason, filePath, interfaceName, action, className, projectName, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "Inline")]
    [Produces(DataTag.ChangeId)]
    [Description("Inlines a symbol by replacing all usages with its definition.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: methodName required for kind=parameter; not needed otherwise. Enforced at runtime, not by the schema.
    public Task<SentinelCallToolResult<object>> InlineSymbolTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Description("The symbol to inline.")][Consumes(DataTag.SymbolName, required: true)] string targetName, [Description("method: inline body at call sites (expression-body/single-return only). variable/field: inline into usages. parameter: NOT IMPLEMENTED yet; always refused with NotImplemented, do not use.")][Consumes(DataTag.SymbolKind, required: true)] InlineKind kind, [Description("Only used by kind=parameter, which is not implemented yet; leave unset.")][Consumes(DataTag.SymbolName)] string? methodName = null, [Description(ToolParams.ContainerName)][Consumes(DataTag.SymbolName)] string? containerName = null, [Description(ToolParams.ContextSnippet)][Consumes(DataTag.ContextSnippet)] string? contextSnippet = null, [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore)] string? lineBefore = null, [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter)] string? lineAfter = null, [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("Inline", _logger, () => _advancedRefactoringService.InlineSymbolTool(reason, filePath, targetName, kind, methodName, containerName, contextSnippet, lineBefore, lineAfter, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "WrapRange")]
    [Produces(DataTag.ChangeId)]
    [Description("Wraps a line range or snippet in a try/catch, using, or #region block.")]
    // CONDITIONAL-PARAM-REVIEW-REQUIRED: exactly one of (startLine and endLine) or contextSnippet must be supplied. name is required for wrapper=using/region; optional for wrapper=tryCatch (defaults to exception type "Exception"). None of these is individually required by the schema.
    // TOOL-OPTION-REQUIRED-FLAG-STALE: wrapper is now a nullable enum (WrapRangeWrapper) with a null default, kept after startLine/endLine so existing positional call sites still bind; the schema still reports it optional, and a null wrapper is rejected with "wrapper is required".
    public Task<SentinelCallToolResult<AppliedChangeSummary>> WrapRangeTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Description("Provide both startLine and endLine, or use contextSnippet instead.")][Consumes(DataTag.StartLine)] int startLine = 0, [Description("Provide both startLine and endLine, or use contextSnippet instead.")][Consumes(DataTag.EndLine)] int endLine = 0, [Description("Which block to wrap in (using/region also require name).")][ExternalInputRequired(DataTag.Wrapper)] WrapRangeWrapper? wrapper = null, [Description("tryCatch: exception type name (default \"Exception\"). using: disposal variable name (required). region: region label (required).")][ExternalInputRequired(DataTag.SymbolName)] string? name = null, [Description("wrapper=tryCatch only: exception variable name.")][ExternalInputRequired(DataTag.SymbolName)] string catchVariableName = "ex", [Description("wrapper=tryCatch only: catch-block statements. Defaults to empty.")][ExternalInputRequired(DataTag.SourceCode)] string? catchBody = null, [Description(ToolParams.ContextSnippet)][Consumes(DataTag.ContextSnippet)] string? contextSnippet = null, [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore)] string? lineBefore = null, [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter)] string? lineAfter = null, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                      // [Description(ToolParams.AutoStage)][ToolOptionAttribute(ToolOptionTag.AutoStage)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("WrapRange", _logger, () => _advancedRefactoringService.WrapRangeTool(reason, filePath, startLine, endLine, wrapper, name, catchVariableName, catchBody, contextSnippet, lineBefore, lineAfter, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "MoveType")]
    [Produces(DataTag.ChangeId)]
    [Description("Moves a type to its own file, or a nested type out to its containing namespace.")]
    public Task<SentinelCallToolResult<AppliedChangeSummary>> MoveTypeTool([Description(ToolParams.Reason)] ToolCallReason reason, [Consumes(DataTag.SourceFilepath, required: true)] string filePath, [Consumes(DataTag.SymbolName, required: true)] string typeName, [Description("ownFile: into its own new file. outerScope: nested type out to containing namespace.")] string destination, // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
                                                                                                                                                                                                                                                                                                                                                                                                       // [Description(ToolParams.AutoStage)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false, [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false, // RequestContext<CallToolRequestParams> requestParams = null,
        [Description("outerScope only: when true, a nested type declared private/protected is widened to internal instead of refused. Default false.")] bool allowWidenToInternal = false,
        [Description("ownFile only: folder for the new file. Default: the source file's folder.")] string? targetFolder = null,
 CancellationToken cancellationToken = default) => ToolCall.RunAsync("MoveType", _logger, () => _advancedRefactoringService.MoveTypeTool(reason, filePath, typeName, destination, dryRun, returnDiff, allowWidenToInternal, targetFolder, cancellationToken));
}