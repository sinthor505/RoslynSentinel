using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

// Guard order at the write chokepoint (plan_pwm_p7_write_chokepoint_pipeline, Step 1; Decisions Q11 and Q19). Each test
// sets up two refusal conditions on one ApplyProposedChangesAsync call and asserts which outcome wins. The order pinned
// is the one in WriteChokepoint.ApplyCoreAsync: halt, workspace stale, opener, per-target
// ledger, write/delete overlap, compile gate, concurrent edit, revalidation, cross-process write lock, stale read.
// Every test uses the real manager (TestEngines), as the seam tests it copies from do. Structured asserts only.
[TestFixture]
[NonParallelizable] // writes AgentOperatingModeOptions.Configure
public class WriteChokepointGuardOrderTests
{
    private const string AOriginal = "namespace T;\r\npublic class A\r\n{\r\n    public int M() => 1;\r\n    public int N() => 2;\r\n}\r\n";
    private const string BOriginal = "namespace T;\r\npublic class B\r\n{\r\n    public int C() => 0;\r\n}\r\n";
    // A without M: breaks any B that still calls A.M().
    private const string ANoM = "namespace T;\r\npublic class A\r\n{\r\n    public int N() => 2;\r\n}\r\n";
    private const string BCallsM = "namespace T;\r\npublic class B\r\n{\r\n    public int C() => new A().M();\r\n}\r\n";
    private const string BCallsN = "namespace T;\r\npublic class B\r\n{\r\n    public int C() => new A().N();\r\n}\r\n";
    private const string BMissing = "namespace T;\r\npublic class B\r\n{\r\n    public int C() => new Missing().M();\r\n}\r\n";

    private string _dir = null!;
    private string _aPath = null!;
    private string _bPath = null!;
    private PersistentWorkspaceManager? _manager;

    private PersistentWorkspaceManager Manager => _manager!;

    [SetUp]
    public void SetUp()
    {
        OperationContext.Set(null);
        _dir = Path.Combine(ScratchRoot.Resolve(), "tmp", "WriteChokepointGuardOrderTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _aPath = Path.Combine(_dir, "A.cs");
        _bPath = Path.Combine(_dir, "B.cs");
        File.WriteAllText(_aPath, AOriginal);
        File.WriteAllText(_bPath, BOriginal);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        _manager?.Dispose();
        _manager = null;
        Directory.Delete(_dir, recursive: true);
    }

    // Real manager over the two files. withLockRoot adds the OS write-lock root with a short chokepoint wait.
    private PersistentWorkspaceManager Build(bool withLockRoot)
    {
        var projectId = ProjectId.CreateNewId();
        var solution = new AdhocWorkspace().CurrentSolution
            .AddProject(ProjectInfo.Create(projectId, VersionStamp.Default, "GuardOrder", "GuardOrder", LanguageNames.CSharp,
                metadataReferences: new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) }))
            .AddDocument(DocumentId.CreateNewId(projectId), "A.cs", SourceText.From(AOriginal), filePath: _aPath)
            .AddDocument(DocumentId.CreateNewId(projectId), "B.cs", SourceText.From(BOriginal), filePath: _bPath);

        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(solution);
        if (withLockRoot)
        {
            manager.SetTestSolutionRoot(_dir);
            manager.WriteLockOptions = new() { ChokepointWait = TimeSpan.FromMilliseconds(200) };
        }

