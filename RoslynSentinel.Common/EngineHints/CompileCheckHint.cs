namespace RoslynSentinel.Common.EngineHints;

/// <summary>
/// An engine fact: an operation could not read what it needs from a file, and whether that file compiles is what to check.
/// The Rendering layer renders it into the build call; the fact itself carries no wording and names no tool.
/// </summary>
/// <param name="FilePath">The file to check.</param>
public sealed record CompileCheckHint(string FilePath) : IEngineHint;
