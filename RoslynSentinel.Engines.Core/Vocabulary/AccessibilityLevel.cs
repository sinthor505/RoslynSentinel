using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AccessibilityLevel
{
    @public, @private, @internal, @protected,
    [JsonStringEnumMemberName("protected internal")] protectedInternal,
    [JsonStringEnumMemberName("private protected")] privateProtected,
}
