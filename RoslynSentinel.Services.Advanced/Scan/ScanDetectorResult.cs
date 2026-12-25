using System.Text.Json.Serialization;

using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Advanced.Scan;

/// <summary>Success data of a list-returning scan detector. Items keep their own record types and serialize by runtime type.</summary>
public sealed record ScanDetectorResult(
    [property: ResultRecords] IReadOnlyList<object> Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
