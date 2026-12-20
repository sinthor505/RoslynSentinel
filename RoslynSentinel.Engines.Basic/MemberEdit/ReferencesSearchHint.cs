using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Basic.MemberEdit;

/// <summary>A symbol has usages that block the operation; the caller can list them.</summary>
/// <param name="Name">The symbol's name.</param>
/// <param name="ContainerName">The type that declares the symbol, when known.</param>
public sealed record ReferencesSearchHint(string Name, string? ContainerName = null) : IEngineHint;
