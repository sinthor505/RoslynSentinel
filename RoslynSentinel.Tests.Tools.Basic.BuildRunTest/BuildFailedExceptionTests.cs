using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Tools.Basic.BuildRunTest;

[TestFixture]
[Category("BuildEngine")]
public class BuildFailedExceptionTests
{
    [Test]
    public async Task QuickBuild_WithCompileError_ThrowsWithTheResult()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(
            "Broken", [("Sample.cs", "public class Sample { public void Run() { int x = \"text\"; _ = x; } }")]));
        var buildEngine = TestTools.Create<BuildEngine>(workspaceManager);

        var ex = await Assert.ThrowsAsync<BuildFailedException>(async () =>
            await buildEngine.RunQuickBuildAsync(ScopeLevel.solution, null, CancellationToken.None));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.BuildFailed));
        Assert.That(ex.Result.Errors, Has.Some.Matches<DiagnosticInfo>(d => d.Id == "CS0029"));
        Assert.That(ex.Result.ErrorCount, Is.EqualTo(1));
    }
}
