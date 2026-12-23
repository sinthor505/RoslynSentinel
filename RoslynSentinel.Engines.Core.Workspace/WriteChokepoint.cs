using Microsoft.Extensions.Logging;

using RoslynSentinel.Common;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Locking;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>One write call to the chokepoint: the changes and the options the PWM forwarder collected.</summary>
// TODO: WriteRequest.Progress is never read; drop it with the IWorkspaceMutator parameter
internal sealed record WriteRequest(
    Dictionary<FilePathWrapper, string> Changes,
    int RetryCount,
    bool ValidateChanges,
    bool RollbackOnPartialFailure,
    IProgress<EngineProgress>? Progress,
    IReadOnlyCollection<FilePathWrapper> DeletePaths,
    bool ExactRestore,
    string? OperationLabel,
    StaleReadPolicy StaleReadPolicy,
    bool Verbatim);

/// <summary>Per-call mutable working state of one chokepoint write (never returned or serialized).</summary>
internal sealed class WriteAttempt(WriteRequest request)
{
    internal WriteRequest Request { get; } = request;

    internal DiagnosticReport? ValidationReport { get; set; }

    internal List<FilePathWrapper> UnobservedTargets { get; } = [];

    internal List<OtherDataItem> FoldFindings { get; } = [];

    internal IReadOnlyList<OtherDataItem> EolFindings { get; set; } = [];
}

/// <summary>What the disk steps of one write did: deletes, writes, rollback.</summary>
internal sealed class DiskWriteResult
{
    internal List<string> Succeeded { get; } = [];

    internal List<string> NoOp { get; } = [];

    internal Dictionary<FilePathWrapper, string> Failed { get; } = [];

    internal List<string> RolledBack { get; } = [];

    internal List<string> RollbackFailed { get; } = [];

    internal Dictionary<string, string?> PostImages { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal List<string> CreatedFiles { get; } = [];
}

/// <summary>
/// Control flow inside <see cref="WriteChokepoint"/> only: a guard throws it to refuse the write. It is caught in
/// <c>ApplyCoreAsync</c> and never thrown past it; deliberately not a <c>SentinelException</c>.
/// </summary>
internal sealed class WriteRefusedException(ApplyChangesResult result) : Exception("The write chokepoint refused the change; the refusal is in Result.")
{
    internal ApplyChangesResult Result { get; } = result;
}

/// <summary>The single write path of a workspace: guards, disk steps, attribution and the in-memory fold.</summary>
internal sealed class WriteChokepoint(
    WorkspaceKernel kernel,
    FileBaseline fileBaseline,
    ObservedHashLedger observedLedger,
    WorkspaceLoadTracker loadTracker,
    EditAttributionState editAttribution,
    EolPrePass eolPrePass,
    OpenerTrackingLedger ledger,
    UnrecoverableCircuitBreaker unrecoverableBreaker,
    DocumentFolder folder,
    ReloadCoordinator coordinator,
    Func<Action?> afterWriteLockAcquired,
    Func<Action?> afterWriteLeaseDispose,
    Func<Func<WorkspaceWriteScope, List<string>, CancellationToken, Task<bool>>?> postWriteFoldOverride,
    ILogger logger)
{
    private readonly WorkspaceKernel _kernel = kernel;
    private readonly FileBaseline _fileBaseline = fileBaseline;
    private readonly ObservedHashLedger _observedLedger = observedLedger;
    private readonly WorkspaceLoadTracker _loadTracker = loadTracker;
    private readonly EditAttributionState _editAttribution = editAttribution;
    private readonly EolPrePass _eolPrePass = eolPrePass;
    private readonly OpenerTrackingLedger _ledger = ledger;
    private readonly UnrecoverableCircuitBreaker _unrecoverableBreaker = unrecoverableBreaker;
    private readonly DocumentFolder _folder = folder;
    private readonly ReloadCoordinator _coordinator = coordinator;
    // Read at each call (the PWM test hooks are set after construction).
    private readonly Func<Action?> _afterWriteLockAcquired = afterWriteLockAcquired;
    private readonly Func<Action?> _afterWriteLeaseDispose = afterWriteLeaseDispose;
    private readonly Func<Func<WorkspaceWriteScope, List<string>, CancellationToken, Task<bool>>?> _postWriteFoldOverride = postWriteFoldOverride;
    private readonly ILogger _logger = logger;

    internal Task<ApplyChangesResult> ApplyAsync(WriteRequest request, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO: implement (Step 5)
    }

    internal Task<ApplyChangesResult> RetryFailedChangesAsync(List<string>? specificFiles, int retryCount, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO: implement (Step 5)
    }
}
