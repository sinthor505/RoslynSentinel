using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Resolution;

// plan_resolver_write_residue Step 1: picks the symbol a call binds to, or the first candidate only when every candidate
// shares its containing type. In-memory compilations only (no workspace, no files on disk). Asserts symbol identity and null.
[TestFixture]
public sealed class CandidateSymbolPickTests
{
    private static (SemanticModel Model, SymbolInfo Info) BindLastCall(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: "Snippet.cs");
        var compilation = CSharpCompilation.Create(
            "Snippet",
            [tree],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = compilation.GetSemanticModel(tree);
        var call = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().Last();
        return (model, model.GetSymbolInfo(call));
    }

    [Test]
    public void CallBindingToOneMethod_ReturnsTheBoundSymbol()
    {
        var (_, info) = BindLastCall("""
            public static class Holder
            {
                static void Target(int x) { }
                public static void Caller() { Target(1); }
            }
            """);

        Assert.That(info.Symbol, Is.Not.Null);
        Assert.That(CandidateSymbolPick.FromSymbolInfo(info), Is.SameAs(info.Symbol));
    }

    [Test]
    public void UnknownName_ReturnsNull()
    {
        var (_, info) = BindLastCall("""
            public static class Holder
            {
                public static void Caller() { Missing(1); }
            }
            """);

        Assert.That(info.Symbol, Is.Null);
        Assert.That(info.CandidateSymbols.Length, Is.EqualTo(0));
        Assert.That(CandidateSymbolPick.FromSymbolInfo(info), Is.Null);
    }

    [Test]
    public void AmbiguousOverloadsOnOneType_ReturnsASymbolOfThatType()
    {
        var (model, info) = BindLastCall("""
            public static class Holder
            {
                static void M(string s) { }
                static void M(object[] a) { }
                public static void Caller() { M(null); }
            }
            """);

        Assert.That(info.Symbol, Is.Null);
        Assert.That(info.CandidateSymbols.Length, Is.EqualTo(2));
        var holder = model.GetDeclaredSymbol(model.SyntaxTree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single());
        var picked = CandidateSymbolPick.FromSymbolInfo(info);
        Assert.That(picked, Is.Not.Null);
        Assert.That(picked!.ContainingType, Is.SameAs(holder));
    }

    [Test]
    public void AmbiguousCandidatesAcrossTypes_ReturnsNull()
    {
        var (_, info) = BindLastCall("""
            using static A;
            using static B;

            public static class A { public static void Run(string s) { } }
            public static class B { public static void Run(string s) { } }
            public static class Caller
            {
                public static void Go() { Run(null); }
            }
            """);

        Assert.That(info.Symbol, Is.Null);
        Assert.That(info.CandidateSymbols.Length, Is.EqualTo(2));
        Assert.That(CandidateSymbolPick.FromSymbolInfo(info), Is.Null);
    }
}
