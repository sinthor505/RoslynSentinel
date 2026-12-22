namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>
/// Role interface for workspace load tracking. Implemented by <c>WorkspaceLoadTracker</c>. The hub property
/// <c>IWorkspaceManager.LoadTracking</c> is the single route to it; callers do not reach the tracker any other way.
/// </summary>
public interface IWorkspaceLoadTracking : IWorkspaceReloadFailureProvider, IBackgroundReloadSource, IEdgeGateLeaseSource
{
}
