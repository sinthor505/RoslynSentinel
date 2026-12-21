using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Result shape for Member(operation: view) - lists a container's direct members. Mirrors the
/// element shape GetContainerMembersAsync returns (SymbolNavigationEngine.ContainerMemberInfo),
/// unchanged rather than reprojected, so the tool's wire shape
/// matches the engine's own record 1:1.
/// </summary>
public record MemberViewResult(IReadOnlyList<SymbolNavigationEngine.ContainerMemberInfo> Members);

/// <summary>
/// Result shape for Member(operation: view, memberName: ...) - one member's declaration source
/// (doc comment, attributes, body/initializer) plus its line range. Mirrors the record
/// ReadMemberSourceAsync returns (SymbolNavigationEngine.MemberSourceInfo), unchanged rather than
/// reprojected. Source is capped at 200 lines and cut at a whole line when over the inline budget;
/// Member.IsComplete is false when it was truncated either way, and NextStartLine is the file line to continue at
/// with ReadFile(startLine). The ReadFile paging switch (ReadFilePagingOptions) does not affect member reads.
/// </summary>
public record MemberSourceViewResult(
    SymbolNavigationEngine.MemberSourceInfo Member,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<RoslynSentinel.Common.OtherDataItem>? OtherData = null,
    [property: System.Text.Json.Serialization.JsonPropertyOrder(-1), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? NextStartLine = null,
    [property: System.Text.Json.Serialization.JsonPropertyOrder(-1), System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RoslynSentinel.Common.Paging.ReadNotice? Notice = null) : RoslynSentinel.Common.IOtherDataResult, RoslynSentinel.Common.Resolution.ISelectionResult
{
    /// <summary>The automatic pick the read made; null when there was none.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RoslynSentinel.Common.Resolution.SelectionFact? Selection { get; init; }

    public object WithOtherData(IReadOnlyList<RoslynSentinel.Common.OtherDataItem> items) => this with { OtherData = RoslynSentinel.Common.OtherDataItem.Merge(OtherData, items) };
}

/// <summary>
/// Result shape for UsingDirective(operation: view) - lists a file's using directives. Element
/// type is UsingDirectiveInfo (Name/IsStatic/Alias, declared in BasicRefactoringEngine.cs), the actual return
/// element of GetUsingDirectivesAsync - not a bare string as originally planned; confirmed by a
/// CS1503 the write-chokepoint's compile check caught before this landed on disk.
/// </summary>
public record UsingDirectiveViewResult(IReadOnlyList<UsingDirectiveInfo> Usings);

/// <summary>
/// Result shape for SummaryComment(operation: view) - the XML summary comment text for a target,
/// or null if it has none. When there is none, Message carries the engine's explanation (and next step) so the
/// serialized result is never an empty object; it is null (omitted) when a summary exists.
/// </summary>
public record SummaryCommentViewResult(string? SummaryText, string? Message = null);

/// <summary>
/// Result shape for MethodSignature(operation: view) - lists a method's parameters. NOT shared
/// with ConstructorParameter(operation: view): GetMethodParametersAsync and
/// GetConstructorParametersAsync return genuinely different element types
/// (MethodParameterInfo's third field is DefaultValue; ConstructorParameterInfo's is FieldName -
/// both nested in MemberRefactoringEngine), so a single ParameterViewResult would either drop one of
/// those fields or force an artificial common shape neither engine method actually returns.
/// See docs/current/blockers/blocking_error_membershaped_success_types_not_unified.md's
/// resolution notes for why this diverges from the originally planned single shared record.
/// </summary>
public record MethodSignatureViewResult(IReadOnlyList<MethodParameterInfo> Parameters);

/// <summary>
/// Result shape for ConstructorParameter(operation: view) - lists a class's constructor
/// parameters alongside their inferred backing field. See MethodSignatureViewResult's remarks
/// for why this is a distinct type rather than a shared ParameterViewResult.
/// </summary>
public record ConstructorParameterViewResult(IReadOnlyList<ConstructorParameterInfo> Parameters);
