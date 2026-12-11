using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("BulkComment")]
public class CommentFilePerItemFailureTests
{
    [Test]
    public async Task CommentFile_OneMemberCannotBeFound_OtherMemberIsStillCommented()
    {
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var root = Path.Combine(Path.GetTempPath(), "CommentFilePerItemFailureTests");
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", Path.Combine(root, "TestProj.csproj"),
            [("OrderService.cs", "public class OrderService\n{\n    public int Count() => 1;\n}\n", Path.Combine(root, "OrderService.cs"))]);
        workspaceManager.SetTestSolution(solution);
        using var provider = Support.Basic.TestTools.ToolContainer(workspaceManager);
        var refactoringEngine = provider.GetRequiredService<BasicRefactoringEngine>();
        var engine = new CommentingEngine(workspaceManager, refactoringEngine, new FakeLlmClient());

        var stale = await engine.FindStaleMembersAsync(ToolScope.project, "TestProj", null);
        var real = stale.Single(s => s.MemberName == "Count");
        var missing = real with { MemberName = "DoesNotExist" };

        var (finalText, outcomes) = await engine.CommentFileAsync(solution, new FilePathWrapper(real.FilePath), [missing, real], maxTokens: 100);

        Assert.That(outcomes, Has.Count.EqualTo(2));
        Assert.That(outcomes[0].Succeeded, Is.False);
        Assert.That(outcomes[0].FailureReason, Does.StartWith("AddSummaryComment failed:"));
        Assert.That(outcomes[1].Succeeded, Is.True, outcomes[1].FailureReason);
        Assert.That(finalText, Is.Not.Null);
    }
}
