using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.BuildTest;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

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
        var impl = new WorkspaceBuildTestService(workspaceManager, TestEngines.DiagnosticEngine(workspaceManager),
            TestEngines.BuildEngine(workspaceManager, TestEngines.DiagnosticEngine(workspaceManager)),
            TestEngines.TestRunEngine(workspaceManager), NullLogger<WorkspaceBuildTestService>.Instance);

        var result = await impl.Build("zero-project build hint check", BuildVerifyLevel.quickBuild, ToolScope.solution);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Facts, Has.Count.EqualTo(1));
        Assert.That(result.ErrorData!.Facts[0], Is.InstanceOf<BuildHint>());
        Assert.That(((BuildHint)result.ErrorData!.Facts[0]).Key, Is.EqualTo(BuildHintKey.ScopeResolvedNothing));

        workspaceManager.Dispose();
    }
}
