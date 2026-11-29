namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// One call site rewritten from a caller-supplied callSiteFixups entry (not an auto-resolved one).
/// <paramref name = "Line"/> is the 1-based line in the PROPOSED (post-rewrite, post-normalization)
/// content, so it lines up with the compile gate's diagnostics - the MoveMember tool uses it to tell
/// the caller when a rejection's errors sit on lines their own fixup value produced.
/// </summary>
public record AppliedCallSiteFixup(string FilePath, int Line, string FixupKey, string FixupValue);
