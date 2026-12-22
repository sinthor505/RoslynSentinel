namespace RoslynSentinel.Common.OperationLedger;

/// <summary>
/// Role interface for edit attribution state. Implemented by <c>EditAttributionState</c>. The hub property
/// <c>IWorkspaceManager.EditAttribution</c> is the single route to it; callers do not reach the state any other way.
/// </summary>
public interface IEditAttributionState : IEditAttributionLedgerProvider, IEditEffectIndexProvider
{
}
