using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Tools.Core;

/// <summary>
/// Return type for source-transform tools that compute an updated file but do NOT write to disk.
/// Always pass <see cref="UpdatedSource"/> to <c>apply_proposed_changes</c> to persist the change.
/// </summary>
/// <param name="UpdatedSource">Full updated source content for the file.</param>
/// <param name="WroteToFile">Always <c>false</c> -> these tools never write to disk.</param>
/// <param name="WorkspaceUpdated">Always <c>false</c> -> these tools never update the in-memory workspace.</param>
/// <param name="FilePath">Echo of the input file path for routing to <c>apply_proposed_changes</c>.</param>
public record SourceTransformResult(
    string UpdatedSource,
    bool WroteToFile,
    bool WorkspaceUpdated,
    FilePathWrapper FilePath,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null
) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
// v2 -> ScanOptions() now derived from ScanTools.scan_descriptors (single source of truth)