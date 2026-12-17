using RoslynSentinel.Engines.Core.Navigation;

namespace RoslynSentinel.Engines.Core.Navigation;

/// <summary>
/// Where a symbol is declared, as a snippet that <see cref="SnippetSymbolLocator"/> can be given back: text around the
/// declaration (usually its trimmed line, possibly a part of it or several lines), plus the line before the snippet when
/// that is needed to match one place. Line is the declaration's line, 1-based.
/// </summary>
public sealed record SymbolDeclarationSnippet(string FilePath, int Line, string ContextSnippet, string? LineBefore);
