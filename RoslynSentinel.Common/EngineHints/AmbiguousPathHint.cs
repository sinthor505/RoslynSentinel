
namespace RoslynSentinel.Common.EngineHints;

/// <summary>
/// A fact: a bare file name in the caller's call matches several files. The renderer repeats the caller's call once per
/// candidate, replacing whichever argument held the name, so the reporting layer needs no input name.
/// </summary>
/// <param name="RequestedName">The bare file name that matched several files.</param>
/// <param name="CandidatePaths">The full path of each matching file.</param>
public sealed record AmbiguousPathHint(string RequestedName, IReadOnlyList<string> CandidatePaths) : IEngineHint;
