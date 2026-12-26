using System.Diagnostics;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;
using Microsoft.Extensions.Logging;

using RoslynSentinel.Engines.Core.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.Workspace;

/// <summary>
/// In-process state of one solution workspace, guarded by the write lock. Lock order, outermost first: the edge gate,
/// then this kernel's semaphore (the write lock), then the OS write lock (CrossProcessWriteLock), then FilePathLock.
/// Release in reverse order: FilePathLock, then the OS write lock, then the semaphore, then the edge gate.
/// </summary>
internal sealed class WorkspaceKernel : IDisposable
{
    internal static readonly EventId SlowReadWaitEvent = new(1, nameof(SlowReadWaitEvent));
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _solutionLock = new(1, 1);
    private volatile int _version;

    /// <summary>Waits longer than this are logged as slow reads of the workspace write lock.</summary>
    internal TimeSpan SlowReadWaitThreshold { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Creates a kernel that logs slow read waits to <paramref name="logger"/>.</summary>
    public WorkspaceKernel(ILogger logger, IFileSystem? fileSystem = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        FileSystem = fileSystem ?? DiskFileSystem.Instance;
    }

    /// <summary>The disk access of this workspace.</summary>
    internal IFileSystem FileSystem { get; }

    public MSBuildWorkspace? Workspace { get; private set; }

    public Solution? Solution { get; private set; }

    public int Version => _version;

    public DateTime LastLoadedAt { get; private set; } = DateTime.MinValue;

    public DateTime? LastSuccessfulLoadUtc { get; private set; }

    /// <summary>Path of the loaded solution file, used by <see cref="SolutionRoot"/> when no solution is published.</summary>
    public string? SolutionPath { get; set; }

    /// <summary>Test seam: when set, <see cref="WriteLockRoot"/> returns this directory instead of the solution directory.</summary>
    internal string? TestSolutionRoot { get; set; }

    /// <summary>Options for the cross-process write lock taken by <see cref="WorkspaceWriteScope"/>.</summary>
    internal CrossProcessWriteLockOptions WriteLockOptions { get; set; } = new();

    /// <summary>The published solution's file path, else <see cref="SolutionPath"/>; null when neither is known.</summary>
    public string? SolutionFilePath() => Solution?.FilePath ?? SolutionPath;

    /// <summary>
    /// Returns the directory that contains the loaded solution file, or <c>null</c> if no
    /// solution is loaded. Documentation tools use this to anchor their docs/ subdirectory.
    /// </summary>
    public string? SolutionRoot()
    {
        var filePath = SolutionFilePath();
        return filePath is not null ? Path.GetDirectoryName(filePath) : null;
    }

    /// <summary>Directory the cross-process write lock is rooted in: the test root if set, else what <see cref="FileSystem"/> makes of <see cref="SolutionRoot"/>.</summary>
    internal string? WriteLockRoot() => TestSolutionRoot ?? FileSystem.WriteLockRoot(SolutionRoot());

    /// <summary>Waits for the write lock (cancellable) and returns a scope that owns it until disposed.</summary>
    public async Task<WorkspaceWriteScope> EnterWriteAsync(CancellationToken cancellationToken)
    {
        await _solutionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new WorkspaceWriteScope(this);
    }

    /// <summary>Waits for the write lock (cancellable), returns the current solution, and releases the lock.</summary>
    public async Task<Solution?> ReadAfterWritersAsync(CancellationToken cancellationToken)
    {
        long startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            await _solutionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            TimeSpan elapsed = Stopwatch.GetElapsedTime(startTimestamp);
            if (elapsed >= SlowReadWaitThreshold && _logger.IsEnabled(LogLevel.Warning))
            {
                _logger.LogWarning(SlowReadWaitEvent, "Read waited {ElapsedMs} ms for the workspace write lock", elapsed.TotalMilliseconds);
            }
        }

        try
        {
            return Solution;
        }
        finally
        {
            _solutionLock.Release();
        }
    }

