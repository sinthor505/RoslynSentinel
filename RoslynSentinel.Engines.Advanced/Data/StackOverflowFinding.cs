using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Data;

public sealed record StackOverflowFinding(
    string Kind,
    StackOverflowRisk Risk,
    FilePathWrapper FilePath,
    int LineNumber,
    string ContainingMember,
    string Description,
    string? CyclePath = null,
    string? Recommendation = null);
