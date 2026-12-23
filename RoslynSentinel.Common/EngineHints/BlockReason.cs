namespace RoslynSentinel.Common.EngineHints;

/// <summary>
/// A fact: the operation is blocked and no changed call would get past it. Carries the concrete cause so the refusal
/// names a block reason instead of a retry (CLAUDE.md: every refusal names a verified one-call retry or a concrete block reason).
/// </summary>
/// <param name="Cause">Short machine-readable cause of the block, a situation name rather than wording.</param>
/// <param name="Detail">Optional specifics (the offending symbol, count or path); null when the cause says it all.</param>
public sealed record BlockReason(string Cause, string? Detail = null) : IEngineHint;