    public void SetWorkspace(WorkspaceWriteScope scope, MSBuildWorkspace workspace)
    {
        ValidateScope(scope);
        ArgumentNullException.ThrowIfNull(workspace);
        Workspace = workspace;
    }

    public void Publish(WorkspaceWriteScope scope, Solution? solution)
    {
        ValidateScope(scope);
        Solution = solution;
    }

    public void BumpVersion(WorkspaceWriteScope scope)
    {
        ValidateScope(scope);
        Interlocked.Increment(ref _version);
    }

    public void MarkLoadedAt(WorkspaceWriteScope scope, DateTime value)
    {
        ValidateScope(scope);
        LastLoadedAt = value;
    }

    public void MarkSuccessfulLoad(WorkspaceWriteScope scope, DateTime utc)
    {
        ValidateScope(scope);
        LastSuccessfulLoadUtc = utc;
    }

    /// <summary>Test seam: sets the solution without holding a write scope.</summary>
    public void PublishForTest(Solution? solution)
    {
        Solution = solution;
    }

    public void Dispose()
    {
        _solutionLock.Dispose();
    }

    /// <summary>Releases the semaphore. Used only by <see cref="WorkspaceWriteScope"/>.</summary>
    internal void ReleaseSolutionLock()
    {
        _solutionLock.Release();
    }

    private void ValidateScope(WorkspaceWriteScope scope)
    {
        if (scope is null || !ReferenceEquals(scope.Owner, this) || scope.IsDisposed)
        {
            throw new InvalidOperationException("The write scope is missing, belongs to another kernel, or is disposed.");
        }
    }
}

/// <summary>
/// A held write lock on one <see cref="WorkspaceKernel"/>. Owns the kernel's semaphore from EnterWriteAsync until
/// DisposeAsync, and may hold the cross-process OS write lock between AcquireOsLockAsync and ReleaseOsLockAsync.
/// DisposeAsync releases the OS write lock first, then the semaphore.
/// </summary>
internal sealed class WorkspaceWriteScope : IAsyncDisposable
{
    private readonly WorkspaceKernel _owner;
    private WriteLockLease? _lease;
    private int _disposed;

    internal WorkspaceWriteScope(WorkspaceKernel owner)
    {
        _owner = owner;
    }

    internal WorkspaceKernel Owner => _owner;

    internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public Action? AfterLeaseDisposeForTest { get; set; }

    /// <summary>Takes the cross-process OS write lock and keeps its lease on success.</summary>
    public async Task<WriteLockAcquireResult> AcquireOsLockAsync(WriteLockHolder holder, TimeSpan wait, CancellationToken cancellationToken)
    {
        if (IsDisposed)
        {
            throw new InvalidOperationException("The write scope has been disposed.");
        }

        if (_lease is not null)
        {
            throw new InvalidOperationException("The OS write lock is already held by this scope.");
        }

        string? solutionRoot = _owner.WriteLockRoot();
        if (solutionRoot is null)
        {
            throw new InvalidOperationException("No lock root is available for the OS write lock.");
        }

        WriteLockAcquireResult result = await CrossProcessWriteLock.AcquireAsync(solutionRoot, holder, wait, cancellationToken).ConfigureAwait(false);
        if (result.Acquired)
        {
            _lease = result.Lease;
        }

        return result;
    }

    /// <summary>Releases the OS write lock if this scope holds it; a no-op otherwise.</summary>
    public async ValueTask ReleaseOsLockAsync()
    {
        WriteLockLease? lease = Interlocked.Exchange(ref _lease, null);
        if (lease is not null)
        {
            await lease.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            await ReleaseOsLockAsync().ConfigureAwait(false);
            AfterLeaseDisposeForTest?.Invoke();
        }
        finally
        {
            try
            {
                _owner.ReleaseSolutionLock();
            }
            catch (ObjectDisposedException)
            {
                // The kernel was disposed first; there is no semaphore left to release.
            }
        }
    }
}
