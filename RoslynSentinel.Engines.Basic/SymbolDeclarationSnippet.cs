namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// Where a symbol is declared, as a snippet that <see cref="SnippetSymbolLocator"/> can be given back: the trimmed
/// declaration line, plus the line before it when the declaration line alone does not match one place.
/// Line is 1-based.
/// </summary>
public sealed record SymbolDeclarationSnippet(string FilePath, int Line, string ContextSnippet, string? LineBefore);
