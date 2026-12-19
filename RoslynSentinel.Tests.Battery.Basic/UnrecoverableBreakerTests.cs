// IUnrecoverableBreaker -> the halt that no agent action can clear.
//
// A warning alone was judged insufficient for a failed operation-blob write: agents routinely read
// one and carry on, which run 20260910-013550-398 demonstrates over 60 turns. A failed blob write
// is a *server* bug, so work must not continue on an unundoable footing and the agent must have no
// lever to clear it. IManualCircuitBreaker was rejected as the carrier precisely because
// ResetMutationBreaker is an exposed tool that clears it -> see IUnrecoverableBreaker's remarks.
//
// The most valuable test here is ResetMutationBreaker_DoesNotClearTheUnrecoverableHalt: it proves
// the halt is out of the agent's reach. Note the no-Reset() design makes "the agent clears it"
// largely unrepresentable in test code at all, which is the point -> the interface has no such
// member to call, so these tests guard the tool/write surface rather than the interface.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Battery.Basic;

[TestFixture]
public class UnrecoverableBreakerTests
{
    private FakeWorkspaceManager _workspaceManager;

    // The in-memory fake serves the breaker tests. The disk tests and the three breaker-wiring tests
    // build their own real PersistentWorkspaceManager inline (disk: needs a solution; wiring: real subject).
    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    private IUnrecoverableBreaker Breaker => _workspaceManager.Breakers.Unrecoverable;

