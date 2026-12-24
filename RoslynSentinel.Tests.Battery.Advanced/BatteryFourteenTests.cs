using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Advanced;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Battery.Advanced;
// ────────────────────────────────────────────────────────────────────────────
// Battery #14 -> AdvancedLogicEngine, AdvancedRefactoringEngine,
//               AdvancedStructuralEngine, AntiPatternEngine
// ────────────────────────────────────────────────────────────────────────────
[TestFixture]
[Category("LogicSimplificationEngine")] // sentinel:auto-category
public class AdvancedLogicEngineTests
{
    private FakeWorkspaceManager _mgr = null!;
    private LogicSimplificationEngine _engine = null!;
    [SetUp]
    public void SetUp()
    {
        _mgr = FakeWorkspaceManager.ReadWrite();
        _engine = TestEnginesAdvanced.LogicSimplificationEngine(_mgr);
    }

    [TearDown]
    public void TearDown()
    {
        _mgr?.Dispose();
    }
    [Test]
    public async Task ConvertIfToSwitchExpression_MissingFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class Other {}")]);
        _mgr.SetTestSolution(solution);
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await TestEnginesAdvanced.LogicSimplificationEngine(_mgr).ConvertIfToSwitchExpressionAsync("NoSuchFile.cs", "GetValue"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ExtensionToStatic_MethodWithThisParam_RemovesThisKeyword()
    {
        const string source = @"
namespace MyNs;
public static class MyExtensions
{
    public static string Shout(this string s) => s.ToUpperInvariant();
}";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Extensions.cs", source)]);
        _mgr.SetTestSolution(solution);
        var result = await TestEnginesAdvanced.LogicSimplificationEngine(_mgr).ExtensionToStaticAsync("Extensions.cs", "Shout");
        Assert.That(result.UpdatedText, Does.Not.Contain("this string"), "this keyword should be stripped from first parameter");
        Assert.That(result.UpdatedText, Does.Contain("Shout"), "method should still be present");
    }
}

[TestFixture]
[Category("SyntaxModernizationEngine")] // sentinel:auto-category
public class AdvancedRefactoringEngineTests
{
    private FakeWorkspaceManager _mgr = null!;
    private AdvancedRefactoringEngine _engine = null!;
    [SetUp]
    public void SetUp()
    {
        _mgr = FakeWorkspaceManager.ReadWrite();
        _engine = TestEnginesAdvanced.AdvancedRefactoringEngine(_mgr);
    }

    [TearDown]
    public void TearDown()
    {
        _mgr?.Dispose();
    }
    [Test]
    public async Task ReplaceStringConcat_UnknownFile_ThrowsFileNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class Other {}")]);
        _mgr.SetTestSolution(solution);
        await Assert.ThrowsAsync<NotFoundException>(async () => await TestToolsAdvanced.Create<SyntaxModernizationEngine>(_mgr).ReplaceStringConcatWithInterpolationAsync("NoSuchFile.cs"));
    }

    [Test]
    public async Task ReplaceStringConcat_WithPlusConcat_ConvertsToInterpolation()
    {
        const string source = @"
namespace MyNs;
public class Greeter
{
    public string Greet(string name) => ""Hello "" + name + ""!"";
}";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Greeter.cs", source)]);
        _mgr.SetTestSolution(solution);
        var result = await TestToolsAdvanced.Create<SyntaxModernizationEngine>(_mgr).ReplaceStringConcatWithInterpolationAsync("Greeter.cs");
        Assert.That(result.UpdatedText, Does.Contain("$\""), "result should use string interpolation syntax");
    }

    [Test]
    [Category("AdvancedRefactoringEngine")] // sentinel:auto-category
    public async Task OptimizeTaskWait_UnknownFile_ThrowsFileNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class Other {}")]);
        _mgr.SetTestSolution(solution);
        await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.OptimizeTaskWaitAsync("NoSuchFile.cs"));
    }
}

[TestFixture]
[Category("StructuralRefactoringEngine")] // sentinel:auto-category
public class AdvancedStructuralEngineTests
{
    private FakeWorkspaceManager _mgr = null!;
    private StructuralRefactoringEngine _engine = null!;
    [SetUp]
    public void SetUp()
    {
        _mgr = FakeWorkspaceManager.ReadWrite();
        _engine = TestEnginesAdvanced.StructuralRefactoringEngine(_mgr);
    }

