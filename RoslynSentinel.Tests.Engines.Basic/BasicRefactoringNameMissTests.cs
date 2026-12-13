using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Fakes;
using static RoslynSentinel.Tests.Support.NotFoundTextAssert;

namespace RoslynSentinel.Tests.Engines.Basic;

// Not-found texts of the BasicRefactoringEngine producers that share DeclarationNotFoundDetail, engine-direct.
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

    private static BasicRefactoringEngine EngineFor(IWorkspaceManager workspace)
    {
        return Support.Basic.TestTools.Create<BasicRefactoringEngine>(workspace);
    }

    [Test]
    public async Task AnalyzeControlFlow_NoCandidateName_EngineThrowsToolNotFound()
    {
        LoadCalculator(out var workspace);
        var engine = EngineFor(workspace);
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await engine.AnalyzeControlFlowAsync("Calc.cs", "ApplyLoyaltyBonus"));
        AssertNoCandidateText(ex!.Message);
    }

    [Test]
    public async Task UpdateXmlDocsFromSignature_CandidateName_EngineNamesNearestMethod()
    {
        LoadCalculator(out var workspace);
        var engine = EngineFor(workspace);
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await engine.UpdateXmlDocsFromSignatureAsync("Calc.cs", "CalcDsc"));
        ErrorAssert.Is(ex, ToolErrorCode.NotFound, "'CalcDsc'");
        Assert.That(ex.Message, Does.Contain("Did you mean 'CalcDisc'"));
    }

    [Test]
    public async Task UpdateXmlDocsFromSignature_NoCandidateName_EngineStatesFactsOnly()
    {
        LoadCalculator(out var workspace);
        var engine = EngineFor(workspace);
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await engine.UpdateXmlDocsFromSignatureAsync("Calc.cs", "ApplyLoyaltyBonus"));
        ErrorAssert.Is(ex, ToolErrorCode.NotFound, "'ApplyLoyaltyBonus'");
        AssertNoCandidateText(ex.Message);
    }
}
