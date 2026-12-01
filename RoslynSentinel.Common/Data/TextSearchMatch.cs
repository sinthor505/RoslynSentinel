using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Common.Data;

/// <summary>Single text-search hit returned by search_solution_text.</summary>
public record TextSearchMatch(FilePathWrapper FilePath, int Line, int Column, string Preview, MatchKind MatchedAs, string? EnclosingMember = null, IReadOnlyList<string>? ContextBefore = null, IReadOnlyList<string>? ContextAfter = null);
