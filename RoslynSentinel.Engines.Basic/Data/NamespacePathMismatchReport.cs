using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic.Data;

public class NamespacePathMismatchReport : IOtherDataResult
{
    public List<NamespacePathMismatch> Errors { get; set; } = [];
    public List<NamespacePathMismatch> Warnings { get; set; } = [];
    public int TotalFiles
    {
        get; set;
    }
    public int MismatchCount
    {
        get; set;
    }
    public bool IsClean
    {
        get; set;
    }
    public string Summary { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; }

    // A class, not a record, so the copy is written by hand: a new member must be added here too.
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => new NamespacePathMismatchReport
    {
        Errors = Errors,
        Warnings = Warnings,
        TotalFiles = TotalFiles,
        MismatchCount = MismatchCount,
        IsClean = IsClean,
        Summary = Summary,
        OtherData = OtherDataItem.Merge(OtherData, items),
    };
}
