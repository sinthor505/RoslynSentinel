using System.Text.Json.Serialization;

using RoslynSentinel.Common.Paging;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Services.Basic.FileEdits;

// No [ResultRecords]: the default sequence rule pages Source by lines. SequencePager and SequenceMessages read these
// property names from the wire.
/// <summary>ReadFile success data: a whole file or a line range of it. LineEndings is present only when requested.
/// NextStartLine is present only when the read was cut to fit the inline budget: pass it as startLine to continue.
/// Notice is present only for a special case of the read.</summary>
public sealed record FileSourceResult(
    string FilePath,
    int StartLine,
    int EndLine,
    int TotalLines,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? NextStartLine,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReadNotice? Notice,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LineEndings,
    string Source,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<OtherDataItem>? OtherData = null) : IOtherDataResult
{
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
