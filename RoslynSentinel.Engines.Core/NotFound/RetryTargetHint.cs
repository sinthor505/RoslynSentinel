using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Resolution;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>
/// A fact: a lookup missed and the engine knows what the caller probably meant, so the next call is the caller's own call with the target corrected.
/// The library reports the corrected target; the renderer repeats the call.
/// </summary>
/// <param name="Selection">The selectors of the target the caller probably meant; <see cref="CandidateSelection.Name"/> is always set.</param>
/// <param name="FailedValue">The value that failed (a wrong id or a misspelt container name); the renderer replaces the one argument equal to it. Null when the call is repeated by selection.</param>
/// <param name="CorrectedValue">The value that replaces <paramref name="FailedValue"/>; set exactly when <paramref name="FailedValue"/> is set.</param>
public sealed record RetryTargetHint(CandidateSelection Selection, string? FailedValue = null, string? CorrectedValue = null) : IEngineHint;
