using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

// Caller-supplied path spellings (docs/current/issues/issue_path_comparison_case_sensitivity.md): the same file can reach a tool with a
// different drive-letter or folder case than Document.FilePath holds. Same-file detection must ignore that case.
[TestFixture]
[Category("PathComparison")]
public class PathCaseStructureTests
{
    [Test]
    public async Task PreviewMoveFileToNamespaceFolder_UpperCaseCallerPath_StaysAlreadyInCorrectFolder()
    {
        // The document sits in the folder its namespace implies, so the correct spelling needs no move.
        using var workspaceManager = FakeWorkspaceManager.ReadWrite();
        var filePath = Path.Combine(Path.GetTempPath(), "TestProj", "Order.cs");
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(filePath, "namespace TestProj;\npublic class Order { }\n")]);
        workspaceManager.SetTestSolution(solution);

        var engine = Support.Advanced.TestToolsAdvanced.Create<SolutionStructureEngine>(workspaceManager);
        var result = await engine.PreviewMoveFileToNamespaceFolderAsync(filePath.ToUpperInvariant());

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.NoCandidatesFound));
    }
}
