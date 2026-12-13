using RoslynSentinel.Common;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public sealed record StackOverflowReport(
    FilePathWrapper FilePath,
    int DefiniteCount,
    int SuspiciousCount,
    int InformationalCount,
    List<StackOverflowFinding> Findings,
    string Summary,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