    [TearDown]
    public void TearDown()
    {
        _mgr?.Dispose();
    }
    [Test]
    public async Task ConvertAbstractClassToInterface_MissingFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class Other {}")]);
        _mgr.SetTestSolution(solution);
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.ConvertAbstractClassToInterfaceAsync("NoSuchFile.cs", "MyBase"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ConvertAbstractClassToInterface_AbstractClass_GeneratesInterface()
    {
        const string source = @"
namespace MyNs;
public abstract class Animal
{
    public abstract void Speak();
}";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Animal.cs", source)]);
        _mgr.SetTestSolution(solution);
        var result = await _engine.ConvertAbstractClassToInterfaceAsync("Animal.cs", "Animal");
        Assert.That(result.UpdatedText, Does.Contain("interface IAnimal"), "abstract class should become an interface");
        Assert.That(result.UpdatedText, Does.Contain("Speak"), "interface should include the abstract method signature");
    }

    [Test]
    public async Task ReplaceConstructorWithFactory_ClassWithCtor_AddsFactoryMethod()
    {
        const string source = @"
namespace MyNs;
public class Widget
{
    private readonly int _id;
    public Widget(int id) { _id = id; }
}";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Widget.cs", source)]);
        _mgr.SetTestSolution(solution);
        var result = await _engine.ReplaceConstructorWithFactoryAsync("Widget.cs", "Widget");
        Assert.That(result.UpdatedText, Does.Contain("static"), "factory method should be static");
        Assert.That(result.UpdatedText, Does.Contain("Create"), "factory method should be named Create");
    }
}

[TestFixture]
[Category("AntiPatternEngine")] // sentinel:auto-category
public class AntiPatternEngineTests
{
    private FakeWorkspaceManager _mgr = null!;
    private AntiPatternEngine _engine = null!;
    [SetUp]
    public void SetUp()
    {
        _mgr = FakeWorkspaceManager.ReadWrite();
        _engine = TestEnginesAdvanced.AntiPatternEngine(_mgr);
    }

    [TearDown]
    public void TearDown()
    {
        _mgr?.Dispose();
    }
    [Test]
    public async Task DetectAntiPatterns_AsyncVoidMethod_ReturnsFindings()
    {
        const string source = @"
public class Handler
{
    public async void OnEvent() { await System.Threading.Tasks.Task.CompletedTask; }
}";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Handler.cs", source)]);
        _mgr.SetTestSolution(solution);
        var findings = await _engine.DetectAntiPatternsAsync(filePath: "Handler.cs", patternFilter: new[] { "AsyncVoidMethod" });
        Assert.That(findings, Is.Not.Empty, "async void method should be detected as an anti-pattern");
        Assert.That(findings.All(f => f.Pattern == "AsyncVoidMethod"), Is.True, "all findings should match the requested pattern");
    }

    [Test]
    public async Task DetectAntiPatterns_PatternFilter_LimitsResults()
    {
        const string source = @"
public class BigClass
{
    public async void BadHandler() { await System.Threading.Tasks.Task.CompletedTask; }
    public void Looper(System.Collections.Generic.List<string> list) 
    {
        string result = """";
        foreach (var s in list) result += s;
    }
}";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("BigClass.cs", source)]);
        _mgr.SetTestSolution(solution);
        // Only ask for StringConcatInLoop; async void should NOT appear
        var findings = await _engine.DetectAntiPatternsAsync(filePath: "BigClass.cs", patternFilter: new[] { "StringConcatInLoop" });
        Assert.That(findings.All(f => f.Pattern == "StringConcatInLoop"), Is.True, "pattern filter should exclude AsyncVoidMethod findings");
    }

    [Test]
    public async Task DetectAntiPatterns_UnknownFilePath_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class Other {}")]);
        _mgr.SetTestSolution(solution);
        await Assert.ThrowsAsync<NotFoundException>(() => _engine.DetectAntiPatternsAsync(filePath: "Ghost.cs"));
    }

    [Test]
    public async Task FindObsoleteCallers_UnknownProject_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class Other {}")]);
        _mgr.SetTestSolution(solution);
        await Assert.ThrowsAsync<NotFoundException>(() => _engine.FindObsoleteCallersAsync(projectName: "NoSuchProject"));
    }

    [Test]
    public async Task FindObsoleteCallers_UnknownFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class Other {}")]);
        _mgr.SetTestSolution(solution);
        await Assert.ThrowsAsync<NotFoundException>(() => _engine.FindObsoleteCallersAsync(filePath: "DoesNotExist.cs"));
    }

    [Test]
    public async Task FindObsoleteCallers_EmptyFilePath_ReturnsCallers()
    {
        var source = "public class Target { [System.Obsolete(\"x\")] public static void Old() {} public static void Caller() { Old(); } }";
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Target.cs", source)]);
        _mgr.SetTestSolution(solution);
        var results = await _engine.FindObsoleteCallersAsync(filePath: "");
        Assert.That(results, Is.Not.Empty);
    }
}