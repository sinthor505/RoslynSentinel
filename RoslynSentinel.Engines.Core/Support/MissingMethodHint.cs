using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.Support;

/// <summary>
/// An engine fact: a called method does not exist anywhere in the solution and can be added to a type.
/// The Rendering layer renders it into that call; the fact itself carries no wording.
/// </summary>
/// <param name="Name">The name of the missing method.</param>
/// <param name="ContainerName">The type that contains the call, when known.</param>
public sealed record MissingMethodHint(string Name, string? ContainerName) : IEngineHint;
