using System.Collections.Concurrent;

using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

// WorkspaceKernel contract: EnterWriteAsync holds the kernel semaphore until WorkspaceWriteScope.DisposeAsync, and
// ReadAfterWritersAsync waits for any open scope. The OS write lock is released before the semaphore. Publish refuses a
// disposed or foreign scope. A read that waits at least SlowReadWaitThreshold logs SlowReadWaitEvent, also when the
// wait is cancelled.
[TestFixture]
public class WorkspaceKernelTests
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);

    private readonly List<string> _tempDirs = new();

    [TearDown]
    public void DeleteTempDirs()
    {
        foreach (var dir in _tempDirs)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        _tempDirs.Clear();
    }

    private string NewTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "WorkspaceKernelTests", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        _tempDirs.Add(root);
        return root;
    }

    private static WriteLockHolder Holder() =>
        new("kernel-session", "kernel-agent", "WriteFile", null, DateTime.UtcNow);

    private static WriteLockHolder ProbeHolder() =>
        new("probe-session", "probe-agent", "probe", null, DateTime.UtcNow);

    // Takes the OS write lock without waiting and, when it was free, releases the probe lease again.
    private static async Task<bool> ProbeOsLockAsync(string root)
    {
        var probe = await CrossProcessWriteLock.AcquireAsync(root, ProbeHolder(), TimeSpan.Zero, CancellationToken.None);
        var acquired = probe.Acquired;
        if (probe.Lease is not null)
        {
            await probe.Lease.DisposeAsync();
        }

        return acquired;
    }

    private static List<LogEntry> SlowReadEntries(RecordingLogger logger) =>
        logger.Entries.Where(entry => entry.Id.Equals(WorkspaceKernel.SlowReadWaitEvent)).ToList();

    private static double ElapsedMs(LogEntry entry) =>
        (double)entry.State!.Single(pair => pair.Key == "ElapsedMs").Value!;

    private sealed record LogEntry(LogLevel Level, EventId Id, IReadOnlyList<KeyValuePair<string, object?>>? State);

    // Records every log call with its structured state so tests can check the event id, level and values.
    private sealed class RecordingLogger : ILogger
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue(new LogEntry(logLevel, eventId, state as IReadOnlyList<KeyValuePair<string, object?>>));
    }

    [Test]
    public async Task EnterWrite_SecondWriter_WaitsUntilFirstDisposes()
    {
        using var kernel = new WorkspaceKernel(new RecordingLogger());
        var first = await kernel.EnterWriteAsync(CancellationToken.None);

        var second = kernel.EnterWriteAsync(CancellationToken.None);
        await Task.Delay(Settle);
        Assert.That(second.IsCompleted, Is.False);

        await first.DisposeAsync();
        var secondScope = await second.WaitAsync(WaitLimit);
        await secondScope.DisposeAsync();
    }

    [Test]
    public async Task ReadAfterWriters_OpenScope_WaitsThenReturnsPublishedSolution()
    {
        using var workspace = new AdhocWorkspace();
        var solution = workspace.CurrentSolution;
        using var kernel = new WorkspaceKernel(new RecordingLogger());
        var scope = await kernel.EnterWriteAsync(CancellationToken.None);

        var read = kernel.ReadAfterWritersAsync(CancellationToken.None);
        await Task.Delay(Settle);
        Assert.That(read.IsCompleted, Is.False);

        kernel.Publish(scope, solution);
        await scope.DisposeAsync();

        var result = await read.WaitAsync(WaitLimit);
        Assert.That(result, Is.SameAs(solution));
    }

    [Test]
    public async Task DisposeAsync_ReleasesOsLockBeforeSemaphore()
    {
        var root = NewTempRoot();
        using var kernel = new WorkspaceKernel(new RecordingLogger());
        var scope = await kernel.EnterWriteAsync(CancellationToken.None);
        kernel.TestSolutionRoot = root;
        var acquired = await scope.AcquireOsLockAsync(Holder(), TimeSpan.Zero, CancellationToken.None);
        Assert.That(acquired.Acquired, Is.True);

        var read = kernel.ReadAfterWritersAsync(CancellationToken.None);
        await Task.Delay(Settle);
        Assert.That(read.IsCompleted, Is.False);

        var osLockFreeInHook = false;
        var readWaitingInHook = false;
        scope.AfterLeaseDisposeForTest = () =>
        {
            osLockFreeInHook = ProbeOsLockAsync(root).GetAwaiter().GetResult();
            readWaitingInHook = !read.IsCompleted;
        };

        await scope.DisposeAsync();

        Assert.That(osLockFreeInHook, Is.True);
        Assert.That(readWaitingInHook, Is.True);
        await read.WaitAsync(WaitLimit);
        Assert.That(await ProbeOsLockAsync(root), Is.True);
    }

    [Test]
    public async Task ReleaseOsLock_KeepsSemaphoreHeld()
    {
        var root = NewTempRoot();
        using var kernel = new WorkspaceKernel(new RecordingLogger());
        var scope = await kernel.EnterWriteAsync(CancellationToken.None);
        kernel.TestSolutionRoot = root;
        var acquired = await scope.AcquireOsLockAsync(Holder(), TimeSpan.Zero, CancellationToken.None);
        Assert.That(acquired.Acquired, Is.True);

        var read = kernel.ReadAfterWritersAsync(CancellationToken.None);
        await Task.Delay(Settle);

        await scope.ReleaseOsLockAsync();

        Assert.That(await ProbeOsLockAsync(root), Is.True);
        Assert.That(read.IsCompleted, Is.False);

        await scope.DisposeAsync();
        await read.WaitAsync(WaitLimit);
    }

    [Test]
    public async Task AcquireOsLockAsync_NoLockRoot_Throws()
    {
        using var kernel = new WorkspaceKernel(new RecordingLogger());
        var scope = await kernel.EnterWriteAsync(CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.AcquireOsLockAsync(Holder(), TimeSpan.Zero, CancellationToken.None));

        await scope.DisposeAsync();
    }

    [Test]
    public async Task DisposeAsync_Twice_ReleasesOnce()
    {
        using var kernel = new WorkspaceKernel(new RecordingLogger());
        var first = await kernel.EnterWriteAsync(CancellationToken.None);
        await first.DisposeAsync();
        await first.DisposeAsync();

        var second = await kernel.EnterWriteAsync(CancellationToken.None);
        var read = kernel.ReadAfterWritersAsync(CancellationToken.None);
        var third = kernel.EnterWriteAsync(CancellationToken.None);
        await Task.Delay(Settle);
        Assert.That(read.IsCompleted, Is.False);
        Assert.That(third.IsCompleted, Is.False);

        await second.DisposeAsync();
        var thirdScope = await third.WaitAsync(WaitLimit);
        await thirdScope.DisposeAsync();
        await read.WaitAsync(WaitLimit);
    }

    [Test]
    public async Task DisposeAsync_HookThrows_StillReleasesSemaphore()
    {
        using var kernel = new WorkspaceKernel(new RecordingLogger());
        var scope = await kernel.EnterWriteAsync(CancellationToken.None);
        scope.AfterLeaseDisposeForTest = () => throw new InvalidOperationException("hook");

        await Assert.ThrowsAsync<InvalidOperationException>(() => scope.DisposeAsync().AsTask());

        var next = await kernel.EnterWriteAsync(CancellationToken.None).WaitAsync(WaitLimit);
        await next.DisposeAsync();
    }

    [Test]
    public async Task Publish_DisposedScope_Throws()
    {
        using var workspace = new AdhocWorkspace();
        using var kernel = new WorkspaceKernel(new RecordingLogger());
        var scope = await kernel.EnterWriteAsync(CancellationToken.None);
        await scope.DisposeAsync();

        Assert.Throws<InvalidOperationException>(() => kernel.Publish(scope, workspace.CurrentSolution));
        Assert.That(kernel.Solution, Is.Null);
    }

    [Test]
    public async Task Publish_ScopeOfOtherKernel_Throws()
    {
        using var workspace = new AdhocWorkspace();
        using var kernelA = new WorkspaceKernel(new RecordingLogger());
        using var kernelB = new WorkspaceKernel(new RecordingLogger());
        var scopeB = await kernelB.EnterWriteAsync(CancellationToken.None);

        Assert.Throws<InvalidOperationException>(() => kernelA.Publish(scopeB, workspace.CurrentSolution));
        Assert.That(kernelA.Solution, Is.Null);

        await scopeB.DisposeAsync();
    }

    [Test]
    public async Task SlowRead_HeldPastThreshold_LogsEvent()
    {
        var logger = new RecordingLogger();
        using var kernel = new WorkspaceKernel(logger) { SlowReadWaitThreshold = TimeSpan.FromMilliseconds(100) };
        var scope = await kernel.EnterWriteAsync(CancellationToken.None);

        var read = kernel.ReadAfterWritersAsync(CancellationToken.None);
        await Task.Delay(200);
        await scope.DisposeAsync();
        await read.WaitAsync(WaitLimit);

        var slow = SlowReadEntries(logger);
        Assert.That(slow.Count, Is.EqualTo(1));
        Assert.That(slow[0].Level, Is.EqualTo(LogLevel.Warning));
        Assert.That(ElapsedMs(slow[0]), Is.GreaterThanOrEqualTo(100d));
    }

    [Test]
    public async Task SlowRead_CancelledWaitPastThreshold_LogsEvent()
    {
        var logger = new RecordingLogger();
        using var kernel = new WorkspaceKernel(logger) { SlowReadWaitThreshold = TimeSpan.FromMilliseconds(100) };
        var scope = await kernel.EnterWriteAsync(CancellationToken.None);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.CatchAsync<OperationCanceledException>(() => kernel.ReadAfterWritersAsync(cts.Token));
        await scope.DisposeAsync();

        Assert.That(SlowReadEntries(logger).Count, Is.EqualTo(1));
    }

    [Test]
    public async Task Read_NoContention_LogsNothing()
    {
        var logger = new RecordingLogger();
        using var kernel = new WorkspaceKernel(logger);

        await kernel.ReadAfterWritersAsync(CancellationToken.None);

        Assert.That(SlowReadEntries(logger), Is.Empty);
    }

    [Test]
    public void WriteLockRoot_PrecedenceIsTestRootThenSolutionFileThenSolutionPath()
    {
        using var kernel = new WorkspaceKernel(NullLogger.Instance);
        var pathA = Path.Combine(Path.GetTempPath(), "a", "x.sln");
        var pathB = Path.Combine(Path.GetTempPath(), "b", "y.sln");
        var dirC = Path.Combine(Path.GetTempPath(), "c");

        kernel.SolutionPath = pathA;
        Assert.That(kernel.WriteLockRoot(), Is.EqualTo(Path.GetDirectoryName(pathA)));
        Assert.That(kernel.SolutionRoot(), Is.EqualTo(Path.GetDirectoryName(pathA)));

        using var workspace = new AdhocWorkspace();
        var solution = workspace.AddSolution(SolutionInfo.Create(SolutionId.CreateNewId(), VersionStamp.Create(), filePath: pathB));
        kernel.PublishForTest(solution);
        Assert.That(kernel.WriteLockRoot(), Is.EqualTo(Path.GetDirectoryName(pathB)));
        Assert.That(kernel.SolutionRoot(), Is.EqualTo(Path.GetDirectoryName(pathB)));

        kernel.TestSolutionRoot = dirC;
        Assert.That(kernel.WriteLockRoot(), Is.EqualTo(dirC));
        Assert.That(kernel.SolutionRoot(), Is.EqualTo(Path.GetDirectoryName(pathB)));
    }

    [Test]
    public void WriteLockRoot_NoSolutionAndNoPath_IsNull()
    {
        using var kernel = new WorkspaceKernel(NullLogger.Instance);

        Assert.That(kernel.WriteLockRoot(), Is.Null);
        Assert.That(kernel.SolutionRoot(), Is.Null);
    }
}
