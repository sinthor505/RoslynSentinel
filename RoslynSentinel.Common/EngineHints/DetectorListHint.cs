namespace RoslynSentinel.Common.EngineHints;

/// <summary>
/// A fact: the named detector is unknown, and the list of detectors is what to read. The Rendering layer renders it into
/// the listing call; the fact itself carries no wording and names no tool.
/// </summary>
public sealed record DetectorListHint : IEngineHint;
