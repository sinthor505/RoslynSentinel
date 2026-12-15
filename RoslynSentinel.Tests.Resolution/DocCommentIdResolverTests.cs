using Microsoft.CodeAnalysis;
using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Resolution;

[TestFixture]
public sealed class DocCommentIdResolverTests
{
    private const string WidgetId = "T:Shared.Widget";
    private const string WidgetSource = "namespace Shared { public class Widget { } }";
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "DocCommentIdResolverTests");

    private static TestProjectSpec Project(string name, string[]? references = null, string? source = WidgetSource, string? pathOverride = null) =>
        new(name, references ?? [], source is null ? [] : [new TestSourceFile("Widget.cs", source, pathOverride)]);

    [Test]
    public async Task SameFqnInTwoUnrelatedProjects_ReturnsTwoDeclarationsWithProjectNames()
    {
        var solution = TestSolutionBuilder.CreateSolution(Root, Project("A"), Project("B"));

        var result = await DocCommentIdResolver.ResolveAsync(solution, WidgetId, null, CancellationToken.None);

        Assert.That(result.Declarations.Count, Is.EqualTo(2));
        Assert.That(result.Declarations[0].SeenFromProjects, Is.EqualTo(new[] { "A" }));
        Assert.That(result.Declarations[1].SeenFromProjects, Is.EqualTo(new[] { "B" }));
        Assert.That(result.Single, Is.Null);
    }

    [Test]
    public async Task LinkedFileInTwoProjects_IsOneDeclarationSeenFromBoth()
    {
        var shared = Path.Combine(Root, "Linked", "Widget.cs");
        var solution = TestSolutionBuilder.CreateSolution(Root, Project("A", pathOverride: shared), Project("B", pathOverride: shared));

        var result = await DocCommentIdResolver.ResolveAsync(solution, WidgetId, null, CancellationToken.None);

        Assert.That(result.Declarations.Count, Is.EqualTo(1));
        Assert.That(result.Single!.SeenFromProjects, Is.EquivalentTo(new[] { "A", "B" }));
        Assert.That(result.Single.DeclaringFilePaths, Is.EqualTo(new[] { shared }));
    }

    [Test]
    public async Task ProjectFilterNamingOneDeclaringProject_SelectsIt()
    {
        var solution = TestSolutionBuilder.CreateSolution(Root, Project("A"), Project("B"));

        var result = await DocCommentIdResolver.ResolveAsync(solution, WidgetId, ["B"], CancellationToken.None);

        Assert.That(result.Declarations.Count, Is.EqualTo(1));
        Assert.That(result.Single!.SeenFromProjects, Is.EqualTo(new[] { "B" }));
    }

    [Test]
    public async Task ProjectFilterNamingOnlyAConsumer_SelectsTheDeclarationItSees()
    {
        var solution = TestSolutionBuilder.CreateSolution(
            Root,
            Project("A"),
            Project("B"),
            Project("Consumer", ["A"], source: null));

        var result = await DocCommentIdResolver.ResolveAsync(solution, WidgetId, ["Consumer"], CancellationToken.None);

        Assert.That(result.Declarations.Count, Is.EqualTo(1));
        Assert.That(result.Single!.SeenFromProjects, Does.Contain("A"));
        Assert.That(result.Single.SeenFromProjects, Does.Contain("Consumer"));
        Assert.That(result.Single.SeenFromProjects, Does.Not.Contain("B"));
    }

    [Test]
    public async Task RequireSingle_TwoDeclarations_ThrowsAmbiguousWithProjectNames()
    {
        var solution = TestSolutionBuilder.CreateSolution(Root, Project("A"), Project("B"));
        var result = await DocCommentIdResolver.ResolveAsync(solution, WidgetId, null, CancellationToken.None);

        var ex = Assert.Throws<ToolAmbiguousMatchException>(() => result.RequireSingle("projectFilter", name => $"X(projectFilter: \"{name}\")"))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.Ambiguous));
        Assert.That(ex.Candidates!.Count, Is.EqualTo(2));
        Assert.That(ex.Candidates[0].ProjectNames, Is.EqualTo(new[] { "A" }));
        Assert.That(ex.Candidates[1].ProjectNames, Is.EqualTo(new[] { "B" }));
    }

    [Test]
    public async Task RequireSingle_ConsumerOfBoth_RetryNamesOnlyProjectsThatSeeOneDeclaration()
    {
        var solution = TestSolutionBuilder.CreateSolution(Root, Project("Consumer", ["A", "B"], source: null), Project("A"), Project("B"));
        var result = await DocCommentIdResolver.ResolveAsync(solution, WidgetId, null, CancellationToken.None);
        var named = new List<string>();

        Assert.Throws<ToolAmbiguousMatchException>(() => result.RequireSingle("projectFilter", name =>
        {
            named.Add(name);
            return null;
        }));

        Assert.That(named, Is.EquivalentTo(new[] { "A", "B" }));
    }

    [Test]
    public async Task RequireSingle_NoDeclaration_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolution(Root, Project("A", source: null));
        var result = await DocCommentIdResolver.ResolveAsync(solution, WidgetId, null, CancellationToken.None);

        var ex = Assert.Throws<ToolNotFoundException>(() => result.RequireSingle("projectFilter", null))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
        Assert.That(result.Declarations.Count, Is.EqualTo(0));
    }
}
