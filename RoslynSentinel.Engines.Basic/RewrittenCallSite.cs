namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// One bare same-class call (`M(x)` in a remaining member of the source class) that a remove-mode instance move rewrote to
/// `this.<field>.M(x)`. <paramref name = "Line"/> is the 1-based line in the ORIGINAL source text. The MoveMember tool reports each one as a finding.
/// </summary>
public record RewrittenCallSite(string FilePath, int Line, string OldText, string NewText);
