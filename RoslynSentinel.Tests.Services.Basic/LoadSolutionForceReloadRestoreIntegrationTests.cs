
// End to end (punchlist #24): a scratch solution is loaded, a second project (referencing the first) is added with
// `dotnet sln add` and never restored, then LoadSolution(forceReload) with the REAL restore must load it. Starts dotnet
// processes, so it is excluded from the fast suite.

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ChildProcess;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Services.Basic;

[TestFixture]
[Category("OutOfProcess")] // starts git/dotnet/powershell processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class LoadSolutionForceReloadRestoreIntegrationTests
{
    private string _root = null!;

    [SetUp]
    public void CreateScratchDirectory()
    {
        _root = Path.Combine(ScratchRoot.Resolve(), "LoadSolutionForceReloadRestoreIntegrationTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void DeleteScratchDirectory()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A lingering MSBuild node can hold a handle; a leftover scratch folder is not a test failure.
        }
    }

    [Test]
    public async Task LoadSolution_ForceReloadAfterProjectAddedMidSession_LoadsItWithoutUnableToFindProject()
    {
        WriteProject("A", referencesA: false);
        RunDotnet("new sln --name Demo --format sln --output .");
        var solutionPath = Path.Combine(_root, "Demo.sln");
        RunDotnet("sln Demo.sln add A/A.csproj");
        var firstRestore = await SolutionRestore.RestoreAsync(solutionPath, TimeSpan.FromMinutes(3), CancellationToken.None);
        Assert.That(firstRestore.Succeeded, Is.True, firstRestore.OutputTail);

        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        var tool = CreateService(workspaceManager);
        var firstLoad = await TestCall.Run(() => tool.LoadSolution(new ToolCallReason("loads the scratch solution with project A"), solutionPath, timeoutSeconds: 120));
        Assert.That(firstLoad.IsError, Is.False, firstLoad.ErrorData?.Message);

        // The project added mid-session: no restore has run for it, so it has no obj/project.assets.json.
        WriteProject("B", referencesA: true);
        RunDotnet("sln Demo.sln add B/B.csproj");
        Assert.That(File.Exists(Path.Combine(_root, "B", "obj", "project.assets.json")), Is.False, "precondition: B is unrestored");

        var reload = await TestCall.Run(() => tool.LoadSolution(new ToolCallReason("reloads after adding project B"), solutionPath, forceReload: true, timeoutSeconds: 120));

        Assert.That(reload.IsError, Is.False, reload.ErrorData?.Message);
        Assert.That(((LoadSolutionResult)reload.SuccessData!).Message, Does.Contain("Restored the solution first"));
        Assert.That(workspaceManager.GetWorkspaceLoadErrors(), Has.None.Contain("Unable to find project"));
        var solution = await workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        Assert.That(solution!.Projects.Select(p => p.Name), Is.SupersetOf(new[] { "A", "B" }));
        Assert.That(File.Exists(Path.Combine(_root, "B", "obj", "project.assets.json")), Is.True, "the forced reload must have restored B");
    }

    private void WriteProject(string name, bool referencesA)
    {
        var directory = Path.Combine(_root, name);
        Directory.CreateDirectory(directory);
        var reference = referencesA ? "<ItemGroup><ProjectReference Include=\"..\\A\\A.csproj\" /></ItemGroup>" : "";
        File.WriteAllText(
            Path.Combine(directory, name + ".csproj"),
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>{reference}</Project>");
        File.WriteAllText(Path.Combine(directory, name + "Type.cs"), $"namespace {name}; public class {name}Type {{ }}");
    }

    private void RunDotnet(string arguments)
    {
        // The test host pins an MSBuild toolset in its environment; the child resolves its own (null removes the variable).
        var environment = new Dictionary<string, string?>();
        MsBuildPins.RemoveInheritedMsBuildPins(environment);
        // Callers pass plain space-separated tokens (no quoting), so a split is faithful to the old command-line string.
        var request = new ChildProcessRequest(
            "dotnet", arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries), TimeSpan.FromMinutes(2), _root, environment);

        // Blocking is acceptable: synchronous NUnit helper with no synchronization context, and RunAsync never resumes on the caller's context (ConfigureAwait(false)).
        var result = ChildProcessCapture.RunAsync(request, CancellationToken.None).GetAwaiter().GetResult();
        Assert.That(result.TimedOut, Is.False, $"dotnet {arguments} did not finish");
        Assert.That(result.ExitCode, Is.Zero, $"dotnet {arguments} failed: {result.StdOut} {result.StdErr}");
    }

    private static WorkspaceProjectManagementService CreateService(PersistentWorkspaceManager workspaceManager)
    {
        var provider = Support.Basic.TestTools.ToolContainer(workspaceManager);
        return new WorkspaceProjectManagementService(
            workspaceManager, provider.GetRequiredService<StructuralRefinementEngine>(), NullLogger<WorkspaceProjectManagementService>.Instance, provider.GetRequiredService<ProjectSetupEngine>(),
            SolutionRestore.RestoreAsync, backgroundReloadSource: workspaceManager.LoadTracking, editAttributionLedgerProvider: workspaceManager.EditAttribution); // opts in to the real restore: the test-host ambient default is a no-op
    }
}
