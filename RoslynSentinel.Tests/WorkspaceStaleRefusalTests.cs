using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

// Covers the stale-workspace write refusal in ApplyProposedChangesAsync: while ReloadFailure is set, targets
// that are not .csproj/.sln/.slnx are refused with nothing written, and a successful reload clears the latch.
[TestFixture]
public class WorkspaceStaleRefusalTests
{
    private TestSolutionFixture _fixture = null!;
    private PersistentWorkspaceManager? _realManager;
    private PersistentWorkspaceManager Manager => _realManager ??= BuildRealManager();

    [OneTimeSetUp]
    public void OneTimeSetUp() => _fixture = new TestSolutionFixture();

    [OneTimeTearDown]
    public void OneTimeTearDown() => _fixture.Dispose();

    [TearDown]
    public void TearDown()
    {
        _realManager?.Dispose();
        _realManager = null;
    }

    private PersistentWorkspaceManager BuildRealManager() =>
        Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);

    private string ProjectDirectory() =>
        Path.GetDirectoryName(Manager.CurrentSolution!.Projects
            .Select(p => p.FilePath)
            .First(f => f is not null && File.Exists(f) && f.StartsWith(_fixture.SolutionDirectory, StringComparison.OrdinalIgnoreCase))!)!;

    private static Dictionary<FilePathWrapper, string> NewFileChange(string path) =>
        new() { [new FilePathWrapper(path)] = "class StaleProbe { }\n" };

    [Test]
    public async Task StaleWorkspace_CsWrite_IsRefusedAndNothingWritten()
    {
        await Manager.LoadSolutionAsync(_fixture.SolutionPath);
        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.ProjectFileChange, "Test.csproj", new InvalidOperationException("boom"), oldWorkspaceKept: true);
        var target = Path.Combine(ProjectDirectory(), "StaleProbe_Refused.cs");

        var refused = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(NewFileChange(target)));

        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.WorkspaceStale), "a stale refusal carries the WorkspaceStale code");
        Assert.That(refused.Failure.RefusalCode, Is.EqualTo(FailureCode.WorkspaceStale), "the failure record carries the WorkspaceStale refusal code");
        Assert.That(refused.Failure.FailedFiles.Keys, Is.EquivalentTo(new[] { new FilePathWrapper(target) }), "the refusal lists exactly the refused target");
        Assert.That(refused.Failure.Facts.OfType<WorkspaceReloadHint>().Single().SolutionPath, Is.EqualTo(Manager.CurrentSolution!.FilePath), "the refusal carries the reload fact with the solution path");
        Assert.That(File.Exists(target), Is.False, "a refused write must not touch disk");
        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Not.Null, "the latch stays set until a reload succeeds");
    }

    [Test]
    public async Task StaleWorkspace_MixedCsAndCsprojTargets_IsRefused()
    {
        await Manager.LoadSolutionAsync(_fixture.SolutionPath);
        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.ProjectFileChange, "Test.csproj", new InvalidOperationException("boom"), oldWorkspaceKept: true);
        var dir = ProjectDirectory();
        var csTarget = Path.Combine(dir, "StaleProbe_Mixed.cs");
        var projTarget = Path.Combine(dir, "StaleProbe_Mixed.csproj");
        var changes = new Dictionary<FilePathWrapper, string>
        {
            [new FilePathWrapper(csTarget)] = "class StaleProbe { }\n",
            [new FilePathWrapper(projTarget)] = "<Project />\n",
        };

        var refused = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(changes));

        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.WorkspaceStale), "a stale refusal carries the WorkspaceStale code");
        Assert.That(refused.Failure.RefusalCode, Is.EqualTo(FailureCode.WorkspaceStale), "the failure record carries the WorkspaceStale refusal code");
        Assert.That(refused.Failure.FailedFiles.Keys, Is.EquivalentTo(new[] { new FilePathWrapper(csTarget) }), "only the non-structural .cs target is listed");
        Assert.That(File.Exists(csTarget), Is.False, "the .cs target must not be written");
        Assert.That(File.Exists(projTarget), Is.False, "the .csproj target must not be written when the batch is refused");
    }

    [Test]
    public async Task StaleWorkspace_AfterSuccessfulReload_WriteIsAllowed()
    {
        await Manager.LoadSolutionAsync(_fixture.SolutionPath);
        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.ProjectFileChange, "Test.csproj", new InvalidOperationException("boom"), oldWorkspaceKept: true);
        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Not.Null, "precondition: the failure must be recorded");

        await Manager.LoadSolutionAsync(_fixture.SolutionPath);

        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Null, "a successful reload must clear the failure");
        var target = Path.Combine(ProjectDirectory(), "StaleProbe_Recovered.cs");

        var result = await Manager.ApplyProposedChangesAsync(NewFileChange(target));

        Assert.That(result.IsError, Is.False, result.Summary);
        Assert.That(File.Exists(target), Is.True, "the write must land once the workspace is fresh");
    }

    [Test]
    public async Task NoFailure_CsWrite_IsNotRefused()
    {
        await Manager.LoadSolutionAsync(_fixture.SolutionPath);
        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Null, "precondition: no failure recorded");
        var target = Path.Combine(ProjectDirectory(), "StaleProbe_NoFailure.cs");

        var result = await Manager.ApplyProposedChangesAsync(NewFileChange(target));

        Assert.That(result.IsError, Is.False, result.Summary);
        Assert.That(File.Exists(target), Is.True, "the write must land when no failure is recorded");
    }

    // Pins the current undo behaviour: exactRestore (UndoChange) is refused while stale.
    [Test]
    public async Task StaleWorkspace_ExactRestoreWrite_IsRefused()
    {
        await Manager.LoadSolutionAsync(_fixture.SolutionPath);
        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.ProjectFileChange, "Test.csproj", new InvalidOperationException("boom"), oldWorkspaceKept: true);
        var target = Path.Combine(ProjectDirectory(), "StaleProbe_ExactRestore.cs");

        var refused = await Assert.ThrowsAsync<WriteRejectedException>(async () => await Manager.ApplyProposedChangesAsync(NewFileChange(target), exactRestore: true));

        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.WorkspaceStale), "a stale refusal carries the WorkspaceStale code");
        Assert.That(refused.Failure.RefusalCode, Is.EqualTo(FailureCode.WorkspaceStale), "the failure record carries the WorkspaceStale refusal code");
        Assert.That(refused.Failure.FailedFiles.Keys, Is.EquivalentTo(new[] { new FilePathWrapper(target) }), "the refusal lists exactly the refused target");
        Assert.That(File.Exists(target), Is.False, "a refused undo write must not touch disk");
    }

    [TestCase("a.csproj", true)]
    [TestCase("A.CSPROJ", true)]
    [TestCase("x\\y.sln", true)]
    [TestCase("y.slnx", true)]
    [TestCase("a.cs", false)]
    [TestCase("a.props", true)]
    [TestCase("Directory.Build.targets", true)]
    [TestCase("a", false)]
    public void IsStructuralTarget_ClassifiesByExtension(string path, bool expected) =>
        Assert.That(WorkspaceStaleText.IsStructuralTarget(path), Is.EqualTo(expected));

    [Test]
    [Category("MessageTextSubject")]
    public void Reason_NamesTriggerAndCause()
    {
        var failure = new WorkspaceReloadFailure(WorkspaceReloadTriggerKind.SolutionFileChange, "My.sln", DateTime.UtcNow, 1, true, "IOException: locked");

        var reason = WorkspaceStaleText.Reason(failure);

        Assert.That(reason, Does.Contain("SolutionFileChange"));
        Assert.That(reason, Does.Contain("My.sln"));
        Assert.That(reason, Does.Contain("locked"));
    }
}
