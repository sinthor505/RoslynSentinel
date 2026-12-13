using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Resolution;

// plan_resolver_reads_and_ratchet Step 4: the one lookup for "the type named X". Asserts exception types, missing-target
// kinds, candidate rows and selection facts, never message text.
[TestFixture]
public sealed class TypeNameLookupTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "TypeNameLookupRoot");

    private static Solution Load(params (string File, string Content)[] files)
        => TestSolutionBuilder.CreateSolution(Root, new TestProjectSpec("App", [], files.Select(f => new TestSourceFile(f.File, f.Content)).ToList()));

    private static Task<TypeLookup> Find(Solution solution, string typeName, string? containerName = null, string? projectName = null, Func<INamedTypeSymbol, bool>? kind = null)
        => TypeNameLookup.FindSingleAsync(solution, typeName, containerName, projectName, kind, CancellationToken.None);

    private static string Display(ISymbol symbol) => symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

    private static Solution TwoNamespaces() => Load(
        ("A.cs", "namespace A { public class Foo { } }"),
        ("B.cs", "namespace B { public class Foo { } }"));

    [Test]
    public async Task UnknownName_IsNotFoundWithTypeKind()
    {
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(() => Find(TwoNamespaces(), "Missing"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Type));
        Assert.That(ex.MissingTargetName, Is.EqualTo("Missing"));
        Assert.That(ex.Candidates, Is.Null);
        Assert.That(ex.Trace!.Outcome, Is.EqualTo(ResolutionOutcomes.NotFound));
    }

    [Test]
    public async Task UnknownProject_IsNotFoundWithProjectKind()
    {
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(() => Find(TwoNamespaces(), "Foo", projectName: "Nope"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Project));
        Assert.That(ex.MissingTargetName, Is.EqualTo("Nope"));
    }

    [Test]
    public async Task UnknownProject_FindCandidatesReturnsEmpty()
    {
        var candidates = await TypeNameLookup.FindCandidatesAsync(TwoNamespaces(), "Foo", null, "Nope", null, CancellationToken.None);

        Assert.That(candidates, Is.Empty);
    }

    [Test]
    public async Task ContainerMiss_IsNotFoundWithRowPerSameNamedType()
    {
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(() => Find(TwoNamespaces(), "Foo", containerName: "C"));

        Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Type));
        Assert.That(ex.Candidates!.Select(c => c.Signature), Is.EquivalentTo(new[] { "A.Foo", "B.Foo" }));
    }

    [Test]
    public async Task KindMiss_IsNotFoundWithRow()
    {
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(
            () => Find(TwoNamespaces(), "Foo", containerName: "A", kind: t => t.TypeKind == TypeKind.Interface));

        Assert.That(ex!.Candidates!.Select(c => c.Signature), Does.Contain("A.Foo"));
    }

    [Test]
    public async Task SameNameInTwoNamespaces_IsAmbiguousWithRows()
    {
        var ex = await Assert.ThrowsAsync<ToolAmbiguousMatchException>(() => Find(TwoNamespaces(), "Foo"));

        Assert.That(ex!.Candidates!.Select(c => c.Signature), Is.EquivalentTo(new[] { "A.Foo", "B.Foo" }));
        Assert.That(ex.Trace!.Outcome, Is.EqualTo(ResolutionOutcomes.Ambiguous));
        Assert.That(ex.Trace.CandidateCount, Is.EqualTo(2));
    }

    [Test]
    public async Task CandidateRow_PointsAtIdentifierLineNotAttributeLine()
    {
        var solution = Load(
            ("A.cs", "namespace A\n{\n    [System.Serializable]\n    public class Foo { }\n}"),
            ("B.cs", "namespace B { public class Foo { } }"));

        var ex = await Assert.ThrowsAsync<ToolAmbiguousMatchException>(() => Find(solution, "Foo"));

        var row = ex!.Candidates!.Where(c => c.Signature == "A.Foo").ToList();
        Assert.That(row.Select(c => c.Line), Is.EqualTo(new[] { 4 }));
    }

    [TestCase("Foo", "B")]
    [TestCase("B.Foo", null)]
    [TestCase("global::B.Foo", null)]
    public async Task ContainerOrDottedName_SelectsOne(string typeName, string? containerName)
    {
        var result = await Find(TwoNamespaces(), typeName, containerName);

        Assert.That(Display(result.Type), Is.EqualTo("B.Foo"));
        Assert.That(result.Selection, Is.Null);
    }

    [Test]
    public async Task GlobalQualifier_SelectsTheGlobalNamespaceType()
    {
        var solution = Load(
            ("Global.cs", "public class Foo { }"),
            ("A.cs", "namespace A { public class Foo { } }"));

        var result = await Find(solution, "global::Foo");

        Assert.That(result.Type.ContainingNamespace.IsGlobalNamespace, Is.True);
    }

    [Test]
    public async Task BareName_TakesNonGenericAndReportsTheSelection()
    {
        var solution = Load(("A.cs", "namespace A { public class Box { } public class Box<T> { } }"));

        var result = await Find(solution, "Box");

        Assert.That(result.Type.Arity, Is.Zero);
        Assert.That(result.Selection, Is.Not.Null);
        Assert.That(result.Selection!.Rule, Is.EqualTo(SelectionRules.Arity));
        Assert.That(result.Selection.Chosen, Is.EqualTo("A.Box"));
        Assert.That(result.Selection.Others.Select(c => c.Signature), Is.EqualTo(new[] { "A.Box<T>" }));
        Assert.That(result.Selection.Trace!.Excluded.Select(e => e.Rule), Is.EqualTo(new[] { SelectionRules.Arity }));
    }

    [Test]
    public async Task GenericName_TakesThatArity()
    {
        var solution = Load(("A.cs", "namespace A { public class Box { } public class Box<T> { } }"));

        var result = await Find(solution, "Box<T>");

        Assert.That(result.Type.Arity, Is.EqualTo(1));
        Assert.That(result.Selection, Is.Null);
    }

    [Test]
    public async Task BareName_WithOnlyGenericTypesOfDifferentArity_IsAmbiguous()
    {
        var solution = Load(("A.cs", "namespace A { public class Box<T> { } public class Box<T, U> { } }"));

        var ex = await Assert.ThrowsAsync<ToolAmbiguousMatchException>(() => Find(solution, "Box"));

        Assert.That(ex!.Candidates, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task PartialParts_AreOneType()
    {
        var solution = Load(
            ("One.cs", "namespace A { public partial class Foo { } }"),
            ("Two.cs", "namespace A { public partial class Foo { } }"));

        var result = await Find(solution, "Foo");

        Assert.That(result.Type.DeclaringSyntaxReferences, Has.Length.EqualTo(2));
    }

    [Test]
    public async Task OneDeclarationSeenByTwoProjects_CountsOnce()
    {
        var shared = new TestSourceFile("Shared.cs", "namespace A { public class Foo { } }", Path.Combine(Root, "Shared.cs"));
        var solution = TestSolutionBuilder.CreateSolution(
            Root,
            new TestProjectSpec("First", [], [shared]),
            new TestProjectSpec("Second", [], [shared]));

        var result = await Find(solution, "Foo");

        Assert.That(result.Type.ContainingAssembly.Name, Is.EqualTo("First"));
    }
}
