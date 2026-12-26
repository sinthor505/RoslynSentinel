using System.ComponentModel;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Metadata;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Metadata;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// <c>ParameterEditTool</c>: one tool for adding, removing or viewing parameters, merging MethodSignatureTool and
/// ConstructorParameterTool behind a closed <see cref="ParameterEditOperation"/> enum.
/// Opt-in and additive: exposed only in claude-lean, off until McpToolsetControlTool enables it
/// (see ServiceRegistrationExtensionsBasic); the two original tools are untouched and stay
/// available in the other modes. Each operation delegates to the same Service method its original tool calls, so
/// behavior is identical. proposal_reduce_tool_schema_token_cost.md, Step 4a.
/// </summary>
[McpServerToolType]
public class ParameterEditTools
{
    private readonly RefactoringSignatureService _signature;
    private readonly ILogger<ParameterEditTools> _logger;

    public ParameterEditTools(RefactoringSignatureService signature, ILogger<ParameterEditTools>? logger = null)
    {
        _signature = signature;
        _logger = logger ?? NullLogger<ParameterEditTools>.Instance;
    }

    // CONDITIONAL-PARAM-REVIEW-REQUIRED: the required-param set depends on 'operation' and 'action' (documented once on them);
    // the checks below turn a wrong subset into an InvalidArgument naming the missing/unexpected params.
    [McpServerTool(Name = "ParameterEdit")]
    [Produces(DataTag.ChangeId)]
    [Description("Add, remove, or view parameters of a method (operation method, any method) or of a class's DI constructor (operation constructor, with a backing field). " +
        "For overloaded methods or same-named classes in one file, combine the name with contextSnippet/lineBefore/lineAfter. Returns changeId.")]
    public Task<object> ParameterEditTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Required params per operation. " +
            "method: filePath+methodName+action; remove " + ToolParams.RemoveNamedParameter + " it refuse. " +
            "constructor: filePath+className+action; add creates a private readonly field, parameter and body assignment (and the constructor if none exists); " +
            "remove deletes the parameter and its assignment, and the backing field only if nothing else in the class uses it; fieldName and callSiteFixups are constructor-only.")]
        [Consumes(DataTag.Action, required: true)] ParameterEditOperation operation,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Description("add needs paramName+paramType and appends the parameter; remove needs paramName; view lists the parameters (method: name, type, default; constructor: parameters and backing fields). method only: " + ToolParams.ParamsModifierActions)]
        [Consumes(DataTag.Action, required: true)] MethodParameterAction action,
        [Description("method: the method to change.")]
        [Consumes(DataTag.MethodName, required: false)] string? methodName = null,
        [Description("constructor: the class whose constructor to change; with several constructors the snippet selects the constructor.")]
        [Consumes(DataTag.ClassName, required: false)] string? className = null,
        [Consumes(DataTag.SymbolName, required: false)] string? paramName = null,
        [Consumes(DataTag.DataType, required: false)] string? paramType = null,
        [Description("constructor, add only. " + ToolParams.FieldNameOverride)]
        [Consumes(DataTag.SymbolName, required: false)] string? fieldName = null,
        [Description(ToolParams.DefaultValueLead + "\"3\"" + ToolParams.DefaultValueTail)]
        [ExternalInputRequired(DataTag.Initializer, required: false)] string? defaultValue = null,
        [Description(ToolParams.NullDefaultLead + "." + ToolParams.NullDefaultTail)] bool nullDefault = false,
        [Description("constructor, add only. Argument expression per existing constructor call site " + ToolParams.CallSiteTargets + ", " +
            ToolParams.CallSiteKeys + " the most specific key wins. " +
            ToolParams.CallSiteFallback + " key.")] Dictionary<string, string>? callSiteFixups = null,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
        // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default)
        => _signature.ParameterEdit(reason, operation, filePath, action, methodName, className, paramName, paramType, fieldName, defaultValue, nullDefault, callSiteFixups, contextSnippet, lineBefore, lineAfter, dryRun, returnDiff, cancellationToken);
}
