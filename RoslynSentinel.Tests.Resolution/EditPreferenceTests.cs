using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Resolution;

// plan_resolver_foundation Step 13 (D10, D15): the modifier, attribute and signature edits no longer prefer the
// implementation over an interface member, and the attribute edits no longer prefer a type over its own constructor;
// both are ambiguous until a contextSnippet selects one. Asserts exception type, typed candidate fields, batch error
// codes and the edited node via parsed syntax, never message text.
[TestFixture]
public sealed class EditPreferenceTests
{
    private const string InterfaceAndImplementation = """
        namespace N;

        public interface IFoo
        {
            void M();
        }

        public class Foo : IFoo
        {
            public void M() { }
        }
        """;

    private const string TypeAndConstructor = """
        using System;

        namespace N;

        [Obsolete("old")]
        public class Foo
        {
            [Obsolete("old")]
            public Foo(int x) { }
        }
        """;

    private IWorkspaceManager _workspaceManager = null!;
    private AttributeEditEngine _attributeEditEngine = null!;
    private ModifierEditEngine _modifierEditEngine = null!;
    private SignatureEditEngine _signatureEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _attributeEditEngine = Support.Basic.TestTools.Create<AttributeEditEngine>(_workspaceManager);
        _modifierEditEngine = Support.Basic.TestTools.Create<ModifierEditEngine>(_workspaceManager);
        _signatureEngine = Support.Basic.TestEngines.SignatureEditEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static SyntaxNode Root(string text) => CSharpSyntaxTree.ParseText(text).GetRoot();

    [Test]
    public async Task AddModifier_InterfaceAndImplementation_IsAmbiguous()
    {
        SetSource(InterfaceAndImplementation);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
            await _modifierEditEngine.AddModifierAsync("Test.cs", "M", "virtual"));

        Assert.That(ex!.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates!.Select(c => c.ContainingType), Is.EquivalentTo(new[] { "IFoo", "Foo" }));
    }

    [Test]
    public async Task AddMethodParameter_SnippetPicksTheImplementation()
    {
        SetSource(InterfaceAndImplementation);

        var result = await _signatureEngine.AddMethodParameterAsync("Test.cs", "M", "x", "int", contextSnippet: "public void M() { }");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        var root = Root(result.UpdatedText);
        var implementation = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single().Members.OfType<MethodDeclarationSyntax>().Single();
        var declaration = root.DescendantNodes().OfType<InterfaceDeclarationSyntax>().Single().Members.OfType<MethodDeclarationSyntax>().Single();
        Assert.That(implementation.ParameterList.Parameters, Has.Count.EqualTo(1));
        Assert.That(declaration.ParameterList.Parameters, Is.Empty);
    }

    [Test]
    public async Task AddAttribute_TypeAndOwnConstructor_IsAmbiguousWithBoth()
    {
        SetSource(TypeAndConstructor);

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(async () =>
            await _attributeEditEngine.AddAttributeAsync("Test.cs", "Foo", "Serializable"));

        Assert.That(ex!.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates, Has.Count.EqualTo(2));
        Assert.That(ex.Candidates!.Select(c => c.Kind).Distinct().Count(), Is.EqualTo(2));
        Assert.That(ex.Candidates!.Count(c => c.IsTopLevel), Is.EqualTo(1), "The type is one candidate.");
        Assert.That(ex.Candidates!.Count(c => c.ContainingType == "Foo"), Is.EqualTo(1), "The constructor is the other.");
    }

    [Test]
    public async Task ReplaceAttribute_SnippetOnConstructor_EditsTheConstructor()
    {
        SetSource(TypeAndConstructor);

        var result = await _attributeEditEngine.ReplaceAttributeAsync("Test.cs", "Foo", "Obsolete", "Obsolete(\"new\")", contextSnippet: "public Foo(int x)");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        var root = Root(result.UpdatedText);
        var constructor = root.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single();
        var type = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
        Assert.That(constructor.AttributeLists.SelectMany(l => l.Attributes).Single().ArgumentList!.Arguments.Single().ToString(), Is.EqualTo("\"new\""));
        Assert.That(type.AttributeLists.SelectMany(l => l.Attributes).Single().ArgumentList!.Arguments.Single().ToString(), Is.EqualTo("\"old\""));
    }

    [Test]
    public async Task AttributeBatch_TypeAndOwnConstructor_ReportsAmbiguousItem()
    {
        SetSource(TypeAndConstructor);

        var ex = await Assert.ThrowsAsync<BatchEditException>(async () =>
            await _attributeEditEngine.ApplyAttributeBatchAsync(
                "Test.cs",
                [new(0, "Foo", "Serializable", AttributeModifyAction.add)]));

        Assert.That(ex!.Failures, Has.Count.EqualTo(1));
        Assert.That(ex.Failures[0].ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Failures[0].Index, Is.EqualTo(0));
    }
}
