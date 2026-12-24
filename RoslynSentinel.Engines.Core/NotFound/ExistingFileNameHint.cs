using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>
/// An engine fact: a new file has the file name of a loaded document, and can still be created at its own path.
/// The Rendering layer renders it into that call; the fact itself carries no wording.
/// </summary>
/// <param name="NewPath">The path of the file that was to be created.</param>
/// <param name="ExistingPath">The path of the loaded document with the same file name.</param>
public sealed record ExistingFileNameHint(string NewPath, string ExistingPath) : IEngineHint;
