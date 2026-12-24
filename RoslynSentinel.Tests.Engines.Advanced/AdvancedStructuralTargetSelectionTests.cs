using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

#pragma warning disable CS8618

namespace RoslynSentinel.Tests.Engines.Advanced;

/// <summary>
/// <c>StructuralRefactoringEngine</c> operations refuse a target they would otherwise guess (first constructor, first
/// anonymous object, nearest expression), and MoveTypeToOuterScope finds every nested type kind.
/// </summary>
[TestFixture]
[Category("StructuralRefactoringEngine")]
public class AdvancedStructuralTargetSelectionTests
{
    private FakeWorkspaceManager _workspaceManager;
    private StructuralRefactoringEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source) =>
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("C.cs", source)]));

    private const string TwoConstructors = "public class C\n{\n    static C() { }\n    public C() { }\n    public C(int x) { }\n}\n";

    [Test]
    public async Task ReplaceConstructorWithFactory_SeveralInstanceConstructors_IsAmbiguous()
    {
        SetSource(TwoConstructors);
        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () => await _engine.ReplaceConstructorWithFactoryAsync("C.cs", "C"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ReplaceConstructorWithFactory_ContextSnippet_PicksThatConstructor()
    {
        SetSource(TwoConstructors);
        var result = await _engine.ReplaceConstructorWithFactoryAsync("C.cs", "C", "public C(int x)");
        Assert.That(result.UpdatedText, Does.Contain("private C(int x)").And.Contain("public C()"));
    }

    [Test]
    public async Task ReplaceConstructorWithFactory_StaticConstructorFirst_IsSkipped()
    {
        SetSource("public class C\n{\n    static C() { }\n    public C(int x) { }\n}\n");
        var result = await _engine.ReplaceConstructorWithFactoryAsync("C.cs", "C");
        Assert.That(result.UpdatedText, Does.Contain("private C(int x)").And.Contain("static C()"));
    }

    [Test]
    public async Task ReplaceConstructorWithFactory_OnlyStaticConstructor_IsNotFound()
    {
        SetSource("public class C\n{\n    static C() { }\n}\n");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.ReplaceConstructorWithFactoryAsync("C.cs", "C"));
        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Constructor));
    }

    [Test]
    public async Task ConvertAnonymousToNamed_SeveralAnonymousObjects_IsAmbiguous()
    {
        SetSource("public class C\n{\n    public void M()\n    {\n        var a = new { Id = 1 };\n        var b = new { Name = 2 };\n    }\n}\n");
        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () => await _engine.ConvertAnonymousToNamedAsync("C.cs", "Item"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
    }

    private const string Expressions = "public class C\n{\n    public int M(int a, int b)\n    {\n        return a * 2 + b;\n    }\n}\n";

    [TestCase("a * 2 +")]
    [TestCase("2 + b")]
    public async Task Introduce_PartialSnippet_IsRefused(string snippet)
    {
        SetSource(Expressions);
        var variable = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _engine.IntroduceVariableAsync("C.cs", snippet, "v"));
        var parameter = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _engine.IntroduceParameterAsync("C.cs", snippet, "p"));
        var field = await Assert.ThrowsAsync<InvalidArgumentException>(async () => await _engine.IntroduceFieldAsync("C.cs", snippet, "_f"));
        Assert.That(new[] { variable!.ErrorCode, parameter!.ErrorCode, field!.ErrorCode }, Is.All.EqualTo(FailureCode.InvalidArgument));
    }

    [TestCase("a * 2 + b")]
    [TestCase("  a * 2 + b  ")]
    [TestCase("a * 2 + b;")]
    public async Task Introduce_WholeExpressionSnippet_ExtractsAllOfIt(string snippet)
    {
        SetSource(Expressions);
        var variable = await _engine.IntroduceVariableAsync("C.cs", snippet, "v");
        var parameter = await _engine.IntroduceParameterAsync("C.cs", snippet, "p");
        var field = await _engine.IntroduceFieldAsync("C.cs", snippet, "_f");
        Assert.That(variable.UpdatedText, Does.Contain("var v = a * 2 + b;"));
        Assert.That(parameter.UpdatedText, Does.Contain("return p;"));
        Assert.That(field.UpdatedText, Does.Contain("return _f;"));
    }

    [TestCase("public enum Kind { A }", "Kind")]
    [TestCase("public delegate void Changed(int x);", "Changed")]
    [TestCase("public record struct Pair(int X);", "Pair")]
    public async Task MoveTypeToOuterScope_NestedNonClassType_IsMoved(string declaration, string name)
    {
        SetSource("public class Outer\n{\n    " + declaration + "\n}\n");
        var result = await _engine.MoveTypeToOuterScopeAsync("C.cs", name);
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        var root = await Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(result.UpdatedText).GetRootAsync();
        var members = ((Microsoft.CodeAnalysis.CSharp.Syntax.CompilationUnitSyntax)root).Members;
        Assert.That(members, Has.Count.EqualTo(2));
        Assert.That(members[1].ToString(), Is.EqualTo(declaration));
    }
}
