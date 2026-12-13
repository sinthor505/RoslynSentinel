using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Tests.Fakes;

/// <summary>Kind of workspace lifecycle call recorded by <see cref="FakeWorkspaceWarmup"/>.</summary>
public enum FakeWarmupCallKind
{
    SolutionLoaded,
    SolutionReloaded,
    WorkspaceSwapped,
    ManagerDisposed,
}

/// <summary>One recorded lifecycle call; Solution and WorkspaceVersion are null for calls that take neither.</summary>
public sealed record FakeWarmupCall(FakeWarmupCallKind Kind, Solution? Solution, int? WorkspaceVersion);

/// <summary>In-memory IWorkspaceWarmup test double: records the four lifecycle calls and exposes a settable Status.</summary>
public sealed class FakeWorkspaceWarmup : IWorkspaceWarmup
{
    private readonly object _gate = new();
    private readonly List<FakeWarmupCall> _calls = new();

    /// <summary>Status returned by the Status property; set it in a test to script what the status tool reports.</summary>
    public CompilationWarmupSnapshot Status { get; set; } = new(CompilationWarmupState.NotRun, null, CompilationWarmupDepth.Models, null, 0, null);

    /// <summary>Snapshot of every lifecycle call recorded so far, in arrival order.</summary>
    public IReadOnlyList<FakeWarmupCall> Calls
    {
        get
        {
            lock (_gate)
            {
                return _calls.ToArray();
            }
        }
    }

    /// <summary>Records a solution load.</summary>
    public void OnSolutionLoaded(Solution solution, int workspaceVersion) =>
        Record(new FakeWarmupCall(FakeWarmupCallKind.SolutionLoaded, solution, workspaceVersion));

    /// <summary>Records a solution reload.</summary>
    public void OnSolutionReloaded(Solution solution, int workspaceVersion) =>
        Record(new FakeWarmupCall(FakeWarmupCallKind.SolutionReloaded, solution, workspaceVersion));

    /// <summary>Records a workspace swap.</summary>
    public void OnWorkspaceSwapped() => Record(new FakeWarmupCall(FakeWarmupCallKind.WorkspaceSwapped, null, null));

    /// <summary>Records the manager disposal.</summary>
    public void OnManagerDisposed() => Record(new FakeWarmupCall(FakeWarmupCallKind.ManagerDisposed, null, null));

    private void Record(FakeWarmupCall call)
    {
        lock (_gate)
        {
            _calls.Add(call);
        }
    }
}
