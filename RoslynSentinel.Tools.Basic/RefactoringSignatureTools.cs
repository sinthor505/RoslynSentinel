using System.ComponentModel;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Basic;

[McpServerToolType]
public class RefactoringSignatureTools
{
    private readonly RefactoringSignatureService _service;
    private readonly ILogger<RefactoringSignatureTools> _logger;

    public RefactoringSignatureTools(RefactoringSignatureService service, ILogger<RefactoringSignatureTools>? logger = null)
    {
        _service = service;
        _logger = logger ?? NullLogger<RefactoringSignatureTools>.Instance;
    }

    [McpServerTool(Name = "RenameSymbol")]
    [Produces(DataTag.ChangeId)]
    [Description("Renames a symbol and all its references; also renames the file when it is named after the renamed top-level type (fileRenamed). Returns changeId, updatedHandle, residualMentions (summary of old-name hits it couldn't reach; rows via details). Types/members: does not touch using directives (use UsingDirective). Namespace: docCommentId N:Ns.Name, newName = new last segment. Or target any symbol, including a parameter or local, by filePath + contextSnippet + symbolName.")]
    public Task<SentinelCallToolResult<object>> RenameSymbolTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("New name for the symbol. Must be a valid C# identifier.")] string newName,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required with docCommentId, optional with filePath.
        [Description(ToolParams.ProjectName)] string? projectName = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: one of docCommentId or filePath+contextSnippet+symbolName is required.
        [Description(ToolParams.DocCommentId)][Consumes(DataTag.DocCommentId, required: false)] string? docCommentId = null,
        [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        [Description("With filePath+contextSnippet: the current name, as written in the snippet, of the symbol to rename.")]
        [Consumes(DataTag.SymbolName, required: false)] string? symbolName = null,
        [Description("Parameter rename only: also rename the matching parameter of overridden, overriding, interface and implementing members.")]
        bool renameCounterparts = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default) =>
        ToolCall.RunAsync("RenameSymbol", _logger, () => _service.RenameSymbol(reason, projectName, docCommentId, newName, dryRun, returnDiff, requestParams, cancellationToken,
            filePath, contextSnippet, lineBefore, lineAfter, symbolName, renameCounterparts));

    [McpServerTool(Name = "MethodSignature")]
    [Produces(DataTag.ChangeId)]
    [Description("Add, remove, or view a method's parameters (any method; ConstructorParameter handles DI constructor parameters with a backing field). For overloaded methods, combine methodName with contextSnippet/lineBefore/lineAfter.")]
    public Task<SentinelCallToolResult<object>> MethodSignatureTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Description("add (needs paramName+paramType): appends a parameter to the end of the list. remove (needs paramName): " + ToolParams.RemoveLastParameter + " the operation refuse. view: lists parameters (name, type, default). " + ToolParams.ParamsModifierActions)]
        [Consumes(DataTag.Action, required: true)] MethodParameterAction operation,
        [Consumes(DataTag.MethodName, required: true)] string methodName,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required for operation=add/remove, unused for operation=view.
        [Consumes(DataTag.SymbolName, required: false)] string? paramName = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required for operation=add, unused for remove/view.
        [Consumes(DataTag.DataType, required: false)] string? paramType = null,
        [Description(ToolParams.DefaultValueLead + "\"3\", \"\\\"foo\\\"\"" + ToolParams.DefaultValueTail)]
        [ExternalInputRequired(DataTag.Initializer, required: false)] string? defaultValue = null,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
        // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default,
        [Description(ToolParams.NullDefaultLead + " (use instead of defaultValue:\"null\")." + ToolParams.NullDefaultTail)] bool nullDefault = false) =>
        ToolCall.RunAsync("MethodSignature", _logger, () => _service.MethodSignature(reason, filePath, operation, methodName, paramName, paramType, defaultValue, contextSnippet, lineBefore, lineAfter, autoStage: true, dryRun, returnDiff, cancellationToken, nullDefault));

    [McpServerTool(Name = "ChangeAccessibility")]
    [Produces(DataTag.ChangeId)]
    [Description("Sets the accessibility of a type or member to the given level, replacing whatever is present. For overloaded members, provide contextSnippet and optionally lineBefore/lineAfter. Accessibility only (others: ModifyModifier, ModifyAttribute). Returns changeId.")]
    public Task<SentinelCallToolResult<AppliedChangeSummary>> ChangeAccessibilityTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Consumes(DataTag.SymbolName, required: true)] string targetName,
        [Description(ToolParams.AccessibilityValues)][ExternalInputRequired(DataTag.Accessibility, required: true)] AccessibilityLevel accessibility,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
        // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default) =>
        ToolCall.RunAsync("ChangeAccessibility", _logger, () => _service.ChangeAccessibility(reason, filePath, targetName, accessibility, contextSnippet, lineBefore, lineAfter, autoStage: true, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "ConstructorParameter")]
    [Produces(DataTag.ChangeId)]
    [Description("Add, remove, or view DI constructor parameters on a class. For same-named classes in one file, combine className with contextSnippet/lineBefore/lineAfter; with several constructors the snippet selects the constructor. add accepts defaultValue/nullDefault so existing call sites that omit the argument keep compiling.")]
    public Task<SentinelCallToolResult<object>> ConstructorParameterTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Description("add (needs paramName+paramType): creates a private readonly field, parameter and body assignment; creates a constructor if none exists. remove (needs paramName): deletes the parameter and its assignment; the backing field is deleted only if nothing else in the class uses it. view: lists constructor parameters and their backing fields.")]
        [Consumes(DataTag.Action, required: true)] AddRemoveViewAction operation,
        [Consumes(DataTag.ClassName, required: true)] string className,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required for operation=add/remove, unused for operation=view.
        [Consumes(DataTag.SymbolName, required: false)] string? paramName = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required for operation=add, unused for remove/view.
        [Consumes(DataTag.DataType, required: false)] string? paramType = null,
        [Description("add only. " + ToolParams.FieldNameOverride)]
        [Consumes(DataTag.SymbolName, required: false)] string? fieldName = null,
        [Description(ToolParams.DefaultValueLead + "\"null!\", \"new SentinelConfiguration()\"" + ToolParams.DefaultValueTail)]
        [ExternalInputRequired(DataTag.Initializer, required: false)] string? defaultValue = null,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
        // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default,
        [Description(ToolParams.NullDefaultLead + " (use instead of defaultValue:\"null\")." + ToolParams.NullDefaultTail)] bool nullDefault = false,
        [Description("add only. Supplies the new parameter's argument at existing constructor call sites " + ToolParams.CallSiteTargets + " " + ToolParams.CallSiteKeys + " an exact line beats FilePath:*, which beats *. Value: the argument expression for that site (e.g. \"config\", \"_config\" or \"new SentinelConfiguration()\"); appended as a named argument when the site uses named arguments or omits trailing optional parameters. " + ToolParams.CallSiteFallback + " exact key.")] Dictionary<string, string>? callSiteFixups = null) =>
        ToolCall.RunAsync("ConstructorParameter", _logger, () => _service.ConstructorParameter(reason, filePath, operation, className, paramName, paramType, fieldName, contextSnippet, lineBefore, lineAfter, autoStage: true, dryRun, returnDiff, cancellationToken, defaultValue, nullDefault, callSiteFixups));
}
