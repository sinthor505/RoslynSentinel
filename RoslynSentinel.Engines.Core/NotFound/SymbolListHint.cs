using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.NotFound;

/// <summary>
/// A fact: a lookup missed and the caller should list the declarations of a kind instead of guessing a name.
/// The library reports the kind and the optional project filter; the renderer picks the listing or search call.
/// </summary>
/// <param name="Kind">The declaration kind wire string, for example "class" or "all".</param>
/// <param name="ProjectName">The project to restrict the listing to; null when the listing covers the whole solution.</param>
public sealed record SymbolListHint(string Kind, string? ProjectName = null) : IEngineHint;
