using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Tests.Support.Basic;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Engines.Basic;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

// KNOWN FLAKE on full/parallel runs (spawns child processes through ChildProcessCapture): disregard a failure here when the change did not touch process spawning; re-run the class alone first.
// Suspected cause: ChildProcessCapture's pool-backed async pipe reads starved under load. Reference fix to copy if confirmed: GitProcess.TryRun dedicated reader threads (docs/current/issues/closed/issue_process_spawn_test_flake.md).
[TestFixture]
[Category("BuildEngine")]
[Category("OutOfProcess")] // starts git/dotnet/powershell processes; excluded from RunTest suite "fast" (the default), run with suite "full"
public class BuildScopeFullBuildTests
{
    // The six tests below are read-only builds of the same fixture, so the solution is written and described once
    // per class. Tests stay [NonParallelizable] because they share one manager and one build output tree.
    private string _root = string.Empty;
    private IWorkspaceManager _workspaceManager = null!;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "RoslynSentinelScope_" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(_root);
        WriteFixtureSolution(_root);
        _workspaceManager = DiskProjectsWorkspace.Create(Path.Combine(_root, "ScopeFixture.slnx"), "Good", "Bad");
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        (_workspaceManager as IDisposable)?.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort temp cleanup; a build worker node may still hold a handle briefly.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort temp cleanup.
        }
    }

    private static void WriteProject(string root, string name, string source)
    {
        var directory = Path.Combine(root, name);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, name + ".csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(directory, name + "Value.cs"), source);
    }

    private static void WriteFixtureSolution(string root)
    {
        File.WriteAllText(Path.Combine(root, "ScopeFixture.slnx"), """
            <Solution>
              <Project Path="Good/Good.csproj" />
              <Project Path="Bad/Bad.csproj" />
            </Solution>
            """);

        WriteProject(root, "Good", """
            namespace Scope.Good;

            public static class GoodValue
            {
                public static string Name => "good";
            }
            """);

        WriteProject(root, "Bad", """
            namespace Scope.Bad;

            public static class BadValue
            {
                public static string Name => "bad";

                // Deliberate compile error inside a method body; the public surface stays valid.
                public static int Broken()
                {
                    int x = "text";
                    return x;
                }
            }
            """);
    }

    // Characterises RunFullBuildAsync scope handling: scope=project and scope=file build only the scoped
    // project plus its project references. Good and Bad are independent (no ProjectReference between them),
    // so a scoped build of Good must not compile Bad and must not inherit Bad's error.
    [Test]
    [NonParallelizable]
    public async Task FullBuild_ProjectScopeGood_SucceedsAndOnlyListsGoodProject()
    {
        using var provider = TestTools.ToolContainer(_workspaceManager);
        var buildEngine = provider.GetRequiredService<BuildEngine>();

        var result = await buildEngine.RunFullBuildAsync(CancellationToken.None, level: BuildVerifyLevel.fullBuildThrowaway,
            scope: ToolScope.project, scopeName: "Good");

        Assert.That(result, Is.Not.Null);
        Assert.That(result.Outcome, Is.EqualTo(BuildOutcome.Succeeded), result.StdoutTail);
        Assert.That(result.ProjectsCompiled, Is.EqualTo(new[] { "Good" }));
    }

    [Test]
    [NonParallelizable]
    public async Task FullBuild_SolutionScope_FailsBecauseOfBadProject()
    {
        using var provider = TestTools.ToolContainer(_workspaceManager);
        var buildEngine = provider.GetRequiredService<BuildEngine>();

        var result = await buildEngine.RunFullBuildAsync(CancellationToken.None, level: BuildVerifyLevel.fullBuildThrowaway);

        Assert.That(result, Is.Not.Null);
        Assert.That(result.Outcome, Is.EqualTo(BuildOutcome.Failed), result.StdoutTail);
    }

    [Test]
    [NonParallelizable]
    public async Task FullBuild_ProjectScopeBad_Fails()
    {
        using var provider = TestTools.ToolContainer(_workspaceManager);
        var buildEngine = provider.GetRequiredService<BuildEngine>();

        var result = await buildEngine.RunFullBuildAsync(CancellationToken.None, level: BuildVerifyLevel.fullBuildThrowaway,
            scope: ToolScope.project, scopeName: "Bad");

        Assert.That(result, Is.Not.Null);
        Assert.That(result.Outcome, Is.EqualTo(BuildOutcome.Failed), result.StdoutTail);
    }

    [Test]
    [NonParallelizable]
    public async Task FullBuild_FileScope_BuildsContainingProjectOnly()
    {
        using var provider = TestTools.ToolContainer(_workspaceManager);
        var buildEngine = provider.GetRequiredService<BuildEngine>();
        var goodFile = Path.Combine(_root, "Good", "GoodValue.cs");

        var result = await buildEngine.RunFullBuildAsync(CancellationToken.None, level: BuildVerifyLevel.fullBuildThrowaway,
            scope: ToolScope.file, scopeName: goodFile);

        Assert.That(result, Is.Not.Null);
        Assert.That(result.Outcome, Is.EqualTo(BuildOutcome.Succeeded), result.StdoutTail);
        Assert.That(result.ProjectsCompiled, Is.EqualTo(new[] { "Good" }));
    }

    [Test]
    [NonParallelizable]
    public async Task FullBuild_UnknownProject_ThrowsNotFoundWithScopeResolvedNothingFact()
    {
        using var provider = TestTools.ToolContainer(_workspaceManager);
        var buildEngine = provider.GetRequiredService<BuildEngine>();

        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await buildEngine.RunFullBuildAsync(CancellationToken.None, level: BuildVerifyLevel.fullBuildThrowaway,
            scope: ToolScope.project, scopeName: "Nope"));

        Assert.That(ex.Facts, Has.Count.EqualTo(1));
        Assert.That((ex.Facts[0] as RoslynSentinel.Engines.Basic.BuildHint)?.Key, Is.EqualTo(RoslynSentinel.Engines.Basic.BuildHintKey.ScopeResolvedNothing));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Project));
        Assert.That(ex.MissingTargetName, Is.EqualTo("Nope"));
    }

    [Test]
    [NonParallelizable]
    public async Task FullBuild_ProjectScopeWithoutScopeName_ThrowsInvalidArgument()
    {
        using var provider = TestTools.ToolContainer(_workspaceManager);
        var buildEngine = provider.GetRequiredService<BuildEngine>();

        await Assert.ThrowsAsync<ToolInvalidArgumentException>(async () => await buildEngine.RunFullBuildAsync(CancellationToken.None, level: BuildVerifyLevel.fullBuildThrowaway,
            scope: ToolScope.project, scopeName: null));
    }
}
