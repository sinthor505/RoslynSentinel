using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Basic.TypeFiles;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class ResidualMentionScannerScopedTests
{
    private const string Source =
        "// OldName outside the span\n" +
        "public class Holder\n" +
        "{\n" +
        "    public string Text = \"OldName inside the span\";\n" +
        "    public void M() { var OldName = 1; }\n" +
        "}\n";

    private static Document BuildDocument(string text)
    {
        var projectId = ProjectId.CreateNewId();
        var path = Path.Combine(Path.GetTempPath(), "ScopedScan", "Holder.cs");
        var solution = new AdhocWorkspace().CurrentSolution
            .AddProject(projectId, "Demo", "Demo", LanguageNames.CSharp)
            .AddDocument(DocumentId.CreateNewId(projectId), "Holder.cs", SourceText.From(text), filePath: path);
        return solution.GetProject(projectId)!.Documents.Single();
    }

    [Test]
    public async Task ScopedScan_IgnoresMentionsOutsideTheSpan()
    {
        var document = BuildDocument(Source);
        const string statement = "public string Text = \"OldName inside the span\";";
        var scope = new TextSpan(Source.IndexOf(statement, StringComparison.Ordinal), statement.Length);

        var mentions = await ResidualMentionScanner.ScanAsync(document, scope, null, "OldName", CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(mentions, Has.Count.EqualTo(1));
            Assert.That(mentions.Select(m => m.Bucket), Is.EqualTo(new[] { ResidualBucket.String }));
        }
    }

    [Test]
    public async Task ScopedScan_ClassifiesCommentAndString()
    {
        var document = BuildDocument(Source);
        var scope = TextSpan.FromBounds(0, Source.IndexOf("public void M()", StringComparison.Ordinal));

        var mentions = await ResidualMentionScanner.ScanAsync(document, scope, null, "OldName", CancellationToken.None);

        Assert.That(mentions.Select(m => m.Bucket), Is.EqualTo(new[] { ResidualBucket.Comment, ResidualBucket.String }));
    }
}
