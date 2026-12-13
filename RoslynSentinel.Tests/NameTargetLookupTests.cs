using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests;

public class NameTargetLookupTests
{
    [Test]
    public void RequireSingle_EmptyList_ReturnsNull()
    {
        var matches = new System.Collections.Generic.List<MethodDeclarationSyntax>();

        Assert.That(NameTargetLookup.RequireSingle(matches, "Method", "M"), Is.Null);
    }

    [Test]
    public void RequireSingle_SingleMatch_ReturnsIt()
    {
        var tree = CSharpSyntaxTree.ParseText("class C { void M() { } }");
        var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();

        var result = NameTargetLookup.RequireSingle(methods, "Method", "M");

        Assert.That(result, Is.SameAs(methods[0]));
    }

    [Test]
    public void RequireSingle_TwoOverloads_ThrowsNamingBothLines()
    {
        var tree = CSharpSyntaxTree.ParseText("class C\n{\n    void M() { }\n    void M(int x) { }\n}");
        var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();

        var ex = Assert.Throws<ToolAmbiguousMatchException>(() => NameTargetLookup.RequireSingle(methods, "Method", "M"));

        Assert.That(ex!.Message, Is.EqualTo("Method " + SyntaxTargetResolver.AmbiguityMessage("M", 2)));
        Assert.That(ex.Candidates!.Select(c => c.Line), Is.EqualTo(new[] { 3, 4 }));
    }

    [Test]
    public void RequireSingle_InterfaceMethodPlusOneImplementation_IsAmbiguousWithBothContainers()
    {
        var tree = CSharpSyntaxTree.ParseText("interface I { void M(); }\nclass C : I { public void M() { } }");
        var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();

        var ex = Assert.Throws<ToolAmbiguousMatchException>(() => NameTargetLookup.RequireSingle(methods, "Method", "M"));

        Assert.That(ex!.Candidates, Is.Not.Null);
        Assert.That(ex.Candidates!.Select(c => c.ContainingType), Is.EquivalentTo(new[] { "I", "C" }));
    }

    [Test]
    public void RequireSingle_TwoOverloadsPlusInterfaceDeclaration_Throws()
    {
        var tree = CSharpSyntaxTree.ParseText("interface I { void M(); }\nclass C\n{\n    void M() { }\n    void M(int x) { }\n}");
        var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();

        Assert.Throws<ToolAmbiguousMatchException>(() => NameTargetLookup.RequireSingle(methods, "Method", "M"));
    }

    [Test]
    public void RequireSingle_SameSourceSamePath_CollapsesCopiesToOne()
    {
        var first = CSharpSyntaxTree.ParseText("class C { void M() { } }", path: "C.cs");
        var second = CSharpSyntaxTree.ParseText("class C { void M() { } }", path: "C.cs");
        var methods = new System.Collections.Generic.List<MethodDeclarationSyntax>
        {
            first.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(),
            second.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(),
        };

        var result = NameTargetLookup.RequireSingle(methods, "Method", "M");

        Assert.That(result, Is.SameAs(methods[0]));
    }

    [Test]
    public void RequireSingle_SameSourceDifferentPaths_StillThrows()
    {
        var first = CSharpSyntaxTree.ParseText("class C { void M() { } }", path: "A.cs");
        var second = CSharpSyntaxTree.ParseText("class C { void M() { } }", path: "B.cs");
        var methods = new System.Collections.Generic.List<MethodDeclarationSyntax>
        {
            first.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(),
            second.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(),
        };

        Assert.Throws<ToolAmbiguousMatchException>(() => NameTargetLookup.RequireSingle(methods, "Method", "M"));
    }

    [Test]
    public void RequireSingle_PartialDeclarationsOfOneClass_CollapseToOne()
    {
        var tree = CSharpSyntaxTree.ParseText("partial class Source {}\npartial class Source {}");
        var types = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().ToList();

        var result = NameTargetLookup.RequireSingle(types, "Type", "Source");

        Assert.That(result, Is.Not.Null);
    }

    [Test]
    public void RequireSingle_PartialClassesInDifferentNamespaces_StillThrow()
    {
        var tree = CSharpSyntaxTree.ParseText("namespace A { partial class Svc {} }\nnamespace B { partial class Svc {} }");
        var types = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().ToList();

        Assert.Throws<ToolAmbiguousMatchException>(() => NameTargetLookup.RequireSingle(types, "Type", "Svc"));
    }
}
