using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.RoslynFeatures;

namespace RoslynSentinel.Tests.Engines.RoslynFeatures;

[TestFixture]
public class ExtractInterfaceTests
{
    // Never touched on disk: AdhocWorkspace documents carry these paths only as identity.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ExtractInterfaceTests");

    private const string Source = "public class C { public void M() { } }";

    private static Document NewDocument(AdhocWorkspace workspace)
    {
        var projectId = ProjectId.CreateNewId();
        var path = Path.Combine(Root, "Proj", "C.cs");
        var info = ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            "Proj",
            "Proj",
            LanguageNames.CSharp,
            Path.Combine(Root, "Proj", "Proj.csproj"),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            metadataReferences: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            documents:
            [
                DocumentInfo.Create(
                    DocumentId.CreateNewId(projectId),
                    "C.cs",
                    null,
                    SourceCodeKind.Regular,
                    TextLoader.From(TextAndVersion.Create(SourceText.From(Source), VersionStamp.Create())),
                    path),
            ]);
        return workspace.AddProject(info).Documents.Single();
    }

    private static TextSpan ClassNameCaret() => new(Source.IndexOf("C {", StringComparison.Ordinal), 0);

    [Test]
    public async Task ReflectedOptions_AddsInterfaceDocumentWithPath()
    {
        using var workspace = new AdhocWorkspace();
        var document = NewDocument(workspace);
        var runner = new RoslynFeatureRunner(RoslynFeatureHost.Instance);

        var result = await runner.RunExtractInterfaceAsync(document, ClassNameCaret(), new ExtractInterfaceRequest("IC", "IC.cs", ["M"]), CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.Changes, Has.Count.EqualTo(2));
        Assert.That(result.Changes.ContainsKey(new FilePathWrapper(Path.Combine(Root, "Proj", "C.cs"), Root)), Is.True);
        Assert.That(result.Changes.Keys.Count(k => k.EndsWith("IC.cs")), Is.EqualTo(1));
        Assert.That(result.CreatesFiles, Is.True);
    }

    [Test]
    public async Task UnknownMemberName_ReturnsMemberNotFoundWithUnknownNames()
    {
        using var workspace = new AdhocWorkspace();
        var document = NewDocument(workspace);
        var runner = new RoslynFeatureRunner(RoslynFeatureHost.Instance);

        var result = await runner.RunExtractInterfaceAsync(document, ClassNameCaret(), new ExtractInterfaceRequest("IC", "IC.cs", ["Nope"]), CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.MemberNotFound));
        Assert.That(result.UnknownNames, Does.Contain("Nope"));
        Assert.That(result.Changes, Is.Empty);
    }
}
