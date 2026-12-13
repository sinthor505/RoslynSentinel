using System.Text.Json.Serialization;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public record AntiPatternFinding(
    [property: JsonPropertyName("patternType")] string Pattern,
    string Description,
    string Severity,
    FilePathWrapper FilePath,
    int Line,
    string Snippet,
    string Remediation = ""
);
