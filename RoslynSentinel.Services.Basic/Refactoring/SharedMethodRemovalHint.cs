using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Basic.Refactoring;

/// <summary>A static method's callers can be moved to another method, after which the removal can be repeated.</summary>
/// <param name="Symbol">The documentation comment id of the method being removed.</param>
/// <param name="Factory">The documentation comment id of the method the callers move to.</param>
public sealed record SharedMethodRemovalHint(string Symbol, string Factory) : IEngineHint;
