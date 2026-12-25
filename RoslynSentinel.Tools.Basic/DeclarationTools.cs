using System.ComponentModel;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Metadata;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.BatchItems;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Metadata;

namespace RoslynSentinel.Tools.Basic;

/// <summary>
/// <c>DeclarationTool</c>: one tool for changing a declaration, merging ModifyModifierTool, ChangeAccessibilityTool,
/// ModifyAttributeTool and ModifyBaseTypeTool behind a closed <see cref="DeclarationOperation"/> enum.
/// Opt-in and additive: exposed only in claude-lean, off until McpToolsetControlTool enables it
/// (see ServiceRegistrationExtensionsBasic); the four original tools are untouched and stay
/// available in the other modes. Each operation delegates to the same Service method its original tool calls, so
/// behavior is identical. proposal_reduce_tool_schema_token_cost.md, Step 4a.
/// </summary>
[McpServerToolType]
public class DeclarationTools
{
    private readonly DeclarationService _declaration;
    private readonly ILogger<DeclarationTools> _logger;

    public DeclarationTools(DeclarationService declaration, ILogger<DeclarationTools>? logger = null)
    {
        _declaration = declaration;
        _logger = logger ?? NullLogger<DeclarationTools>.Instance;
    }

    // CONDITIONAL-PARAM-REVIEW-REQUIRED: the required-param set depends on 'operation' (documented once on it);
    // the checks below turn a wrong subset into an InvalidArgument naming the missing/unexpected params.
    [McpServerTool(Name = "Declaration")]
    [SupportsBatching]
    [Produces(DataTag.ChangeId)]
    [Description("Changes a declaration's modifier, accessibility, attribute or base type. For overloaded targets provide contextSnippet. " +
        "modifier: ADD STATIC on a method or property is a conversion - the member must use no instance state, and instance-qualified callers are rewritten to Type.M(...) in the same atomic change; " +
        "not supported for " + ToolParams.AddStaticUnsupported + ". Returns changeId.")]
    public Task<AppliedChangeSummary> DeclarationTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Description("Required params per operation. " +
            "modifier: add or remove a non-accessibility modifier keyword; filePath+targetName+modifier+action (add|remove), or modifierBatchEdits instead of those four. " +
            "accessibility: set accessibility, replacing the current one; filePath+targetName+accessibility. " +
            "attribute: add, replace or remove an [Attribute]; filePath+targetName+existingAttribute+action, plus newAttribute for replace, or attributeBatchEdits instead. " +
            "baseType: add or remove a base type or interface; filePath+typeName+baseTypeName+action (add|remove), or baseTypeBatchEdits instead.")]
        [Consumes(DataTag.Action, required: true)] DeclarationOperation operation,
        [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null,
        [Description("modifier, accessibility, attribute: the declaration to change.")]
        [Consumes(DataTag.SymbolName, required: false)] string? targetName = null,
        [ExternalInputRequired(DataTag.Modifier, required: false)] NonAccessibilityModifier? modifier = null,
        [Description("add or remove; replace is for attribute only.")]
        [Consumes(DataTag.Action, required: false)] DeclarationAction? action = null,
        [Description(ToolParams.AccessibilityValues)][ExternalInputRequired(DataTag.Accessibility, required: false)] AccessibilityLevel? accessibility = null,
        [Description("attribute: the " + ToolParams.AttributeNameClause)]
        [ExternalInputRequired(DataTag.AttributeName, required: false)] string? existingAttribute = null,
        [Description("attribute, action=replace: " + ToolParams.NewAttributeClause)]
        [ExternalInputRequired(DataTag.AttributeName, required: false)] string? newAttribute = null,
        [Description("baseType: the type to change.")]
        [Consumes(DataTag.SymbolName, required: false)] string? typeName = null,
        [Description("baseType: the " + ToolParams.BaseTypeNameClause)] string? baseTypeName = null,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        [Description("modifier. " + ToolParams.ModifierEdits)] List<ModifierEdit>? modifierBatchEdits = null,
        [Description("attribute. " + ToolParams.AttributeEdits)] List<AttributeEdit>? attributeBatchEdits = null,
        [Description("baseType. " + ToolParams.BaseTypeEdits)] List<BaseTypeEdit>? baseTypeBatchEdits = null,
        // autoStage removed from the schema: stage-then-apply is retired, the service hardcodes it to true.
        // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default) => _declaration.Declaration(reason, operation, filePath, targetName, modifier, action, accessibility,
            existingAttribute, newAttribute, typeName, baseTypeName, contextSnippet, lineBefore, lineAfter,
            modifierBatchEdits, attributeBatchEdits, baseTypeBatchEdits, dryRun, returnDiff, cancellationToken);
}
