using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Services.Basic.ProjectAdmin;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Services.Basic;

// Pins the typed BuildHint facts that BuildEngine attaches to its zero-project and unknown-project exceptions.
[TestFixture]
[Category("BuildEngine")]
public class SurfaceAwareHintsBuildTestingTests
{

    [Test]
    public async Task RunQuickBuildAsync_ZeroProjectsSolutionScope_ThrowsNoProjectsWithScopeResolvedNothingFact()
    {
        var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateEmptySolution());
        var buildEngine = TestTools.Create<BuildEngine>(workspaceManager);

        var ex = await Assert.ThrowsAsync<NoProjectsException>(async () => await buildEngine.RunQuickBuildAsync(ScopeLevel.solution, null, CancellationToken.None));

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
        var buildEngine = TestTools.Create<BuildEngine>(workspaceManager);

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
        var buildEngine = TestTools.Create<BuildEngine>(workspaceManager);

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await buildEngine.RunFullBuildAsync(CancellationToken.None, level: BuildVerifyLevel.fullBuildThrowaway,
            scope: ScopeLevel.project, scopeName: "Nope"));

        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Project));
        Assert.That(ex.Facts, Has.Count.EqualTo(1));
        Assert.That(ex.Facts[0], Is.InstanceOf<BuildHint>());
        Assert.That(((BuildHint)ex.Facts[0]).Key, Is.EqualTo(BuildHintKey.ScopeResolvedNothing));

        workspaceManager.Dispose();
    }
}
