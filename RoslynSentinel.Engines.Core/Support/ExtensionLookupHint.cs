using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>
/// An engine fact: a member was not found on a type, and the extension methods of that type can be listed.
/// The Rendering layer renders it into that call; the fact itself carries no wording.
/// </summary>
/// <param name="TypeName">The simple name of the type, without generic arguments.</param>
public sealed record ExtensionLookupHint(string TypeName) : IEngineHint;
