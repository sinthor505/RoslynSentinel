using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// One parameter that corresponds by position to a renamed parameter (override, base, interface member or implementation).
/// <paramref name="Member"/> is the containing method's display string; <paramref name="FilePath"/> and the 1-based
/// <paramref name="Line"/> are null for a metadata declaration, whose <paramref name="Outcome"/> is Skipped.
/// </summary>
public sealed record ParameterCounterpart(string Member, string? FilePath, int? Line, ItemOutcome Outcome);
