using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Tools.Basic;

// Pins the typed BuildHint facts that BuildEngine attaches to its zero-project and unknown-project exceptions.
[TestFixture]
[Category("BuildEngine")]
public class SurfaceAwareHintsBuildTestingTests
{

    private static readonly HashSet<string> LeanSurface = new(StringComparer.Ordinal)
    {
        "ReadFile", "GetFileOutline", "Search", "ListSolutionItems", "GetLargeResult", "ReplaceSnippet",
        "Member", "RenameSymbol", "CreateFile", "DeleteFile", "Build", "RunTest", "GetMethodSource",
        "UndoChange", "ChangeSignature", "ChangeAccessibility", "ModifyModifier", "UsingDirective",
    };

    [Test]
    public async Task GetWorkspaceHealth_QuickBuildLeanSurface_OneProjectBuildsAndEmptySolutionSkipsBuild()
    {
        // Pins only the verification gate; the zero-project facts are pinned by the engine-level tests above.
        var none = new HashSet<string>();
        var assemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name?.StartsWith("RoslynSentinel", StringComparison.Ordinal) == true)
            .ToArray();
        var activeClasses = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, className) in McpToolSchemaPatcher.DiscoverAllDeclaredTools(assemblies))
        {
            activeClasses.Add(className);
        }
        var surface = new ActiveToolSurface("test", none, none, none, activeClasses, classModes: null, allowedToolNames: LeanSurface);

        var withProjectManager = FakeWorkspaceManager.ReadWrite();
        withProjectManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("Real", new[] { ("Real.cs", "namespace Real; public class C { }") }));
        withProjectManager.SolutionPath = "C:/fake/Real.slnx";
        var withProject = new WorkspaceHealthMiscService(withProjectManager, new SentinelConfiguration(),
            TestEngines.BuildEngine(withProjectManager, TestEngines.DiagnosticEngine(withProjectManager)),
            NullLogger<WorkspaceHealthMiscService>.Instance, surface);

        var built = await withProject.GetWorkspaceHealth(reason: "lean surface health check", verify: BuildVerifyLevel.quickBuild);

        Assert.That(built.IsError, Is.False);
        Assert.That(built.SuccessData!.BuildVerification, Is.Not.Null);

        var emptyManager = FakeWorkspaceManager.ReadWrite();
        emptyManager.SetTestSolution(TestSolutionBuilder.CreateEmptySolution());
        emptyManager.SolutionPath = "C:/fake/Empty.slnx";
        var empty = new WorkspaceHealthMiscService(emptyManager, new SentinelConfiguration(),
            TestEngines.BuildEngine(emptyManager, TestEngines.DiagnosticEngine(emptyManager)),
            NullLogger<WorkspaceHealthMiscService>.Instance, surface);

        var skipped = await empty.GetWorkspaceHealth(reason: "lean surface health check", verify: BuildVerifyLevel.quickBuild);

        Assert.That(skipped.IsError, Is.False);
        Assert.That(skipped.SuccessData!.BuildVerification, Is.Null);

        withProjectManager.Dispose();
        emptyManager.Dispose();
    }

    [Test]
    public async Task RunQuickBuildAsync_ZeroProjectsSolutionScope_ThrowsNoProjectsWithScopeResolvedNothingFact()
    {
        var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateEmptySolution());
        using var provider = TestTools.ToolContainer(workspaceManager);
        var buildEngine = provider.GetRequiredService<BuildEngine>();

        var ex = await Assert.ThrowsAsync<NoProjectsException>(async () => await buildEngine.RunQuickBuildAsync(ToolScope.solution, null, CancellationToken.None));

        Assert.That(ex.Facts, Has.Count.EqualTo(1));
        Assert.That(ex.Facts[0], Is.InstanceOf<BuildHint>());
        Assert.That(((BuildHint)ex.Facts[0]).Key, Is.EqualTo(BuildHintKey.ScopeResolvedNothing));

        workspaceManager.Dispose();
    }

    [Test]
    public async Task RunFullBuildAsync_NoProjects_ThrowsNoProjectsWithSolutionHasNoProjectsFact()
    {
        var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateEmptySolution());
        workspaceManager.SolutionPath = "C:/fake/EmptySolution.slnx";
        using var provider = TestTools.ToolContainer(workspaceManager);
        var buildEngine = provider.GetRequiredService<BuildEngine>();

        var ex = await Assert.ThrowsAsync<NoProjectsException>(async () => await buildEngine.RunFullBuildAsync(CancellationToken.None));

        Assert.That(ex.Facts, Has.Count.EqualTo(1));
        Assert.That(ex.Facts[0], Is.InstanceOf<BuildHint>());
        Assert.That(((BuildHint)ex.Facts[0]).Key, Is.EqualTo(BuildHintKey.SolutionHasNoProjects));

        workspaceManager.Dispose();
    }

    [Test]
    public async Task RunFullBuildAsync_UnknownProjectScope_ThrowsToolNotFoundWithScopeResolvedNothingFact()
    {
        var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "Real", new[] { ("C:/fake/Real/RealValue.cs", "namespace Fake; public static class RealValue { }") }));
        workspaceManager.SolutionPath = "C:/fake/Real.slnx";
        using var provider = TestTools.ToolContainer(workspaceManager);
        var buildEngine = provider.GetRequiredService<BuildEngine>();

        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await buildEngine.RunFullBuildAsync(CancellationToken.None, level: BuildVerifyLevel.fullBuildThrowaway,
            scope: ToolScope.project, scopeName: "Nope"));

        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Project));
        Assert.That(ex.Facts, Has.Count.EqualTo(1));
        Assert.That(ex.Facts[0], Is.InstanceOf<BuildHint>());
        Assert.That(((BuildHint)ex.Facts[0]).Key, Is.EqualTo(BuildHintKey.ScopeResolvedNothing));

        workspaceManager.Dispose();
    }
}
