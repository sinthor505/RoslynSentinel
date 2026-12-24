using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// RemoveConstructorParameterAsync counts every constructor declaring the parameter before it refuses an unsupported shape (Q14). An
/// expression-bodied constructor is a constructor, so it is counted (two declaring constructors are ambiguous) and, when it is the only one
/// declaring the parameter, it is refused with the existing constructor-parameter refusal. A field declaring several names loses only the
/// declarator that the removed parameter feeds.
/// </summary>
[TestFixture]
public class RemoveConstructorParameterTargetTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private SignatureEditEngine _signatureEditEngine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _signatureEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestTools.Create<SignatureEditEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetFiles(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    [Category("MemberRefactoringEngine")] // sentinel:auto-category
    public async Task RemoveConstructorParameter_ExpressionBodiedFirstConstructorDeclaresIt_CountsEveryConstructorAndThrowsAmbiguous()
    {
        const string source = """
            public class Service
            {
                private readonly int _count;

                public Service(int count) => _count = count;

                public Service(int count, string label)
                {
                    _count = count;
                }
            }
            """;
        SetFiles(("Service.cs", source));
        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => _signatureEditEngine.RemoveConstructorParameterAsync("Service.cs", "Service", "count"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        Assert.That(ex.Candidates!.Count(), Is.EqualTo(2), "Both constructors declaring count are rows, the expression-bodied one included");
    }

    [Test]
    [Category("MemberRefactoringEngine")] // sentinel:auto-category
    public async Task RemoveConstructorParameter_OnlyDeclaringConstructorIsExpressionBodied_RefusesWithConstructorParameterNotFound()
    {
        const string source = """
            public class Service
            {
                private readonly int _count;

                public Service(int count) => _count = count;
            }
            """;
        SetFiles(("Service.cs", source));
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => _signatureEditEngine.RemoveConstructorParameterAsync("Service.cs", "Service", "count"));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("MemberRefactoringEngine")] // sentinel:auto-category
    public async Task RemoveConstructorParameter_FieldDeclaresTwoNames_RemovesOnlyTheFedDeclarator()
    {
        const string source = """
            public class Service
            {
                private int a, b;

                public Service(int a)
                {
                    this.a = a;
                }

                public int B => b;
            }
            """;
        SetFiles(("Service.cs", source));
        var result = await _signatureEditEngine.RemoveConstructorParameterAsync("Service.cs", "Service", "a");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        var root = CSharpSyntaxTree.ParseText(result.UpdatedText!).GetCompilationUnitRoot();
        var declaratorNames = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
            .SelectMany(field => field.Declaration.Variables)
            .Select(variable => variable.Identifier.Text)
            .ToList();
        Assert.That(declaratorNames, Is.EqualTo(new[] { "b" }), "Only the a declarator is removed; the b field stays declared");
        var constructorParameterCount = root.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
            .Sum(constructor => constructor.ParameterList.Parameters.Count);
        Assert.That(constructorParameterCount, Is.Zero, "The constructor no longer takes a");
    }
}
