namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// One line a rename changed in a document: <paramref name="Line"/> is 1-based in the NEW text, <paramref name="Text"/> is the trimmed line.
/// </summary>
public sealed record RewrittenLine(int Line, string Text);

/// <summary>
/// The lines a rename changed in one document. <paramref name="File"/> is the display path with forward slashes; <paramref name="Lines"/>
/// holds at most the per-file cap; <paramref name="MoreCount"/> counts the changed lines not shown (0 when all are shown).
/// </summary>
public sealed record RewrittenFileSites(string File, IReadOnlyList<RewrittenLine> Lines, int MoreCount);
