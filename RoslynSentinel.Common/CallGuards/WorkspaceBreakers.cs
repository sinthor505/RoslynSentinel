namespace RoslynSentinel.Common.CallGuards;

/// <summary>The three breaker roles of one workspace manager. Holder of existing role types; carries no wire data.</summary>
public sealed record WorkspaceBreakers(IManualCircuitBreaker Manual, IAutomaticCircuitBreaker Orientation, IUnrecoverableBreaker Unrecoverable);
