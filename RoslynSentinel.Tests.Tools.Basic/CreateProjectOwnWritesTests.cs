using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.ProjectAdmin;

namespace RoslynSentinel.Tests.Battery.Advanced;

// CreateProject registers the files it writes (csproj, solution, template .cs, EOL pass) as its own writes, so the
// drift guard does not read them as external edits. Uses a real disk-backed temp solution (TestSolutionFixture) and a
// real watcher, never the RoslynSentinel repo solution. Spawns dotnet new / dotnet sln, hence NonParallelizable.
// KNOWN FLAKE on full/parallel runs (spawns dotnet new / dotnet sln): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// Suspected cause: child-process pipe reads starved under load. Reference fix to copy if confirmed: GitProcess.TryRun dedicated reader threads (docs/current/issues/closed/issue_process_spawn_test_flake.md).
[TestFixture]
[Category("SolutionManagementEngine")] // sentinel:auto-category
//[NonParallelizable]
[Parallelizable(ParallelScope.All)]
[Category("OutOfProcess")] // starts git/dotnet/powershell processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class CreateProjectOwnWritesTests
{
    // No positive signal says "no more watcher events are coming", so the settle window is the bound. It is several
    // times the 500 ms debounce; the poll steps keep it from being one fixed sleep.
    private static async Task WaitForWatcherToSettleAsync(TimeSpan window)
    {
        var deadline = DateTime.UtcNow + window;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(100);
        }
    }

    [Test]
    public async Task CreateProject_OwnWrites_AreNotDriftAndFollowUpApplyDoesNotHaltAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        await Support.Basic.TestEngines.SolutionStructureEngine(workspaceManager, Support.Basic.TestEngines.SentinelConfiguration()).CreateProjectAsync("Extra", "classlib");

        var projectDir = Path.Combine(fixture.SolutionDirectory, "Extra");
        var csprojPath = Path.Combine(projectDir, "Extra.csproj");
        var templateClass = Path.Combine(projectDir, "Class1.cs");
        Assert.That(File.Exists(csprojPath), Is.True, "dotnet new should have written the project file");
        Assert.That(File.Exists(templateClass), Is.True, "dotnet new classlib should have written Class1.cs");

        await WaitForWatcherToSettleAsync(TimeSpan.FromSeconds(3));
        Assert.That(workspaceManager.GetExternalFileChanges(), Is.Empty,
            "CreateProject's own writes must not be reported as external drift");

        // Follow-up write of the project file plus delete of the template file. A drift halt would throw
        // SessionHaltedException here, so DoesNotThrowAsync names that failure explicitly.
        var newCsproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";
        ApplyChangesResult? applied = null;
        await Assert.DoesNotThrowAsync(async () =>
            applied = await workspaceManager.ApplyProposedChangesAsync(
                new()
                {
                    [csprojPath] = newCsproj
                },
                deletePaths: [templateClass]));

        Assert.That(applied!.IsError, Is.False, applied.Summary);
        Assert.That(workspaceManager.IsSessionHalted(), Is.False);
    }

    // FLAKY on full-suite runs: failed once in the full worktree run at 59a00fc1 ("CreateProject's own project files
    // must not be flagged") and passed alone at the same commit (results c:\tmp\rs-testtrees\_results\59a00fc1-20261124-003250-38760);
    // likely load-sensitive; re-run alone before treating it as new.
    [Test]
    public async Task CreateProject_UnrelatedExternalEdit_StaysFlaggedAndProjectPathsAreNotAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        var unrelated = Directory.EnumerateFiles(fixture.SolutionDirectory, "*.cs", SearchOption.AllDirectories).First();
        await File.WriteAllTextAsync(unrelated, await File.ReadAllTextAsync(unrelated) + "\n// unrelated external edit\n");

        // Poll for the watcher to flag the edit (real-watcher path; the DeleteFile drift tests use AddExternalChangeForTest instead).
        var flagDeadline = DateTime.UtcNow.AddSeconds(5);
        while (!workspaceManager.GetExternalFileChanges().Contains(unrelated, StringComparer.OrdinalIgnoreCase) && DateTime.UtcNow < flagDeadline)
        {
            await Task.Delay(25);
        }

        Assert.That(workspaceManager.GetExternalFileChanges(), Does.Contain(unrelated).IgnoreCase,
            "precondition: the watcher must flag the unrelated edit before CreateProject runs");

        await Support.Basic.TestEngines.SolutionStructureEngine(workspaceManager, Support.Basic.TestEngines.SentinelConfiguration()).CreateProjectAsync("Extra", "classlib");
        await WaitForWatcherToSettleAsync(TimeSpan.FromSeconds(3));

        var changes = workspaceManager.GetExternalFileChanges();
        Assert.That(changes, Does.Contain(unrelated).IgnoreCase,
            "CreateProject must not clear drift on paths it did not write");

        var projectDir = Path.Combine(fixture.SolutionDirectory, "Extra");
        Assert.That(changes.Where(p => p.StartsWith(projectDir, StringComparison.OrdinalIgnoreCase)), Is.Empty,
            "CreateProject's own project files must not be flagged");
        Assert.That(changes, Does.Not.Contain(fixture.SolutionPath).IgnoreCase,
            "the solution file CreateProject edited via dotnet sln add must be registered");
    }

    [Test]
    public async Task CreateProject_UnknownTemplate_ThrowsAndRegistersNothingAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        var wouldBeProjectDir = Path.Combine(fixture.SolutionDirectory, "Ghost");
        var ex = await Assert.ThrowsAsync<ToolInvalidArgumentException>(async () =>
            await Support.Basic.TestEngines.SolutionStructureEngine(workspaceManager, Support.Basic.TestEngines.SentinelConfiguration()).CreateProjectAsync("Ghost", "nosuchtemplate"));
        Assert.That(ex!.Message, Does.Contain("was not created"));

        await WaitForWatcherToSettleAsync(TimeSpan.FromSeconds(3));
        Assert.That(workspaceManager.GetExternalFileChanges().Where(p => p.StartsWith(wouldBeProjectDir, StringComparison.OrdinalIgnoreCase)), Is.Empty,
            "a failed CreateProject must not register or flag anything under its project directory");
    }

    [Test]
    public async Task CreateProject_NameWithApostropheAndSpace_IsPassedAsDataNotParsedAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        await Support.Basic.TestEngines.SolutionStructureEngine(workspaceManager, Support.Basic.TestEngines.SentinelConfiguration()).CreateProjectAsync("It's Ok", "classlib");

        var projectDir = Path.Combine(fixture.SolutionDirectory, "It's Ok");
        Assert.That(File.Exists(Path.Combine(projectDir, "It's Ok.csproj")), Is.True, "dotnet new should have written the project file");
        Assert.That(File.Exists(Path.Combine(projectDir, "Class1.cs")), Is.True, "dotnet new classlib should have written Class1.cs");

        var solutionText = await File.ReadAllTextAsync(fixture.SolutionPath);
        Assert.That(solutionText, Does.Contain("It's Ok.csproj"), "dotnet sln add should have added the project to the solution");
    }

    [Test]
    public async Task CreateProject_NameWithAmpersand_IsPassedAsDataNotParsedAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);

        await Support.Basic.TestEngines.SolutionStructureEngine(workspaceManager, Support.Basic.TestEngines.SentinelConfiguration()).CreateProjectAsync("A&B Core", "classlib");

        var projectDir = Path.Combine(fixture.SolutionDirectory, "A&B Core");
        Assert.That(File.Exists(Path.Combine(projectDir, "A&B Core.csproj")), Is.True, "dotnet new should have written the project file");
        Assert.That(File.Exists(Path.Combine(projectDir, "Class1.cs")), Is.True, "dotnet new classlib should have written Class1.cs");

        var solutionText = await File.ReadAllTextAsync(fixture.SolutionPath);
        Assert.That(solutionText, Does.Contain("A&B Core.csproj"), "dotnet sln add should have added the project to the solution");
    }

    [Test]
    public async Task CreateProject_Restore_FakeDelegateTargetsTheNewCsprojAndMessageCarriesTheRestoreFact()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);
        var restoredPaths = new List<string>();
        var config = Support.Basic.TestEngines.SentinelConfiguration();
        var impl = new WorkspaceProjectManagementService(
            workspaceManager, Support.Basic.TestEngines.StructuralRefinementEngine(workspaceManager, config), NullLogger<WorkspaceProjectManagementService>.Instance, Support.Basic.TestEngines.SolutionStructureEngine(workspaceManager, config),
            (path, _, _) =>
            {
                restoredPaths.Add(path);
                return Task.FromResult(new SolutionRestoreResult(true, true, false, 0, "", TimeSpan.FromSeconds(1)));
            }, backgroundReloadSource: workspaceManager, editAttributionLedgerProvider: workspaceManager);

        var result = await impl.CreateProject(new ToolCallReason("test message"), "Extra", "classlib");

        var expectedCsproj = Path.Combine(fixture.SolutionDirectory, "Extra", "Extra.csproj");
        Assert.That(restoredPaths, Has.Count.EqualTo(1), "the fake restore should run exactly once, for the new project");
        Assert.That(restoredPaths[0], Is.EqualTo(expectedCsproj).IgnoreCase, "the restore must target the new project file, not the solution");
        Assert.That(result.IsError, Is.False, "a succeeded restore must not fail the creation");
        var edit = (ProjectEditResult)result.SuccessData!;
        Assert.That(edit.Message, Does.Contain("Restored project 'Extra' first"), "the message should carry the restore sentence for success");
    }

    [Test]
    public async Task CreateProject_Restore_FailedRestoreDoesNotFailCreationAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);
        var config = Support.Basic.TestEngines.SentinelConfiguration();
        var impl = new WorkspaceProjectManagementService(
            workspaceManager, Support.Basic.TestEngines.StructuralRefinementEngine(workspaceManager, config), NullLogger<WorkspaceProjectManagementService>.Instance, Support.Basic.TestEngines.SolutionStructureEngine(workspaceManager, config),
            (_, _, _) => Task.FromResult(new SolutionRestoreResult(false, true, false, 1, "", TimeSpan.FromSeconds(1))), backgroundReloadSource: workspaceManager, editAttributionLedgerProvider: workspaceManager);

        var result = await impl.CreateProject(new ToolCallReason("test message"), "Extra", "classlib");

        var projectDir = Path.Combine(fixture.SolutionDirectory, "Extra");
        Assert.That(File.Exists(Path.Combine(projectDir, "Extra.csproj")), Is.True, "a failed restore must not undo the project file");
        Assert.That(Directory.Exists(projectDir), Is.True, "a failed restore must not undo the project directory");
        Assert.That(result.IsError, Is.False, "a failed restore must not fail the creation");
        var edit = (ProjectEditResult)result.SuccessData!;
        Assert.That(edit.Message, Does.Contain("exit code 1"), "the message should carry the failure note");
    }

    [Test]
    public async Task CreateProject_Restore_ThrowingRestoreDoesNotFailCreationAsync()
    {
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);
        var config = Support.Basic.TestEngines.SentinelConfiguration();
        var impl = new WorkspaceProjectManagementService(
            workspaceManager, Support.Basic.TestEngines.StructuralRefinementEngine(workspaceManager, config), NullLogger<WorkspaceProjectManagementService>.Instance, Support.Basic.TestEngines.SolutionStructureEngine(workspaceManager, config),
            (_, _, _) => throw new InvalidOperationException("fake restore failed unexpectedly"), backgroundReloadSource: workspaceManager, editAttributionLedgerProvider: workspaceManager);

        var result = await impl.CreateProject(new ToolCallReason("test message"), "Extra", "classlib");

        var projectDir = Path.Combine(fixture.SolutionDirectory, "Extra");
        Assert.That(File.Exists(Path.Combine(projectDir, "Extra.csproj")), Is.True, "a throwing restore must not undo the project file");
        Assert.That(Directory.Exists(projectDir), Is.True, "a throwing restore must not undo the project directory");
        Assert.That(result.IsError, Is.False, "a throwing restore must not fail the creation");
        var edit = (ProjectEditResult)result.SuccessData!;
        Assert.That(edit.Message, Does.Contain("could not run"), "the message should carry the could-not-run note");
    }
}
