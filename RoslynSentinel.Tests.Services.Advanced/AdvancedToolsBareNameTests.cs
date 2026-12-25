using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Advanced;

// plan_resolver_writing_tools Step 16: an advanced write tool given a bare file name edits the one loaded file with that
// name and reports a FileResolved finding; before, it addressed a path at the solution root that holds no document.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("AdvancedRefactoringTools")] // sentinel:auto-category
public sealed class AdvancedToolsBareNameTests
{
    private static readonly string CrlfSource = Sources.Order.ReplaceLineEndings("\r\n");

    [Test]
    public async Task InvertAssignments_BareFileName_EditsTheRealFileAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("Sub/Order.cs", CrlfSource));
        workspace.Manager.SolutionPath = workspace.PathOf("Test.sln");
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);

        var result = await tools.InvertAssignmentsTool(reason: "bare name test", filePath: "Order.cs", startLine: 8, endLine: 12);

        Assert.That(ServiceError.IsError(result), Is.False);
        var summary = (AppliedChangeSummary)result;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/Order.cs"), Does.Contain("orderId = OrderId"));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("Order.cs")), Is.Empty);
            Assert.That(summary.OtherData, Has.Some.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }
}
