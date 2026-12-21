using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using RoslynSentinel.Common;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tools.Advanced;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Fakes;
using static RoslynSentinel.Tests.Support.NotFoundTextAssert;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Advanced;

// Not-found texts of the BasicRefactoringEngine producers that share DeclarationNotFound (Engines.Core.NotFound).
// Each test builds its own workspace, so the fixture is safe under ParallelScope.All.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class BasicRefactoringNameMissTests
{
    private const string CalcSource = """
public class OrderPricingCalculator
{
    public decimal CalcDisc(decimal total) { return total * 0.1m; }
    public decimal OrderCheckout(decimal total) { return total - CalcDisc(total); }
    public decimal GetTotal(decimal total) { return total; }
}
""";

    private static void LoadCalculator(out IWorkspaceManager workspace)
    {
        var persistent = FakeWorkspaceManager.ReadWrite();
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Calc.cs", CalcSource)]);
        persistent.SetTestSolution(solution);
        workspace = persistent;
    }

    [Test]
    public async Task AnalyzeControlFlow_CandidateName_ToolNamesNearestMethod()
    {
        LoadCalculator(out var workspace);
        var scan = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Scan.ScanService>(workspace);
        var result = await TestCall.Run(() => scan.AnalyzeMethodTool(reason: "name miss candidate test", filePath: "Calc.cs", methodName: "CalcDsc", aspect: "controlFlow"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Message, Does.Contain("Did you mean 'CalcDisc'"));
    }

    [Test]
    public async Task AnalyzeControlFlow_NoCandidateName_ToolStatesFactsOnly()
    {
        LoadCalculator(out var workspace);
        var scan = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Scan.ScanService>(workspace);
        var result = await TestCall.Run(() => scan.AnalyzeMethodTool(reason: "name miss no-candidate test", filePath: "Calc.cs", methodName: "ApplyLoyaltyBonus", aspect: "controlFlow"));
        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!.Message);
    }

    [Test]
    public async Task AnalyzeDataFlow_CandidateName_ToolNamesNearestMethod()
    {
        LoadCalculator(out var workspace);
        var scan = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Scan.ScanService>(workspace);
        var result = await TestCall.Run(() => scan.AnalyzeMethodTool(reason: "name miss candidate test", filePath: "Calc.cs", methodName: "CalcDsc", aspect: "dataFlow"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Message, Does.Contain("Did you mean 'CalcDisc'"));
    }

    [Test]
    public async Task AnalyzeDataFlow_NoCandidateName_ToolStatesFactsOnly()
    {
        LoadCalculator(out var workspace);
        var scan = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Scan.ScanService>(workspace);
        var result = await TestCall.Run(() => scan.AnalyzeMethodTool(reason: "name miss no-candidate test", filePath: "Calc.cs", methodName: "ApplyLoyaltyBonus", aspect: "dataFlow"));
        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!.Message);
    }

    [Test]
    public async Task GetSummaryComment_CandidateName_ToolNamesNearestDeclaration()
    {
        LoadCalculator(out var workspace);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace);
        var result = await TestCall.Run(() => tools.SummaryComment(reason: "name miss candidate test", filePath: "Calc.cs", operation: AddRemoveViewAction.view, targetName: "CalcDsc"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Message, Does.Contain("Did you mean 'CalcDisc'"));
    }

    [Test]
    public async Task GetSummaryComment_NoCandidateName_ToolStatesFactsOnly()
    {
        LoadCalculator(out var workspace);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace);
        var result = await TestCall.Run(() => tools.SummaryComment(reason: "name miss no-candidate test", filePath: "Calc.cs", operation: AddRemoveViewAction.view, targetName: "ApplyLoyaltyBonus"));
        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!.Message);
    }

    [Test]
    public async Task SummaryCommentAdd_UnknownName_WritesNothing()
    {
        LoadCalculator(out var workspace);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace);
        var versionBefore = workspace.WorkspaceVersion;
        var result = await TestCall.Run(() => tools.SummaryComment(reason: "name miss write-tool test", filePath: "Calc.cs", operation: AddRemoveViewAction.add, targetName: "ApplyLoyaltyBonus", summaryText: "Adds a loyalty bonus."));
        Assert.That(result.IsError, Is.True);
        Assert.That(workspace.WorkspaceVersion, Is.EqualTo(versionBefore));
    }

    private const string UsingSource = """
using System.Linq;

public class Counter
{
    public int Count(int[] values) { return values.Length; }
    public int CalcDisc(int total) { return total; }
}
""";

    private static void LoadSource(string fileName, string source, out IWorkspaceManager workspace)
    {
        var persistent = FakeWorkspaceManager.ReadWrite();
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        persistent.SetTestSolution(solution);
        workspace = persistent;
    }

    [Test]
    public async Task RemoveUsingDirective_CandidateName_ToolNamesNearestUsing()
    {
        LoadSource("Counter.cs", UsingSource, out var workspace);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace);
        var result = await TestCall.Run(() => tools.UsingDirective(reason: "name miss candidate test", filePath: "Counter.cs", operation: AddRemoveViewAction.remove, namespaceName: "System.Linqq"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Message, Does.Contain("Did you mean 'System.Linq'"));
        Assert.That(result.ErrorData!.Message, Does.Not.Contain("tell the user"));
    }

    [Test]
    public async Task RemoveUsingDirective_NoCandidateName_ToolStatesFactsOnly()
    {
        LoadSource("Counter.cs", UsingSource, out var workspace);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace);
        var versionBefore = workspace.WorkspaceVersion;
        var result = await TestCall.Run(() => tools.UsingDirective(reason: "name miss no-candidate test", filePath: "Counter.cs", operation: AddRemoveViewAction.remove, namespaceName: "Contoso.Missing.Zzz"));
        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!.Message);
        Assert.That(workspace.WorkspaceVersion, Is.EqualTo(versionBefore));
    }

    [Test]
    public async Task SummaryCommentAdd_CandidateName_ToolNamesNearestDeclaration()
    {
        LoadCalculator(out var workspace);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace);
        var result = await TestCall.Run(() => tools.SummaryComment(reason: "name miss candidate test", filePath: "Calc.cs", operation: AddRemoveViewAction.add, targetName: "CalcDsc", summaryText: "Calculates the discount."));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Message, Does.Contain("Did you mean 'CalcDisc'"));
    }

    [Test]
    public async Task SummaryCommentAdd_NoCandidateName_ToolStatesFactsOnly()
    {
        LoadCalculator(out var workspace);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace);
        var versionBefore = workspace.WorkspaceVersion;
        var result = await TestCall.Run(() => tools.SummaryComment(reason: "name miss no-candidate test", filePath: "Calc.cs", operation: AddRemoveViewAction.add, targetName: "ApplyLoyaltyBonus", summaryText: "Adds a loyalty bonus."));
        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!.Message);
        Assert.That(workspace.WorkspaceVersion, Is.EqualTo(versionBefore));
    }

    [Test]
    public async Task SummaryCommentRemove_CandidateName_ToolNamesNearestDeclaration()
    {
        LoadCalculator(out var workspace);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace);
        var result = await TestCall.Run(() => tools.SummaryComment(reason: "name miss candidate test", filePath: "Calc.cs", operation: AddRemoveViewAction.remove, targetName: "CalcDsc"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Message, Does.Contain("Did you mean 'CalcDisc'"));
    }

    [Test]
    public async Task SummaryCommentRemove_NoCandidateName_ToolStatesFactsOnly()
    {
        LoadCalculator(out var workspace);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringExtractionDocsService>(workspace);
        var versionBefore = workspace.WorkspaceVersion;
        var result = await TestCall.Run(() => tools.SummaryComment(reason: "name miss no-candidate test", filePath: "Calc.cs", operation: AddRemoveViewAction.remove, targetName: "ApplyLoyaltyBonus"));
        Assert.That(result.IsError, Is.True);
        AssertNoCandidateText(result.ErrorData!.Message);
        Assert.That(workspace.WorkspaceVersion, Is.EqualTo(versionBefore));
    }
}
