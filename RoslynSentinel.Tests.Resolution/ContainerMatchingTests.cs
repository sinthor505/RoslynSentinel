using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Resolution;

// The exact container matcher (plan_resolver_foundation Step 8): a request must equal the tail of the
// declaration's namespace-then-enclosing-type chain, ordinally. Asserts booleans and candidate identity only.
[TestFixture]
public sealed class ContainerMatchingTests
{
    private const string Nested = """
        namespace Ns;

        public class Outer
        {
            public class Inner
            {
                public void Run() { }
            }
        }
        """;

    private static SyntaxNode Parse(string source) => CSharpSyntaxTree.ParseText(source).GetRoot();

    private static MethodDeclarationSyntax Method(string source, string name) =>
        Parse(source).DescendantNodes().OfType<MethodDeclarationSyntax>().First(m => m.Identifier.Text == name);

    private static List<SyntaxNodeCandidate> Candidates(string source, string name)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        return SyntaxTargetResolver.ResolveCandidates(tree.GetRoot(), SourceText.From(source), name);
    }

    [Test]
    public void WrongQualifier_DoesNotMatch()
    {
        var run = Method(Nested, "Run");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Wrong.Inner"), Is.False);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Other.Outer.Inner"), Is.False);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Ns.Wrong.Inner"), Is.False);
        }
    }

    [Test]
    public void WrongCase_DoesNotMatch()
    {
        var run = Method(Nested, "Run");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "inner"), Is.False);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "outer.Inner"), Is.False);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "ns.Outer.Inner"), Is.False);
        }
    }

    [Test]
    public void PartialSuffix_Matches()
    {
        var run = Method(Nested, "Run");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Inner"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Outer.Inner"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Ns.Outer.Inner"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "global::Ns.Outer.Inner"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(run, "Outer"), Is.False, "a member needs its declaring type");
        }
    }

    [Test]
    public void Namespace_MatchesTypeTargetOnly()
    {
        const string source = "namespace Ns;\npublic class Box\n{\n    public int Get() => 1;\n}\n";
        var box = Parse(source).DescendantNodes().OfType<ClassDeclarationSyntax>().First();
        var get = Method(source, "Get");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SyntaxTargetResolver.ContainerMatches(box, "Ns"), Is.True, "a type target accepts its namespace");
            Assert.That(SyntaxTargetResolver.ContainerMatches(get, "Ns"), Is.False, "a member needs its declaring type");
            Assert.That(SyntaxTargetResolver.ContainerMatches(get, "Ns.Box"), Is.True);
        }
    }

    [Test]
    public void LocalFunction_MatchesEnclosingMember()
    {
        const string source = "namespace Ns;\npublic class Svc\n{\n    public void Host()\n    {\n        void Work() { }\n        Work();\n    }\n}\n";
        var local = Parse(source).DescendantNodes().OfType<LocalFunctionStatementSyntax>().Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(SyntaxTargetResolver.ContainerMatches(local, "Svc"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(local, "Host"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(local, "Svc.Host"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(local, "Ns.Svc.Host"), Is.True);
            Assert.That(SyntaxTargetResolver.ContainerMatches(local, "Other.Host"), Is.False);
            Assert.That(SyntaxTargetResolver.ContainerMatches(local, "host"), Is.False);
        }
    }

    [Test]
    public void SymbolOverload_AgreesWithNodeOverload()
    {
        const string source = """
            namespace Ns;

            public class Outer
            {
                public class Inner
                {
                    public void Run()
                    {
                        void Work() { }
                        Work();
                    }
                }
            }

            public class Box
            {
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create(
            "ContainerMatchingProbe", [tree], [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)]);
        var model = compilation.GetSemanticModel(tree);
        var root = tree.GetRoot();
        var requests = new[] { "Inner", "Outer.Inner", "Ns.Outer.Inner", "Wrong.Inner", "inner", "Ns", "Run", "Inner.Run", "Outer", "Inner.", "" };
        var declarations = root.DescendantNodes()
            .Where(n => n is MethodDeclarationSyntax or LocalFunctionStatementSyntax or ClassDeclarationSyntax)
            .ToList();

        Assert.That(declarations, Has.Count.EqualTo(5));
        foreach (var declaration in declarations)
        {
            var symbol = model.GetDeclaredSymbol(declaration)!;
            foreach (var request in requests)
            {
                Assert.That(
                    SyntaxTargetResolver.ContainerMatches(symbol, request),
                    Is.EqualTo(SyntaxTargetResolver.ContainerMatches(declaration, request)),
                    $"{symbol.Name} against '{request}'");
            }
        }
    }

    [Test]
    public void KeepingNamedType_PreferType_KeepsTheTypeTheContainerNames()
    {
        var candidates = Candidates("namespace Ns;\npublic class Box\n{\n    public Box() { }\n}\n", "Box");

        var preferType = SyntaxTargetResolver.FilterByContainerKeepingNamedType(candidates, "Box", preferType: true);
        var strictOnly = SyntaxTargetResolver.FilterByContainerKeepingNamedType(candidates, "Box", preferType: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(preferType.Select(c => c.Kind), Is.EquivalentTo(new[] { CandidateKind.Constructor, CandidateKind.Class }));
            Assert.That(strictOnly.Select(c => c.Kind), Is.EqualTo(new[] { CandidateKind.Constructor }));
        }
    }

    [Test]
    public void KeepingNamedType_NothingElseMatches_KeepsTheNamedType()
    {
        var candidates = Candidates("namespace Ns;\npublic class Plain\n{\n}\n", "Plain");

        var preferType = SyntaxTargetResolver.FilterByContainerKeepingNamedType(candidates, "Plain", preferType: true);
        var strictOnly = SyntaxTargetResolver.FilterByContainerKeepingNamedType(candidates, "Plain", preferType: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(preferType.Select(c => c.Kind), Is.EqualTo(new[] { CandidateKind.Class }));
            Assert.That(strictOnly.Select(c => c.Kind), Is.EqualTo(new[] { CandidateKind.Class }));
        }
    }

    [Test]
    public void KeepingNamedType_TypeInNamespaceOfItsOwnName_IsListedOnce()
    {
        var candidates = Candidates("namespace Box\n{\n    public class Box\n    {\n    }\n}\n", "Box");

        var result = SyntaxTargetResolver.FilterByContainerKeepingNamedType(candidates, "Box", preferType: true);

        Assert.That(result, Has.Count.EqualTo(1));
    }

    [Test]
    public void KeepingNamedType_BlankContainer_ReturnsTheInput()
    {
        var candidates = Candidates("namespace Ns;\npublic class Plain\n{\n}\n", "Plain");

        Assert.That(SyntaxTargetResolver.FilterByContainerKeepingNamedType(candidates, null, preferType: true), Is.SameAs(candidates));
        Assert.That(SyntaxTargetResolver.FilterByContainerKeepingNamedType(candidates, "  ", preferType: false), Is.SameAs(candidates));
    }
}
