// Engine tests split from ComprehensiveToolTests in Tests.Tools.Advanced.
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class ComprehensiveToolTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private DeadCodeEngine _deadCodeEngine;
    private ImpactAnalyzer _impactAnalyzer;
    private SyntaxModernizationEngine _modernizationEngine;
    private PerformanceEngine _performanceEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _config = Support.Basic.TestEngines.SentinelConfiguration();
        _deadCodeEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.DeadCodeEngine(_workspaceManager);
        _impactAnalyzer = Support.Basic.TestEngines.ImpactAnalyzer(_workspaceManager, NullLogger<ImpactAnalyzer>.Instance);
        _modernizationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.SyntaxModernizationEngine(_workspaceManager, _config);
        _performanceEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.PerformanceEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private Solution CreateSolution(string source, string fileName = "Test.cs") =>
        TestSolutionBuilder.CreateSolutionWithProject("TestProject", [(fileName, source)]);

    private void SetSource(string source, string fileName)
    {
        _workspaceManager.SetTestSolution(CreateSolution(source, fileName));
    }

    [Test]
    [Category("ImpactAnalyzer")] // sentinel:auto-category
    public async Task GetBlastRadius_ShouldReturnReport()
    {
        var source = "public class C { public void M() {} }";
        _workspaceManager.SetTestSolution(CreateSolution(source, "C.cs"));
        var report = await _impactAnalyzer.AnalyzeImpactAsync("C.cs", "public void M()");
        Assert.That(report.SymbolName, Is.EqualTo("C.M()")); Assert.That(report.TotalCallSites, Is.EqualTo(0));
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task ClassToRecord_ShouldReturnString()
    {
        var source = "public class C { public int Id { get; init; } }";
        _workspaceManager.SetTestSolution(CreateSolution(source, "C.cs"));
        var result = await _modernizationEngine.ClassToRecordAsync("C.cs", "C");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified)); Assert.That(result.UpdatedText, Does.Contain("record C"));
    }

    [Test]
    [Category("PerformanceEngine")] // sentinel:auto-category
    public async Task FindBoxingAllocations_ShouldReturnList()
    {
        var source = "public class C { void M() { object o = 1; } }";
        _workspaceManager.SetTestSolution(CreateSolution(source, "C.cs"));
        var results = await _performanceEngine.FindBoxingAllocationsAsync("C.cs");
        Assert.That(results, Has.Count.EqualTo(1)); Assert.That(results[0].Line, Is.EqualTo(1));
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task Comprehensive_DeadCode_Analysis()
    {
        SetSource("public class C { private int _unused; }", "C.cs");
        var deadCode = await _deadCodeEngine.DetectUnusedPrivateFieldsAsync("C.cs");
        Assert.That(deadCode.Any(r => r.SymbolName == "_unused"), Is.True);
    }

    [Test]
    public async Task GetBlastRadius_SnippetMatchesNoSymbol_ErrorNamesInnermostNode()
    {
        var source = "using System;\n";
        _workspaceManager.SetTestSolution(CreateSolution(source, "C.cs"));
        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.NotFoundException>(async () => await _impactAnalyzer.AnalyzeImpactAsync("C.cs", "using"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(RoslynSentinel.Common.NotFound.MissingTargetKinds.Symbol));
        // TODO: SIGNAL-GAP: NotFoundException carries no typed field for the innermost node kind (UsingDirectiveSyntax); only the message names it.
        Assert.That(ex.Message, Does.Contain("innermost node (UsingDirective"));
    }
}
