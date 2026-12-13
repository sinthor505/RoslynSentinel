using System.Text.Json.Serialization;

namespace RoslynSentinel.Common;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestResultsFilter
{
    all, failed, skipped
}
