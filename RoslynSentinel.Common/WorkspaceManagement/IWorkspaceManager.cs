using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.WorkspaceManagement;
namespace RoslynSentinel.Common.WorkspaceManagement;

/// <summary>
/// Full workspace contract: solution access, mutation, health reporting, and breaker/session
/// bookkeeping. Prefer a narrower interface (ISolutionProvider, etc.) where possible.
/// Implementations: <c>PersistentWorkspaceManager</c> (production, real MSBuild-backed
/// solution) and <c>RoslynSentinel.Tests.Fakes.FakeWorkspaceManager</c> (test double, throws
/// NotImplementedException on anything not explicitly stubbed; create it with FakeWorkspaceManager.ReadOnly() or
/// ReadWrite(), and build its solution from source strings with <c>RoslynSentinel.Tests.Fakes.InMemoryWorkspace</c>,
/// which does no disk I/O). For tests that need a real
/// on-disk solution rather than the fake's in-memory/SetTestSolution path, see
/// <c>RoslynSentinel.Tests.TestSolutionFixture</c>, which loads via
/// <c>PersistentWorkspaceManager</c>.
/// </summary>
/// <remarks>View: narrows what a caller sees of the workspace; adds no work to the manager.</remarks>
[WorkspaceView]
public interface IWorkspaceManager :
    ISolutionProvider,
    IWorkspaceHealthReporter, IWorkspaceMutator, IWorkspaceReader
{
    /// <summary>Releases workspace resources. DI container owns lifetime; no production caller as of this writing.</summary>
    void Dispose();
    /// <summary>Resolves a symbol by its documentation-comment ID. Superseded by ResolveFromWireAsync; no production caller as of this writing.</summary>
    [Obsolete("Superseded by ResolveFromWireAsync. No production caller; do not add new usages.")]
    Task<ISymbol?> ResolveByDocCommentIdAsync(string symbolId, string projectName, CancellationToken cancellationToken = default);
    /// <summary>Resolves a symbol by handle. Superseded by ResolveFromWireAsync; no production caller as of this writing.</summary>
    [Obsolete("Superseded by ResolveFromWireAsync. No production caller; do not add new usages.")]
    Task<ISymbol?> ResolveSymbolAsync(SymbolHandle handle, CancellationToken cancellationToken);
    /// <summary>Test-only seam: injects a solution directly, bypassing LoadSolutionAsync.</summary>
    void SetTestSolution(Solution solution);
    /// <summary>Associates a symbol handle with an agent for later lookup. No production caller as of this writing.</summary>
    [Obsolete("No production caller. Reserved for external consumers; do not add new usages.")]
    void TrackSymbol(string agentHandle, SymbolHandle handle);

    /// <summary>Breaker roles of this manager: manual, automatic and unrecoverable circuit breakers.</summary>
    WorkspaceBreakers Breakers
    {
        get;
    }

    /// <summary>Per-tool rate limiter role of this manager.</summary>
    IRateLimiter RateLimiter
    {
        get;
    }

    /// <summary>Observed-content ledger role of this manager.</summary>
    IObservedContentLedger ObservedContent
    {
        get;
    }

    /// <summary>Scoped operation ledger role of this manager.</summary>
    IScopedOperationLedger OperationLedger
    {
        get;
    }

    /// <summary>Symbol resolver role of this manager.</summary>
    ISymbolResolver Symbols
    {
        get;
    }

    /// <summary>Load-tracking role of this manager: load counters, load-wait signal, last reload outcome and the edge-gate lease.</summary>
    IWorkspaceLoadTracking LoadTracking
    {
        get;
    }

    /// <summary>Drift role of this manager: external file changes, own-write registration and acknowledgement.</summary>
    IWorkspaceDrift Drift
    {
        get;
    }

    /// <summary>Status role of this manager: health components, load errors and the workspace status summary.</summary>
    IWorkspaceStatusReporter Status
    {
        get;
    }

    /// <summary>Candidate-solution role of this manager: the solutions a caller could load.</summary>
    ISolutionCandidateSource Candidates
    {
        get;
    }

    /// <summary>Edit attribution role of this manager: the attribution ledger and the edit effect index.</summary>
    IEditAttributionState EditAttribution
    {
        get;
    }
}
