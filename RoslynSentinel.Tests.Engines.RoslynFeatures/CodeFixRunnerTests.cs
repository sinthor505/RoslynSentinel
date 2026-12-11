using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using NUnit.Framework;
using RoslynSentinel.Engines.RoslynFeatures;

namespace RoslynSentinel.Tests.Engines.RoslynFeatures;

[TestFixture]
public class CodeFixRunnerTests
{
    // Never touched on disk: AdhocWorkspace documents carry these paths only as identity.
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "CodeFixRunnerTests");

    private const string OneOccurrence = "class C { int M(int[] arr) { return arr[arr.Length - 1]; } }";

    private const string ThreeOccurrences =
        "class C { int M(int[] arr) { return arr[arr.Length - 1] + arr[arr.Length - 1] + arr[arr.Length - 1]; } }";

    private const string OtherShapes =
        "class C { int M(int[] a, int[] b, System.Collections.Generic.Dictionary<int, int> dict) { return a[b.Length - 1] + dict[dict.Count - 1]; } }";

    private static RoslynFeatureRunner Runner() => new(RoslynFeatureHost.Instance);

    private static Document SingleDocument(AdhocWorkspace workspace, string text)
    {
        var projectId = ProjectId.CreateNewId();
        var path = Path.Combine(Root, "Proj", "C.cs");
        var documentInfo = DocumentInfo.Create(
            DocumentId.CreateNewId(projectId),
            "C.cs",
            null,
            SourceCodeKind.Regular,
            TextLoader.From(TextAndVersion.Create(SourceText.From(text), VersionStamp.Create())),
            path);
        var info = ProjectInfo.Create(
            projectId,
            VersionStamp.Create(),
            "Proj",
            "Proj",
            LanguageNames.CSharp,
            Path.Combine(Root, "Proj", "Proj.csproj"),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
            parseOptions: new CSharpParseOptions(LanguageVersion.Latest),
            metadataReferences: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            documents: [documentInfo]);
        return workspace.AddProject(info).Solution.Projects.Single().Documents.Single();
    }

    [Test]
    public async Task UseIndexOperatorAnalyzer_ReportsIde0056OnLengthMinusOne()
    {
        using var workspace = new AdhocWorkspace();
        var document = SingleDocument(workspace, OneOccurrence);

        var diagnostics = await Runner().RunAnalyzerAsync(document, ProviderKeys.UseIndexOperatorAnalyzer, CancellationToken.None);

        Assert.That(diagnostics, Has.Count.EqualTo(1));
        Assert.That(diagnostics.Single().Id, Is.EqualTo("IDE0056"));
    }

    [Test]
    public async Task UseIndexOperatorAnalyzer_IgnoresDifferentReceiverShapes()
    {
        using var workspace = new AdhocWorkspace();
        var document = SingleDocument(workspace, OtherShapes);

        var diagnostics = await Runner().RunAnalyzerAsync(document, ProviderKeys.UseIndexOperatorAnalyzer, CancellationToken.None);

        Assert.That(diagnostics, Is.Empty);
    }

    [Test]
    public async Task CodeFix_Ide0056_ReturnsChangedWithIndexOperator()
    {
        using var workspace = new AdhocWorkspace();
        var document = SingleDocument(workspace, OneOccurrence);
        var diagnostics = await Runner().RunAnalyzerAsync(document, ProviderKeys.UseIndexOperatorAnalyzer, CancellationToken.None);
        Assert.That(diagnostics, Has.Count.EqualTo(1));

        var result = await Runner().RunCodeFixAsync(document, diagnostics.Single(), ProviderKeys.UseIndexOperatorFixer, ActionSelectors.UseIndexOperatorFix, CancellationToken.None);

        Assert.That(result.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(result.Changes, Has.Count.EqualTo(1));
        Assert.That(result.ProjectName, Is.EqualTo("Proj"));
        // The rewritten text is the behaviour under test here, so a text check is deliberate.
        Assert.That(result.Changes.Values.Single(), Does.Contain("^1"));
    }

    [Test]
    public async Task FixAllInDocument_FixesEveryOccurrenceUpToMaxFixes()
    {
        using var workspace = new AdhocWorkspace();
        var document = SingleDocument(workspace, ThreeOccurrences);

        var stopwatch = Stopwatch.StartNew();
        var all = await Runner().FixAllInDocumentAsync(document, ProviderKeys.UseIndexOperatorAnalyzer, ProviderKeys.UseIndexOperatorFixer, ActionSelectors.UseIndexOperatorFix, RoslynFeatureRunner.DefaultMaxFixes, CancellationToken.None);
        stopwatch.Stop();
        TestContext.Out.WriteLine($"T30 wall ms: {stopwatch.ElapsedMilliseconds}");

        Assert.That(all.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(all.FixesApplied, Is.EqualTo(3));

        var capped = await Runner().FixAllInDocumentAsync(document, ProviderKeys.UseIndexOperatorAnalyzer, ProviderKeys.UseIndexOperatorFixer, ActionSelectors.UseIndexOperatorFix, 2, CancellationToken.None);

        Assert.That(capped.Outcome, Is.EqualTo(FeatureOutcome.Changed));
        Assert.That(capped.FixesApplied, Is.EqualTo(2));
    }
}
