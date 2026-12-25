using System.Text.Json.Serialization;

namespace RoslynSentinel.Services.Core.Vocabulary;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AnalyzerRulesAction
{
    list, get, update
}
