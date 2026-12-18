// Battery #24 engine tests (split from the tool-level battery in Tests.Tools.Advanced).
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class BatteryTwentyFourTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private BasicRefactoringEngine _refactoringEngine;
    private StructuralRefactoringEngine _advancedStructuralEngine;
    private CodeStyleEngine _codeStyleEngine;
    private AdvancedRefactoringEngine _advancedRefactoringEngine;
    private LogicSimplificationEngine _logicOptimizationEngine;
    private SyntaxModernizationEngine _modernizationEngine;
    private static readonly string RefactorSource = Sources.AnimalHierarchy;
    private static readonly string SimpleSource = Sources.Order;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _config = Support.Basic.TestEngines.SentinelConfiguration();
        _refactoringEngine = Support.Basic.TestEngines.BasicRefactoringEngine(_workspaceManager, NullLogger<BasicRefactoringEngine>.Instance, _config);
        _advancedStructuralEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager);
        _codeStyleEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.CodeStyleEngine(_workspaceManager, _config);
        _advancedRefactoringEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AdvancedRefactoringEngine(_workspaceManager);
        _logicOptimizationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.LogicSimplificationEngine(_workspaceManager);
        _modernizationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.SyntaxModernizationEngine(_workspaceManager, _config);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private void SetMultiFile(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- ExtensionToStatic ---
    [Test]
    [Category("LogicSimplificationEngine")] // sentinel:auto-category
    public async Task ExtensionToStatic_ValidMethod_ReturnsString()
    {
        const string src = "namespace TestProj; public static class Helper { public static string Trim(this string s) => s.Trim(); }";
        SetSource(src, "Helper.cs");
        var result = await _logicOptimizationEngine.ExtensionToStaticAsync("Helper.cs", "Trim");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("Trim(string s)"));
    }

    // --- ConvertAbstractToInterface ---
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertAbstractToInterface_AbstractClass_ReturnsString()
    {
        SetMultiFile(("Refactor.cs", RefactorSource));
        var result = await _advancedStructuralEngine.ConvertAbstractClassToInterfaceAsync("Refactor.cs", "Animal");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("interface IAnimal"));
    }

    // --- ConvertPropertyToMethods ---
    [Test]
    [Category("CodeStyleEngine")] // sentinel:auto-category
    public async Task ConvertPropertyToMethods_ValidProperty_ReturnsString()
    {
        SetSource(SimpleSource, "Order.cs");
        var result = await _codeStyleEngine.ConvertPropertyToMethodsAsync("Order.cs", "OrderId");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("GetOrderId"));
    }

    // --- ConvertMethodToIndexer ---
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertMethodToIndexer_ValidMethod_ReturnsString()
    {
        SetSource(@"namespace TestProj; public class C { public string Get(int i) { return ""x"" + i; } }", "Order.cs");
        var result = await _advancedStructuralEngine.ConvertMethodToIndexerAsync("Order.cs", "Get");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("this["));
    }

    // --- ReplaceConstructorWithFactory ---
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task ReplaceConstructorWithFactory_ValidClass_ReturnsString()
    {
        SetSource(SimpleSource, "Order.cs");
        var result = await _advancedStructuralEngine.ReplaceConstructorWithFactoryAsync("Order.cs", "Order");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public static Order Create("));
        Assert.That(result.UpdatedText, Does.Contain("private Order("));
    }

    // --- ReduceBlockDepth ---
    [Test]
    [Category("LogicSimplificationEngine")] // sentinel:auto-category
    public async Task ReduceBlockDepth_ValidMethod_ReturnsString()
    {
        const string src = @"namespace TestProj; public class C { public void Log(int a) { if (a > 0) { System.Console.WriteLine(a); } } }";
        SetSource(src, "Order.cs");
        var result = await _logicOptimizationEngine.ReduceBlockDepthAsync("Order.cs", "Log");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("return;"));
        Assert.That(result.UpdatedText, Does.Contain("System.Console.WriteLine(a);"));
    }

    // --- OptimizeTaskWait ---
    [Test]
    [Category("AdvancedRefactoringEngine")] // sentinel:auto-category
    public async Task OptimizeTaskWait_ValidFile_ReturnsString()
    {
        SetSource(@"namespace TestProj; public class C { public void M() { System.Threading.Tasks.Task.Delay(1).Wait(); } }", "Order.cs");
        var result = await _advancedRefactoringEngine.OptimizeTaskWaitAsync("Order.cs");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("await"));
    }

    // --- UpdateXmlDocsFromSignature---
    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task UpdateXmlDocsFromSignature_ValidMethod_ReturnsString()
    {
        SetSource(@"namespace TestProj; public class C { public string Get(int a, string b) { return b + a; } }", "C.cs");
        var result = await _refactoringEngine.UpdateXmlDocsFromSignatureAsync("C.cs", "Get");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("<param"));
    }

    // --- ConvertExpressionBody ---
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task ConvertExpressionBody_ToBlockBody_ReturnsString()
    {
        SetSource(@"namespace TestProj; public class C { public string Sound() => ""woof""; }", "Refactor.cs");
        var result = await _advancedStructuralEngine.ConvertExpressionBodyAsync("Refactor.cs", "Sound", "ToBlockBody");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("{"));
    }

    // --- AnalyzeControlFlow ---
    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task AnalyzeControlFlow_ValidMethod_ReturnsSummary()
    {
        SetSource(SimpleSource, "Order.cs");
        var result = await _refactoringEngine.AnalyzeControlFlowAsync("Order.cs", "GetStatus");
        Assert.That(result.MethodName, Is.EqualTo("GetStatus"));
        Assert.That(result.AlwaysReturns, Is.True);
        Assert.That(result.NeverReturns, Is.False);
        Assert.That(result.ReturnPoints, Has.Count.EqualTo(3));
        Assert.That(result.ThrowPoints, Is.Empty);
    }

    // --- AnalyzeDataFlow ---
    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task AnalyzeDataFlow_ValidMethod_ReturnsSummary()
    {
        var source = "namespace TestProj;\n\npublic class Order\n{\n    public int Sum(int a)\n    {\n        var total = a;\n        total += 1;\n        return total;\n    }\n}\n";
        SetSource(source, "Order.cs");
        var result = await _refactoringEngine.AnalyzeDataFlowAsync("Order.cs", "Sum");
        Assert.That(result.MethodName, Is.EqualTo("Sum"));
        Assert.That(result.WrittenInside, Does.Contain("total"));
        Assert.That(result.ReadInside, Does.Contain("total"));
        Assert.That(result.WrittenInside, Does.Not.Contain("a"));
    }

    // --- FormatDocumentPreview ---
    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task FormatDocumentPreview_ValidFile_ReturnsPreviewResult()
    {
        SetSource("namespace TestProj;\n\npublic class Order{public int X(){return 1;}}\n", "Order.cs");
        var result = await _refactoringEngine.FormatDocumentPreviewAsync("Order.cs");
        Assert.That(result.Changed, Is.True);
        Assert.That(result.TotalHunks, Is.GreaterThan(0));
        Assert.That(result.Hunks, Has.Count.EqualTo(result.TotalHunks));
    }

    // --- ConvertToNullCoalescing ---
    [Test]
    [Category("LogicSimplificationEngine")] // sentinel:auto-category
    public async Task ConvertToNullCoalescing_ValidFile_ReturnsString()
    {
        const string src = @"namespace TestProj; public class C { public string Get(string s) { if (s == null) s = ""default""; return s; } }";
        SetSource(src, "C.cs");
        var result = await _logicOptimizationEngine.ConvertToNullCoalescingAsync("C.cs");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("??="));
    }

    [Test]
    [Category("LogicSimplificationEngine")] // sentinel:auto-category
    public async Task ConvertToNullCoalescing_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _logicOptimizationEngine.ConvertToNullCoalescingAsync("NonExistent.cs"));
        // DEFERRED (accepted 2026-10-22, finding #24): engines return the text "// Document not found." as a result string instead of throwing a typed not-found exception; it is emitted at ~36 engine sites and is migrated with the throw-migration work.
        // Left as-is on purpose until scheduled; do not re-raise in reviews.
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- ConvertToSwitch ---
    [Test]
    [Category("LogicSimplificationEngine")] // sentinel:auto-category
    public async Task ConvertToSwitch_FileWithIfElseChain_ReturnsString()
    {
        const string source = @"namespace TestProj; public class C { public string Get(int x) { if (x == 1) return ""a""; else if (x == 2) return ""b""; return ""c""; } }";
        SetSource(source, "Order.cs");
        var result = await _logicOptimizationEngine.ConvertToSwitchAsync("Order.cs");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.NoCandidatesFound));
        Assert.That(result.UpdatedText, Is.EqualTo(source));
        
    }

    [Test]
    [Category("LogicSimplificationEngine")] // sentinel:auto-category
    public async Task ConvertToSwitch_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _logicOptimizationEngine.ConvertToSwitchAsync("NonExistent.cs"));
        // DEFERRED (accepted 2026-10-22, finding #24): engines return the text "// Document not found." as a result string instead of throwing a typed not-found exception; it is emitted at ~36 engine sites and is migrated with the throw-migration work.
        // Left as-is on purpose until scheduled; do not re-raise in reviews.
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- ConvertToPattern ---
    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task ConvertToPattern_ValidFile_ReturnsString()
    {
        const string source = @"namespace TestProj; public class C { public bool Check(object o) { var s = o as string; return s != null && s.Length > 0; } }";
        SetSource(source, "Order.cs");
        var result = await _modernizationEngine.ConvertToPatternAsync("Order.cs");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Common.EditApplication.EditOutcome.NoCandidatesFound));
        Assert.That(result.UpdatedText, Is.EqualTo(source));
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task ConvertToPattern_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _modernizationEngine.ConvertToPatternAsync("NonExistent.cs"));
        // DEFERRED (accepted 2026-10-22, finding #24): engines return the text "// Document not found." as a result string instead of throwing a typed not-found exception; it is emitted at ~36 engine sites and is migrated with the throw-migration work.
        // Left as-is on purpose until scheduled; do not re-raise in reviews.
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }
}