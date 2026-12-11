using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.RoslynFeatures;

namespace RoslynSentinel.Tests.Engines.RoslynFeatures;

[TestFixture]
public class ChangedSolutionConverterTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ChangedSolutionConverterTests");

    private static string PathUnder(params string[] parts) => Path.Combine(new[] { Root }.Concat(parts).ToArray());

    private static FilePathWrapper Key(string path) => new(path, Root);

    private static DocumentInfo Doc(ProjectId projectId, string name, string? path, string text, params string[] folders)
        => DocumentInfo.Create(
            DocumentId.CreateNewId(projectId),
            name,
            folders,
            SourceCodeKind.Regular,
            TextLoader.From(TextAndVersion.Create(SourceText.From(text), VersionStamp.Create())),
            path);

    private static ProjectInfo Project(ProjectId projectId, string name, params DocumentInfo[] documents)
        => ProjectInfo.Create(projectId, VersionStamp.Create(), name, name, LanguageNames.CSharp, PathUnder(name, name + ".csproj"), documents: documents);

    private static Task<FeatureResult> ConvertAsync(Solution original, Solution changed)
        => ChangedSolutionConverter.ConvertAsync(original, changed, ProviderKeys.InlineTemporary, Root, CancellationToken.None);

    [Test]
    public async Task ModifiedDocument_ReturnsChangedText()
    {
        using var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var path = PathUnder("Proj", "A.cs");
        var doc = Doc(projectId, "A.cs", path, "class A { }");
        var original = workspace.AddProject(Project(projectId, "Proj", doc)).Solution;
        var changed = original.WithDocumentText(doc.Id, SourceText.From("class A { int x; }"));

        var result = await ConvertAsync(original, changed);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.Provider, Is.EqualTo(ProviderKeys.InlineTemporary));
        Assert.That(result.Changes, Has.Count.EqualTo(1));
        Assert.That(result.Changes[Key(path)], Is.EqualTo("class A { int x; }"));
        Assert.That(result.DeletePaths, Is.Empty);
        Assert.That(result.CreatesFiles, Is.False);
        Assert.That(result.ProjectName, Is.EqualTo("Proj"));
    }

    [Test]
    public async Task AddedDocumentWithFilePath_UsesItAndSetsCreatesFiles()
    {
        using var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var original = workspace.AddProject(Project(projectId, "Proj", Doc(projectId, "A.cs", PathUnder("Proj", "A.cs"), "class A { }"))).Solution;
        var newPath = PathUnder("Proj", "Elsewhere", "B.cs");
        var changed = original.AddDocument(DocumentId.CreateNewId(projectId), "B.cs", SourceText.From("class B { }"), null, newPath);

        var result = await ConvertAsync(original, changed);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.Changes, Has.Count.EqualTo(1));
        Assert.That(result.Changes[Key(newPath)], Is.EqualTo("class B { }"));
        Assert.That(result.CreatesFiles, Is.True);
    }

    [Test]
    public async Task AddedDocumentWithNullFilePath_ComposesProjectDirectoryFoldersAndName()
    {
        using var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var original = workspace.AddProject(Project(projectId, "Proj", Doc(projectId, "A.cs", PathUnder("Proj", "A.cs"), "class A { }"))).Solution;
        var changed = original.AddDocument(DocumentId.CreateNewId(projectId), "B.cs", SourceText.From("class B { }"), new[] { "Sub", "Deep" });

        var result = await ConvertAsync(original, changed);

        var expected = PathUnder("Proj", "Sub", "Deep", "B.cs");
        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.Changes, Has.Count.EqualTo(1));
        Assert.That(result.Changes.ContainsKey(Key(expected)), Is.True);
        Assert.That(result.CreatesFiles, Is.True);
    }

    [Test]
    public async Task RemovedDocument_AppearsInDeletePaths()
    {
        using var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var keep = Doc(projectId, "A.cs", PathUnder("Proj", "A.cs"), "class A { }");
        var remove = Doc(projectId, "B.cs", PathUnder("Proj", "B.cs"), "class B { }");
        var original = workspace.AddProject(Project(projectId, "Proj", keep, remove)).Solution;
        var changed = original.RemoveDocument(remove.Id);

        var result = await ConvertAsync(original, changed);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.DeletePaths, Has.Count.EqualTo(1));
        Assert.That(result.DeletePaths[0], Is.EqualTo(Key(PathUnder("Proj", "B.cs"))));
        Assert.That(result.Changes, Is.Empty);
    }

    [Test]
    public async Task NameOnlyRename_IsDeleteOldPlusWriteNew()
    {
        using var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var doc = Doc(projectId, "A.cs", PathUnder("Proj", "A.cs"), "class A { }");
        var original = workspace.AddProject(Project(projectId, "Proj", doc)).Solution;
        var changed = original.WithDocumentName(doc.Id, "Renamed.cs");

        var result = await ConvertAsync(original, changed);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.DeletePaths, Has.Count.EqualTo(1));
        Assert.That(result.DeletePaths[0], Is.EqualTo(Key(PathUnder("Proj", "A.cs"))));
        Assert.That(result.Changes, Has.Count.EqualTo(1));
        Assert.That(result.Changes[Key(PathUnder("Proj", "Renamed.cs"))], Is.EqualTo("class A { }"));
        Assert.That(result.CreatesFiles, Is.True);
    }

    [Test]
    public async Task CaseOnlyRename_ReturnsCaseOnlyRename()
    {
        using var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var doc = Doc(projectId, "A.cs", PathUnder("Proj", "A.cs"), "class A { }");
        var original = workspace.AddProject(Project(projectId, "Proj", doc)).Solution;
        var changed = original.WithDocumentName(doc.Id, "a.cs");

        var result = await ConvertAsync(original, changed);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.CaseOnlyRename));
        Assert.That(result.Changes, Is.Empty);
        Assert.That(result.DeletePaths, Is.Empty);
    }

    // Two projects that link the same file path.
    private static (Solution Solution, DocumentId First, DocumentId Second) LinkedSolution(AdhocWorkspace workspace, string sharedPath)
    {
        var firstProject = ProjectId.CreateNewId();
        var secondProject = ProjectId.CreateNewId();
        var firstDoc = Doc(firstProject, "Shared.cs", sharedPath, "class S { }");
        var secondDoc = Doc(secondProject, "Shared.cs", sharedPath, "class S { }");
        workspace.AddProject(Project(firstProject, "ProjOne", firstDoc));
        var solution = workspace.AddProject(Project(secondProject, "ProjTwo", secondDoc)).Solution;
        return (solution, firstDoc.Id, secondDoc.Id);
    }

    [Test]
    public async Task IdenticalTextsForOnePath_CollapseToOneWrite()
    {
        using var workspace = new AdhocWorkspace();
        var path = PathUnder("Shared", "Shared.cs");
        var (original, first, second) = LinkedSolution(workspace, path);
        var changed = original.WithDocumentText(first, SourceText.From("class S { int a; }")).WithDocumentText(second, SourceText.From("class S { int a; }"));

        var result = await ConvertAsync(original, changed);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.Changes, Has.Count.EqualTo(1));
        Assert.That(result.Changes[Key(path)], Is.EqualTo("class S { int a; }"));
    }

    [Test]
    public async Task DifferentTextsForOnePath_ReturnsDivergentLinkedTexts()
    {
        using var workspace = new AdhocWorkspace();
        var path = PathUnder("Shared", "Shared.cs");
        var (original, first, second) = LinkedSolution(workspace, path);
        var changed = original.WithDocumentText(first, SourceText.From("class S { int a; }")).WithDocumentText(second, SourceText.From("class S { int b; }"));

        var result = await ConvertAsync(original, changed);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.DivergentLinkedTexts));
        Assert.That(result.ConflictingProjects, Is.EquivalentTo(new[] { "ProjOne", "ProjTwo" }));
        Assert.That(result.Changes, Is.Empty);
    }

    [Test]
    public async Task NonDocumentChange_ReturnsUnsupportedChange()
    {
        using var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var doc = Doc(projectId, "A.cs", PathUnder("Proj", "A.cs"), "class A { }");
        var original = workspace.AddProject(Project(projectId, "Proj", doc)).Solution;
        var reference = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var changed = original.AddMetadataReference(projectId, reference).WithDocumentText(doc.Id, SourceText.From("class A { int x; }"));

        var result = await ConvertAsync(original, changed);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.UnsupportedChange));
        Assert.That(result.Changes, Is.Empty);
    }

    [Test]
    public async Task AddedPathAlreadyInSolution_ReturnsPathAlreadyExists()
    {
        using var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var existingPath = PathUnder("Proj", "A.cs");
        var original = workspace.AddProject(Project(projectId, "Proj", Doc(projectId, "A.cs", existingPath, "class A { }"))).Solution;
        var changed = original.AddDocument(DocumentId.CreateNewId(projectId), "Other.cs", SourceText.From("class B { }"), null, existingPath);

        var result = await ConvertAsync(original, changed);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.PathAlreadyExists));
        Assert.That(result.Changes, Is.Empty);
        Assert.That(result.DeletePaths, Is.Empty);
    }

    [Test]
    public async Task UnchangedText_IsNotWritten()
    {
        using var workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        var doc = Doc(projectId, "A.cs", PathUnder("Proj", "A.cs"), "class A { }");
        var original = workspace.AddProject(Project(projectId, "Proj", doc)).Solution;
        var changed = original.WithDocumentText(doc.Id, SourceText.From("class A { }"));

        var result = await ConvertAsync(original, changed);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.NoActionOffered));
        Assert.That(result.Changes, Is.Empty);
        Assert.That(result.DeletePaths, Is.Empty);
    }
}
