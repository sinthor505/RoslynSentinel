using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Services.Basic;

// Pins that the Build tool carries the BuildHint fact from the engine exception onto the ErrorData it returns.
[TestFixture]
[Category("BuildEngine")]
public class BuildToolFactsRouteTests
{
    [Test]
    public async Task Build_QuickBuildZeroProjects_ErrorDataCarriesTheBuildHintFact()
    {
        var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateEmptySolution());
        using var provider = TestTools.ToolContainer(workspaceManager);
        var impl = new WorkspaceBuildTestService(workspaceManager, provider.GetRequiredService<DiagnosticEngine>(),
            provider.GetRequiredService<BuildEngine>(),
            provider.GetRequiredService<TestRunEngine>(), NullLogger<WorkspaceBuildTestService>.Instance);

        var result = await ServiceError.ExpectAsync(() => impl.Build("zero-project build hint check", BuildVerifyLevel.quickBuild, ScopeLevel.solution));

        Assert.That(result.Facts, Has.Count.EqualTo(1));
        Assert.That(result.Facts[0], Is.InstanceOf<BuildHint>());
        Assert.That(((BuildHint)result.Facts[0]).Key, Is.EqualTo(BuildHintKey.ScopeResolvedNothing));

        workspaceManager.Dispose();
    }
}
