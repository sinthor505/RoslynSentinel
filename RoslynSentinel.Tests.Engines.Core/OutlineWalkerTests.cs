using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Engines.Core.SnippetMatching;

namespace RoslynSentinel.Tests.Engines.Core;

/// <summary>Pins the shared outline walk's overload signatures and context snippets (plan Step 9a, T3-T6).</summary>
[TestFixture]
[Category("OutlineWalker")]
public class OutlineWalkerTests
{
    private const string SignatureSource = """
public class Overloads
{
    public void Add(ref int a, params string[] rest) { }
    public void Add(int a) { }
    public void Map<T>(List<T> items, out T first) { first = default!; }
    public void Map(int x) { }
}

public static class StringExtensions
{
    public static void Ext(this string s) { }
    public static void Ext(this string s, int n) { }
}
""";

    private const string NonOverloadSource = """
public class Fixture
{
    public Fixture() { }
    public Fixture(int a) { }
    public int Count { get; set; }
    public int Cap;
    public void Solo(int a) { }
    public void Add(int a) { }
    public void Add(string b) { }
}

public class Other
{
    public void Add(int a) { }
}
""";

    private const string WrappedSource = """
public class Wrapped
{
    public void Add(int first,
        string second)
    {
    }

    public void Add(int first)
    {
    }

    public void Process(
        int a)
    {
    }

    public void Process(
        string b)
    {
    }
}
""";

    private static (SourceText Text, SyntaxNode Root, List<OutlineDeclaration> Rows) Extract(string source)
    {
        var text = SourceText.From(source);
        var root = CSharpSyntaxTree.ParseText(text).GetRoot();
        return (text, root, OutlineWalker.ExtractDeclarations(root));
    }

    [Test]
    public void Signature_TypesOnly_KeepsModifiersAndGenericArity()
    {
        var (_, _, rows) = Extract(SignatureSource);

        var signatures = rows.Where(r => r.Item.Signature is not null).Select(r => r.Item.Signature).ToList();
        Assert.That(signatures, Is.EquivalentTo(new[]
        {
            "Add(ref int, params string[])",
            "Add(int)",
            "Map<T>(List<T>, out T)",
            "Map(int)",
            "Ext(this string)",
            "Ext(this string, int)",
        }));
    }

    [Test]
    public void Signature_OnlyOnOverloadedMethodsAndConstructors()
    {
        var (_, _, rows) = Extract(NonOverloadSource);

        // Overloads: Fixture.Add x2 and the two Fixture constructors. Other.Add shares the name but is not overloaded.
        var overloads = rows.Where(r => r.Item.Container == "Fixture" && r.Item.Name is ("Add" or "Fixture")).ToList();
        Assert.That(overloads, Has.Count.EqualTo(4));
        Assert.That(overloads.All(r => r.Item.Signature is not null), Is.True, "every overload has a signature");
        Assert.That(overloads.Select(r => r.Item.Signature).Distinct().Count(), Is.EqualTo(4), "signatures are distinct within the type");

        // Non-overloaded: property, field, Solo method, Other.Add, and every type row.
        var notOverloaded = rows.Where(r => (r.Item.Kind is OutlineKinds.Property or OutlineKinds.Field)
            || r.Item.Name == "Solo"
            || r.Item.Container == "Other"
            || OutlineKinds.IsTypeKind(r.Item.Kind)).ToList();
        Assert.That(notOverloaded, Has.Count.EqualTo(6));
        Assert.That(notOverloaded.Where(r => r.Item.Signature is not null).Select(r => r.Item.Name), Is.Empty);
    }

    [Test]
    public void ContextSnippet_IsUniqueDeclarationLine_WhenParametersWrap()
    {
        var (text, _, rows) = Extract(WrappedSource);

        var overloads = rows.Where(r => r.Item.Signature is not null).ToList();
        Assert.That(overloads, Has.Count.EqualTo(4));

        foreach (var row in overloads)
        {
            var snippet = row.Item.ContextSnippet;
            Assert.That(snippet, Is.Not.Null, row.Item.Signature);

            var result = SnippetLookup.Resolve(text, snippet!, null, null);
            Assert.That(result.Outcome, Is.EqualTo(SnippetMatchOutcome.Matched), $"{row.Item.Signature}: {snippet}");

            var match = result.Matches.Single();
            var matchLine = text.Lines.GetLineFromPosition(match.Start).LineNumber + 1;
            var declaration = (BaseMethodDeclarationSyntax)row.Node;
            var closeParenLine = text.Lines.GetLineFromPosition(declaration.ParameterList.CloseParenToken.SpanStart).LineNumber + 1;
            Assert.That(matchLine, Is.InRange(row.Item.StartLine, closeParenLine), $"{row.Item.Signature}: {snippet}");
        }
    }

    [Test]
    public void ContextSnippet_ResolvesToTheSameOverload_ThroughSnippetMatcher()
    {
        foreach (var source in new[] { SignatureSource, WrappedSource })
        {
            var (text, root, rows) = Extract(source);

            foreach (var row in rows.Where(r => r.Item.Signature is not null))
            {
                var candidates = SyntaxTargetResolver.ResolveCandidates(root, text, row.Item.Name, CancellationToken.None);
                var (candidate, warning) = SyntaxTargetResolver.ResolveBySnippetWithWarning(
                    candidates, text, row.Item.ContextSnippet, null, null, (_, _, _) => "");

                Assert.That(warning, Is.Null, row.Item.Signature);
                Assert.That(candidate, Is.Not.Null, row.Item.Signature);

                var candidateLine = text.Lines.GetLineFromPosition(candidate!.Node.SpanStart).LineNumber + 1;
                Assert.That(candidateLine, Is.EqualTo(row.Item.StartLine), row.Item.Signature);
            }
        }
    }

    [Test]
    public void Signature_OverloadedOperatorsIndexersAndConversions_GetSignatureAndSnippet()
    {
        const string source = """
public struct Money
{
    public static Money operator +(Money a, Money b) => a;
    public static Money operator +(Money a, int b) => a;
    public static Money operator -(Money a) => a;
    public static implicit operator Money(int v) => default;
    public static implicit operator Money(string v) => default;
    public int this[int i] => i;
    public int this[string key] => 0;
}
""";
        var (text, _, rows) = Extract(source);

        var signatures = rows.Where(r => r.Item.Signature is not null).Select(r => r.Item.Signature).ToList();
        Assert.That(signatures, Is.EquivalentTo(new[]
        {
            "operator +(Money, Money)",
            "operator +(Money, int)",
            "implicit operator Money(int)",
            "implicit operator Money(string)",
            "this[int]",
            "this[string]",
        }));

        // The lone unary minus is not overloaded and stays unannotated.
        Assert.That(rows.Single(r => r.Item.Name == "operator -").Item.Signature, Is.Null);

        foreach (var row in rows.Where(r => r.Item.Signature is not null))
        {
            Assert.That(row.Item.ContextSnippet, Is.Not.Null, row.Item.Signature);
            var result = SnippetLookup.Resolve(text, row.Item.ContextSnippet!, null, null);
            Assert.That(result.Outcome, Is.EqualTo(SnippetMatchOutcome.Matched), row.Item.Signature);
        }
    }
}
