using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>
/// An engine fact: a declaration now exists twice, and this file may be the superseded copy.
/// The Rendering layer renders it into the call that deletes it; the fact itself carries no wording.
/// </summary>
/// <param name="FilePath">The file that may be the superseded copy.</param>
public sealed record SupersededFileHint(string FilePath) : IEngineHint;