    // Proves an allowed write reached disk and was recorded as a real success (not a no-op or failure).
    private async Task AssertAppendLandedAsync(PersistentWorkspaceManager manager, ApplyChangesResult result, string targetFile)
    {
        var absolute = manager.ResolveFromWire(targetFile).Absolute;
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
    public void NotTrippedByDefault()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Breaker.IsTripped(), Is.False);
            Assert.That(Breaker.StateMessage(), Is.Null);
            Assert.That(Breaker.Facts, Is.Empty);
        }
    }

    [Test]
    public void Trip_MessageNamesTheToolChangeIdAndDiagnostic()
    {
        Breaker.Trip("WrapRange_region", "abc12345", "blob write failed: DirectoryNotFoundException");

        var message = Breaker.StateMessage();
        Assert.That(Breaker.IsTripped(), Is.True);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("WrapRange_region"));
            Assert.That(message, Does.Contain("abc12345"));
            Assert.That(message, Does.Contain("DirectoryNotFoundException"));
            Assert.That(message, Does.Contain("restart"),
                "the message must state the only available remedy, since the agent has none");
            Assert.That(Breaker.Facts, Is.Empty, "no call clears this halt");
        }
    }

    [Test]
    public void Trip_IsIdempotentAndKeepsTheFirstDiagnostic()
    {
        // The first fault is closest to the root cause; a later one is almost certainly downstream.
        Breaker.Trip("Inline_method", "first111", "the original cause");
        Breaker.Trip("MoveType_ownFile", "second22", "a later consequence");

        Assert.That(Breaker.StateMessage(), Does.Contain("the original cause"));
        Assert.That(Breaker.StateMessage(), Does.Not.Contain("a later consequence"));
    }

    [Test]
    public async Task Tripped_RefusesEveryWriteAtTheChokepointAsync()
    {
        // Disk tier: the chokepoint refusal must be proven against a real file in a loaded solution.
        using var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        using var fixture = new TestSolutionFixture();
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        // Enforced in ApplyProposedChangesAsync rather than from a list of mutating tool names:
        // every .cs write routes through there, so no tool -> including one added later -> can slip
        // past. That is the whole reason the chokepoint was chosen over a filter deny-list.
        var targetFile = Directory
            .EnumerateFiles(fixture.SolutionDirectory, "*.cs", SearchOption.AllDirectories)
            .First(f => !f.Contains("obj", StringComparison.OrdinalIgnoreCase));
        var original = await File.ReadAllTextAsync(targetFile);

        manager.Breakers.Unrecoverable.Trip("Member_add", "aaa11111", "blob write failed");

        var changes = new Dictionary<FilePathWrapper, string>
        {
            [manager.ResolveFromWire(targetFile)] = original + Environment.NewLine + "// appended by test" + Environment.NewLine
        };

        Assert.That(
            async () => await manager.ApplyProposedChangesAsync(changes, validateChanges: false),
            Throws.TypeOf<SessionHaltedException>());

        Assert.That(await File.ReadAllTextAsync(targetFile), Is.EqualTo(original),
            "the refused write must not have reached disk");
    }

    [Test]
    public async Task NotTripped_WritesStillSucceedAsync()
    {
        // Disk tier: a healthy write must actually reach a real file in a loaded solution.
        using var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        using var fixture = new TestSolutionFixture();
        await manager.LoadSolutionAsync(fixture.SolutionPath);

        // Guards against the halt being on by default or tripping spuriously -> a false positive
        // here would disable every mutating tool on a healthy server.
        var targetFile = Directory
            .EnumerateFiles(fixture.SolutionDirectory, "*.cs", SearchOption.AllDirectories)
            .First(f => !f.Contains("obj", StringComparison.OrdinalIgnoreCase));
        var original = await File.ReadAllTextAsync(targetFile);

        var changes = new Dictionary<FilePathWrapper, string>
        {
            [manager.ResolveFromWire(targetFile)] = original + Environment.NewLine + "// appended by test" + Environment.NewLine
        };

        var result = await manager.ApplyProposedChangesAsync(changes, validateChanges: false);

        await AssertAppendLandedAsync(manager, result, targetFile);
    }

    [Test]
    public void ResetMutationBreaker_DoesNotClearTheUnrecoverableHalt()
    {
        // Real manager: the subject is PersistentWorkspaceManager's own wiring keeping the breakers separate.
        using var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        IUnrecoverableBreaker breaker = manager.Breakers.Unrecoverable;

        // The regression that matters most. ResetMutationBreaker is an exposed MCP tool; if it
        // reached this breaker the agent would have a reset button for a server defect.
        breaker.Trip("SyncInterface_sync", "bbb22222", "blob write failed");

        manager.Breakers.Manual.Reset();

        Assert.That(breaker.IsTripped(), Is.True,
            "the unrecoverable halt must survive a mutation-breaker reset - it is not part of " +
            "IManualCircuitBreaker, so ResetMutationBreaker cannot reach it");
    }

    [Test]
    public void OrientationBreakerReset_DoesNotClearTheUnrecoverableHalt()
    {
        // Real manager: the subject is PersistentWorkspaceManager's own wiring keeping the breakers separate.
        using var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        IUnrecoverableBreaker breaker = manager.Breakers.Unrecoverable;

        // The orientation breaker auto-resets on any successful allowlisted call, so it resets far
        // more often than the manual one -> an accidental shared slot here would be cleared almost
        // immediately and the halt would look like it simply didn't work.
        breaker.Trip("ExtractMembers_interface", "ccc33333", "blob write failed");

        manager.Breakers.Orientation.Reset();

        Assert.That(breaker.IsTripped(), Is.True);
    }

    [Test]
    public void MutationBreakerStatus_IsUnaffectedByTheUnrecoverableHalt()
    {
        // Real manager: the subject is PersistentWorkspaceManager's own wiring keeping the breakers separate.
        using var manager = TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        IUnrecoverableBreaker breaker = manager.Breakers.Unrecoverable;

        // GetMutationBreakerStatus describes batch-failure rate. Reporting a server-integrity
        // fault through it would make the tool report a state its own description doesn't cover.
        breaker.Trip("Inline_field", "ddd44444", "blob write failed");

        var status = manager.Breakers.Manual.GetBreakerStatus();

        Assert.That(status.Open, Is.False,
            "the batch-failure breaker is a separate breaker and must not appear tripped");
    }

    [Test]
    public void UnrecoverableBreakerHasNoResetMember()
    {
        // Unresettability is a compile-time guarantee, not a convention: ICircuitBreaker no longer
        // declares Reset(), so IUnrecoverableBreaker cannot inherit one. Asserted reflectively
        // because the corresponding negative -> calling Reset() -> is not expressible in C# here,
        // which is exactly the property being claimed.
        var members = typeof(IUnrecoverableBreaker).GetMembers().Select(m => m.Name).ToList();

        Assert.That(members, Does.Not.Contain("Reset"));
        Assert.That(typeof(ICircuitBreaker).GetMethod("Reset"), Is.Null,
            "Reset() must stay off the base interface, or IUnrecoverableBreaker inherits one");
    }
}
