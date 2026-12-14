using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Engines.Basic;

// The ambiguity message for overloads/constructors is the shared fact sentence; each candidate row carries the values that
// select it (the retry call is rendered from them at the tool boundary).
[TestFixture]
public class OverloadAmbiguityHintTests
{
    private const string Path = "C:\\x\\C.cs";

    private const string TwoOverloads =
        "public class C\n" +
        "{\n" +
        "    public void Foo(int x)\n" +
        "    {\n" +
        "    }\n" +
        "\n" +
        "    public void Foo(string s)\n" +
        "    {\n" +
        "    }\n" +
        "}\n";

    private static ToolAmbiguousMatchException Ambiguity(string source, string name, string operation)
    {
        var text = SourceText.From(source);
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        // Same narrowing as ReplaceMemberAsync/RemoveMemberAsync: a constructor's name is also its class's name, so type kinds are dropped.
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, text, name)
            .Where(c => c.Kind is not (CandidateKind.Class or CandidateKind.Interface or CandidateKind.Struct or CandidateKind.Record or CandidateKind.Enum or CandidateKind.EnumMember))
            .ToList();
        return Assert.Throws<ToolAmbiguousMatchException>(() => SyntaxTargetResolver.ResolveBySnippetOrThrow(
            candidates, text, contextSnippet: null, lineBefore: null, lineAfter: null,
            (c, m, mode) => SyntaxTargetMessages.BuildOverloadHintForCandidates(c, m, mode, text, Path, operation, name), filePath: Path))!;
    }

    [Test]
    public void PlainOverloads_EachRowOffersItsSignatureAndDeclarationLine()
    {
        var error = Ambiguity(TwoOverloads, "Foo", "replace");

        Assert.That(error.Message, Is.EqualTo(SyntaxTargetResolver.AmbiguityMessage("Foo", 2)));
        Assert.That(error.Candidates![0].Selections!.Select(s => s.Name), Has.Some.EqualTo("Foo(int)"));
        Assert.That(error.Candidates[0].Selections!.Select(s => s.ContextSnippet), Has.Some.EqualTo("public void Foo(int x)"));
    }

    [Test]
    public void TheNamedContextSnippet_SelectsExactlyOneOverload()
    {
        var text = SourceText.From(TwoOverloads);
        var root = CSharpSyntaxTree.ParseText(TwoOverloads).GetRoot();
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, text, "Foo");

        var picked = SyntaxTargetResolver.ResolveBySnippetOrThrow(
            candidates, text, "public void Foo(int x)", null, null, SyntaxTargetResolver.BuildHintForCandidates);

        Assert.That(picked, Is.Not.Null);
        Assert.That(picked!.StartLine, Is.EqualTo(3));
    }

    // Reproduction: a snippet that spans two candidates (previous overload's closing brace plus the next signature) must be refused as ambiguous.
    // Expected to FAIL against current code: the resolver matches on the first non-blank character only and silently picks Foo(int).
    [Test]
    public void SnippetStartingWithThePreviousOverloadsClosingBrace_IsRefusedAsAmbiguous()
    {
        var text = SourceText.From(TwoOverloads);
        var root = CSharpSyntaxTree.ParseText(TwoOverloads).GetRoot();
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, text, "Foo");

        Assert.Throws<ToolAmbiguousMatchException>(() => SyntaxTargetResolver.ResolveBySnippetOrThrow(
            candidates, text, "    }\n\n    public void Foo(string s)", null, null, SyntaxTargetResolver.BuildHintForCandidates));
    }

    [Test]
    public void MultiLineSnippetInsideOneOverload_SelectsThatOverload()
    {
        var text = SourceText.From(TwoOverloads);
        var root = CSharpSyntaxTree.ParseText(TwoOverloads).GetRoot();
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, text, "Foo");

        var picked = SyntaxTargetResolver.ResolveBySnippetOrThrow(
            candidates, text, "public void Foo(string s)\n    {\n    }", null, null, SyntaxTargetResolver.BuildHintForCandidates);

        Assert.That(picked, Is.Not.Null);
        Assert.That(picked!.StartLine, Is.EqualTo(7));
    }

    [Test]
    public void Constructors_GetTheSameRows()
    {
        const string source =
            "public class C\n" +
            "{\n" +
            "    public C(int x)\n" +
            "    {\n" +
            "    }\n" +
            "\n" +
            "    public C(string s, int n)\n" +
            "    {\n" +
            "    }\n" +
            "}\n";

        var error = Ambiguity(source, "C", "replace");

        Assert.That(error.Candidates![0].Selections!.Select(s => s.ContextSnippet), Has.Some.EqualTo("public C(int x)"));
    }

    [Test]
    public void SameNameInDifferentTypes_RowsOfferTheContainer()
    {
        const string source =
            "public class A\n{\n    public void Foo(int x)\n    {\n    }\n}\n\n" +
            "public class B\n{\n    public void Foo(int x)\n    {\n    }\n}\n";

        var error = Ambiguity(source, "Foo", "replace");

        Assert.That(error.Candidates!.Select(c => c.Selections![0].ContainerName), Is.EqualTo(new[] { "A", "B" }));
    }

    [Test]
    public void NotFoundOutcome_KeepsThePlainHint()
    {
        var text = SourceText.From(TwoOverloads);
        var root = CSharpSyntaxTree.ParseText(TwoOverloads).GetRoot();
        var candidates = SyntaxTargetResolver.ResolveCandidates(root, text, "Foo");

        var hint = SyntaxTargetMessages.BuildOverloadHintForCandidates(candidates, [], "not found", text, Path, "replace", "Foo");

        Assert.That(hint, Is.EqualTo(SyntaxTargetResolver.BuildHintForCandidates(candidates, [], "not found")));
    }
}
