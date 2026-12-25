using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Lookup;

namespace RoslynSentinel.Engines.Core.NotFound;

// NEW-DTO: NotFoundText - a message with its facts and candidate rows, returned by three builders; it replaces the
// (Message, Candidates) tuple of the removed container-miss builder. FileNotFoundText and DeclarationNotFoundText are tied
// to their builders and carry no rows.
/// <summary>What a not-found text builder returns: the message, the facts the renderer turns into hints, and the candidate rows.</summary>
/// <param name="Message">The text of the not-found error.</param>
/// <param name="Facts">The facts of the miss; rendered into hints, never written into <paramref name="Message"/>.</param>
/// <param name="Candidates">The candidate rows of the miss; null when the builder has none.</param>
public sealed record NotFoundText(string Message, IReadOnlyList<IEngineHint> Facts, IReadOnlyList<AmbiguousCandidate>? Candidates = null);
