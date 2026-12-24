// IScopedOperationLedger.IsBlocked -> the per-file refusal wired into ApplyProposedChangesAsync
// (see docs/current/plans/closed/plan_scoped_operation_ledger.md, Decision 2). While a ledger is open, only
// its own tracked files (where RecordFix's resolving edits must land) stay writable; every other
// file is refused until every entry is resolved. Unlike IUnrecoverableBreaker, this returns a
// failed ApplyChangesResult rather than throwing SessionHaltedException.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Battery.Basic;

[TestFixture]
public class ScopedOperationLedgerBlockingTests
{
    private PersistentWorkspaceManager? _realManager;

    // Built on first use, so the RecordUndo_* tests (which run on the fake) never build a real manager.
    // No solution is loaded here; the tests that write real files load their own disk fixture inline.
    private PersistentWorkspaceManager _workspaceManager =>
        _realManager ??= TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);

    [TearDown]
    public void TearDown()
    {
        _realManager?.Dispose();
        _realManager = null;
    }

    private IScopedOperationLedger Ledger => _workspaceManager.OperationLedger;

    // Proves an allowed write reached disk and was recorded as a real success (not a no-op or failure).
    private async Task AssertAppendLandedAsync(ApplyChangesResult result, string targetFile)
    {
        var absolute = _workspaceManager.ResolveFromWire(targetFile).Absolute;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.SucceededFiles, Does.Contain(absolute));
            Assert.That(result.FailedFiles, Is.Empty);
            Assert.That(result.NoOpFiles ?? new List<string>(), Does.Not.Contain(absolute));
        }
        Assert.That(await File.ReadAllTextAsync(targetFile), Does.Contain("// appended by test"),
            "the proposed append must have reached disk");
    }

    [Test]
    public async Task OpenLedgerEntry_AllowsWriteToItsOwnTrackedFileAsync()
    {
        // Disk tier: the allowed write must land on a real file in a loaded solution.
        using var fixture = new TestSolutionFixture();
        await _workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        // The ledger's own tracked file is exactly where RecordFix's resolving edit must land ->
        // IsBlocked deliberately lets writes to that file through while entries remain unresolved.
        var targetFile = Directory
            .EnumerateFiles(fixture.SolutionDirectory, "*.cs", SearchOption.AllDirectories)
            .First(f => !f.Contains("obj", StringComparison.OrdinalIgnoreCase));
        var original = await File.ReadAllTextAsync(targetFile);
        var filePath = _workspaceManager.ResolveFromWire(targetFile);

        var opened = Ledger.TryOpen(
            "MoveMember_Test",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = filePath.Absolute,
                    Line = 1,
                    BrokenExpression = "classCLocalVarA.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                }
            ],
            out var rejectionReason);
        Assert.That(opened, Is.True, rejectionReason);

        var changes = new Dictionary<FilePathWrapper, string>
        {
            [filePath] = original + Environment.NewLine + "// appended by test" + Environment.NewLine
        };

        var result = await _workspaceManager.ApplyProposedChangesAsync(changes, validateChanges: false);

        await AssertAppendLandedAsync(result, targetFile);
    }

    [Test]
    public async Task NoOpenLedger_WritesStillSucceedAsync()
    {
        // Disk tier: a healthy write must actually reach a real file in a loaded solution.
        using var fixture = new TestSolutionFixture();
        await _workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        // Guards against the ledger blocking by default -> a false positive here would disable
        // every mutating tool on a healthy server with no ledger ever opened.
        var targetFile = Directory
            .EnumerateFiles(fixture.SolutionDirectory, "*.cs", SearchOption.AllDirectories)
            .First(f => !f.Contains("obj", StringComparison.OrdinalIgnoreCase));
        var original = await File.ReadAllTextAsync(targetFile);

        var changes = new Dictionary<FilePathWrapper, string>
        {
            [_workspaceManager.ResolveFromWire(targetFile)] = original + Environment.NewLine + "// appended by test" + Environment.NewLine
        };

        var result = await _workspaceManager.ApplyProposedChangesAsync(changes, validateChanges: false);

        await AssertAppendLandedAsync(result, targetFile);
    }

    [Test]
    public async Task OpenLedgerEntry_RefusesWriteToUnrelatedFileAsync()
    {
        // Disk tier: the refusal must be proven against real files in a loaded solution.
        using var fixture = new TestSolutionFixture();
        await _workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        // A file the open ledger has no entry for is exactly the "unrelated change" the ledger
        // exists to hold back until every tracked entry is resolved.
        var files = Directory
            .EnumerateFiles(fixture.SolutionDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains("obj", StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToList();
        var trackedFile = files[0];
        var unrelatedFile = files[1];
        var unrelatedOriginal = await File.ReadAllTextAsync(unrelatedFile);
        var trackedPath = _workspaceManager.ResolveFromWire(trackedFile);
        var unrelatedPath = _workspaceManager.ResolveFromWire(unrelatedFile);

        Ledger.TryOpen(
            "MoveMember_Test",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = trackedPath.Absolute,
                    Line = 1,
                    BrokenExpression = "classCLocalVarA.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                }
            ],
            out _);

        var changes = new Dictionary<FilePathWrapper, string>
        {
            [unrelatedPath] = unrelatedOriginal + Environment.NewLine + "// appended by test" + Environment.NewLine
        };

        var refused = await Assert.ThrowsAsync<WriteRejectedException>(async () => await _workspaceManager.ApplyProposedChangesAsync(changes, validateChanges: false));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.ScopedLedgerBlocked));
            Assert.That(refused.Failure.RefusalCode, Is.EqualTo(FailureCode.ScopedLedgerBlocked));
        }
        Assert.That(await File.ReadAllTextAsync(unrelatedFile), Is.EqualTo(unrelatedOriginal),
            "the refused write must not have reached disk");
    }

    [Test]
    public void RecordUndo_OfFixChangeId_ReTripsBreakerAfterRelease()
    {
        // Runs on the fake: this test touches only the ledger, so no disk solution is needed.
        using var fake = FakeWorkspaceManager.ReadWrite();
        IScopedOperationLedger ledger = fake.OperationLedger;

        // Resolve the only entry (breaker releases), then undo that fix's own changeId ->
        // the entry goes back to unresolved and the ledger must be open (blocking) again.
        var opened = ledger.TryOpen(
            "MoveMember_Test",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = "C:\\fake\\Caller.cs",
                    Line = 1,
                    BrokenExpression = "classCLocalVarA.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                }
            ],
            out var rejectionReason,
            openingChangeId: "move-change-id");
        Assert.That(opened, Is.True, rejectionReason);

        ledger.RecordFix(["entry-1"], "fix-change-id");
        Assert.That(ledger.TryRelease(), Is.True, "all entries fixed -> release should succeed");

        // TryRelease cleared the ledger, so there's nothing left to undo against - reopen to
        // exercise the re-trip in a state where the ledger is actually still open.
        ledger.TryOpen(
            "MoveMember_Test",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = "C:\\fake\\Caller.cs",
                    Line = 1,
                    BrokenExpression = "classCLocalVarA.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                }
            ],
            out _,
            openingChangeId: "move-change-id-2");
        ledger.RecordFix(["entry-1"], "fix-change-id-2");
        Assert.That(ledger.GetOpenEntries().Single().IsFixed, Is.True);

        ledger.RecordUndo("fix-change-id-2");

        Assert.That(ledger.GetOpenEntries().Single().IsFixed, Is.False,
            "undoing the fix's own changeId must flip the entry back to unresolved");
        Assert.That(ledger.TryRelease(), Is.False, "an unresolved entry must keep the breaker tripped");
    }

    [Test]
    public void RecordUndo_OfOpeningChangeId_InvalidatesEveryEntryEvenIfAlreadyFixed()
    {
        // Runs on the fake: this test touches only the ledger, so no disk solution is needed.
        using var fake = FakeWorkspaceManager.ReadWrite();
        IScopedOperationLedger ledger = fake.OperationLedger;

        // Undoing the move that created the ledger (not one of its per-entry fixes) invalidates
        // the whole ledger's worth of tracking: every entry - including ones already individually
        // fixed - goes back to unresolved, since the operation they were tracking no longer exists.
        var opened = ledger.TryOpen(
            "MoveMember_Test",
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = "C:\\fake\\Caller1.cs",
                    Line = 1,
                    BrokenExpression = "classCLocalVarA.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                },
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-2",
                    FilePath = "C:\\fake\\Caller2.cs",
                    Line = 5,
                    BrokenExpression = "classCLocalVarB.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                }
            ],
            out var rejectionReason,
            openingChangeId: "move-change-id");
        Assert.That(opened, Is.True, rejectionReason);

        ledger.RecordFix(["entry-1"], "fix-change-id");
        var entries = ledger.GetOpenEntries();
        Assert.That(entries.Single(e => e.EntryId == "entry-1").IsFixed, Is.True);
        Assert.That(entries.Single(e => e.EntryId == "entry-2").IsFixed, Is.False);

        ledger.RecordUndo("move-change-id");

        var afterUndo = ledger.GetOpenEntries();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(afterUndo.Single(e => e.EntryId == "entry-1").IsFixed, Is.False,
                "even the already-fixed entry must be invalidated when the opening move is undone");
            Assert.That(afterUndo.Single(e => e.EntryId == "entry-2").IsFixed, Is.False);
        }
        Assert.That(ledger.TryRelease(), Is.False, "invalidated entries must keep the breaker tripped");
    }
}
