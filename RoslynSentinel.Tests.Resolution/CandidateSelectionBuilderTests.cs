using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Resolution;

// plan_resolver_reads_and_ratchet Step 5: the selector values on candidate rows. Asserts the selections themselves.
[TestFixture]
public sealed class CandidateSelectionBuilderTests
{
    private static IReadOnlyList<AmbiguousCandidate> RowsFor(string name, params string[] lines)
    {
        var text = SourceText.From(string.Join("\r\n", lines));
        var root = CSharpSyntaxTree.ParseText(text).GetRoot();
        var declarations = SyntaxTargetResolver.ResolveCandidates(root, text, name);
        return SyntaxTargetResolver.BuildDeclarationCandidates(declarations, text, "A.cs");
    }

    [Test]
    public void Build_KeepsOnlyMinimalVerifiedSubsets()
    {
        // "a" is picked by its container alone; "b" and "c" only by container and snippet together, or not at all.
        var universe = new Dictionary<string, (string Container, string Snippet)>
        {
            ["a"] = ("One", "x"),
            ["b"] = ("Two", "x"),
            ["c"] = ("Two", "y"),
        };

        var selections = CandidateSelectionBuilder.Build<string>(
            ["a", "b"],
            key => new CandidateSelection { ContainerName = universe[key].Container, ContextSnippet = universe[key].Snippet },
            selection => universe.Keys
                .Where(k => selection.ContainerName is null || universe[k].Container == selection.ContainerName)
                .Where(k => selection.ContextSnippet is null || universe[k].Snippet == selection.ContextSnippet)
                .ToList());

        Assert.That(selections[0], Is.EqualTo(new[] { new CandidateSelection { ContainerName = "One" } }));
        Assert.That(selections[1], Is.EqualTo(new[] { new CandidateSelection { ContainerName = "Two", ContextSnippet = "x" } }));
    }

    [Test]
    public void Overloads_GetASignature()
    {
        var rows = RowsFor(
            "Run",
            "class A",
            "{",
            "    void Run(int x) { }",
            "    void Run(string s) { }",
            "}");

        Assert.That(rows[0].Selections, Does.Contain(new CandidateSelection { Name = "Run(int)" }));
        Assert.That(rows[1].Selections, Does.Contain(new CandidateSelection { Name = "Run(string)" }));
        Assert.That(rows.SelectMany(r => r.Selections!).Select(s => s.ContainerName), Has.None.Not.Null);
    }

    [Test]
    public void SameTypeNameInTwoNamespaces_GetsTheFullChain()
    {
        var rows = RowsFor(
            "Run",
            "namespace N1",
            "{",
            "    class A { void Run() { } }",
            "}",
            "namespace N2",
            "{",
            "    class A { void Run() { } }",
            "}");

        Assert.That(rows[0].Selections, Does.Contain(new CandidateSelection { ContainerName = "N1.A" }));
        Assert.That(rows[1].Selections, Does.Contain(new CandidateSelection { ContainerName = "N2.A" }));
    }

    [Test]
    public void IdenticalDeclarationLines_GetAWidenedSnippet()
    {
        var rows = RowsFor(
            "Run",
            "class A",
            "{",
            "    void Run()",
            "        => One();",
            "}",
            "class B",
            "{",
            "    void Run()",
            "        => Two();",
            "}");

        var snippets = rows.Select(r => r.Selections!.Single(s => s.ContextSnippet is not null).ContextSnippet).ToList();
        Assert.That(snippets, Is.EqualTo(new[] { "void Run()\r\n        => One();", "void Run()\r\n        => Two();" }));
    }

    [Test]
    public void IndistinguishableDeclarations_GetNoSelection()
    {
        var rows = RowsFor(
            "Run",
            "class A",
            "{",
            "    void Run()",
            "    {",
            "    }",
            "}",
            "class A",
            "{",
            "    void Run()",
            "    {",
            "    }",
            "}");

        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows.Select(r => r.Selections), Has.All.Empty);
    }
}
