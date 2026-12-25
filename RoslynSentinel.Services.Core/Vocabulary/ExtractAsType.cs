using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExtractAsType
{
    @interface,
    @partialClass,
    @superclass
}
