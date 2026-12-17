using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common.WorkspaceManagement;

#pragma warning disable CS8618
using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

// ExtractMethodSafeAsync when the file holds two same-named types: the new method must join the type that holds the selection.
[TestFixture]
[Category("MsToolAugmentEngine")]
public class ExtractMethodSameNamedTypeTests
{
    private IWorkspaceManager _workspaceManager;
    private MsToolAugmentEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private static CompilationUnitSyntax Parse(string content) =>
        CSharpSyntaxTree.ParseText(content).GetCompilationUnitRoot();

    private static TypeDeclarationSyntax GenericBox(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(t => t.Identifier.ValueText == "Box" && t.TypeParameterList is not null);

    private static TypeDeclarationSyntax PlainBox(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(t => t.Identifier.ValueText == "Box" && t.TypeParameterList is null);

    private static bool DeclaresMethod(TypeDeclarationSyntax type, string name) =>
        type.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.ValueText == name);

    [Test]
    public async Task ExtractMethod_SelectionInSecondOfTwoSameNamedTypes_AddsMethodToThatType()
    {
        const string source = """
            using System;
            public class Box
            {
                public void First() { int a = 1; Console.WriteLine(a); }
            }
            public class Box<T>
            {
                public void Second()
                {
                    int n = 2;
                    Console.WriteLine(n);
                }
            }
            """;
        SetSource(source, "Sample.cs");

        var result = await _engine.ExtractMethodSafeAsync("Sample.cs", "Step", "Console.WriteLine(n);");

        Assert.That(result.IsError, Is.False, result.Error);
        var root = Parse(result.UpdatedContent!);
        Assert.That(DeclaresMethod(GenericBox(root), "Step"), Is.True,
            "new method must be added to the second type");
        Assert.That(DeclaresMethod(PlainBox(root), "Step"), Is.False,
            "new method must not be added to the first type");
    }
}