        _manager = manager;
        return manager;
    }

    private static void AsAgent(string agentId) =>
        OperationContext.Set(new OperationContext(agentId, null, "WriteFile", null, 0));

    // The caller's context starts at the current attribution sequence, so a foreign write made after it is "after StartSeq".
    private OperationContext Caller(string agentId, bool gatePassed)
    {
        var ctx = new OperationContext(agentId, "implementer", "ReplaceSnippet", "guard order test",
            Manager.EditAttribution.EditAttributions.CurrentSeq);
        if (gatePassed)
        {
            ctx.MarkGatePassed();
        }

        return ctx;
    }

    // A write by another agent. The caller must restore its own context afterwards.
    private async Task ForeignWriteAsync(Dictionary<FilePathWrapper, string> changes)
    {
        OperationContext.Set(new OperationContext("agent-a", null, "WriteFile", null, 0));
        var result = await Manager.ApplyProposedChangesAsync(changes, retryCount: 0, validateChanges: false);
        Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(result), Is.False, result.Summary);
    }

    // A scoped operation ledger that tracks A. Opened with no OperationContext, so it has no opener agent and no opener conflict.
    private void OpenLedgerTracking(string trackedFile)
    {
        var opened = Manager.OperationLedger.TryOpen(
            "MoveMember",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = trackedFile,
                    Line = 1,
                    BrokenExpression = "classCLocalVarA.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                }
            ],
            out var rejectionReason,
            openingChangeId: "move-change-id");
        Assert.That(opened, Is.True, rejectionReason);
    }

    // Same reload-failure seam the stale-workspace refusal tests use.
    private void MarkWorkspaceStale() =>
        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.PostWriteSync, null,
            new InvalidOperationException("guard order test"), oldWorkspaceKept: true);

    private static WriteLockHolder OtherHolder() =>
        new("other-session", "other-agent", "WriteFile", "held by a test", DateTime.UtcNow);

    [Test]
    public async Task HaltedAndWorkspaceStale_ThrowsSessionHalted()
    {
        Build(withLockRoot: false);
        MarkWorkspaceStale();
        Manager.Breakers.Unrecoverable.Trip("WriteFile", "change-1", "diagnostic");
        AsAgent("agent-b");

        await Assert.ThrowsAsync<SessionHaltedException>(async () => await Manager.ApplyProposedChangesAsync(
            new() { [_bPath] = BCallsN }, retryCount: 0, validateChanges: false));

        Assert.That(await File.ReadAllTextAsync(_bPath), Is.EqualTo(BOriginal));
    }

    [Test]
    public async Task WorkspaceStaleAndLedgerBlocked_RefusesWorkspaceStale()
    {
        Build(withLockRoot: false);
        OpenLedgerTracking(_aPath);
        MarkWorkspaceStale();
        AsAgent("agent-b");

        var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new() { [_bPath] = BCallsN }, retryCount: 0, validateChanges: false));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.WorkspaceStale));
        Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.WorkspaceStale));
        Assert.That(await File.ReadAllTextAsync(_bPath), Is.EqualTo(BOriginal));
    }

    [Test]
    public async Task LedgerBlockedAndWriteDeleteOverlap_RefusesScopedLedgerBlocked()
    {
        Build(withLockRoot: false);
        OpenLedgerTracking(_aPath);
        AsAgent("agent-b");

        var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new() { [_bPath] = BCallsN }, retryCount: 0, validateChanges: false,
            deletePaths: new List<FilePathWrapper> { _bPath }));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ScopedLedgerBlocked));
        Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.ScopedLedgerBlocked));
        Assert.That(await File.ReadAllTextAsync(_bPath), Is.EqualTo(BOriginal));
    }

    [Test]
    [NonParallelizable] // AgentOperatingModeOptions is process-wide static; the opener check only runs in single-agent mode.
    public async Task OpenerConflictAndLedgerBlocked_RefusesScopedLedgerOwnedByOtherAgent()
    {
        RoslynSentinel.Common.Configuration.AgentOperatingModeOptions.Configure(new[] { "--operating-mode=single-agent" });
        try
        {
            Build(withLockRoot: false);
            // agent-a opens the ledger tracking A; agent-b then writes B, which is untracked (would be ledger-blocked) too.
            AsAgent("agent-a");
            OpenLedgerTracking(_aPath);
            AsAgent("agent-b");

            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new() { [_bPath] = BCallsN }, retryCount: 0, validateChanges: false));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ScopedLedgerOwnedByOtherAgent));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.ScopedLedgerOwnedByOtherAgent));
            Assert.That(await File.ReadAllTextAsync(_bPath), Is.EqualTo(BOriginal));
        }
        finally
        {
            RoslynSentinel.Common.Configuration.AgentOperatingModeOptions.Configure(Array.Empty<string>());
        }
    }

    [Test]
    public async Task WriteDeleteOverlapAndCompileError_RefusesInvalidArgument()
    {
        Build(withLockRoot: false);
        AsAgent("agent-b");

        var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new() { [_bPath] = BMissing }, retryCount: 0, validateChanges: true,
            deletePaths: new List<FilePathWrapper> { _bPath }));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(await File.ReadAllTextAsync(_bPath), Is.EqualTo(BOriginal));
    }

    [Test]
    public async Task CompileErrorAndConcurrentEdit_RefusesCompileRejection()
    {
        Build(withLockRoot: false);
        var caller = Caller("agent-b", gatePassed: false);
        // The foreign write targets B, the caller's target, so the concurrent-edit check would also fire.
        await ForeignWriteAsync(new() { [_bPath] = BCallsN });
        OperationContext.Set(caller);

        var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new() { [_bPath] = BMissing }, retryCount: 0, validateChanges: true));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(ex.Failure.Diagnostics, Is.Not.Null);
        Assert.That(ex.Failure.RefusalCode, Is.Null);
        Assert.That(await File.ReadAllTextAsync(_bPath), Is.EqualTo(BCallsN));
    }

    [Test]
    public async Task ConcurrentEditAndForeignWriteBreaksBuild_RefusesConcurrentEditWithoutValidationResult()
    {
        Build(withLockRoot: false);
        var caller = Caller("agent-b", gatePassed: true);
        // The foreign write removes A.M, which breaks the caller's B, and also writes B, a target of the caller's batch.
        await ForeignWriteAsync(new() { [_aPath] = ANoM, [_bPath] = BCallsN });
        OperationContext.Set(caller);

        var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new() { [_bPath] = BCallsM }, retryCount: 0, validateChanges: false));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
        Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
        Assert.That(ex.Failure.RefusalReport, Is.Null);
        Assert.That(await File.ReadAllTextAsync(_bPath), Is.EqualTo(BCallsN));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ForeignWriteBreaksBuildAndWriteLockBusy_RefusesConcurrentEditWithValidationResult()
    {
        Build(withLockRoot: true);
        var caller = Caller("agent-b", gatePassed: true);
        // The foreign write removes A.M, which breaks the caller's B, and touches no file the caller writes.
        await ForeignWriteAsync(new() { [_aPath] = ANoM });
        OperationContext.Set(caller);
        var held = await CrossProcessWriteLock.AcquireAsync(_dir, OtherHolder(), TimeSpan.FromMilliseconds(200), CancellationToken.None);
        Assert.That(held.Acquired, Is.True);

        try
        {
            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new() { [_bPath] = BCallsM }, retryCount: 0, validateChanges: false));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
            Assert.That(ex.Failure.RefusalReport, Is.Not.Null);
        }
        finally
        {
            await held.Lease!.DisposeAsync();
        }

        Assert.That(await File.ReadAllTextAsync(_bPath), Is.EqualTo(BOriginal));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task ConcurrentEditAndWriteLockBusy_RefusesConcurrentEdit()
    {
        Build(withLockRoot: true);
        var caller = Caller("agent-b", gatePassed: false);
        await ForeignWriteAsync(new() { [_bPath] = BCallsN });
        OperationContext.Set(caller);
        var held = await CrossProcessWriteLock.AcquireAsync(_dir, OtherHolder(), TimeSpan.FromMilliseconds(200), CancellationToken.None);
        Assert.That(held.Acquired, Is.True);

        try
        {
            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new() { [_bPath] = BCallsM }, retryCount: 0, validateChanges: false));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
        }
        finally
        {
            await held.Lease!.DisposeAsync();
        }

        Assert.That(await File.ReadAllTextAsync(_bPath), Is.EqualTo(BCallsN));
    }

    [Test]
    [CancelAfter(30000)]
    public async Task WriteLockBusyAndStaleRead_RefusesWriteLockBusy()
    {
        Build(withLockRoot: true);
        AsAgent("agent-b");
        Manager.ObservedContent.RecordObserved(new FilePathWrapper(_bPath), BOriginal);
        // Disk moves on after the read; the in-memory document still matches what was read.
        await File.WriteAllTextAsync(_bPath, BCallsN);
        var held = await CrossProcessWriteLock.AcquireAsync(_dir, OtherHolder(), TimeSpan.FromMilliseconds(200), CancellationToken.None);
        Assert.That(held.Acquired, Is.True);

        try
        {
            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(new() { [_bPath] = BCallsM }, retryCount: 0, validateChanges: false,
                staleReadPolicy: StaleReadPolicy.RefuseIfObservedStale));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.WriteLockBusy));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.WriteLockBusy));
        }
        finally
        {
            await held.Lease!.DisposeAsync();
        }

        Assert.That(await File.ReadAllTextAsync(_bPath), Is.EqualTo(BCallsN));
    }
}
