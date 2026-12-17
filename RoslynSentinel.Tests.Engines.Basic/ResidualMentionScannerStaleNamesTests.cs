using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Engines.Basic.TypeFiles;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>Tests for <see cref="ResidualMentionScanner.ScanStaleNamesAsync"/>: in-memory documents and no solution root, so no file or process is touched.</summary>
[TestFixture]
public class ResidualMentionScannerStaleNamesTests
{
    private static readonly string[] StaleNames = ["Acme.Core.Util.Parser", "Core.Util.Parser", "Util.Parser", "Acme.Core.Util"];

    private static async Task<List<ResidualMention>> ScanAsync(params string[] lines)
    {
        var solution = new AdhocWorkspace().CurrentSolution;
        var projectId = ProjectId.CreateNewId();
        solution = solution.AddProject(projectId, "Demo", "Demo", LanguageNames.CSharp);
        solution = solution.AddDocument(DocumentId.CreateNewId(projectId), "Sample.cs", SourceText.From(string.Join("\n", lines)), filePath: Path.Combine(Path.GetTempPath(), "StaleNames", "Sample.cs"));
        return await ResidualMentionScanner.ScanStaleNamesAsync(solution, null, StaleNames, CancellationToken.None);
    }

    [Test]
    public async Task SuffixInStringsAndComments_IsAMention_AlsoWithATrailingMember()
    {
        var mentions = await ScanAsync(
            "// see Util.Parser.Run",
            "class A",
            "{",
            "    string S = \"Core.Util.Parser\";",
            "    string T = \"Acme.Core.Util.\" + nameof(A);",
            "}");

        Assert.That(mentions.Select(m => (m.LineNumber, m.Bucket)), Is.EqualTo(new[]
        {
            (1, ResidualBucket.Comment),
            (4, ResidualBucket.String),
            (5, ResidualBucket.String),
        }));
    }

    [Test]
    public async Task ForeignPrefixBareNameAndLongerIdentifier_AreNotMentions()
    {
        var mentions = await ScanAsync(
            "// Other.Util.Parser",
            "// Parser",
            "// Util.ParserX",
            "// XUtil.Parser",
            "class A { }");

        Assert.That(mentions, Is.Empty);
    }

    [Test]
    public async Task CodeReferences_AreNotMentions_AndDoNotHideALaterCommentOnTheSameLine()
    {
        var mentions = await ScanAsync("class A { object O = Util.Parser.Run; } // Util.Parser", "class B { object O = Util.Parser.Run; }");

        Assert.That(mentions.Select(m => (m.LineNumber, m.Bucket)), Is.EqualTo(new[] { (1, ResidualBucket.Comment) }));
    }
}
