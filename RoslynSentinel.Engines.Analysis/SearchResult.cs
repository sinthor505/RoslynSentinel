namespace RoslynSentinel.Engines.Analysis;

public record SearchResult(string FilePath, string MemberName, string Detail, int Line, string? ContextSnippet);
