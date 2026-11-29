using System.Text.Json.Serialization;

namespace RoslynSentinel.Common;

/// <summary>Return payload for <c>GetFileOutline</c>.</summary>
public record FileOutlineResult
{
    /// <summary>Scope/truncation metadata for the file. See <see cref="ReadEnvelope"/>.</summary>
    public ReadEnvelope Envelope { get; init; } = null!;
    /// <summary>The parsed structural outline.</summary>
    [System.Obsolete("Use Types")]
    [JsonIgnore]
    public List<OutlineItem> Symbols { get; init; } = new();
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
