using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.RoslynFeatures;

namespace RoslynSentinel.Tests.Engines.RoslynFeatures;

[TestFixture]
public class RoslynFeatureRunnerTests
{
    // Never touched on disk: AdhocWorkspace documents carry these paths only as identity.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "RoslynFeatureRunnerTests");

    private const string InlineSource = "class C { int M() { int x = 5; return x + 1; } }";

    // A provider that fails with a message that must never reach the result.
    private sealed class ThrowingProvider : CodeRefactoringProvider
    {
        public override Task ComputeRefactoringsAsync(CodeRefactoringContext context)
            => throw new InvalidOperationException("secret failure text C:\\private\\path");
    }

    private static string PathUnder(params string[] parts) => Path.Combine(new[] { Root }.Concat(parts).ToArray());

    private static RoslynFeatureRunner Runner() => new(RoslynFeatureHost.Instance);

    private static ProjectInfo Project(string name, params (string Name, string Path, string Text)[] documents)
    {
        var projectId = ProjectId.CreateNewId();
        var docs = documents.Select(d => DocumentInfo.Create(
            DocumentId.CreateNewId(projectId),
            d.Name,
            null,
            SourceCodeKind.Regular,
            TextLoader.From(TextAndVersion.Create(SourceText.From(d.Text), VersionStamp.Create())),
            d.Path)).ToList();
        return ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            name,
            name,
            LanguageNames.CSharp,
            PathUnder(name, name + ".csproj"),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            metadataReferences: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            documents: docs);
    }

    private static Document SingleDocument(AdhocWorkspace workspace, string name, string path, string text)
    {
        var solution = workspace.AddProject(Project("Proj", (name, path, text))).Solution;
        return solution.Projects.Single().Documents.Single();
    }

    private static TextSpan CaretAt(string text, string marker) => new(text.IndexOf(marker, StringComparison.Ordinal), 0);

    private static readonly ActionSelector NoMatchSelector = new(Title: "no such action title");

    // Runs with a selector that matches nothing and returns the offered actions, so a test can select one by its real title.
    private static async Task<IReadOnlyList<ActionOffer>> OffersAsync(Document document, TextSpan span, ProviderKey key)
    {
        var result = await Runner().RunRefactoringAsync(document, span, key, NoMatchSelector, CancellationToken.None);
        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.SelectorNoMatch));
        return result.Offers;
    }

    [Test]
    public async Task InlineTemporary_ReturnsChangedWithTheInlinedText()
    {
        using var workspace = new AdhocWorkspace();
        var path = PathUnder("Proj", "C.cs");
        var document = SingleDocument(workspace, "C.cs", path, InlineSource);
        var span = CaretAt(InlineSource, "x = 5");
        var offers = await OffersAsync(document, span, ProviderKeys.InlineTemporary);
        Assert.That(offers, Has.Count.EqualTo(1));

        var result = await Runner().RunRefactoringAsync(document, span, ProviderKeys.InlineTemporary, new ActionSelector(Title: offers[0].Title), CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.Changes, Has.Count.EqualTo(1));
        Assert.That(result.DeletePaths, Is.Empty);
        Assert.That(result.ProjectName, Is.EqualTo("Proj"));
        Assert.That(result.OtherProjects, Is.Empty);
        Assert.That(result.Changes[new FilePathWrapper(path, Root)], Does.Not.Contain("int x"));
    }

    [Test]
    public async Task SharedFilePath_ListsTheOtherProjectInOtherProjects()
    {
        using var workspace = new AdhocWorkspace();
        var shared = PathUnder("Shared", "C.cs");
        workspace.AddProject(Project("ProjOne", ("C.cs", shared, InlineSource)));
        var solution = workspace.AddProject(Project("ProjTwo", ("C.cs", shared, InlineSource))).Solution;
        var document = solution.Projects.Single(p => p.Name == "ProjOne").Documents.Single();
        var span = CaretAt(InlineSource, "x = 5");
        var offers = await OffersAsync(document, span, ProviderKeys.InlineTemporary);

        var result = await Runner().RunRefactoringAsync(document, span, ProviderKeys.InlineTemporary, new ActionSelector(Title: offers.Single().Title), CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.ProjectName, Is.EqualTo("ProjOne"));
        Assert.That(result.OtherProjects, Is.EqualTo(new[] { "ProjTwo" }));
    }

    [Test]
    public async Task NoActionAtSpan_ReturnsNoActionOffered()
    {
        using var workspace = new AdhocWorkspace();
        var document = SingleDocument(workspace, "C.cs", PathUnder("Proj", "C.cs"), InlineSource);

        var result = await Runner().RunRefactoringAsync(document, new TextSpan(0, 0), ProviderKeys.InlineTemporary, NoMatchSelector, CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.NoActionOffered));
        Assert.That(result.Changes, Is.Empty);
    }

    [Test]
    public async Task RenameFileOffer_SelectedByTitle_ReturnsChangedRename()
    {
        // English action title from the Roslyn MoveType provider. Title-change canary: if a Roslyn bump changes this literal (plan risk "Roslyn's English action titles"), this test fails here.
        const string RenameFileTitle = "Rename file to Foo.cs";
        using var workspace = new AdhocWorkspace();
        const string text = "class Foo { }";
        var document = SingleDocument(workspace, "Bar.cs", PathUnder("Proj", "Bar.cs"), text);
        var span = CaretAt(text, "Foo");
        var offers = await OffersAsync(document, span, ProviderKeys.MoveType);
        Assert.That(offers.Count(o => o.Title == RenameFileTitle), Is.EqualTo(1));

        var result = await Runner().RunRefactoringAsync(document, span, ProviderKeys.MoveType, new ActionSelector(Title: RenameFileTitle), CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.DeletePaths, Has.Count.EqualTo(1));
        Assert.That(result.Changes, Has.Count.EqualTo(1));
        Assert.That(result.CreatesFiles, Is.True);
    }

    [Test]
    public async Task SelectorMatchesNoAction_ReturnsSelectorNoMatchWithOffers()
    {
        using var workspace = new AdhocWorkspace();
        var document = SingleDocument(workspace, "C.cs", PathUnder("Proj", "C.cs"), InlineSource);

        var result = await Runner().RunRefactoringAsync(document, CaretAt(InlineSource, "x = 5"), ProviderKeys.InlineTemporary, NoMatchSelector, CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.SelectorNoMatch));
        Assert.That(result.Offers, Is.Not.Empty);
        Assert.That(result.Changes, Is.Empty);
    }

    [Test]
    public async Task UnknownProviderKey_ReturnsProviderNotFound()
    {
        using var workspace = new AdhocWorkspace();
        var document = SingleDocument(workspace, "C.cs", PathUnder("Proj", "C.cs"), InlineSource);
        var unknown = new ProviderKey(RoslynFeatureKind.Refactoring, "No Such Provider");

        var result = await Runner().RunRefactoringAsync(document, new TextSpan(0, 0), unknown, NoMatchSelector, CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.ProviderNotFound));
        Assert.That(result.Provider, Is.EqualTo(unknown));
    }

    [Test]
    public async Task ThrowingProvider_ReturnsProviderFailedWithTypeNameOnly()
    {
        using var workspace = new AdhocWorkspace();
        var document = SingleDocument(workspace, "C.cs", PathUnder("Proj", "C.cs"), InlineSource);
        var host = new RoslynFeatureHost([new ThrowingProvider()]);
        var key = new ProviderKey(RoslynFeatureKind.Refactoring, typeof(ThrowingProvider).FullName!);

        var result = await new RoslynFeatureRunner(host).RunRefactoringAsync(document, new TextSpan(0, 0), key, NoMatchSelector, CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.ProviderFailed));
        Assert.That(result.FailureType, Is.EqualTo(nameof(InvalidOperationException)));
        Assert.That(result.Provider, Is.EqualTo(key));
    }

    [Test]
    public async Task CancelledToken_ThrowsOperationCanceled()
    {
        using var workspace = new AdhocWorkspace();
        var document = SingleDocument(workspace, "C.cs", PathUnder("Proj", "C.cs"), InlineSource);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.CatchAsync<OperationCanceledException>(
            () => Runner().RunRefactoringAsync(document, CaretAt(InlineSource, "x = 5"), ProviderKeys.InlineTemporary, NoMatchSelector, cts.Token));
    }

    [Test]
    public async Task DialogAction_WithoutOptions_ReturnsOptionsRequired()
    {
        using var workspace = new AdhocWorkspace();
        const string text = "public class Foo { public void M() { } }";
        var document = SingleDocument(workspace, "Foo.cs", PathUnder("Proj", "Foo.cs"), text);
        var span = CaretAt(text, "Foo");
        var offers = await OffersAsync(document, span, ProviderKeys.ExtractInterface);
        var dialog = offers.Single(o => o.RequiresOptions);

        var result = await Runner().RunRefactoringAsync(document, span, ProviderKeys.ExtractInterface, new ActionSelector(Title: dialog.Title), CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.OptionsRequired));
        Assert.That(result.Offers, Is.Not.Empty);
        Assert.That(result.Changes, Is.Empty);
    }

    [Test]
    public async Task DocumentFromOlderSnapshot_ActionRunsAgainstThatSnapshot()
    {
        using var workspace = new AdhocWorkspace();
        var pathA = PathUnder("Proj", "C.cs");
        var pathB = PathUnder("Proj", "Other.cs");
        var solution = workspace.AddProject(Project("Proj", ("C.cs", pathA, InlineSource), ("Other.cs", pathB, "class Other { }"))).Solution;
        var older = solution.Projects.Single().Documents.Single(d => d.Name == "C.cs");
        var other = solution.Projects.Single().Documents.Single(d => d.Name == "Other.cs");
        var span = CaretAt(InlineSource, "x = 5");
        var offers = await OffersAsync(older, span, ProviderKeys.InlineTemporary);

        // A later edit to an unrelated file lands in the workspace after the document was taken.
        Assert.That(workspace.TryApplyChanges(workspace.CurrentSolution.WithDocumentText(other.Id, SourceText.From("class Other { int later; }"))), Is.True);

        var result = await Runner().RunRefactoringAsync(older, span, ProviderKeys.InlineTemporary, new ActionSelector(Title: offers.Single().Title), CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.Changes, Has.Count.EqualTo(1));
        Assert.That(result.Changes.ContainsKey(new FilePathWrapper(pathA, Root)), Is.True);
        Assert.That(result.Changes.ContainsKey(new FilePathWrapper(pathB, Root)), Is.False);
    }
}

[TestFixture]
public class ActionSelectorTests
{
    [Test]
    public void SelectorMatchingTwoOffers_IsAmbiguous()
    {
        var offers = new[]
        {
            new ActionOffer("Do it", "key-one", false),
            new ActionOffer("DO IT", "key-two", false),
            new ActionOffer("Other", null, false),
        };

        var matches = new ActionSelector(Title: "Do it").Match(offers);

        Assert.That(matches, Has.Count.EqualTo(2));
    }

    [Test]
    public void TitleAndEquivalenceKey_BothMustMatch()
    {
        var offers = new[]
        {
            new ActionOffer("Do it", "key-one", false),
            new ActionOffer("Do it", "key-two", false),
        };

        var matches = new ActionSelector(Title: "Do it", EquivalenceKey: "key-two").Match(offers);

        Assert.That(matches, Has.Count.EqualTo(1));
        Assert.That(matches[0].EquivalenceKey, Is.EqualTo("key-two"));
    }

    [Test]
    public void BothNull_MatchesNothing()
    {
        var offers = new[] { new ActionOffer("Do it", null, false) };

        Assert.That(new ActionSelector().Match(offers), Is.Empty);
    }
}
