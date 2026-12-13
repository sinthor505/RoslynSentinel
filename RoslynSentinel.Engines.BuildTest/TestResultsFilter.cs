using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.BuildTest;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestResultsFilter
{
    all, failed, skipped
}
