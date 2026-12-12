using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Resolution;

// plan_resolver_write_residue Step 10 (Q15, T11): a contextSnippet that lies inside a nested type picks the innermost
// containing type of the same kind; a snippet outside the nested type still picks the outer type. A type and its own
// constructor keep today's order. Asserts node identity only, never message text.
[TestFixture]
public sealed class NestedTypeSnippetTests
{
    // Generic outer so the nested type can share the simple name legally (CS0542 forbids a same-name nested type otherwise).
    private const string SameNameNested = """
        namespace N;

        public class Outer<T>
        {
            public int OuterField;

            public class Outer
            {
                int Marker;

                void Inner1() { }
            }

            void Outer2() { }
        }
        """;

    private const string SameNameNestedNode = """
        namespace N;

        public class Node<T>
        {
            public int OuterField;

            public class Node
            {
                public int NestedMarker;
            }
        }
        """;

    private const string TypeAndOwnConstructor = """
        namespace N;

        public class C
        {
            public C() { int x = 1; }
        }
        """;

    private static List<SyntaxNodeCandidate> TypeCandidates(SyntaxNode root, SourceText text, string name) =>
        SyntaxTargetResolver.ResolveCandidates(root, text, name)
            .Where(c => c.Kind is CandidateKind.Class or CandidateKind.Struct or CandidateKind.Interface or CandidateKind.Record or CandidateKind.Enum)
            .ToList();

    private static SyntaxNode? Pick(List<SyntaxNodeCandidate> candidates, SourceText text, string snippet) =>
        SyntaxTargetResolver.ResolveBySnippetWithWarning(candidates, text, snippet, null, null, (_, _, _) => "unused").Candidate?.Node;

    [Test]
    public void SnippetInsideNestedSameNameType_PicksTheNestedType()
    {
        var root = CSharpSyntaxTree.ParseText(SameNameNested).GetRoot();
        var text = SourceText.From(SameNameNested);

        var picked = Pick(TypeCandidates(root, text, "Outer"), text, "int Marker;");

        var nested = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Parent is ClassDeclarationSyntax);
        Assert.That(picked, Is.SameAs(nested));
    }

    [Test]
    public void SnippetOutsideNestedType_PicksTheOuterType()
    {
        var root = CSharpSyntaxTree.ParseText(SameNameNested).GetRoot();
        var text = SourceText.From(SameNameNested);

        var picked = Pick(TypeCandidates(root, text, "Outer"), text, "public int OuterField;");

        var outer = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Parent is BaseNamespaceDeclarationSyntax);
        Assert.That(picked, Is.SameAs(outer));
    }

    [Test]
    public void SnippetInsideNestedSameNameNode_PicksTheNestedNode()
    {
        var root = CSharpSyntaxTree.ParseText(SameNameNestedNode).GetRoot();
        var text = SourceText.From(SameNameNestedNode);

        var picked = Pick(TypeCandidates(root, text, "Node"), text, "public int NestedMarker;");

        var nested = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Parent is ClassDeclarationSyntax);
        Assert.That(picked, Is.SameAs(nested));
    }

    [Test]
    public void TypeAndOwnConstructorTie_KeepsTheTypeFirst()
    {
        var root = CSharpSyntaxTree.ParseText(TypeAndOwnConstructor).GetRoot();
        var text = SourceText.From(TypeAndOwnConstructor);
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, text, "C");

        Assert.That(candidates.Select(c => c.Kind), Is.EquivalentTo(new[] { CandidateKind.Class, CandidateKind.Constructor }));
        var picked = Pick(candidates, text, "int x = 1;");

        var type = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
        Assert.That(picked, Is.SameAs(type));
    }
}
