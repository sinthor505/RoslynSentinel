using RoslynSentinel.Common;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>
/// Result shape for Member(operation: view) - lists a container's direct members. Mirrors the
/// element shape GetContainerMembersAsync returns (SymbolNavigationEngine.ContainerMemberInfo),
/// unchanged rather than reprojected, so the tool's wire shape
/// matches the engine's own record 1:1.
/// </summary>
public record MemberViewResult(IReadOnlyList<SymbolNavigationEngine.ContainerMemberInfo> Members) : IOtherDataResult, IOperationSuccess
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
