using System.Text.Json.Serialization;

using RoslynSentinel.Common;

namespace RoslynSentinel.Services.Basic.ProjectAdmin;

/// <summary>LoadSolution success data.</summary>
// TODO: SIGNAL-GAP no typed field for already-loaded/loaded/reloaded or the restore outcome, so tests pin Message text.
public sealed record LoadSolutionResult(
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
