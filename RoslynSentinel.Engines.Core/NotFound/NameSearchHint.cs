using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.Vocabulary;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>
/// An engine fact: the caller can look for a name with a Search call.
/// The Rendering layer renders it into that call; the fact itself carries no wording.
/// </summary>
/// <param name="Mode">How the name is searched for.</param>
/// <param name="Query">The name to search for.</param>
public sealed record NameSearchHint(SearchMode Mode, string Query) : IEngineHint;
