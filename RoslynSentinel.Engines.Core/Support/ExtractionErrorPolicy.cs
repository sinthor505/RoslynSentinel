using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.Core.Support;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExtractionErrorPolicy
{
    rejectAll,
    keepValid
}
