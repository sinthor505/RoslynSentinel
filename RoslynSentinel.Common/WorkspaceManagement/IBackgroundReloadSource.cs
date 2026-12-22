using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>
/// Tells a caller whether the solution load it is waiting on is a background reload after a project-file write. Implemented by
/// <c>WorkspaceLoadTracker</c> only; deliberately NOT a member of <see cref="IWorkspaceManager"/> or
/// <see cref="ISolutionProvider"/>. Callers inject it or reach it through <c>IWorkspaceManager.LoadTracking</c>
/// (see <see cref="SolutionNotLoadedMessage.LoadWaitTimedOutFor(IBackgroundReloadSource, TimeSpan)"/>), the same pattern as <see cref="IEdgeGateLeaseSource"/>.
/// </summary>
public interface IBackgroundReloadSource
{
    /// <summary>True while at least one background reload is running.</summary>
    bool BackgroundReloadInProgress { get; }
}
