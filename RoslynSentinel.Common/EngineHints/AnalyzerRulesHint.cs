namespace RoslynSentinel.Common.EngineHints;

/// <summary>
/// A fact: analyzer rules that gate this result are disabled, so their findings are absent from it. The Rendering layer
/// renders it into the call that enables them; the fact itself carries no wording and names no tool.
/// </summary>
/// <param name="Rules">The disabled rule names.</param>
public sealed record AnalyzerRulesHint(IReadOnlyList<string> Rules) : IEngineHint;
