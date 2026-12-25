using System.Text.Json.Serialization;

using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Basic.FileEdits;

/// <summary>UndoChange success data.</summary>
public sealed record UndoChangeResult(
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
