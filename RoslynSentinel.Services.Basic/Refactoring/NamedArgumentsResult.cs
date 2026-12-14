using System.Text.Json.Serialization;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>One file's converted call sites in a NamedArguments result.</summary>
/// <param name="File">The file path.</param>
/// <param name="CallSites">Call sites converted (or that apply would convert) in the file.</param>
/// <param name="Arguments">Arguments given a name in the file.</param>
public sealed record NamedArgumentsFileEntry(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("callSites")] int CallSites,
    [property: JsonPropertyName("arguments")] int Arguments);

/// <summary>
/// Result of the NamedArguments tool in its three shapes (preview, nothing to convert, apply). Fields a shape does not
/// carry are null and omitted from the JSON; <see cref="Mode"/> is always written and <see cref="FilesChanged"/> is
/// written for the apply shapes (0 when nothing was converted).
/// </summary>
public sealed record NamedArgumentsResult : IOtherDataResult
{
    /// <summary>"preview" or "apply".</summary>
    [JsonPropertyName("mode")]
    public string Mode { get; init; } = "";

    /// <summary>Preview only: files with at least one conversion.</summary>
    [JsonPropertyName("filesAffected")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FilesAffected { get; init; }

    /// <summary>Apply only: files written; 0 when nothing matched.</summary>
    [JsonPropertyName("filesChanged")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FilesChanged { get; init; }

    /// <summary>Apply only: undo id of the written batch.</summary>
    [JsonPropertyName("changeId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChangeId { get; init; }

    /// <summary>Nothing-to-convert shape only: why nothing was changed.</summary>
    [JsonPropertyName("message")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; init; }

    /// <summary>Call sites converted; null for the nothing-to-convert shape.</summary>
    [JsonPropertyName("totalCallSites")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TotalCallSites { get; init; }

    /// <summary>Arguments named; null for the nothing-to-convert shape.</summary>
    [JsonPropertyName("totalArguments")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? TotalArguments { get; init; }

    /// <summary>Per-file counts; null for the nothing-to-convert shape.</summary>
    [JsonPropertyName("files")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<NamedArgumentsFileEntry>? Files { get; init; }

    /// <summary>Findings such as the resolved file path. Null, and so omitted, when there are none.</summary>
    [JsonPropertyName(WireKeys.OtherData)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}
