using System.Text.Json.Serialization;
using RoslynSentinel.Common;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Core.Navigation;

namespace RoslynSentinel.Services.Core.Data;

/// <summary>Return payload for <c>GetFileOutline</c>.</summary>
public record FileOutlineResult : IOtherDataResult, IOperationSuccess
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; }
    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };

    /// <summary>Scope/truncation metadata for the file. See <see cref="ReadEnvelope"/>.</summary>
    public ReadEnvelope ReadScope { get; init; } = null!;
    /// <summary>Namespace shared by all outline types; null when the file's types span several namespaces or none are declared.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Namespace { get; init; }
    /// <summary>Nested type rows with their members; null in the flat output.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OutlineTypeItem>? Types { get; init; }
    /// <summary>Dotted names of outer types that contain outline members, for filter discovery.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? AvailableContainingTypes { get; init; }
    /// <summary>Outline kinds present in the file, for filter discovery.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? AvailableKinds { get; init; }
}
