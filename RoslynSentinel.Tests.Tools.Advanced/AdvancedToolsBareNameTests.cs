using RoslynSentinel.Common;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Tools.Advanced;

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

        var result = await TestCall.Run(() => tools.InvertAssignmentsTool(reason: "bare name test", filePath: "Order.cs", startLine: 8, endLine: 12));

        Assert.That(result.IsError, Is.False, result.ErrorData?.ErrorCode.ToString());
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/Order.cs"), Does.Contain("orderId = OrderId"));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("Order.cs")), Is.Empty);
            Assert.That(summary.OtherData, Has.Some.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }

    [Test]
    public async Task GenerateMapping_BareFileName_CreatesTheMapperBesideTheRealFileAsync()
    {
        const string source = "namespace TestProj;\r\n\r\npublic class Order\r\n{\r\n    public int OrderId { get; set; }\r\n}\r\n\r\npublic class OrderDto\r\n{\r\n    public int OrderId { get; set; }\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("Sub/Order.cs", source));
        workspace.Manager.SolutionPath = workspace.PathOf("Test.sln");
        // TODO: GenerateMapping has no service method, so this call stays on GenerationTools (plan_tool_tests_codemod_retarget).
        var tools = BatteryToolFactory.CreateGenerationTools(workspace.Manager);

        var result = await tools.GenerateMapping("Order.cs", "Order", "OrderDto");

        Assert.That(result.IsError, Is.False, result.ErrorData?.ErrorCode.ToString());
        var summary = (AppliedChangeSummary)result.SuccessData!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(workspace.ReadText("Sub/OrderToOrderDtoMapper.cs"), Does.Contain("MapOrderToOrderDto"));
            Assert.That(workspace.Manager.CurrentSolution!.GetDocumentIdsWithFilePath(workspace.PathOf("OrderToOrderDtoMapper.cs")), Is.Empty);
            Assert.That(summary.OtherData, Has.Some.Matches<OtherDataItem>(item => item.Source == OtherDataItem.Sources.FileResolved));
        }
    }
}
