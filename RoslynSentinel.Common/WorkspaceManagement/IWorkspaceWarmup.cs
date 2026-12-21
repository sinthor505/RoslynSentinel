using Microsoft.CodeAnalysis;

namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>
/// Receives workspace lifecycle events and runs the compilation warm-up pass in the background. Every method returns at
/// once (the caller holds the workspace write lock) and a method never throws.
/// </summary>
public interface IWorkspaceWarmup
{
    /// <summary>Notes a solution load and schedules a warm-up pass for it; returns at once.</summary>
    /// <param name="solution">The solution that was loaded.</param>
    /// <param name="workspaceVersion">Workspace version the solution belongs to.</param>
    void OnSolutionLoaded(Solution solution, int workspaceVersion);

    /// <summary>Notes a solution reload and schedules a warm-up pass for it; returns at once.</summary>
    /// <param name="solution">The solution that was reloaded.</param>
    /// <param name="workspaceVersion">Workspace version the solution belongs to.</param>
    void OnSolutionReloaded(Solution solution, int workspaceVersion);

    /// <summary>Cancels or discards any pass for the previous workspace; returns at once.</summary>
    void OnWorkspaceSwapped();

    /// <summary>Stops any pass and releases its resources; returns at once.</summary>
    void OnManagerDisposed();

    /// <summary>Point-in-time status of the warm-up pass.</summary>
    CompilationWarmupSnapshot Status { get; }
}
