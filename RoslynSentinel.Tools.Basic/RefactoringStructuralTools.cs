using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ToolVocabulary;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tools.Basic;

// Decision 7 step 3 (plan_split_workspace_refactoring_tools_for_di.md): MCP-surface half of the
// RefactoringStructuralTools/Service pair. All method bodies delegate one-line to _service; all original
// [McpServerTool]/[Produces]/[Description] attributes are preserved verbatim from RefactoringStructuralTools.cs.
[McpServerToolType]
public class RefactoringStructuralTools
{
    private readonly RefactoringStructuralService _service;
    private readonly ILogger<RefactoringStructuralTools> _logger;

    public RefactoringStructuralTools(RefactoringStructuralService service, ILogger<RefactoringStructuralTools>? logger = null)
    {
        _service = service;
        _logger = logger ?? NullLogger<RefactoringStructuralTools>.Instance;
    }

    // CONDITIONAL-PARAM-REVIEW-REQUIRED: required-param set depends entirely on 'operation' -> add
    // needs containerName (or, for a brand-new top-level type, newMemberSource alone); view needs containerName (list) or memberName (one member's source); remove needs memberName; replace needs memberName +
    // newMemberSource. Within add, newMemberSource is required
    // (a generated typed property/field is the TypedMember tool). No param besides filePath/operation is universally required, so a model can
    // supply the wrong subset for its chosen operation and only find out at runtime.
    [McpServerTool(Name = "Member")]
    [Produces(DataTag.ChangeId)]
    //[Description("Add (as a raw source member, a generated typed property/field, or a brand-new top-level type), remove, replace, or view a type member (method, property, field, constructor). This is the right choice even for a one-line change inside a member - read the member's current source first (e.g. via GetMethodSourceTool/ReadFileTool), copy it verbatim, make your edit, and pass the whole resulting member as newMemberSource, not a fragment. Prefer this over a unified diff to edit part of a member: a whole-member replacement can't drift out of sync the way a hand-built diff hunk can.")]
    [Description("Add, remove, replace, or view a raw source member, or add a brand-new top-level type. Also views constructors.")]
    public Task<SentinelCallToolResult<object>> MemberTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        //[Description("addMember: adds raw member source into an existing container (requires containerName + newMemberSource). addTopLevelType: adds a brand-new top-level type declaration - no container (requires newMemberSource as the full type source; optional namespaceName). remove: deletes a member - by default checks for callers/implementations first (see skipPrecheck); for a zero-usages-only contract use DeleteUnusedSymbolTool instead. replace: replaces a member's full source, including for small in-member batchEdits. view: lists a container's direct members (name, kind, signature, line range) to find the exact memberName/contextSnippet to pass to remove or replace.")]
        //[Description("Add, remove, replace, or view a raw source member, a typed property/field, or a brand-new top-level type. Also views constructors.")]
        // hint-ok: const [Description] text cannot call ToolCallHint; names the continuation call for a cut member read
        [Description("Required params per operation. addMember: containerName+newMemberSource (optional insertAfterMemberName or insertBeforeMemberName). addTopLevelType: newMemberSource (optional namespaceName). remove: memberName or memberNames (exactly one). replace: memberName+newMemberSource (extra members after the first are added after it). view: containerName (lists its members) or memberName (returns that member's source; a type name returns the whole type's source). A long member stops at a whole line and returns nextStartLine; continue with ReadFile(startLine: nextStartLine, endLine: member.memberEndLine).")]
        [Consumes(DataTag.Action, required: true)] MemberAction operation,
        [Description(ToolParams.ContainerName)]
        [Consumes(DataTag.SymbolName, required: false)] string? containerName = null,
        [Description("Target namespace for addTopLevelType, when the file has more than one.")]
        [ExternalInputRequired(DataTag.SymbolName, required: false)] string? namespaceName = null,
        [Description("The member to target. For overloads, combine with contextSnippet/lineBefore/lineAfter. A local function matches when no member has that name.")]
        [Consumes(DataTag.SymbolName, required: false)] string? memberName = null,
        [Description("For replace the member (plus optional extras, added after it); for addMember one or more, each with signature and body (a doc comment in it replaces the old one on replace, and with none the old doc comment is kept); for addTopLevelType, the full type declaration. replace also takes a whole class or record; members it drops are removed and reported.")]
        [Consumes(DataTag.SourceCode, required: false)] string? newMemberSource = null,
        // No [Description] on the two anchor names by design (owner ruling): the names say they are member names, not line numbers.
        [ExternalInputRequired(DataTag.SymbolName, required: false)] string? insertAfterMemberName = null,
        [ExternalInputRequired(DataTag.SymbolName, required: false)] string? insertBeforeMemberName = null,
        [Description("Skips the tool-level caller/implementation precheck for a member. The engine's own usage check and the compile check still apply. Not needed for type declarations.")] bool skipPrecheck = false,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        [Description("view: class = type over any same-named member; omitted = server default. remove: type or constructor, ambiguous if omitted.")] PreferredTarget? preferredTarget = null,
        // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
        // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        [Description("remove: several members of this file in one edit; uses between them are ignored.")]
        [Consumes(DataTag.SymbolName, required: false)] string[]? memberNames = null,
        RequestContext<CallToolRequestParams>? requestParams = null,
        CancellationToken cancellationToken = default) =>
        ToolCall.RunAsync("Member", _logger, () => _service.Member(reason, filePath, operation, containerName, namespaceName, memberName, newMemberSource, insertAfterMemberName, insertBeforeMemberName,
            skipPrecheck, contextSnippet, lineBefore, lineAfter, autoStage: true, dryRun, returnDiff,
            preferredTarget, memberNames, requestParams, cancellationToken));

    [McpServerTool(Name = "ModifyEnum")]
    [Produces(DataTag.ChangeId)]
    [Description("Replaces an enum's complete member list in one operation. Use GetTypeInfo(typeName, include:\"members\") to see current values first.")]
    public Task<SentinelCallToolResult<AppliedChangeSummary>> ModifyEnumTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Consumes(DataTag.SymbolName, required: true)] string enumName,
        [Description("Complete final member list in order: a comma-separated string or a JSON array of entries `Name` or `Name=IntValue`, e.g. \"Pending,Shipped,Archived=99\" or [\"Pending\",\"Archived=99\"]. Not a delta: omitted names are removed, new names added, explicit values kept, implicit members take the next ordinal.")]
        [ExternalInputRequired(DataTag.SymbolName, required: true)] string values,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
        // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default) =>
        ToolCall.RunAsync("ModifyEnum", _logger, () => _service.ModifyEnum(reason, filePath, enumName, values, contextSnippet, lineBefore, lineAfter, autoStage: true, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "ModifyAttribute")]
    [SupportsBatching]
    [Produces(DataTag.ChangeId)]
    [Description("Adds, replaces, or removes an [Attribute] on a type or member. Use ChangeAccessibility for accessibility keywords and ModifyModifier for other modifier keywords.")]
    public Task<SentinelCallToolResult<AppliedChangeSummary>> ModifyAttributeTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required only when 'batchEdits' is omitted -> see the either/or check below.
        [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null,
        [Description("For overloads, combine with contextSnippet/lineBefore/lineAfter.")]
        [Consumes(DataTag.SymbolName, required: false)] string? targetName = null,
        [Description("The " + ToolParams.AttributeNameClause)]
        [ExternalInputRequired(DataTag.AttributeName, required: false)] string? existingAttribute = null,
        [Consumes(DataTag.Action, required: false)] AttributeModifyAction? action = null,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required for action=replace, unused for add/remove.
        [Description("action=replace: " + ToolParams.NewAttributeClause)]
        [ExternalInputRequired(DataTag.AttributeName, required: false)] string? newAttribute = null,
        [Description("Alias for existingAttribute (e.g. \"Obsolete\" or \"[Obsolete]\").")]
        [ExternalInputRequired(DataTag.AttributeName, required: false)] string? attribute = null,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        [Description(ToolParams.AttributeEdits)] List<AttributeEdit>? batchEdits = null,
        // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
        // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default) =>
        ToolCall.RunAsync("ModifyAttribute", _logger, () => _service.ModifyAttribute(reason, filePath, targetName, existingAttribute, action, newAttribute, attribute, contextSnippet, lineBefore, lineAfter, batchEdits, autoStage: true, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "ModifyModifier")]
    [SupportsBatching]
    [Produces(DataTag.ChangeId)]
    [Description("Adds or removes a non-accessibility modifier keyword (use ChangeAccessibility for private/public/etc., ModifyAttribute for [Attribute]). For overloaded targets, provide contextSnippet and optionally lineBefore/lineAfter. ADD STATIC on a method or property is a conversion: the member must use no instance state (no this/base or instance members of its type), and instance-qualified callers (receiver.M(...), receiver.P) are rewritten to Type.M(...) in the same atomic change; members that only use each other may be converted together in one 'batchEdits' batch. Not supported for add static: " + ToolParams.AddStaticUnsupported + ". Returns changeId.")]
    public Task<SentinelCallToolResult<AppliedChangeSummary>> ModifyModifierTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required only when 'batchEdits' is omitted -> see the either/or check below.
        [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null,
        [Consumes(DataTag.SymbolName, required: false)] string? targetName = null,
        [ExternalInputRequired(DataTag.Modifier, required: false)] NonAccessibilityModifier? modifier = null,
        [Consumes(DataTag.Action, required: false)] AddRemoveAction? action = null,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        [Description(ToolParams.ModifierEdits)] List<ModifierEdit>? batchEdits = null,
        // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
        // [Description(ToolParams.AutoStage)][ToolOption(ToolOptionTag.AutoStage, required: false)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default) =>
        ToolCall.RunAsync("ModifyModifier", _logger, () => _service.ModifyModifier(reason, filePath, targetName, modifier, action, contextSnippet, lineBefore, lineAfter, batchEdits, autoStage: true, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "ModifyBaseType")]
    [SupportsBatching]
    [Produces(DataTag.ChangeId)]
    [Description("Adds or removes a base type or interface from a type declaration.")]
    public Task<SentinelCallToolResult<AppliedChangeSummary>> ModifyBaseTypeTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        // CONDITIONAL-PARAM-REVIEW-REQUIRED: required only when 'batchEdits' is omitted -> see the either/or check below.
        [Consumes(DataTag.SourceFilepath, required: false)] string? filePath = null,
        [Description("For same-named types in one file, combine with contextSnippet/lineBefore/lineAfter.")]
        [Consumes(DataTag.SymbolName, required: false)] string? typeName = null,
        [Description("The " + ToolParams.BaseTypeNameClause)] string? baseTypeName = null,
        AddRemoveAction? action = null,
        [Description(ToolParams.ContextSnippet)][ExternalInputRequired(DataTag.ContextSnippet, required: false)] string? contextSnippet = null,
        [Description(ToolParams.LineBefore)][ExternalInputRequired(DataTag.LineBefore, required: false)] string? lineBefore = null,
        [Description(ToolParams.LineAfter)][ExternalInputRequired(DataTag.LineAfter, required: false)] string? lineAfter = null,
        [Description(ToolParams.BaseTypeEdits)] List<BaseTypeEdit>? batchEdits = null,
        // autoStage removed from the schema: stage-then-apply is retired, the value is hardcoded to true below.
        // [Description(ToolParams.AutoStage)] bool autoStage = true,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default) =>
        ToolCall.RunAsync("ModifyBaseType", _logger, () => _service.ModifyBaseType(reason, filePath, typeName, baseTypeName, action, contextSnippet, lineBefore, lineAfter, batchEdits, autoStage: true, dryRun, returnDiff, cancellationToken));

    [McpServerTool(Name = "SyncTypeAndFilename")]
    [Produces(DataTag.ResultOnly)]
    [Description("Synchronizes the filename to match a type declared in the file.")]
    public Task<SentinelCallToolResult<object>> SyncTypeAndFilenameTool(
        [Description(ToolParams.Reason)] ToolCallReason reason,
        [Consumes(DataTag.SourceFilepath, required: true)] string filePath,
        [Description("The top-level type to sync the filename to. Omit only when the file declares one top-level type; a file with several top-level types and no name is an ambiguity error listing each type.")]
        string? targetTypeName = null,
        [Description(ToolParams.DryRun)][ToolOption(ToolOptionTag.DryRun)] bool dryRun = false,
        [Description(ToolParams.ReturnDiff)][ToolOption(ToolOptionTag.ReturnDiff)] bool returnDiff = false,
        CancellationToken cancellationToken = default) =>
        ToolCall.RunAsync("SyncTypeAndFilename", _logger, () => _service.SyncTypeAndFilename(reason, filePath, targetTypeName, dryRun, returnDiff, cancellationToken));
}
