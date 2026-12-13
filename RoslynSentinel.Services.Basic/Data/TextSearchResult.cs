using RoslynSentinel.Common;

namespace RoslynSentinel.Services.Basic.Data;

/// <summary>
/// Return payload for <c>SearchSolutionText</c>. <see cref="Summary"/> counts every matching line, including rows the
/// maxResults cap cut, and is an object, so every delivered page carries it whole. <see cref="Matches"/> is the one paged
/// list: one row per line matched as a literal substring and/or as a regex, in path and line order, after the cap.
/// <see cref="RegexPatternValid"/> is false when <c>pattern</c> does not compile as a regex (literal search is unaffected)
/// and null, so omitted from the JSON, when it does.
/// </summary>
public record TextSearchResult(
    ListSummary Summary,
    [property: ResultRecords] List<TextSearchMatch> Matches,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? RegexPatternValid,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
